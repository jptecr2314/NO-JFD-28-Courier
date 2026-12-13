using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using Object=UnityEngine.Object;
using K=Japensou.NuclearOption.CurrentDamage.FreshRuptureKernel;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Opt-in visual backend for the Courier refit. Native HP, forces, joints and
    // physical contacts remain synchronous. Only mesh work is scheduled here.
    internal sealed class CourierDamageVisuals:IDisposable
    {
        private const double FrameBudgetMs=.65;
        private const int Batch=16,LipBudget=2048;
        private sealed class Operation
        {
            internal string SourceId;internal int Kind,Stage,Seed,Direction;
            internal Vector3 Center,Axis;internal K.Wound Wound;internal FreshPartProfile Profile;internal float Area,Radius;internal bool Distributed,Rejected,NeedsAreaCheck;
        }
        private sealed class Surface
        {
            internal NativePartitionSurface Meta;internal MeshFilter Filter;internal MeshRenderer Renderer;
            internal Mesh Original,Changed,LipMesh;internal Vector2[] BaseUv;internal GameObject LipObject;
            internal Bounds HealthBounds;internal int TriangleCount;
            internal Vector3 ToMeters=Vector3.one,ToMeshUnits=Vector3.one;
            internal TriangleBuffer Faces,Lips;internal readonly List<Operation> Operations=new List<Operation>();
            internal int Epoch,Applied;internal bool Rebuild;
            internal float SkinArea=-1;
            internal bool AwaitingArea;
            private double openArea;
            internal float OpenArea=>(float)openArea;
            internal void AddHole(Operation op)
            {
                Operations.Add(op);
                openArea+=op.Area;
                AwaitingArea|=op.NeedsAreaCheck;
            }
            // Compact in event order. Existing holes, seams and non-capped
            // contact tears keep their position when an area read completes.
            internal int RecountHoles()
            {
                openArea=0;AwaitingArea=false;
                int kept=0;
                for(int i=0;i<Operations.Count;i++)
                {
                    var op=Operations[i];
                    if(op.NeedsAreaCheck&&SkinArea>=0)
                    {
                        if(OpenArea+op.Area>OpenLimit*SkinArea)continue;
                        op.NeedsAreaCheck=false;
                    }
                    AwaitingArea|=op.NeedsAreaCheck;
                    if(op.Kind==0)openArea+=op.Area;
                    if(i!=kept)Operations[kept]=op;
                    kept++;
                }
                int removed=Operations.Count-kept;
                if(removed>0)Operations.RemoveRange(kept,removed);
                return removed;
            }
            internal float Target,TopUpHp;internal Matrix4x4 ToAircraft,FromAircraft;internal bool AxisShell;internal readonly List<Vector3> Hotspots=new List<Vector3>();internal string TopUpId;internal FreshPartProfile TopUpProfile;internal int TopUpIndex,DistributedCount;
            internal Mesh SampledMesh,SootMesh;internal float[] Cumulative;internal Vector3[] SampleVertices;internal int[] SampleTriangles;internal GameObject SootObject;
        }
        private readonly NativePartitionController graph;
        private readonly List<Surface> surfaces=new List<Surface>();
        private readonly Dictionary<string,Surface[]> owners=new Dictionary<string,Surface[]>();
        private readonly Dictionary<string,int> stages=new Dictionary<string,int>();
        private readonly Queue<Surface> queue=new Queue<Surface>();private readonly HashSet<Surface> queued=new HashSet<Surface>();
        private readonly Stopwatch watch=new Stopwatch();private IEnumerator active;private Material lipMaterial;
        private int channel,sequence;private bool disposed;private Mesh stagedMesh,stagedLip,stagedSoot;
        private static int preparation;private static CourierDamageVisuals preparationOwner;private string phase="idle";
        internal int Commits,NoOpCuts,Cancelled,RejectedGrowth,ChangedSurfaces,GeneratedLipTriangles;
        internal int DeferredHits,AreaResolutions,LodRebuilds;
        internal static bool SootReady=>sootMaterial&&sootTexture;
        internal double PeakStepMs,TotalStepMs;internal string PeakStepPhase;internal int Pending=>queue.Count+(active!=null?1:0)+topUp.Count;
        internal int LipObjects=>surfaces.Count(s=>s.LipObject);
        internal int DeferredHidden=>surfaces.Count(s=>s.Renderer&&!s.Renderer.enabled&&s.Operations.Count>0&&(s.Rebuild||s.Applied<s.Operations.Count));
        private static bool NeedsWork(Surface s)=>s.Rebuild||s.Applied<s.Operations.Count;

        internal CourierDamageVisuals(NativePartitionController owner,int paintChannel)
        {
            graph=owner;channel=paintChannel;
            foreach(var meta in owner.Parts.Values.SelectMany(p=>p.GetComponentsInChildren<NativePartitionSurface>(true)).Distinct())
                surfaces.Add(new Surface{Meta=meta,Filter=meta.GetComponent<MeshFilter>(),Renderer=meta.GetComponent<MeshRenderer>(),Original=meta.Original?meta.Original:meta.GetComponent<MeshFilter>().sharedMesh});
            if(graph.Presentation)foreach(var s in surfaces)if(!s.Meta.BakedInterior)s.Original=graph.Presentation.SourceMesh(s.Filter,s.Original);
            foreach(var group in surfaces.GroupBy(s=>s.Meta.PartId))owners[group.Key]=group.ToArray();
            foreach(var s in surfaces)
            {
                // Damage profiles use metres, including when an authored mesh keeps a
                // centimetre-scale transform after its part breaks away.
                var transform=s.Filter.transform;
                s.ToMeters=new Vector3(transform.TransformVector(Vector3.right).magnitude,
                    transform.TransformVector(Vector3.up).magnitude,transform.TransformVector(Vector3.forward).magnitude);
                for(int axis=0;axis<3;axis++)if(s.ToMeters[axis]<1e-6f)s.ToMeters[axis]=1f;
                s.ToMeshUnits=new Vector3(1f/s.ToMeters.x,1f/s.ToMeters.y,1f/s.ToMeters.z);
                s.TriangleCount=(int)s.Original.GetIndexCount(0)/3;s.HealthBounds=s.Original.bounds;
                if(s.Meta.Fresh&&!s.Meta.BakedInterior)foreach(var other in owners[s.Meta.PartId].Where(o=>o.Meta.Fresh))
                {
                    var b=other.Original.bounds;
                    for(int mask=0;mask<8;mask++){var p=new Vector3((mask&1)==0?b.min.x:b.max.x,(mask&2)==0?b.min.y:b.max.y,(mask&4)==0?b.min.z:b.max.z);s.HealthBounds.Encapsulate(s.Filter.transform.InverseTransformPoint(other.Filter.transform.TransformPoint(p)));}
                }
                s.HealthBounds=MetricBounds(s,s.HealthBounds);
            }
            lipMaterial=new Material(CurrentAirframeDamagePlugin.Assets[graph.SourceKey].Plain){name="Courier family exposed airframe metal"};
            var metal=new Color(.36f,.38f,.39f,1f);
            if(lipMaterial.HasProperty("_BaseColor"))lipMaterial.SetColor("_BaseColor",metal);
            if(lipMaterial.HasProperty("_Color"))lipMaterial.SetColor("_Color",metal);
            if(lipMaterial.HasProperty("_Smoothness"))lipMaterial.SetFloat("_Smoothness",.21f);
            if(lipMaterial.HasProperty("_Metallic"))lipMaterial.SetFloat("_Metallic",.32f);
            if(lipMaterial.HasProperty("_Cull"))lipMaterial.SetFloat("_Cull",0f);
            if(preparation==0){preparation=1;preparationOwner=this;graph.StartCoroutine(PrepareVisualPath());}
        }
        private IEnumerator PrepareVisualPath()
        {
            // Exercise only this visual backend on an invisible disposable
            // quad during aircraft loading. Never warm native HP or physics.
            var go=new GameObject("Courier visual preparation"){hideFlags=HideFlags.HideAndDontSave};go.SetActive(false);var filter=go.AddComponent<MeshFilter>();go.AddComponent<MeshRenderer>();var meta=go.AddComponent<NativePartitionSurface>();meta.PartId="visual preparation";
            var mesh=new Mesh();mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(1,1,0),new Vector3(-1,1,0)};mesh.normals=Enumerable.Repeat(Vector3.forward,4).ToArray();mesh.tangents=Enumerable.Repeat(new Vector4(1,0,0,1),4).ToArray();mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};mesh.triangles=new[]{0,1,2,0,2,3};mesh.RecalculateBounds();filter.sharedMesh=mesh;
            var s=new Surface{Meta=meta,Filter=filter,Renderer=go.GetComponent<MeshRenderer>(),Original=mesh,TriangleCount=2};var p=NativePartitionIntegration.Assets[graph.SourceKey].Profiles.ById.Values.First();
            var wound=K.Prepare(Vector3.zero,Vector3.forward,Vector3.right,.2f,1.1f,.05f,7,917);s.AddHole(new Operation{SourceId=meta.PartId,Kind=0,Center=Vector3.zero,Axis=Vector3.forward,Wound=wound,Profile=p,Seed=917,Radius=.2f});
            s.Operations.Add(new Operation{SourceId=meta.PartId,Kind=1,Center=Vector3.left,Axis=Vector3.right,Profile=p,Direction=1,Seed=918});
            bool finished=false;int beforeCommits=Commits,beforeNoOps=NoOpCuts;
            try
            {
                // A very small test cut can produce zero decal triangles.
                // Prepare the shared material explicitly, even in that case.
                if(!sootMaterial)
                {
                    var pixels=Task.Run(BuildSootPixels);
                    var pending=Wait(pixels,"soot prewarm");
                    while(pending.MoveNext())yield return null;
                    if(!pixels.IsFaulted)
                    {
                        var prepare=PrepareSootMaterial(pixels.Result);
                        while(prepare.MoveNext())yield return null;
                    }
                }
                var work=Process(s);
                var slice=Stopwatch.StartNew();
                while(work.MoveNext())
                {
                    if(work.Current is Task task)
                    {
                        while(!task.IsCompleted)yield return null;
                    }
                    else if(slice.Elapsed.TotalMilliseconds<FrameBudgetMs)continue;
                    else yield return null;
                    slice.Restart();
                }
                finished=true;
            }
            finally{ReleaseChanged(s);ReleaseLips(s);ReleaseStaged();Object.Destroy(mesh);Object.Destroy(go);Commits=beforeCommits;NoOpCuts=beforeNoOps;if(preparationOwner==this){preparation=finished?2:0;preparationOwner=null;}}
        }
        internal bool Exposed(string id)=>owners.TryGetValue(id,out var group)&&group.Any(s=>s.Operations.Count>0);
        private static Bounds MetricBounds(Surface surface,Bounds bounds)=>
            new Bounds(Vector3.Scale(bounds.center,surface.ToMeters),Vector3.Scale(bounds.size,surface.ToMeters));
        private static Vector3 MetricPoint(Surface surface,Vector3 point)=>
            Vector3.Scale(surface.Filter.transform.InverseTransformPoint(point),surface.ToMeters);
        private static Vector3 MetricDirection(Surface surface,Vector3 direction)=>
            Vector3.Scale(surface.Filter.transform.InverseTransformVector(direction),surface.ToMeters).normalized;
        private void Schedule(Surface s){if(queued.Add(s))queue.Enqueue(s);}
        private void Reset(Surface s){s.Epoch++;s.Rebuild=true;s.Applied=0;Schedule(s);}
        // Owner references 24/11/2026 (Centurion / Darkreach at 0 % health): stock skins show health-driven damage spread
        // over the whole part - many small ragged holes revealing the ribs, soot streaking aft, panels flat and attached.
        // Measured on the stock AircraftSkin shader (flight-stockshader3-20261124): open skin 1 % at 80 HP, 6 % at 60,
        // 10 % at 40, 12 % at 20, 13 % at 0 and nothing more below 0. The old whole-panel sine warp and uniform darkening
        // are not part of that look and are retired for skins; skins now receive distributed ragged hole clusters
        // up to that curve, plus soot decals around every hole.
        private static readonly float[] CurveHp={100f,90f,80f,60f,40f,20f,0f},CurveOpen={0f,0f,.01f,.06f,.10f,.12f,.13f};
        private const int MaxClustersPerCall=24,MaxDistributedPerSurface=110;
        private static readonly string[] ExteriorCategories={"wing_root","wing_mid","wing_outer","wing_rear_box","stabilizer","fin_root","fin_upper","tail_spine","flap","slat","spoiler","control"};
        internal int DistributedHoles;
        internal static float OpenTarget(float hp)
        {
            if(hp>=CurveHp[0])return 0f;if(hp<=0f)return CurveOpen[CurveOpen.Length-1];
            for(int i=1;i<CurveHp.Length;i++)if(hp>=CurveHp[i]){float t=(hp-CurveHp[i])/(CurveHp[i-1]-CurveHp[i]);return Mathf.Lerp(CurveOpen[i],CurveOpen[i-1],t);}
            return CurveOpen[CurveOpen.Length-1];
        }
        private static bool Skin(Surface s)=>s.Meta&&s.Filter&&s.Renderer&&!s.Meta.FixedReceiver&&!s.Meta.BakedInterior&&!s.Meta.Interior&&!s.Meta.InteriorFurniture;
        internal void Health(AeroPart owner,FreshPartProfile profile)
        {
            string id=owner.GetComponent<NativePartitionPart>().Id;
            int stage=owner.hitPoints>=95?0:owner.hitPoints>=65?1:owner.hitPoints>=35?2:3;
            if(!owners.TryGetValue(id,out var group)){if(!stages.TryGetValue(id,out var o0)||o0!=stage){stages[id]=stage;graph.Presentation?.Health(id,stage);}return;}
            if(!stages.TryGetValue(id,out var old)||old!=stage)
            {
                stages[id]=stage;graph.Presentation?.Health(id,stage);
                foreach(var s in group)if(s.Meta.Fresh&&s.Meta.BakedInterior)Tint(s,stage);
            }
            if(profile==null||profile.category==null)return;
            // Exterior sections that show health damage on the stock aircraft: fuselage skins, wings, tail and the
            // movable surfaces (owner references: wings and tail are as damaged as the fuselage).
            bool shell=profile.category.StartsWith("skin_",StringComparison.Ordinal);
            if(!shell&&Array.IndexOf(ExteriorCategories,profile.category)<0)return;
            float target=OpenTarget(owner.hitPoints)*.76f;if(target<=0f)return;
            int index=0;
            foreach(var s in group)
            {
                index++;if(!Skin(s))continue;
                if(target<=s.Target)continue;
                s.Target=target;s.AxisShell=shell;s.TopUpId=id;s.TopUpProfile=profile;s.TopUpHp=owner.hitPoints;s.TopUpIndex=index;topUp.Add(s);
            }
        }
        // Clusters are added a few at a time from Step() inside the frame budget, so a large health drop never
        // stalls one frame (flight-health1-20261124: 277-376 ms frames when every cluster was added in Health()).
        private readonly HashSet<Surface> topUp=new HashSet<Surface>();
        private bool TopUp(double budget)
        {
            if(topUp.Count==0)return false;var s=topUp.First();
            if(!s.Filter||!s.Meta){topUp.Remove(s);return true;}
            if(s.SampledMesh!=s.Original||s.Cumulative==null){active=PrepareSampler(s);return true;}
            if(s.Cumulative.Length==0){topUp.Remove(s);return true;}
            float goal=s.Target*s.SkinArea;int added=0;
            while(watch.Elapsed.TotalMilliseconds<budget&&added<MaxClustersPerCall)
            {
                if(s.OpenArea>=goal||s.DistributedCount>=MaxDistributedPerSurface||!AddCluster(s,s.TopUpId,s.TopUpProfile,s.TopUpHp,s.TopUpIndex)){topUp.Remove(s);break;}
                added++;
            }
            if(added>0)Schedule(s);return true;
        }
        private void SetArea(Surface s,float area)
        {
            s.SkinArea=area;
            AreaResolutions++;
            if(s.AwaitingArea)CappedHoles+=s.RecountHoles();
        }
        private IEnumerator PrepareSampler(Surface s)
        {
            var source=s.Original;
            int epoch=s.Epoch;
            if(!source||!source.isReadable)
            {
                if(s.SkinArea<0)SetArea(s,1f);
                s.SampledMesh=source;
                s.Cumulative=Array.Empty<float>();
                yield break;
            }
            var toMeters=s.ToMeters;
            var toAircraft=graph.transform.worldToLocalMatrix*s.Filter.transform.localToWorldMatrix*
                Matrix4x4.Scale(s.ToMeshUnits);
            phase="read sampling positions";
            var vertices=source.vertices;
            yield return null;
            if(!Current(s,epoch)||s.Original!=source)yield break;
            phase="read sampling indices";
            var indices=source.triangles;
            bool needsArea=s.SkinArea<0;
            bool areaOnly=s.Target<=0f;
            float area=0f,total=0f;
            float[] cumulative=null;
            phase="prepare damage sampler";
            var task=Task.Run(()=>
            {
                // Preserve the original area precision and sampling weights.
                if(needsArea)area=SurfaceArea(vertices,indices,toMeters);
                if(areaOnly)return;
                for(int i=0;i<vertices.Length;i++)vertices[i]=Vector3.Scale(vertices[i],toMeters);
                cumulative=new float[indices.Length/3];
                for(int i=0;i<cumulative.Length;i++)
                {
                    int start=i*3;
                    total+=Vector3.Cross(vertices[indices[start+1]]-vertices[indices[start]],
                        vertices[indices[start+2]]-vertices[indices[start]]).magnitude*.5f;
                    cumulative[i]=total;
                }
            });
            var wait=Wait(task,"health sampler");
            while(wait.MoveNext())yield return wait.Current;
            if(!Current(s,epoch)||s.Original!=source)yield break;
            if(needsArea&&s.SkinArea<0)SetArea(s,task.IsFaulted?1f:area);
            if(areaOnly)yield break;
            s.SampledMesh=source;
            s.Cumulative=task.IsFaulted||total<=1e-6f?Array.Empty<float>():cumulative;
            if(s.Cumulative.Length==0)yield break;
            // Outward side per sample: the two-sided skins carry both windings (flight-health7-20261124: half the holes
            // had their cavity outside), so each sampled normal is flipped to point away from the fuselage axis
            // (aircraft-local x=0, y=4.2 m; all Courier skin sections are shells).
            s.ToAircraft=toAircraft;s.FromAircraft=toAircraft.inverse;
            s.SampleVertices=vertices;s.SampleTriangles=indices;
        }
        // One damage cluster: a main ragged hole plus 0-3 smaller overlapping satellites, so the union outline is
        // irregular like the stock masks. Positions are area-weighted and deterministic per part/surface/count.
        private bool AddCluster(Surface s,string id,FreshPartProfile profile,float hp,int surfaceIndex)
        {
            int n=s.DistributedCount;int seed=unchecked(K.StableHash(id)*31+surfaceIndex*7919+n*104729);
            var cum=s.Cumulative;var v=s.SampleVertices;var t=s.SampleTriangles;
            // Stock damage is patchy, not uniform (owner references ref18/ref20): 60 % of new clusters gather near an
            // earlier one - best of six area-weighted samples - so damaged regions grow while others stay cleaner.
            bool gather=s.Hotspots.Count>0&&K.Noise(seed,8)<.6f;Vector3 hotspot=gather?s.Hotspots[(int)(K.Noise(seed,9)*s.Hotspots.Count)%s.Hotspots.Count]:Vector3.zero;
            Vector3 a=Vector3.zero,b=Vector3.zero,c=Vector3.zero,p=Vector3.zero;float best=float.MaxValue;
            for(int k=0;k<(gather?6:1);k++)
            {
                float pick=K.Noise(seed,100+k)*cum[cum.Length-1];int l=0,h=cum.Length-1;while(l<h){int mid=(l+h)/2;if(cum[mid]<pick)l=mid+1;else h=mid;}
                Vector3 ka=v[t[l*3]],kb=v[t[l*3+1]],kc=v[t[l*3+2]];float r1=(float)Math.Sqrt(K.Noise(seed,200+k)),r2=K.Noise(seed,300+k);var kp=ka*(1-r1)+kb*(r1*(1-r2))+kc*(r1*r2);
                float dist=gather?(kp-hotspot).sqrMagnitude:0f;if(dist<best){best=dist;a=ka;b=kb;c=kc;p=kp;}
            }
            var normal=Vector3.Cross(b-a,c-a);if(normal.sqrMagnitude<1e-12f)return false;normal.Normalize();
            Vector3 radial;
            if(s.AxisShell){var pa=s.ToAircraft.MultiplyPoint3x4(p);radial=s.FromAircraft.MultiplyVector(new Vector3(pa.x,pa.y-4.2f,0f));}
            else radial=p-s.HealthBounds.center; // wings, tail, movable surfaces: away from the section's own centre
            if(Vector3.Dot(normal,radial)<0f)normal=-normal;
            var tangent=Vector3.Cross(normal,Math.Abs(normal.y)<.8f?Vector3.up:Vector3.right).normalized;
            tangent=Quaternion.AngleAxis(K.Noise(seed,4)*360f,normal)*tangent;var bitangent=Vector3.Cross(normal,tangent);
            // The Courier is roughly twice the Darkreach's size; stock holes (~50 cm2) read as pinpricks on it
            // (flight-health1-20261124 hp60), so clusters are sized for the same on-screen look at the same framing.
            float grow=1f+.45f*Mathf.Clamp01((60f-hp)/60f);
            // heavy-tailed sizes: mostly small specks, some medium, a few large torn openings (stock masks)
            float q=K.Noise(seed,5);float radius=Math.Min((.024f+.035f*q+.24f*(float)Math.Pow(q,6))*grow,Math.Max(.03f,profile.tearMaxRadiusM));
            // Stock tears are jagged and often elongated, not round blobs (flight-health11-20261124 vs ref18): most
            // clusters stay near-round, a quarter stretch past 2x along a random direction.
            float sq=K.Noise(seed,6);float stretch=1f+.3f*sq+1.9f*sq*sq*sq;float depth=profile.tearDepthM+radius*.16f;
            // A few elongated openings among fine specks read like torn sheet metal.
            radius=Math.Min(radius*1.14f,Math.Max(.03f,profile.tearMaxRadiusM));
            stretch*=1f+.32f*K.Noise(seed,81);
            Add(s,id,profile,p,normal,tangent,radius,stretch,depth,seed,Mathf.PI*radius*radius*stretch);
            int satellites=Math.Min(4,1+(int)(K.Noise(seed,7)*2.99f)+(int)(radius/.06f));if(!gather)s.Hotspots.Add(p);
            for(int k=0;k<satellites;k++)
            {
                // Satellites trail along the tear's long axis (ragged chains like the stock masks) and every other one
                // is a detached speck further out, so edges read as torn rather than as a rosette of discs.
                bool speck=(k&1)==1;float side=K.Noise(seed,60+k)<.5f?-1f:1f;
                float ang=(side<0f?Mathf.PI:0f)+(K.Noise(seed,10+k)-.5f)*(speck?2.4f:1.1f);
                float dist=radius*(speck?1.8f+2.2f*K.Noise(seed,20+k):(.9f+.8f*K.Noise(seed,20+k))*(float)Math.Sqrt(stretch));
                float sr=radius*(speck?.12f+.16f*K.Noise(seed,30+k):.3f+.3f*K.Noise(seed,30+k));
                var center=p+(tangent*(float)Math.Cos(ang)+bitangent*(float)Math.Sin(ang))*dist;
                var dir=Quaternion.AngleAxis((K.Noise(seed,40+k)-.5f)*(speck?360f:50f),normal)*tangent;
                Add(s,id,profile,center,normal,dir,sr,speck?1f+.8f*K.Noise(seed,50+k):1.2f+1.2f*K.Noise(seed,50+k),profile.tearDepthM+sr*.16f,seed*7+k+1,Mathf.PI*sr*sr*.6f);
            }
            s.DistributedCount++;DistributedHoles++;return true;
        }
        private static void Add(Surface s,string id,FreshPartProfile profile,Vector3 center,Vector3 axis,Vector3 longitudinal,float radius,float stretch,float depth,int seed,float area)
        {
            var wound=K.Prepare(center,axis,longitudinal,radius,stretch,depth,7,seed); // 7 sides keep the clipped mesh growth bounded
            s.AddHole(new Operation{SourceId=id,Kind=0,Center=center,Axis=axis,Wound=wound,Profile=profile,Seed=seed,Area=area,Radius=radius*(float)Math.Sqrt(stretch),Distributed=true});
        }
        internal void Hit(AeroPart owner,Vector3 point,Vector3 axis,float loss,int kind,int seed,FreshPartProfile profile)
        {
            string id=owner.GetComponent<NativePartitionPart>().Id;if(!owners.TryGetValue(id,out var group))return;
            if(axis.sqrMagnitude<.01f)axis=owner.transform.forward;axis.Normalize();
            // Owner report (0.1.9): a few .50 hits stripped whole panels down to
            // the frames. Native HP loss of a 12.7 mm penetration is ~24 on a
            // skin section, which the profile scale turned into a ~900 cm2 tear
            // (fragments x2.4, ~4400 cm2). Stock and MRB-100 airframes show
            // ~50 cm2 typical holes, ~5 holes/m2 and ~17-19 % open skin at 0 %
            // health. Ballistic holes are now small and round and grow only for
            // cannon-class losses; contact tears keep the profile formula, and
            // ballistic holes stop opening a surface past ~19 % of its area.
            float root=(float)Math.Sqrt(loss),radius,stretch=profile.tearStretch;
            if(kind==1||kind==2)
            {
                radius=(kind==1?.022f+.0045f*root:.018f+.0035f*root)+.02f*Math.Max(0f,root-8f);
                radius=Mathf.Clamp(radius,.015f,Math.Min(kind==1?.35f:.12f,profile.tearMaxRadiusM));stretch=Math.Min(stretch,1.25f);
            }
            else radius=Mathf.Clamp(profile.tearMinRadiusM+profile.tearEnergyScale*root*1.7f,profile.tearMinRadiusM,profile.tearMaxRadiusM);
            float area=Mathf.PI*radius*radius*stretch;
            foreach(var s in group)if(s.Meta&&s.Filter&&!s.Meta.FixedReceiver&&!s.Meta.BakedInterior)
            {
                var bounds=s.Renderer.bounds;bounds.Expand(radius*stretch*2+profile.tearDepthM);if(!bounds.Contains(point))continue;
                // Capture the moving part's local pose now. The first area
                // measurement runs in the same worker as distributed damage,
                // outside the native contact callback.
                bool capped=kind==1||kind==2;
                bool deferred=capped&&s.SkinArea<0;
                if(capped&&!deferred&&s.OpenArea+area>OpenLimit*s.SkinArea){CappedHoles++;continue;}
                if(deferred)DeferredHits++;
                var center=MetricPoint(s,point);var localAxis=MetricDirection(s,axis);
                var longitudinal=MetricDirection(s,owner.transform.TransformDirection(NativePartitionIntegration.V(profile.seamNormal)));
                var wound=K.Prepare(center,localAxis,longitudinal,radius,stretch,profile.tearDepthM+radius*.16f,profile.rimSides,seed*917+K.StableHash(id));
                s.AddHole(new Operation{SourceId=id,Kind=0,Center=center,Axis=localAxis,Wound=wound,Profile=profile,Seed=seed,Area=area,Radius=radius*(float)Math.Sqrt(stretch),NeedsAreaCheck=deferred});Schedule(s);
            }
        }
        private const float OpenLimit=.19f;internal int CappedHoles;
        private static float SurfaceArea(Vector3[] v,int[] t,Vector3 toMeters)
        {
            double a=0;
            for(int i=0;i<t.Length;i+=3)
                a+=Vector3.Cross(Vector3.Scale(v[t[i+1]]-v[t[i]],toMeters),
                    Vector3.Scale(v[t[i+2]]-v[t[i]],toMeters)).magnitude*.5;
            return Math.Max(.05f,(float)a);
        }
        internal void Seam(AeroPart owner,Vector3 point,Vector3 axis,FreshPartProfile profile,int direction,string sourceId)
        {
            string id=owner.GetComponent<NativePartitionPart>().Id;if(!owners.TryGetValue(id,out var group))return;
            if(id==sourceId)graph.Presentation?.Health(id,3);
            foreach(var s in group)if(s.Meta&&s.Filter&&!s.Meta.FixedReceiver&&!s.Meta.BakedInterior)
            {
                var center=MetricPoint(s,point);var normal=MetricDirection(s,axis);
                var bounds=MetricBounds(s,s.Original.bounds);float distance=Vector3.Dot(bounds.center-center,normal),extent=Vector3.Dot(bounds.extents,new Vector3(Math.Abs(normal.x),Math.Abs(normal.y),Math.Abs(normal.z)));
                if(Math.Abs(distance)>extent+Math.Max(.035f,profile.seamRaggednessM))continue;
                s.Operations.Add(new Operation{SourceId=sourceId,Kind=1,Center=center,Axis=normal,Profile=profile,Direction=direction,Seed=++sequence});Schedule(s);
            }
        }
        internal void Repair(string id)
        {
            stages.Remove(id);
            graph.Presentation?.Health(id,0);
            foreach(var s in surfaces)if(s.Meta&&(s.Meta.PartId==id||s.Operations.Any(o=>o.SourceId==id)))
            {
                if(s.Meta.BakedInterior){Tint(s,0);continue;}
                s.Operations.RemoveAll(o=>o.SourceId==id);s.RecountHoles();
                if(s.Meta.PartId==id){s.DistributedCount=0;s.Target=0;s.Hotspots.Clear();topUp.Remove(s);}Reset(s);
                if(s.Meta.Fresh){int stage;stages.TryGetValue(s.Meta.PartId,out stage);Tint(s,stage);}
            }
        }
        private static void Tint(Surface s,int stage)
        {
            if(!s.Meta.BakedInterior)stage=0; // skins: soot decals replace the old uniform darkening
            var block=new MaterialPropertyBlock();s.Renderer.GetPropertyBlock(block);
            var material=s.Renderer.sharedMaterial;var baseline=material&&material.HasProperty("_BaseColor")?material.GetColor("_BaseColor"):Color.white;
            block.SetColor("_BaseColor",Color.Lerp(baseline,new Color(baseline.r*.28f,baseline.g*.23f,baseline.b*.18f,baseline.a),stage/3f));s.Renderer.SetPropertyBlock(block);
        }
        internal void Paint(int paintChannel)
        {
            channel=paintChannel;
            // Layout changes do not rebuild geometry or discard wounds.
            foreach(var s in surfaces)if(s.Meta.Painted&&s.Changed)Layout(s.Changed,channel,s.BaseUv);
            foreach(var s in surfaces)if(!s.Changed&&!s.Meta.BakedInterior)s.Filter.sharedMesh=BaseMesh(s);
        }
        private Mesh BaseMesh(Surface s){var original=s.Meta.Painted&&channel==1&&s.Meta.Paint1?s.Meta.Paint1:s.Meta.Painted&&channel==2&&s.Meta.Paint2?s.Meta.Paint2:s.Original;return graph.Presentation?graph.Presentation.PaintMesh(s.Filter,channel,original):original;}
        internal void QualityChanged()
        {
            if(!graph.Presentation)return;
            foreach(var s in surfaces)if(s.Meta&&s.Filter&&!s.Meta.BakedInterior)
            {
                var mesh=graph.Presentation.SourceMesh(s.Filter,s.Meta.Original);
                if(mesh&&mesh!=s.Original)
                {
                    s.Original=mesh;s.TriangleCount=(int)mesh.GetIndexCount(0)/3;
                    s.SkinArea=-1f;s.SampledMesh=null;s.SampleVertices=null;s.SampleTriangles=null;s.Cumulative=null;
                    if(s.Operations.Count!=0||s.Changed||s.Faces!=null){LodRebuilds++;Reset(s);}
                    else s.Epoch++;
                }
                if(s.Operations.Count==0)s.Filter.sharedMesh=BaseMesh(s);
            }
        }
        internal void Step()
        {
            if(preparation==1&&(preparationOwner==null||preparationOwner.disposed||!preparationOwner.graph)){preparation=0;preparationOwner=null;}
            if(disposed||preparation==1||WaitingForWorker())return;
            watch.Restart();
            double budget=graph.Presentation&&graph.Presentation.Available?graph.Presentation.WorkBudgetMs:FrameBudgetMs;
            while(watch.Elapsed.TotalMilliseconds<budget)
            {
                if(active==null)
                {
                    if(topUp.Count>0&&watch.Elapsed.TotalMilliseconds<budget*.5&&TopUp(budget*.5))continue;
                    if(queue.Count==0)break;var s=queue.Dequeue();queued.Remove(s);
                    if(!s.Filter||!s.Meta||!NeedsWork(s))continue;
                    // Keep events for hidden/distant surfaces, but spend mesh
                    // time only when the owner can actually show the result.
                    // Empty repair transactions still restore their mesh now.
                    if(!s.Renderer.enabled&&s.Operations.Count>0)continue;
                    if(s.AwaitingArea)
                    {
                        // Re-queue before starting so repair or a genuine LOD
                        // change can invalidate a pending worker safely.
                        Schedule(s);active=PrepareSampler(s);continue;
                    }
                    active=Process(s);
                }
                if(!active.MoveNext()){(active as IDisposable)?.Dispose();active=null;ReleaseStaged();}
                else if(WaitingForWorker())break;
            }
            watch.Stop();double elapsed=watch.Elapsed.TotalMilliseconds;if(elapsed>PeakStepMs){PeakStepMs=elapsed;PeakStepPhase=phase;}TotalStepMs+=elapsed;
        }
        // Ordinary yields split Unity mesh work inside the time slice. A worker
        // yield waits for another frame instead of spending the slice polling.
        private bool WaitingForWorker()=>active?.Current is Task task&&!task.IsCompleted;
        internal void SyncVisibility()
        {
            foreach(var s in surfaces)
            {
                if(s.Renderer&&s.Renderer.enabled&&NeedsWork(s))Schedule(s);
                if(s.LipObject){var r=s.LipObject.GetComponent<MeshRenderer>();r.enabled=s.Renderer&&s.Renderer.enabled;r.gameObject.layer=s.Filter.gameObject.layer;}
                if(s.SootObject){var r=s.SootObject.GetComponent<MeshRenderer>();r.enabled=s.Renderer&&s.Renderer.enabled;r.gameObject.layer=s.Filter.gameObject.layer;}
            }
        }
        private static bool Current(Surface s,int epoch)=>s.Filter&&s.Meta&&s.Epoch==epoch;
        // Background work (24/11/2026): with the 0.35-1.0 ms/frame visual budget, a few hundred distributed health
        // clusters took minutes to appear when every face pass ran on the main thread (flight-health2-20261124).
        // Pure geometry - face decode, wound clipping, rims, vertex de-duplication and soot - now runs on a worker
        // thread; only Mesh API calls stay on the main thread, still spread over frames. Unity extern helpers
        // (Bounds, Quaternion) are not used inside the worker code.
        private static IEnumerator Wait(Task task,string label)
        {
            while(!task.IsCompleted)yield return task;
            if(task.IsFaulted)CurrentAirframeDamagePlugin.Log.LogWarning("Courier damage visuals: "+label+" failed: "+task.Exception?.GetBaseException().Message);
        }
        private static float SqrDistance(K.Triangle t,Vector3 c)
        {
            float d=0f;
            float lo=Math.Min(t.A.Position.x,Math.Min(t.B.Position.x,t.C.Position.x)),hi=Math.Max(t.A.Position.x,Math.Max(t.B.Position.x,t.C.Position.x));if(c.x<lo)d+=(lo-c.x)*(lo-c.x);else if(c.x>hi)d+=(c.x-hi)*(c.x-hi);
            lo=Math.Min(t.A.Position.y,Math.Min(t.B.Position.y,t.C.Position.y));hi=Math.Max(t.A.Position.y,Math.Max(t.B.Position.y,t.C.Position.y));if(c.y<lo)d+=(lo-c.y)*(lo-c.y);else if(c.y>hi)d+=(c.y-hi)*(c.y-hi);
            lo=Math.Min(t.A.Position.z,Math.Min(t.B.Position.z,t.C.Position.z));hi=Math.Max(t.A.Position.z,Math.Max(t.B.Position.z,t.C.Position.z));if(c.z<lo)d+=(lo-c.z)*(lo-c.z);else if(c.z>hi)d+=(c.z-hi)*(c.z-hi);
            return d;
        }
        private IEnumerator Process(Surface s)
        {
            int batch=graph.Presentation&&graph.Presentation.Available?graph.Presentation.WorkBatch:Batch;
            int epoch=s.Epoch;bool rebuild=s.Rebuild||s.Faces==null;int start=rebuild?0:s.Applied;
            var ops=s.Operations.Take(Math.Min(s.Operations.Count,start+256)).ToArray();if(!rebuild&&start>=ops.Length)yield break;
            if(ops.Length==0)
            {
                s.Filter.sharedMesh=BaseMesh(s);ReleaseChanged(s);ReleaseLips(s);s.Faces=null;s.Lips=null;s.Applied=0;s.Rebuild=false;Commits++;yield break;
            }
            var faces=rebuild?null:s.Faces;var lips=new TriangleBuffer();if(!rebuild&&s.Lips!=null)for(int i=0;i<s.Lips.Count;i++){lips.Add(s.Lips[i]);if(i%batch==0)yield return null;}
            if(faces==null)
            {
                var m=s.Original;phase="read positions";var positions=m.vertices;yield return null;phase="read normals";var normals=m.normals;yield return null;phase="read tangents";var tangents=m.tangents;yield return null;
                var uv=new Vector2[4][];for(int channel=0;channel<4;channel++){phase="read UV "+channel;uv[channel]=channel==0?m.uv:channel==1?m.uv2:channel==2?m.uv3:m.uv4;yield return null;}
                phase="read indices";var indices=m.triangles;yield return null;var decoded=new TriangleBuffer();phase="decode source faces";
                var toMeters=s.ToMeters;var toMeshUnits=s.ToMeshUnits;
                var decode=System.Threading.Tasks.Task.Run(()=>
                {
                    for(int i=0;i<positions.Length;i++)positions[i]=Vector3.Scale(positions[i],toMeters);
                    for(int i=0;i<normals.Length;i++)normals[i]=Vector3.Scale(normals[i],toMeshUnits).normalized;
                    for(int i=0;i<indices.Length;i+=3)decoded.Add(new K.Triangle(Read(indices[i],positions,normals,tangents,uv),Read(indices[i+1],positions,normals,tangents,uv),Read(indices[i+2],positions,normals,tangents,uv)));
                });
                var w=Wait(decode,"decode");while(w.MoveNext())yield return w.Current;
                if(decode.IsFaulted||!Current(s,epoch)){Cancelled++;yield break;}
                faces=decoded;
            }
            bool changed=rebuild&&s.Changed;
            int rimLimit=graph.Presentation&&graph.Presentation.Available?graph.Presentation.RimBudget:LipBudget;
            for(int oi=start;oi<ops.Length;oi++)
            {
                if(!Current(s,epoch)){Cancelled++;yield break;}var op=ops[oi];var kept=new TriangleBuffer();var edges=new List<K.Edge>();bool modified=false;phase="clip / seam faces";
                if(op.Kind==0)
                {
                    int end=oi;while(end<ops.Length&&ops[end].Kind==0)end++;
                    var run=ops.Skip(oi).Take(end-oi).ToArray();var current=faces;int noOps=0,rejected=0;bool any=false;
                    int growthLimit=s.TriangleCount*2+512,distributedLimit=s.TriangleCount*12+12288;bool distributedSurface=s.DistributedCount>0;
                    var clip=System.Threading.Tasks.Task.Run(()=>
                    {
                        var scratchA=new TriangleBuffer();
                        var scratchB=new TriangleBuffer();
                        var rimEdges=new List<K.Edge>();
                        foreach(var o in run)
                        {
                            // Keep the input intact until a cut is accepted.
                            // Subsequent cuts reuse the other buffer's chunks.
                            var keep=ReferenceEquals(current,scratchA)?scratchB:scratchA;
                            keep.ResetForReuse();
                            rimEdges.Clear();
                            bool mod=false;
                            float reach=Math.Max(o.Profile.tearMaxRadiusM*(o.Profile.tearStretch+1),o.Radius*3f)+o.Profile.tearDepthM;
                            for(int i=0;i<current.Count;i++){var t=current[i];if(SqrDistance(t,o.Center)>reach*reach)keep.Add(t);else mod|=K.SubtractIfRemoved(t,o.Wound,keep,rimEdges);}
                            if(!mod)noOps++;
                            // distributed health damage needs room for a few hundred small clusters per skin surface
                            if(keep.Count>(o.Distributed||distributedSurface?distributedLimit:growthLimit)){rejected++;mod=false;o.Rejected=true;}
                            if(mod){current=keep;any=true;var rim=AddLips(lips,rimEdges,o,rimLimit,int.MaxValue);while(rim.MoveNext()){}}
                        }
                        if(current==scratchA||current==scratchB)current.TrimUnusedChunks();
                    });
                    var w=Wait(clip,"clip");while(w.MoveNext())yield return w.Current;
                    if(clip.IsFaulted||!Current(s,epoch)){Cancelled++;yield break;}
                    NoOpCuts+=noOps;RejectedGrowth+=rejected;if(any){faces=current;changed=true;}
                    oi=end-1;continue;
                }
                else if(op.Kind==1)
                {
                    float band=Math.Max(.035f,op.Profile.seamRaggednessM);var boundary=new Dictionary<(PointKey,PointKey),(K.Vertex A,K.Vertex B,int Count)>();
                    for(int i=0;i<faces.Count;i++)
                    {
                        var t=faces[i];Edge(boundary,t.A,t.B,op,band);Edge(boundary,t.B,t.C,op,band);Edge(boundary,t.C,t.A,op,band);
                        if(i%batch==0){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                    }
                    int edgeIndex=0;foreach(var edge in boundary.Values){if(edge.Count==1)edges.Add(new K.Edge(Shear(edge.A,op,band),Shear(edge.B,op,band)));if(++edgeIndex%batch==0){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}}
                    modified=edges.Count>0;
                    if(modified)for(int i=0;i<faces.Count;i++)
                    {
                        var t=faces[i];kept.Add(new K.Triangle(Shear(t.A,op,band),Shear(t.B,op,band),Shear(t.C,op,band)));
                        if(i%batch==0){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                    }
                }
                else
                {
                    var b=s.HealthBounds;var size=b.size;int axis=size.x>=size.y&&size.x>=size.z?0:size.y>=size.z?1:2;float span=Mathf.Max(.001f,size[axis]);float amount=Mathf.Min(.22f,op.Profile.seamRaggednessM*op.Stage);
                    for(int i=0;i<faces.Count;i++)
                    {
                        var t=faces[i];kept.Add(new K.Triangle(Warp(t.A,b,axis,span,amount),Warp(t.B,b,axis,span,amount),Warp(t.C,b,axis,span,amount)));
                        if(i%batch==0){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                    }
                    modified=true;
                }
                if(modified){faces=kept;changed=true;var rim=AddLips(lips,edges,op,rimLimit,batch);while(rim.MoveNext()){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}}
            }
            if(!Current(s,epoch)){Cancelled++;yield break;}
            if(changed)
            {
                // Soot only once this surface's queue drains, so long bursts do not rebuild it on every pass.
                bool drained=s.Operations.Count<=ops.Length;var aft=MetricDirection(s,-graph.transform.forward);
                MeshData faceData=null,lipData=null;SootUpload sootData=null;var finalFaces=faces;
                phase="prepare damage mesh";
                var toMeshUnits=s.ToMeshUnits;var toMeters=s.ToMeters;
                bool needsSootTexture=drained&&!sootTexture;
                Color32[] sootPixels=null;
                var prepare=Task.Run(()=>
                {
                    faceData=Arrays(finalFaces,toMeshUnits,toMeters);
                    if(lips.Count>0)lipData=Arrays(lips,toMeshUnits,toMeters);
                    if(drained)
                    {
                        sootData=PrepareSootUpload(ComputeSoot(finalFaces,ops,aft),toMeshUnits);
                        if(sootData!=null&&needsSootTexture)sootPixels=BuildSootPixels();
                    }
                });
                var w=Wait(prepare,"prepare");while(w.MoveNext())yield return w.Current;
                if(prepare.IsFaulted||!Current(s,epoch)){Cancelled++;yield break;}
                // OwnedAirframePaint retains generated damage meshes by this
                // established prefix when refreshing every painted section.
                phase="build damage mesh";Mesh mesh=null;var build=Assign(faceData,"OWN Courier bounded rupture "+s.Meta.PartId,m=>stagedMesh=mesh=m);
                while(build.MoveNext()){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                Mesh lip=null;
                if(lipData!=null){build=Assign(lipData,"Courier bounded tear rim",m=>stagedLip=lip=m);while(build.MoveNext()){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}}
                Mesh soot=null;
                if(sootData!=null)
                {
                    if(!sootMaterial&&(sootTexture||sootPixels!=null))
                    {
                        build=PrepareSootMaterial(sootPixels);
                        while(build.MoveNext()){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                    }
                    phase="upload soot mesh";
                    build=AssignSoot(sootData,"Courier soot "+s.Meta.PartId,m=>stagedSoot=soot=m);
                    while(build.MoveNext()){yield return null;if(!Current(s,epoch)){Cancelled++;yield break;}}
                }
                if(!Current(s,epoch)){Cancelled++;yield break;}
                phase="publish damage mesh";s.BaseUv=faceData.UV[0];
                if(s.Meta.Painted&&channel>=1&&channel<=2)mesh.SetUVs(0,faceData.UV[channel]);
                ReleaseChanged(s);s.Changed=mesh;s.Filter.sharedMesh=mesh;ChangedSurfaces++;
                var keepSoot=s.SootObject;var keepSootMesh=s.SootMesh;s.SootObject=null;s.SootMesh=null; // ReleaseLips must not drop soot here
                if(lip)
                {
                    if(!s.LipObject){s.LipObject=new GameObject("Courier section tear rims",typeof(MeshFilter),typeof(MeshRenderer));s.LipObject.transform.SetParent(s.Filter.transform,false);var r=s.LipObject.GetComponent<MeshRenderer>();r.sharedMaterial=lipMaterial;r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;}
                    if(s.LipMesh){GeneratedLipTriangles-=(int)s.LipMesh.GetIndexCount(0)/3;Object.Destroy(s.LipMesh);}s.LipMesh=lip;s.LipObject.GetComponent<MeshFilter>().sharedMesh=lip;GeneratedLipTriangles+=lips.Count;
                }
                else ReleaseLips(s);
                s.SootObject=keepSoot;s.SootMesh=keepSootMesh;
                if(drained){phase="publish soot";PublishSoot(s,soot);}
                stagedMesh=stagedLip=stagedSoot=null;Commits++;
            }
            s.Faces=faces;s.Lips=lips;s.Applied=ops.Length;s.Rebuild=false;
            if(s.Operations.Count>s.Applied)Schedule(s);
        }
        private static K.Vertex Read(int i,Vector3[] p,Vector3[] n,Vector4[] t,Vector2[][] u)=>new K.Vertex{Position=p[i],Normal=n.Length>i?n[i]:Vector3.up,Tangent=t.Length>i?t[i]:new Vector4(1,0,0,1),U0=u[0].Length>i?u[0][i]:Vector2.zero,U1=u[1].Length>i?u[1][i]:Vector2.zero,U2=u[2].Length>i?u[2][i]:Vector2.zero,U3=u[3].Length>i?u[3][i]:Vector2.zero};
        private static K.Vertex Warp(K.Vertex v,Bounds b,int axis,float span,float amount){var p=v.Position;p[(axis+1)%3]+=Mathf.Sin(Mathf.Clamp01((p[axis]-b.min[axis])/span)*Mathf.PI)*amount;v.Position=p;return v;}
        private static K.Vertex Shear(K.Vertex v,Operation op,float band){if(Math.Abs(Vector3.Dot(v.Position-op.Center,op.Axis))<=band)v.Position+=op.Axis*(op.Direction*op.Profile.seamRaggednessM*(.2f+.8f*K.Noise(K.StableHash(op.SourceId),Key(v.Position).GetHashCode())));return v;}
        private readonly struct PointKey:IEquatable<PointKey>,IComparable<PointKey>
        {
            private readonly long x,y,z;
            internal PointKey(Vector3 p){x=(long)Math.Round(p.x*100000d);y=(long)Math.Round(p.y*100000d);z=(long)Math.Round(p.z*100000d);}
            public bool Equals(PointKey other)=>x==other.x&&y==other.y&&z==other.z;
            public override bool Equals(object other)=>other is PointKey key&&Equals(key);
            public override int GetHashCode(){unchecked{int h=x.GetHashCode();h=h*31+y.GetHashCode();return h*31+z.GetHashCode();}}
            public int CompareTo(PointKey other){int c=x.CompareTo(other.x);if(c!=0)return c;c=y.CompareTo(other.y);return c!=0?c:z.CompareTo(other.z);}
        }
        private static PointKey Key(Vector3 p)=>new PointKey(p);
        private static (PointKey,PointKey) EdgeKey(Vector3 a,Vector3 b){var ka=Key(a);var kb=Key(b);return ka.CompareTo(kb)<0?(ka,kb):(kb,ka);}
        private static void Edge(Dictionary<(PointKey,PointKey),(K.Vertex A,K.Vertex B,int Count)> edges,K.Vertex a,K.Vertex b,Operation op,float band)
        {
            if(Math.Abs(Vector3.Dot(a.Position-op.Center,op.Axis))>band||Math.Abs(Vector3.Dot(b.Position-op.Center,op.Axis))>band)return;
            var key=EdgeKey(a.Position,b.Position);
            if(edges.TryGetValue(key,out var prior))edges[key]=(prior.A,prior.B,prior.Count+1);else edges[key]=(a,b,1);
        }
        private static IEnumerator AddLips(TriangleBuffer faces,List<K.Edge> edges,Operation op,int limit,int batch)
        {
            int i=0;var seen=new HashSet<(PointKey,PointKey)>();var axis=op.Axis*(op.Kind==1?op.Direction:1);
            foreach(var e in edges)
            {
                if(faces.Count+2>limit)break;if(!seen.Add(EdgeKey(e.A.Position,e.B.Position)))continue;
                var a=e.A;var b=e.B;var c=a;var d=b;
                float noise=K.Noise(op.Seed,i++);
                if(op.Kind==0)
                {
                    // A narrow metal return sits inside the opening. No
                    // raised band is laid over the intact painted sheet.
                    var outward=op.Distributed?axis:-axis;
                    var intoHole=Vector3.ProjectOnPlane(op.Center-(a.Position+b.Position)*.5f,outward).normalized;
                    float depth=Mathf.Clamp(op.Profile.lipWidthM*(.50f+.25f*noise),.007f,.024f);
                    var inset=intoHole*depth*.60f-outward*depth;
                    c.Position+=inset;d.Position+=inset;
                    var normal=Vector3.Cross(b.Position-a.Position,d.Position-a.Position).normalized;
                    a.Normal=b.Normal=c.Normal=d.Normal=normal;
                }
                else
                {
                    var inward=Vector3.Cross(axis,b.Position-a.Position).normalized;
                    float bend=op.Profile.lipWidthM*(.4f+noise);
                    c.Position+=inward*op.Profile.lipWidthM-axis*bend;d.Position+=inward*op.Profile.lipWidthM-axis*bend;
                }
                faces.Add(new K.Triangle(a,b,d));faces.Add(new K.Triangle(a,d,c));
                if(i%batch==0)yield return null;
            }
        }
        private sealed class VertexComparer:IEqualityComparer<K.Vertex>
        {
            public bool Equals(K.Vertex a,K.Vertex b)=>a.Position.Equals(b.Position)&&a.Normal.Equals(b.Normal)&&a.Tangent.Equals(b.Tangent)&&a.U0.Equals(b.U0)&&a.U1.Equals(b.U1)&&a.U2.Equals(b.U2)&&a.U3.Equals(b.U3);
            public int GetHashCode(K.Vertex v){unchecked{int h=v.Position.GetHashCode();h=h*31+v.Normal.GetHashCode();h=h*31+v.Tangent.GetHashCode();h=h*31+v.U0.GetHashCode();h=h*31+v.U1.GetHashCode();h=h*31+v.U2.GetHashCode();return h*31+v.U3.GetHashCode();}}
        }
        private sealed class MeshData {internal Vector3[] P,N;internal Vector4[] T;internal Vector2[][] UV;internal List<int> I;}
        private static MeshData Arrays(TriangleBuffer faces,Vector3 toMeshUnits,Vector3 toMeters)
        {
            var lookup=new Dictionary<K.Vertex,int>(new VertexComparer());var vertices=new List<K.Vertex>();var indices=new List<int>(faces.Count*3);
            for(int i=0;i<faces.Count;i++){var t=faces[i];Index(t.A,lookup,vertices,indices);Index(t.B,lookup,vertices,indices);Index(t.C,lookup,vertices,indices);}
            int count=vertices.Count;var d=new MeshData{P=new Vector3[count],N=new Vector3[count],T=new Vector4[count],UV=new[]{new Vector2[count],new Vector2[count],new Vector2[count],new Vector2[count]},I=indices};
            for(int i=0;i<count;i++){var v=vertices[i];d.P[i]=Vector3.Scale(v.Position,toMeshUnits);var n=Vector3.Scale(v.Normal,toMeters);float l=n.magnitude;d.N[i]=l>1e-8f?n/l:Vector3.up;d.T[i]=v.Tangent;d.UV[0][i]=v.U0;d.UV[1][i]=v.U1;d.UV[2][i]=v.U2;d.UV[3][i]=v.U3;}
            return d;
        }
        private static IEnumerator Assign(MeshData d,string name,Action<Mesh> result)
        {
            var mesh=new Mesh{name=name,indexFormat=d.P.Length>65535?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
            // Cancellation owns the staged resource from its first yield.
            result(mesh);yield return null;mesh.vertices=d.P;yield return null;mesh.normals=d.N;yield return null;mesh.tangents=d.T;yield return null;
            for(int k=0;k<4;k++){mesh.SetUVs(k,d.UV[k]);yield return null;}mesh.SetTriangles(d.I,0);yield return null;mesh.RecalculateBounds();
        }
        private static void Index(K.Vertex v,Dictionary<K.Vertex,int> lookup,List<K.Vertex> vertices,List<int> indices){if(!lookup.TryGetValue(v,out int index)){index=vertices.Count;lookup.Add(v,index);vertices.Add(v);}indices.Add(index);}
        // A triangle stores three complete vertex records. Allocating an
        // entire section in one List<T> produced a measured 6.6 ms pause.
        // Grow by 128 triangles (~27 KiB), between the existing yields.
        private sealed class TriangleBuffer:IList<K.Triangle>
        {
            private const int Shift=7,Size=1<<Shift,Mask=Size-1;
            private readonly List<K.Triangle[]> chunks=new List<K.Triangle[]>();
            public int Count{get;private set;}public bool IsReadOnly=>false;
            public K.Triangle this[int index]{get=>chunks[index>>Shift][index&Mask];set=>chunks[index>>Shift][index&Mask]=value;}
            public void Add(K.Triangle value){int chunk=Count>>Shift;if(chunk==chunks.Count)chunks.Add(new K.Triangle[Size]);chunks[chunk][Count&Mask]=value;Count++;}
            public void Clear(){Count=0;chunks.Clear();}
            internal void ResetForReuse()=>Count=0;
            internal void TrimUnusedChunks()
            {
                int needed=(Count+Mask)>>Shift;
                if(needed<chunks.Count)chunks.RemoveRange(needed,chunks.Count-needed);
            }
            public void RemoveAt(int index){if(index!=Count-1)throw new NotSupportedException("Only tail truncation is used by the rupture kernel.");Count--;chunks[index>>Shift][index&Mask]=default(K.Triangle);}
            public int IndexOf(K.Triangle value){for(int i=0;i<Count;i++)if(this[i].Equals(value))return i;return -1;}
            public bool Contains(K.Triangle value)=>IndexOf(value)>=0;
            public bool Remove(K.Triangle value){int i=IndexOf(value);if(i<0)return false;RemoveAt(i);return true;}
            public void Insert(int index,K.Triangle value){if(index!=Count)throw new NotSupportedException();Add(value);}
            public void CopyTo(K.Triangle[] array,int index){for(int i=0;i<Count;i++)array[index+i]=this[i];}
            public IEnumerator<K.Triangle> GetEnumerator(){for(int i=0;i<Count;i++)yield return this[i];}
            IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
        }
        private static void Layout(Mesh mesh,int paintChannel,Vector2[] baseUv)
        {
            mesh.SetUVs(0,paintChannel==1?mesh.uv2:paintChannel==2?mesh.uv3:baseUv);
        }
        // Soot: for every applied hole, the remaining skin triangles around it are copied 3 mm out along the normal with a
        // planar projection of a shared soot blot (dark core round the hole, streaks trailing aft with the airflow).
        // Built from the already-cut faces, so soot never floats over open holes. Transparent particle-unlit material
        // cloned from the aircraft's own spark material, so the shader variant is known to exist in the game build.
        private const int SootTriangleLimit=2500;private const float SootFront=1.4f,SootBack=5.0f,SootHalfWidth=1.8f,SootLift=.003f;
        internal int SootTriangles;
        private static Material sootMaterial;private static Texture2D sootTexture;
        private const int SootTextureWidth=192,SootTextureHeight=96;
        private static bool SootTemplate(Material m)=>m&&m.name=="jet_mechanical"&&m.shader&&
            m.shader.name=="Universal Render Pipeline/Lit"&&m.IsKeywordEnabled("_ALPHATEST_ON");
        private static float nextTemplateSearch;
        private IEnumerator PrepareSootMaterial(Color32[] pixels)
        {
            if(sootMaterial||Time.realtimeSinceStartup<nextTemplateSearch)yield break;
            phase="find soot material";
            // First attempt (particle-unlit transparent, flight-health1-20261124) produced soot meshes that never showed.
            // Use the aircraft's own alpha-tested URP Lit material instead (jet_mechanical: _ALPHATEST_ON variant is in
            // the build): lit, shadow-receiving, hard but noisy edges that read as streaky soot like the stock masks.
            Material template=null;
            // Prefer the loaded aircraft catalogue. Do not instantiate materials
            // or enumerate every resource in the game during routine damage.
            if(Encyclopedia.Lookup!=null&&Encyclopedia.Lookup.TryGetValue("SmallFighter1",out var stock)&&stock&&stock.unitPrefab)
            {
                var candidates=stock.unitPrefab.GetComponentsInChildren<MeshRenderer>(true);
                var materials=new List<Material>(8);
                for(int i=0;i<candidates.Length&&!template;i++)
                {
                    if(i>0&&i%32==0)yield return null;
                    if(!candidates[i])continue;
                    candidates[i].GetSharedMaterials(materials);
                    foreach(var material in materials)if(SootTemplate(material)){template=material;break;}
                }
            }
            if(!template)template=Resources.FindObjectsOfTypeAll<Material>().FirstOrDefault(SootTemplate);
            if(!template){nextTemplateSearch=Time.realtimeSinceStartup+5f;yield break;}
            yield return null;
            if(!sootTexture)
            {
                phase="upload soot texture";
                sootTexture=new Texture2D(SootTextureWidth,SootTextureHeight,TextureFormat.RGBA32,false)
                {
                    name="Courier soot blot",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,
                    hideFlags=HideFlags.DontUnloadUnusedAsset
                };
                sootTexture.SetPixels32(pixels);
                sootTexture.Apply(false,true);
                yield return null;
            }
            if(sootMaterial||!template)yield break;
            phase="configure soot material";
            sootMaterial=new Material(template){name="Courier soot",hideFlags=HideFlags.DontUnloadUnusedAsset};
            sootMaterial.SetTexture("_BaseMap",sootTexture);
            if(sootMaterial.HasProperty("_MainTex"))sootMaterial.SetTexture("_MainTex",sootTexture);
            sootMaterial.SetTextureScale("_BaseMap",Vector2.one);sootMaterial.SetTextureOffset("_BaseMap",Vector2.zero);
            var grime=new Color(.15f,.14f,.13f,1f);sootMaterial.SetColor("_BaseColor",grime);if(sootMaterial.HasProperty("_Color"))sootMaterial.SetColor("_Color",grime);
            if(sootMaterial.HasProperty("_MetallicGlossMap"))sootMaterial.SetTexture("_MetallicGlossMap",Texture2D.blackTexture);
            if(sootMaterial.HasProperty("_OcclusionMap"))sootMaterial.SetTexture("_OcclusionMap",Texture2D.whiteTexture);
            if(sootMaterial.HasProperty("_BumpMap"))sootMaterial.SetTexture("_BumpMap",null);
            if(sootMaterial.HasProperty("_Smoothness"))sootMaterial.SetFloat("_Smoothness",.05f);if(sootMaterial.HasProperty("_GlossMapScale"))sootMaterial.SetFloat("_GlossMapScale",.05f);
            if(sootMaterial.HasProperty("_Cutoff"))sootMaterial.SetFloat("_Cutoff",.42f);
            if(sootMaterial.HasProperty("_Cull"))sootMaterial.SetFloat("_Cull",0f);
        }
        private static Color32[] BuildSootPixels()
        {
            const int W=SootTextureWidth,H=SootTextureHeight;
            var px=new Color32[W*H];float u0=SootFront/(SootFront+SootBack);
            for(int y=0;y<H;y++)for(int x=0;x<W;x++)
            {
                float u=(x+.5f)/W,v=(y+.5f)/H;float du=(u-u0)*(SootFront+SootBack),dy=(v-.5f)*2f*SootHalfWidth;
                float rho=(float)Math.Sqrt(du*du+dy*dy);
                float core=Mathf.Clamp01((2.7f-rho)/1.7f);core*=core*(3f-2f*core);
                float streak=0f;
                if(du>0f){float w=.9f+.28f*du;float across=Mathf.Clamp01(1f-Math.Abs(dy)/w);
                    float bands=.5f+.5f*(float)Math.Sin(dy*7.3f+(float)Math.Sin(dy*2.1f)*2f)*(.6f+.4f*(float)Math.Sin(dy*17f));
                    streak=(float)Math.Exp(-du/3.2f)*across*(.45f+.55f*bands);}
                float grain=.5f+.5f*K.Noise(4242,(y/2)*W+x/2);
                float a=Math.Max(core*.95f,streak*1.15f)*grain;
                float edge=Mathf.Clamp01(Math.Min(Math.Min(x,W-1-x),Math.Min(y,H-1-y))/4f);a*=edge;
                px[y*W+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(Mathf.Clamp01(a)*255f));
            }
            return px;
        }
        private sealed class SootData {internal List<Vector3> P=new List<Vector3>();internal List<Vector2> UV=new List<Vector2>();}
        private static Vector3 Rotate(Vector3 v,Vector3 n,float degrees){float r=degrees*Mathf.Deg2Rad,c=(float)Math.Cos(r),s=(float)Math.Sin(r);return v*c+Vector3.Cross(n,v)*s+n*(Vector3.Dot(n,v)*(1-c));}
        private static SootData ComputeSoot(TriangleBuffer faces,Operation[] ops,Vector3 aft)
        {
            var holes=ops.Where(o=>o.Kind==0&&o.Radius>0f&&!o.Rejected).ToArray();if(holes.Length==0||faces==null)return null;var d=new SootData();
            // Project soot onto the sheet and leave the cavity open so the
            // existing liners and frames show through the damage.
            foreach(var h in holes)
            {
                var n=(h.Distributed?h.Axis:-h.Axis).normalized;var along=aft-n*Vector3.Dot(aft,n);if(along.sqrMagnitude<1e-6f)along=Vector3.Cross(n,Math.Abs(n.y)<.8f?Vector3.up:Vector3.right);
                along=Rotate(along.normalized,n,(K.Noise(h.Seed,61)-.5f)*30f);var side=Vector3.Cross(n,along);
                float R=h.Radius*(.85f+.5f*K.Noise(h.Seed,62));
                float front=SootFront*R*.82f,length=(SootFront+SootBack)*R*.62f,half=SootHalfWidth*R*.78f;
                float reach=Math.Max(length,2*half)+.05f;
                for(int i=0;i<faces.Count;i++)
                {
                    var t=faces[i];
                    if((t.A.Position-h.Center).sqrMagnitude>reach*reach&&(t.B.Position-h.Center).sqrMagnitude>reach*reach&&(t.C.Position-h.Center).sqrMagnitude>reach*reach)continue;
                    Vector2 a=SootUv(t.A.Position,h.Center,along,side,front,length,half),b=SootUv(t.B.Position,h.Center,along,side,front,length,half),c=SootUv(t.C.Position,h.Center,along,side,front,length,half);
                    if(a.x<0&&b.x<0&&c.x<0||a.x>1&&b.x>1&&c.x>1||a.y<0&&b.y<0&&c.y<0||a.y>1&&b.y>1&&c.y>1)continue;
                    var fn=Vector3.Cross(t.B.Position-t.A.Position,t.C.Position-t.A.Position);float fl=fn.magnitude;if(fl<1e-7f)continue;fn/=fl;
                    float facing=Vector3.Dot(fn,n);if(Math.Abs(facing)<.35f)continue; // rims and faces turned edge-on
                    var lift=(facing>=0f?fn:-fn)*SootLift;
                    d.P.Add(t.A.Position+lift);d.P.Add(t.B.Position+lift);d.P.Add(t.C.Position+lift);d.UV.Add(a);d.UV.Add(b);d.UV.Add(c);
                    if(d.P.Count/3>=SootTriangleLimit)return d;
                }
            }
            return d.P.Count>0?d:null;
        }
        private static Vector2 SootUv(Vector3 p,Vector3 center,Vector3 along,Vector3 side,float front,float length,float half){var d=p-center;return new Vector2((Vector3.Dot(d,along)+front)/length,Vector3.Dot(d,side)/(2*half)+.5f);}
        private sealed class SootUpload
        {
            internal Vector3[] Vertices,Normals;
            internal int[] Indices;
            internal List<Vector2> UV;
        }
        private static SootUpload PrepareSootUpload(SootData d,Vector3 toMeshUnits)
        {
            if(d==null)return null;
            int total=d.P.Count;
            var vertices=new Vector3[total];
            var normals=new Vector3[total];
            var indices=new int[total];
            for(int i=0;i<total;i++){vertices[i]=Vector3.Scale(d.P[i],toMeshUnits);indices[i]=i;}
            for(int i=0;i<total;i+=3)
                normals[i]=normals[i+1]=normals[i+2]=Vector3.Cross(vertices[i+1]-vertices[i],vertices[i+2]-vertices[i]).normalized;
            return new SootUpload{Vertices=vertices,Normals=normals,Indices=indices,UV=d.UV};
        }
        private static IEnumerator AssignSoot(SootUpload d,string name,Action<Mesh> result)
        {
            var mesh=new Mesh{name=name,indexFormat=d.Vertices.Length>65000?UnityEngine.Rendering.IndexFormat.UInt32:UnityEngine.Rendering.IndexFormat.UInt16};
            result(mesh);yield return null;
            mesh.vertices=d.Vertices;yield return null;
            mesh.normals=d.Normals;yield return null;
            mesh.SetUVs(0,d.UV);yield return null;
            mesh.SetTriangles(d.Indices,0,false);yield return null;
            mesh.RecalculateBounds();
        }
        private void PublishSoot(Surface s,Mesh soot)
        {
            if(!soot||!sootMaterial)
            {
                ReleaseSoot(s);
                if(soot)Object.Destroy(soot);
                return;
            }
            if(!s.SootObject)
            {
                s.SootObject=new GameObject("Courier section soot",typeof(MeshFilter),typeof(MeshRenderer));
                s.SootObject.transform.SetParent(s.Filter.transform,false);
                var renderer=s.SootObject.GetComponent<MeshRenderer>();
                renderer.sharedMaterial=sootMaterial;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows=true;
            }
            s.SootObject.layer=s.Filter.gameObject.layer;
            s.SootObject.GetComponent<MeshRenderer>().enabled=s.Renderer&&s.Renderer.enabled;
            if(s.SootMesh)
            {
                SootTriangles-=(int)s.SootMesh.GetIndexCount(0)/3;
                Object.Destroy(s.SootMesh);
            }
            s.SootMesh=soot;
            s.SootObject.GetComponent<MeshFilter>().sharedMesh=soot;
            SootTriangles+=(int)soot.GetIndexCount(0)/3;
        }
        private void ReleaseSoot(Surface s){if(s.SootMesh){SootTriangles-=(int)s.SootMesh.GetIndexCount(0)/3;Object.Destroy(s.SootMesh);}if(s.SootObject)Object.Destroy(s.SootObject);s.SootMesh=null;s.SootObject=null;}
        private void ReleaseChanged(Surface s){if(!s.Changed)return;Object.Destroy(s.Changed);s.Changed=null;ChangedSurfaces--;}
        private void ReleaseLips(Surface s){ReleaseSoot(s);if(s.LipMesh){GeneratedLipTriangles-=(int)s.LipMesh.GetIndexCount(0)/3;Object.Destroy(s.LipMesh);}if(s.LipObject)Object.Destroy(s.LipObject);s.LipMesh=null;s.LipObject=null;}
        private void ReleaseStaged(){if(stagedMesh)Object.Destroy(stagedMesh);if(stagedLip)Object.Destroy(stagedLip);if(stagedSoot)Object.Destroy(stagedSoot);stagedMesh=stagedLip=stagedSoot=null;}
        public void Dispose(){disposed=true;(active as IDisposable)?.Dispose();active=null;ReleaseStaged();queue.Clear();queued.Clear();foreach(var s in surfaces){ReleaseChanged(s);ReleaseLips(s);}if(lipMaterial)Object.Destroy(lipMaterial);topUp.Clear();}
    }
}
