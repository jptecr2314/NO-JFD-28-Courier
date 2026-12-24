using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Unity.Collections;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner report 02/12/2026: leaving the hangar, a light touch of the wing on the side and the whole wing comes apart
    // like lego. Measured with a hangar-like wall meeting the left wingtip (flight-wingtap1-20261202-162400 and the
    // wtfront/wtside/wttaxi/wtcrash runs of the same day):
    // - the first contact was on the 73 kg tip slat: impulse 2403 N s gave the native AeroPart impact load 201 g on the
    //   slat's own body (the same impulse is 0.05 g on the 280 t aircraft), 132 HP, and the slat broke off
    //   (FreshStructureDamage.Contact now evaluates the native impact with the attached assembly's mass);
    // - the contact solver stops the touched section in one physics step and the whole airframe's momentum goes through
    //   its joint: at 1.5 m/s the wingtip joint saw 1.9 MN against 0.84 MN; at 8 m/s the wing, an engine, the forward
    //   fuselage and the cockpit joints all broke in the same step (up to 10.6 MN).
    // Same day, owner asked for ground and aircraft contact: rolled onto the outboard nacelle at 1.5 m/s the engine joint
    // saw 0.56 MN (limit 0.56 MN) and the engine came off (wtg2); the nose nudging a parked aircraft lost its shell
    // sections (wtnose). On its gear the Courier touches the ground only through the wheels (its lowest collider is
    // 2.8 m up), so any collider contact with the ground is a strike, not support.
    // A native aircraft is one rigid body: the obstacle stops all of it and the impact costs HP. Here, for a contact with
    // the static or kinematic world, or with an attached body of another aircraft, that closes slower than CrushSpeed:
    // - in the solver step the touched section passes at most JointShare of its own joint limit, shared between its
    //   contact pairs and leaving room for friction (held to MaxFriction): a nacelle with two colliders sliding on the
    //   runway at 60 m/s broke its joint on friction (c28-gland);
    // - on the next step the joined assembly answers as one rigid body: the impulse that ends the closing at the
    //   contact point, through the assembly's summed mass and inertia (and the other aircraft's, if any), applied to
    //   every body as the motion of one rigid body, so no joint carries it. A wingtip strike turns the aircraft; the
    //   same velocity change on every body lifted the whole aircraft off a tip strike and dropped it on its gear (c28b-g5).
    //   The touched sections absorb the energy: each takes its joint limit (or its parent's, if stronger) x CrushDepth
    //   before it comes off (HP from full to past its integrity threshold, through the native damage path). When the
    //   energy is more than they hold, they come off and the rest of the closing stays for the next contact. A native
    //   aircraft on the other side takes the opposite impulse and the native impact damage for it; another Courier
    //   handles its own side.
    // Faster impacts, vehicles, cargo and debris keep the native contact.
    internal sealed class CourierContactCompliance:MonoBehaviour
    {
        internal const float CrushSpeed=25f,MaxNormalY=.6f,JointShare=.5f,CrushDepth=2f,MaxFriction=.3f;
        [System.ThreadStatic]private static Dictionary<int,int> pairCount;
        private struct Body{public float Impulse;public Vector3 Com;}
        private struct Hit{public float Closing;public Vector3 Away,Obstacle,Point;public int Other,OtherCollider;}
        private struct Foreign{public Rigidbody Rb;public UnitPart Part;public CourierContactCompliance Complied;}
        // Written on the main thread in FixedUpdate, read by the physics callback during the simulation step that follows.
        private static readonly Dictionary<int,Body> bodies=new Dictionary<int,Body>();
        // body -> owning aircraft, for our bodies and every attached body of the aircraft near any Courier
        private static readonly Dictionary<int,int> owner=new Dictionary<int,int>();
        private static readonly HashSet<int> kinematicWorld=new HashSet<int>();
        private static readonly Dictionary<CourierContactCompliance,HashSet<int>> kinematicByOwner=new Dictionary<CourierContactCompliance,HashSet<int>>();
        private readonly Dictionary<int,Foreign> neighbours=new Dictionary<int,Foreign>();
        private readonly HashSet<Aircraft> nearUnits=new HashSet<Aircraft>();
        private readonly HashSet<int> kinematicIds=new HashSet<int>();
        private readonly List<Collider> componentBuffer=new List<Collider>();
        private readonly List<(AeroPart Part,Hit Hit)> pendingHits=new List<(AeroPart Part,Hit Hit)>();
        // The first response in a fixed step must not reduce the relative speed
        // read by the second aircraft. Store the pre-response twist lazily.
        private struct Motion { internal Vector3 Velocity,Angular,Center; }
        private static readonly Dictionary<int,Motion> priorMotion=new Dictionary<int,Motion>();
        private static double motionStep=double.NaN;
        private static Vector3 VelocityAt(Rigidbody body,Vector3 point)
        {
            if(!priorMotion.TryGetValue(body.GetInstanceID(),out var state))return body.GetPointVelocity(point);
            return state.Velocity+Vector3.Cross(state.Angular,point-state.Center);
        }
        private static void Remember(Rigidbody body)
        {
            int id=body.GetInstanceID();
            if(!priorMotion.ContainsKey(id))priorMotion[id]=new Motion{Velocity=body.velocity,Angular=body.angularVelocity,Center=body.worldCenterOfMass};
        }
        private static readonly HashSet<int> externalIds=new HashSet<int>();
        private static void RefreshEntries()
        {
            kinematicWorld.Clear();
            foreach(var ids in kinematicByOwner.Values)kinematicWorld.UnionWith(ids);
            foreach(int id in externalIds)if(!bodies.ContainsKey(id))owner.Remove(id);
            externalIds.Clear();
            foreach(var map in foreignByOwner.Values)foreach(var kv in map)
            {
                var part=kv.Value.Part;
                if(!part||!kv.Value.Rb||bodies.ContainsKey(kv.Key))continue;
                owner[kv.Key]=part.parentUnit?part.parentUnit.GetInstanceID():kv.Key;
                externalIds.Add(kv.Key);
            }
        }
        private static readonly Dictionary<CourierContactCompliance,Dictionary<int,Foreign>> foreignByOwner=new Dictionary<CourierContactCompliance,Dictionary<int,Foreign>>();
        private static readonly Dictionary<int,AeroPart> foreignColliders=new Dictionary<int,AeroPart>();
        private static readonly Dictionary<int,CourierContactCompliance> byAircraft=new Dictionary<int,CourierContactCompliance>();
        // Closing contacts per body, written by the callback (possibly several threads), drained on the main thread.
        private static readonly object gate=new object();private static readonly Dictionary<int,Hit> hits=new Dictionary<int,Hit>();
        private static bool hooked;
        internal static long CappedPoints,Stops;internal static float AbsorbedJ,CrushHp,ForeignHp;
        private NativePartitionController graph;private Aircraft aircraft;private int aircraftId;
        private readonly Dictionary<int,AeroPart> mine=new Dictionary<int,AeroPart>();private float nextScan;
        private static Collider[] near=new Collider[1024];
        internal static int BufferGrowths;
        internal void Bind(NativePartitionController controller)
        {
            graph=controller;aircraft=controller.GetComponent<Aircraft>();aircraftId=aircraft?aircraft.GetInstanceID():controller.GetInstanceID();byAircraft[aircraftId]=this;
            if(!hooked){hooked=true;Physics.ContactModifyEvent+=Modify;Physics.ContactModifyEventCCD+=Modify;}
        }
        private void FixedUpdate()
        {
            // The table is rebuilt before Absorb: a part that comes off in Absorb keeps its capped contact for this step,
            // while its joint (destroyed at the end of the frame) still exists. Taken out first, its native rigid contact
            // pushed the rest of the aircraft through that joint (4.5 MN, wttaxi5-new-20261202).
            foreach(var id in mine.Keys){bodies.Remove(id);if(owner.TryGetValue(id,out var o)&&o==aircraftId)owner.Remove(id);}mine.Clear();
            if(!graph||!graph.Ready)return;
            if(Time.fixedTimeAsDouble!=motionStep){motionStep=Time.fixedTimeAsDouble;priorMotion.Clear();}
            bool scan=Time.time>=nextScan;if(scan)nextScan=Time.time+.25f;
            foreach(var p in graph.Parts.Values)
            {
                if(!p||!p.rb||p.IsDetached())continue;
                float limit=JointLimit(p);if(float.IsInfinity(limit))continue;// the core and welded actors keep the native contact
                int id=p.rb.GetInstanceID();if(mine.ContainsKey(id))continue;
                bodies[id]=new Body{Impulse=limit*JointShare*Time.fixedDeltaTime,Com=p.rb.worldCenterOfMass};mine[id]=p;owner[id]=aircraftId;
                if(scan)
                {
                    p.GetComponentsInChildren(true,componentBuffer);
                    foreach(var c in componentBuffer)if(c&&!c.isTrigger&&!c.hasModifiableContacts)c.hasModifiableContacts=true;
                }
            }
            if(scan)Scan();
            Absorb();
        }
        // Kinematic world bodies (hangar doors, moving buildings) and the attached bodies of other aircraft near this one.
        private void Scan()
        {
            var kin=kinematicIds;var foreign=neighbours;var units=nearUnits;
            kin.Clear();foreign.Clear();units.Clear();
            int n;
            while((n=Physics.OverlapSphereNonAlloc(graph.transform.position,90f,near,~0,QueryTriggerInteraction.Ignore))==near.Length)
            {
                // A dense apron must not lose the last aircraft or a door.
                near=new Collider[checked(near.Length*2)];BufferGrowths++;
            }
            for(int i=0;i<n;i++)
            {
                var c=near[i];near[i]=null;if(!c)continue;var r=c.attachedRigidbody;if(!r||mine.ContainsKey(r.GetInstanceID()))continue;
                var unit=c.GetComponentInParent<Unit>();var part=c.GetComponentInParent<UnitPart>();if(!unit&&part)unit=part.parentUnit;
                if(r.isKinematic){if(!(unit is Aircraft))kin.Add(r.GetInstanceID());continue;}
                if(unit is Aircraft other&&other!=aircraft)units.Add(other);
            }
            foreach(var other in units)
            {
                int oid=other.GetInstanceID();byAircraft.TryGetValue(oid,out var complied);
                foreach(var p in other.partLookup)
                {
                    if(!p||!p.rb||p.rb.isKinematic||p is AeroPart ap&&ap.IsDetached())continue;
                    int id=p.rb.GetInstanceID();if(!foreign.ContainsKey(id))foreign[id]=new Foreign{Rb=p.rb,Part=p,Complied=complied};
                    if(!complied&&p is AeroPart aero)
                    {
                        p.GetComponentsInChildren(true,componentBuffer);
                        foreach(var c in componentBuffer)if(c&&!c.isTrigger)foreignColliders[c.GetInstanceID()]=aero;
                    }
                }
            }
            componentBuffer.Clear();
            foreignByOwner[this]=foreign;kinematicByOwner[this]=kin;
            RefreshEntries();
            if(foreignColliders.Count>4096)foreignColliders.Clear();
        }
        private static float JointLimit(AeroPart p)
        {
            float limit=float.PositiveInfinity;
            foreach(var d in(PartJoint[])NativePartitionIntegration.Get(p,"joints"))if(d.joint)limit=Mathf.Min(limit,d.joint.breakForce);
            return limit;
        }
        // A small section crushes against the structure it is mounted on (a tip slat with the wingtip behind it):
        // it absorbs with the stronger of its own and its parent's joint limit.
        private static float Capacity(AeroPart p)
        {
            float limit=JointLimit(p);
            foreach(var d in(PartJoint[])NativePartitionIntegration.Get(p,"joints"))if(d.joint&&d.connectedPart is AeroPart parent){float up=JointLimit(parent);if(!float.IsInfinity(up))limit=Mathf.Max(limit,up);}
            return float.IsInfinity(limit)?0:limit*CrushDepth;
        }
        private bool TryForeign(int id,out Foreign f)
        {
            foreach(var map in foreignByOwner.Values)if(map.TryGetValue(id,out f)&&f.Rb)return true;
            f=default;return false;
        }
        // A set of bodies moved as one rigid body: mass, centre of mass and inverse world inertia (parallel axis sum).
        private struct Rigid
        {
            public float Mass;public Vector3 Com;public Matrix4x4 InvInertia;public List<Rigidbody> Bodies;
            internal static Rigid Of(List<Rigidbody> set)
            {
                var r=new Rigid{Bodies=set};foreach(var b in set){r.Mass+=b.mass;r.Com+=b.worldCenterOfMass*b.mass;}if(r.Mass<=0)return r;r.Com/=r.Mass;
                var I=Matrix4x4.zero;
                foreach(var b in set)
                {
                    var R=Matrix4x4.Rotate(b.rotation*b.inertiaTensorRotation);var D=Matrix4x4.Scale(b.inertiaTensor);var own=R*D*R.transpose;
                    var d=b.worldCenterOfMass-r.Com;float dd=d.sqrMagnitude;
                    for(int i=0;i<3;i++)for(int j=0;j<3;j++)I[i,j]+=own[i,j]+b.mass*((i==j?dd:0f)-d[i]*d[j]);
                }
                I[3,3]=1;r.InvInertia=I.inverse;r.InvInertia[3,3]=0;return r;
            }
            // velocity change at the point per unit impulse along n
            internal float InverseMass(Vector3 point,Vector3 n){if(Mass<=0)return 0;var r=point-Com;return 1f/Mass+Vector3.Dot(Vector3.Cross(InvInertia.MultiplyVector(Vector3.Cross(r,n)),r),n);}
            internal void Apply(Vector3 point,Vector3 impulse)
            {
                var dv=impulse/Mass;var dw=InvInertia.MultiplyVector(Vector3.Cross(point-Com,impulse));
                foreach(var b in Bodies)if(b&&!b.isKinematic){Remember(b);b.velocity+=dv+Vector3.Cross(dw,b.worldCenterOfMass-Com);b.angularVelocity+=dw;}
            }
        }
        // Contacts of the previous step: the joined assembly answers as one rigid body (what a native aircraft is): the
        // impulse that ends the closing at the contact point, through the assembly's mass and inertia (a wingtip strike
        // turns the aircraft, a nose contact stops it), with the energy charged to the touched parts.
        private void Absorb()
        {
            if(mine.Count==0)return;var mineHits=pendingHits;mineHits.Clear();
            lock(gate){if(hits.Count==0)return;foreach(var kv in mine)if(hits.TryGetValue(kv.Key,out var h)){mineHits.Add((kv.Value,h));hits.Remove(kv.Key);}}
            if(mineHits.Count==0)return;
            foreach(var group in mineHits.Where(x=>x.Part&&x.Part.rb&&!x.Part.IsDetached()).GroupBy(x=>graph.AssemblyRoot(x.Part)))
            {
                var self=Rigid.Of(graph.AssemblyBodies(group.First().Part));if(self.Mass<=0)continue;
                // the strongest current closing in the group, measured again now (after the capped step)
                AeroPart lead=null;Hit leadHit=default;float closing=0;Rigid other=default;Foreign foreign=default;bool dynamic=false;
                foreach(var (part,hit) in group)
                {
                    Foreign f=default;bool dyn=hit.Other!=0&&TryForeign(hit.Other,out f);if(hit.Other!=0&&!dyn&&!kinematicWorld.Contains(hit.Other))continue;
                    var o=dyn?Rigid.Of(f.Complied&&f.Complied.graph?f.Complied.graph.AssemblyBodies(f.Part):new List<Rigidbody>{f.Rb}):default;
                    var ov=dyn?(f.Complied?VelocityAt(f.Rb,hit.Point):f.Rb.GetPointVelocity(hit.Point)):hit.Obstacle;
                    float c=-Vector3.Dot((dyn&&f.Complied?VelocityAt(part.rb,hit.Point):part.rb.GetPointVelocity(hit.Point))-ov,hit.Away);
                    if(c>closing){closing=c;leadHit=hit;lead=part;other=o;foreign=f;dynamic=dyn;}
                }
                if(!lead||closing<=.01f)continue;
                var n=leadHit.Away;float inv=self.InverseMass(leadHit.Point,n)+(dynamic?other.InverseMass(leadHit.Point,n):0f);if(inv<=0)continue;
                float effective=1f/inv;var touched=group.Select(x=>x.Part).Distinct().ToList();
                float energy=.5f*effective*closing*closing,capacity=touched.Sum(Capacity);
                float share=capacity>0?Mathf.Min(1f,energy/capacity):1f;float dv=share<1f?closing:Mathf.Sqrt(2f*capacity/effective);
                float J=effective*dv;self.Apply(leadHit.Point,n*J);
                if(dynamic&&!foreign.Complied)ChargeNative(foreign,leadHit,other,J);
                Stops++;AbsorbedJ+=Mathf.Min(energy,capacity);
                foreach(var p in touched)
                {
                    float integrity=(float)NativePartitionIntegration.Get(p,"integrityThreshold");float damage=share*(100f-integrity+1f);
                    if(damage<.05f)continue;CrushHp+=damage;Damage(p,damage);
                }
            }
        }
        // A native aircraft takes the opposite impulse, and the native impact damage for it (AeroPart.OnCollisionEnter
        // reads impulse / step / own mass from a rigid contact).
        private static void ChargeNative(Foreign f,Hit hit,Rigid other,float J)
        {
            if(J<=0||!f.Rb)return;other.Apply(hit.Point,-hit.Away*J);
            var part=foreignColliders.TryGetValue(hit.OtherCollider,out var ap)&&ap?ap:f.Part as AeroPart;if(!part)return;
            if(!(NativePartitionIntegration.Get(part,"impactDamage") is ImpactDamage impact))return;
            float g=J/Time.fixedDeltaTime/(f.Rb.mass*9.81f),damage=(g-impact.threshold)*impact.multiplier;
            if(damage>0){ForeignHp+=damage;Damage(part,damage);}
        }
        private static void Damage(AeroPart p,float damage)
        {
            if(!p.parentUnit||!p.parentUnit.LocalSim)return;
            if(p.parentUnit.IsServer)p.TakeDamage(0,0,1,0,damage,PersistentID.None);
            else p.parentUnit.Damage((DamageableIndex)NativePartitionIntegration.Get(p,"id"),new DamageInfo(0,0,0,damage));
        }
        private void OnDestroy()
        {
            lock(gate)foreach(var id in mine.Keys){hits.Remove(id);bodies.Remove(id);owner.Remove(id);}
            mine.Clear();kinematicByOwner.Remove(this);foreignByOwner.Remove(this);RefreshEntries();
            if(byAircraft.TryGetValue(aircraftId,out var me)&&me==this)byAircraft.Remove(aircraftId);
            if(byAircraft.Count==0)
            {
                priorMotion.Clear();foreignColliders.Clear();lock(gate)hits.Clear();
                if(hooked){Physics.ContactModifyEvent-=Modify;Physics.ContactModifyEventCCD-=Modify;hooked=false;}
            }
        }
        private static void Modify(PhysicsScene scene,NativeArray<ModifiableContactPair> pairs)
        {
            // a body touching in several pairs (an engine with two colliders on the runway) shares one budget
            var share=pairCount??(pairCount=new Dictionary<int,int>());share.Clear();
            for(int k=0;k<pairs.Length;k++)
            {
                int a=pairs[k].bodyInstanceID,b=pairs[k].otherBodyInstanceID;
                if(bodies.ContainsKey(a)&&Obstacle(a,b))share[a]=share.TryGetValue(a,out var ca)?ca+1:1;
                if(bodies.ContainsKey(b)&&Obstacle(b,a))share[b]=share.TryGetValue(b,out var cb)?cb+1:1;
            }
            for(int k=0;k<pairs.Length;k++)
            {
                var pair=pairs[k];int a=pair.bodyInstanceID,b=pair.otherBodyInstanceID;
                bool aMine=bodies.TryGetValue(a,out var bodyA),bMine=bodies.TryGetValue(b,out var bodyB);if(!aMine&&!bMine)continue;
                // what each side meets: the static world (0), the kinematic world, or an attached body of another aircraft
                bool aOk=aMine&&Obstacle(a,b),bOk=bMine&&Obstacle(b,a);if(!aOk&&!bOk)continue;
                int count=pair.contactCount;if(count<=0)continue;
                float cap=float.PositiveInfinity;if(aOk)cap=bodyA.Impulse/share[a];if(bOk)cap=Mathf.Min(cap,bodyB.Impulse/share[b]);float each=cap/count;
                Hit bestA=default,bestB=default;
                for(int i=0;i<count;i++)
                {
                    // PhysX normals point from the second shape to the first: it pushes body a off body b.
                    var normal=pair.GetNormal(i);var point=pair.GetPoint(i);var rel=pair.bodyVelocity-pair.otherBodyVelocity;
                    float closingA=-Vector3.Dot(rel+(aMine?Vector3.Cross(pair.bodyAngularVelocity,point-bodyA.Com):Vector3.zero)-(bMine?Vector3.Cross(pair.otherBodyAngularVelocity,point-bodyB.Com):Vector3.zero),normal);
                    if(closingA>=CrushSpeed)continue;
                    // the joint carries the normal and the friction impulse: friction is held to MaxFriction and the normal
                    // budget leaves room for it (a nacelle sliding on the runway at 60 m/s broke its joint on friction, c28-gland)
                    float mu=Mathf.Min(pair.GetDynamicFriction(i),MaxFriction);pair.SetDynamicFriction(i,mu);pair.SetStaticFriction(i,Mathf.Min(pair.GetStaticFriction(i),MaxFriction));
                    float limit=each/(1f+mu);if(pair.GetMaxImpulse(i)>limit){pair.SetMaxImpulse(i,limit);Interlocked.Increment(ref CappedPoints);}
                    var away=normal;if(Mathf.Abs(away.y)<MaxNormalY){away.y=0;}away.Normalize();// walls push sideways only; ground strikes push up
                    if(aOk&&closingA>bestA.Closing)bestA=new Hit{Closing=closingA,Away=away,Point=point,Obstacle=pair.otherBodyVelocity,Other=b,OtherCollider=pair.otherColliderInstanceID};
                    if(bOk&&closingA>bestB.Closing)bestB=new Hit{Closing=closingA,Away=-away,Point=point,Obstacle=pair.bodyVelocity,Other=a,OtherCollider=pair.colliderInstanceID};
                }
                if(bestA.Closing>0||bestB.Closing>0)lock(gate)
                {
                    if(bestA.Closing>0&&(!hits.TryGetValue(a,out var oldA)||oldA.Closing<bestA.Closing))hits[a]=bestA;
                    if(bestB.Closing>0&&(!hits.TryGetValue(b,out var oldB)||oldB.Closing<bestB.Closing))hits[b]=bestB;
                }
            }
        }
        // Runs on the physics threads: only the tables filled on the main thread.
        private static bool Obstacle(int own,int other)
        {
            if(other==0||kinematicWorld.Contains(other))return true;
            return owner.TryGetValue(other,out var o)&&owner.TryGetValue(own,out var me)&&o!=me;
        }
    }
}
