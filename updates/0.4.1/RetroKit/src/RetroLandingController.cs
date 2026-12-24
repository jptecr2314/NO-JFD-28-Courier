using System;
using UnityEngine;
namespace Japensou.NuclearOption.Type12Retro
{
    public sealed class RetroLandingController : MonoBehaviour
    {
        public bool Armed { get; private set; }
        public bool HasLanded { get; private set; }
        internal CargoDeploymentSystem Deployment;
        private Unit vehicle;
        // Courier containers (Retro Kit 0.4): a buoyant naval container may finish on the water.
        internal bool WaterLanding;
        private Rigidbody body;
        private float baseMass, fuel, armedAt, settled, nextLog;
        private Vector3 heading;
        internal bool Guided;
        internal GlobalPosition LandingTarget;
        internal void SetLandingTarget(GlobalPosition target, Vector3 direction)
        {
            Guided = true; LandingTarget = target;
            if (direction.sqrMagnitude > .01f) heading = direction.normalized;
        }
        private GameObject frame;
        private bool depletedReported;
        private bool activationReported;
        private bool landingEventSent;
        private bool coastReported;
        private RetroIgnitionState ignition;
        private RetroKitSizing sizing = RetroKitSizing.FromScale(1f);

        internal void SetSizing(RetroKitSizing profile)
        {
            if (!Armed) sizing = profile;
        }

        public static float NativeKitMass(UnitDefinition d) => RetroKitSizing.ForMass(d.mass,Type12RetroKitPlugin.IsType12(d)).KitMass;
        public void ArmNative(GroundVehicle unit) {
            SetSizing(RetroKitSizing.ForMass(unit.rb.mass,Type12RetroKitPlugin.IsType12(unit.definition)));
            Arm(unit);
        }
        public void Arm(GroundVehicle unit) { ArmUnit(unit); }

        public void ArmUnit(Unit unit)
        {
            if (Armed) return;
            vehicle = unit; body = unit.rb;
            if (body == null) return;
            HasLanded=false;landingEventSent=false;settled=0f;
            depletedReported=activationReported=false;nextLog=0f;enabled=true;
            coastReported=false;ignition=default(RetroIgnitionState);
            baseMass = body.mass; fuel = sizing.PropellantMass;
            body.mass = baseMass + sizing.KitMass;
            armedAt = Time.timeSinceLevelLoad;
            if (!Guided) heading = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            if (heading.sqrMagnitude < 0.1f) heading = Vector3.forward;
            Vector3 groundNormal;bool water;
            float launchHeight=RetroKitApi.Height(unit.transform.position,unit.definition.spawnOffset.y,
                out groundNormal,out water);
            // The native spawn position is the predictor's release reference.
            // PushCargoOut may already have let the body fall before activation;
            // using its later position could select the wrong side of 400 m.
            RetroIgnitionPolicy.Step(ref ignition,launchHeight,body.velocity.x,body.velocity.y,body.velocity.z,
                body.mass,fuel,0f,Time.fixedDeltaTime);
            frame = RetroKitVisual.Create(transform, unit.definition);
            Armed = true;
            foreach(var deployment in unit.GetComponentsInChildren<CargoDeploymentSystem>(true))
                Type12RetroKitPlugin.SuppressChutes(deployment, this);
            Type12RetroKitPlugin.Report("Retro kit armed on " + unit.definition.code + ": base mass=" + baseMass + "kg; fuel=" + fuel + "kg; velocity=" + body.velocity);
        }
        void FixedUpdate()
        {
            if (!Armed || vehicle == null || body == null) return;
            if (vehicle.networked && !vehicle.IsServer) return;
            if (vehicle.disabled) { Finish("unit disabled",false); return; }
            float age = Time.timeSinceLevelLoad - armedAt;
            Vector3 normal;bool water,supported;
            float height=RetroKitApi.Height(body.position,vehicle.definition.spawnOffset.y,out normal,out water,out supported);
            Vector3 velocity=body.velocity;
            float vertical=Vector3.Dot(velocity,normal);
            // Native suspension can support the tracks without CollisionStay,
            // and native stationary vehicles can already be kinematic. Inspect
            // the fresh ground sample before the propulsion-only early return.
            var touchdown=new RetroTouchdownSample {
                Supported=supported,Water=water,Height=height,NormalY=normal.y,
                VerticalSpeed=vertical,HorizontalSpeed=Vector3.ProjectOnPlane(velocity,normal).magnitude,
                UprightDot=Vector3.Dot(transform.up,normal),AngularSpeed=body.angularVelocity.magnitude,Age=age
            };
            if(WaterLanding&&water&&height<=0.3f&&Mathf.Abs(vertical)<=3f&&age>=RetroDescentLaw.SeparationDelay)
            {
                Type12RetroKitPlugin.Report("Retro water touchdown on "+vehicle.name+": speed="+velocity+"; the container floats.");
                Finish("landed",true);return;
            }
            if(RetroTouchdownPolicy.Step(ref settled,touchdown,Time.fixedDeltaTime))
            {
                Type12RetroKitPlugin.Report("Retro touchdown confirmed on "+vehicle.name+": height="+height.ToString("F3")+
                    "m; speed="+velocity+"; kinematic="+body.isKinematic+"; native ground control requested.");
                Finish("landed",true);return;
            }
            if (age > RetroGuidancePolicy.MaximumSeconds) { Finish("timed out",false); return; }
            if (body.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            var v = body.velocity;
            bool wasPreparing=ignition.Deploying;
            var burn=RetroIgnitionPolicy.Step(ref ignition,height,v.x,v.y,v.z,
                baseMass+sizing.DryMass+fuel,fuel,age,dt);
            if(ignition.HighDrop&&!ignition.Ignited&&!ignition.Deploying&&!coastReported)
            {
                coastReported=true;
                Type12RetroKitPlugin.Report("Retro high-drop coast on "+vehicle.name+": release height="+
                    ignition.LaunchHeight.ToString("F1")+"m; motors and attitude thrusters off until the braking window.");
            }
            if(ignition.HighDrop&&ignition.Deploying&&!wasPreparing)
                Type12RetroKitPlugin.Report("Retro nozzles preparing on "+vehicle.name+": height="+
                    height.ToString("F1")+"m; fall speed="+Mathf.Max(0f,-v.y).ToString("F1")+"m/s.");
            if(!activationReported&&ignition.Ignited)
            {
                activationReported=true;
                Type12RetroKitPlugin.Report("Retro thrusters activated on "+vehicle.name+" at "+height.ToString("F1")+
                    "m, "+age.ToString("F2")+"s after separation; high-drop profile="+ignition.HighDrop+"; velocity="+v+".");
            }
            Vector3 demand = new Vector3(burn.X, burn.Y, burn.Z);
            if (Guided && ignition.Ignited)
            {
                var error = LandingTarget.ToLocalPosition() - body.position;
                RetroGuidancePolicy.Guide(error.x,error.z,v.x,v.z,height,ref demand.x,ref demand.y,ref demand.z);
            }
            float mass = baseMass + sizing.DryMass + fuel;
            Vector3 thrust = RetroFlightControl.Thrust(body.rotation, demand, mass, dt, ref fuel);
            body.mass = baseMass + sizing.DryMass + fuel;
            Vector3 visualAngularAcceleration = Vector3.zero;
            float brakingTilt = 0f;
            body.AddForce(thrust, ForceMode.Acceleration);
            if (fuel > 0f && ignition.Ignited)
            {
                visualAngularAcceleration = RetroFlightControl.Steer(body.rotation, body.angularVelocity,
                    heading, normal, demand, height, v.y, body.mass, dt, ref fuel, out brakingTilt, sizing.AttitudeLever);
                body.AddTorque(visualAngularAcceleration, ForceMode.Acceleration);
            }
            RetroKitVisual.ShowThrust(frame,thrust,visualAngularAcceleration,RetroIgnitionPolicy.VisualAge(ignition,age));
            if (fuel <= 0f && !depletedReported)
            { depletedReported = true; Type12RetroKitPlugin.Report("Retro kit fuel exhausted at height=" + height + "; velocity=" + body.velocity); }
            if (Time.timeSinceLevelLoad > nextLog)
            {
                nextLog = Time.timeSinceLevelLoad + 2f;
                Type12RetroKitPlugin.Report("Retro descent ["+vehicle.name+"]: height=" + height.ToString("F3") + "m; velocity=" + body.velocity +
                    "; tilt=" + Vector3.Angle(transform.up, Vector3.up).ToString("F1") + "deg; fuel=" + fuel.ToString("F0") +
                    "kg; braking tilt target=" + brakingTilt.ToString("F1") +
                    "deg; phase="+(ignition.Ignited?"burning":ignition.Deploying?"preparing":"coasting")+"; water=" + water);
            }
        }
        void Finish(string reason, bool landed)
        {
            if(!Armed)return;
            Armed = false;
            HasLanded=landed;
            try
            {
                if(body!=null)body.mass=baseMass;
                if(frame!=null)
                {
                    if(landed)RetroKitRelease.Detach(frame,body!=null?body.velocity:Vector3.zero);
                    else {RetroKitReleaseAnimation.StopCosmetics(frame.GetComponent<RetroKitModelTag>());Destroy(frame);}
                    frame=null;
                }
            }
            catch(Exception error){Type12RetroKitPlugin.Report("Retro frame cleanup: "+error.Message);}
            finally
            {
                var deployment=Deployment;Deployment=null;
                try{CompleteDeployment(deployment,landed);}
                finally{enabled=false;}
            }
            Type12RetroKitPlugin.Report("Retro kit "+reason+" on "+(vehicle!=null?vehicle.name:"removed unit")+
                "; remaining fuel="+fuel.ToString("F0")+"kg; nativeEnabled="+(vehicle!=null&&vehicle.enabled)+".");
        }

        // A very late native CheckAirdrop/Initialize must not re-stow a tank
        // whose retro frame has already completed the ground handoff.
        internal void CompleteLateDeployment(CargoDeploymentSystem deployment)
        {
            if(!HasLanded)return;
            if(Deployment==deployment)Deployment=null;
            CompleteDeployment(deployment,vehicle!=null&&!vehicle.disabled);
        }
        private void CompleteDeployment(CargoDeploymentSystem deployment,bool landed)
        {
            try
            {
                if(deployment!=null)
                {
                    if(landed&&!landingEventSent)
                    {
                        landingEventSent=true;
                        // Preserve the public callback: Native Logistics hooks
                        // it to deliver the operation's existing ground order.
                        Type12RetroKitPlugin.Landed.Invoke(deployment,null);
                    }
                    else Destroy(deployment.gameObject);
                }
            }
            catch(Exception error)
            {
                Type12RetroKitPlugin.Report("Native retro landing cleanup: "+error.Message);
                if(deployment!=null)Destroy(deployment.gameObject);
            }
            finally
            {
                if(vehicle!=null)
                {
                    // Same recovery as native deployment.OnDestroy, including
                    // the no-deployment case. Preserve destination/hold/targets
                    // and native kinematic stationary state; never reset jobs.
                    if(vehicle is GroundVehicle ground)
                    {
                        try{ground.SetWheelsLocked(false);}
                        catch(Exception error){Type12RetroKitPlugin.Report("Retro wheel release: "+error.Message);}
                        try{ground.StowTurrets(false);}
                        catch(Exception error){Type12RetroKitPlugin.Report("Retro turret release: "+error.Message);}
                    }
                    if(!vehicle.disabled&&!vehicle.enabled)vehicle.enabled=true;
                }
            }
        }
    }

    internal static class RetroFlightControl
    {
        private const float CorrectionAcceleration = 16f;

        internal static Vector3 Thrust(Quaternion rotation, Vector3 demand, float mass, float dt, ref float fuel)
        {
            if (fuel <= 0f || demand.sqrMagnitude <= 0f) return Vector3.zero;
            Vector3 local = Quaternion.Inverse(rotation) * demand;
            // Four main bells point along local +Y. The other nozzles
            // provide limited correction along local X, -Y and Z.
            float main = (rotation * Vector3.up).y > 0f ? Mathf.Max(0f, local.y) : 0f;
            Vector3 trim = Vector3.ClampMagnitude(new Vector3(local.x, Mathf.Min(0f, local.y), local.z),
                CorrectionAcceleration);
            Vector3 world = rotation * (Vector3.up * main + trim);
            if (world.y < -0.001f) return Vector3.zero;
            float effort = main + Mathf.Abs(trim.x) + Mathf.Abs(trim.y) + Mathf.Abs(trim.z);
            float required = mass * effort * dt / RetroDescentLaw.ExhaustVelocity;
            return SpendFuel(world, required, ref fuel);
        }

        internal static Vector3 Steer(Quaternion rotation, Vector3 rate, Vector3 heading, Vector3 normal,
            Vector3 demand, float height, float verticalSpeed, float mass, float dt, ref float fuel, out float tilt,
            float attitudeLever = 1.5f)
        {
            Vector3 up = height < 15f && normal.y > 0.94f ? normal : Vector3.up;
            Quaternion desired = Quaternion.LookRotation(Vector3.ProjectOnPlane(heading, up), up);
            Vector3 horizontal = new Vector3(demand.x, 0f, demand.z);
            tilt = 0f;
            if (height > 15f && horizontal.sqrMagnitude > 0.0001f)
            {
                // Estimate the time while slowing to the terminal descent
                // speed, so a fast fall does not level the tank too early.
                float timeToGround = 2f * height / (Mathf.Max(0f, -verticalSpeed) + 1.5f);
                float margin = Mathf.Min(Mathf.InverseLerp(15f, 70f, height),
                    Mathf.InverseLerp(2f, 5f, timeToGround));
                float angleToDemand = Mathf.Atan2(horizontal.magnitude, Mathf.Max(9.81f, demand.y)) * Mathf.Rad2Deg;
                tilt = Mathf.Min(50f, angleToDemand) * Mathf.SmoothStep(0f, 1f, margin);
                desired = Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, horizontal).normalized) * desired;
            }
            Quaternion error = desired * Quaternion.Inverse(rotation);
            error.ToAngleAxis(out float angle, out Vector3 axis);
            if (angle > 180f) angle -= 360f;
            Vector3 offset = axis * (angle * Mathf.Deg2Rad);
            Vector3 acceleration = Vector3.ClampMagnitude(new Vector3(
                RetroDescentLaw.AngularDemand(offset.x, rate.x),
                RetroDescentLaw.AngularDemand(offset.y, rate.y),
                RetroDescentLaw.AngularDemand(offset.z, rate.z)), 3.5f);
            float required = mass * acceleration.magnitude * attitudeLever * dt / RetroDescentLaw.ExhaustVelocity;
            return SpendFuel(acceleration, required, ref fuel);
        }

        private static Vector3 SpendFuel(Vector3 acceleration, float required, ref float fuel)
        {
            if (required <= 0f) return acceleration;
            float spent = Mathf.Min(fuel, required);
            fuel -= spent;
            return acceleration * (spent / required);
        }
    }

    public static partial class RetroKitApi
    {
        public static WeaponMount RegisterProvidedCargo(WeaponMount source) =>
            Type12RetroKitPlugin.Instance?.RegisterProviderVariant(source);

        private static readonly System.Reflection.FieldInfo ContainerDrag = HarmonyLib.AccessTools.Field(typeof(Container), "airDragCoef");
        private static readonly System.Reflection.FieldInfo ContainerHeight = HarmonyLib.AccessTools.Field(typeof(Container), "height");
        public static bool IsRetroCargo(MountedCargo mount)
        { return mount != null && mount.GetComponent<RetroCargoMarker>() != null; }
        internal static float Height(Vector3 position, float bottomOffset, out Vector3 normal, out bool water)
        {bool supported;return Height(position,bottomOffset,out normal,out water,out supported);}
        internal static float Height(Vector3 position,float bottomOffset,out Vector3 normal,out bool water,out bool supported)
        {
            RaycastHit hit;
            // Do not start ten metres above the unit: a roof above the tank
            // could otherwise be reported as zero ground clearance.
            bool ground=Physics.Raycast(position+Vector3.up*0.1f,Vector3.down,out hit,20000f,
                PhysicsLayers.StaticsMask,QueryTriggerInteraction.Ignore);
            water = !ground || hit.point.y <= Datum.LocalSeaY + 0.2f;
            normal = ground ? hit.normal : Vector3.up;
            float surface = ground ? Mathf.Max(hit.point.y, Datum.LocalSeaY) : Datum.LocalSeaY;
            float clearance=position.y-bottomOffset-surface;
            supported=ground&&!water&&hit.point.y<=position.y+0.02f&&clearance>=-0.25f;
            return Mathf.Max(0f,clearance);
        }
        // Optional reflection API for Native Logistics; no hard DLL dependency.
        public static bool Predict(MountedCargo mount, Vector3 start, Vector3 velocity,
            out Vector3 point, out float impact, out bool safe, out float seconds)
        {
            return PredictCore(mount,start,velocity,mount != null ? mount.transform.rotation : Quaternion.identity,
                null,Vector3.zero,out point,out impact,out safe,out seconds);
        }

        // Why the last prediction ended as it did (diagnostics for carriers that plan with it).
        public static string LastPrediction = "";
        public static bool PredictGuided(MountedCargo mount, Vector3 start, Vector3 velocity, Quaternion rotation,
            GlobalPosition target, Vector3 heading, out Vector3 point, out bool safe, out float seconds)
        {
            return PredictCore(mount,start,velocity,rotation,target,heading,out point,out _,out safe,out seconds);
        }

        public static bool ArmGuided(GroundVehicle unit, MountedCargo mount, GlobalPosition target, Vector3 heading)
        { return ArmGuidedUnit(unit, mount, target, heading); }

        // Retro Kit 0.4: any released unit (vehicles and Courier containers). A buoyant container may finish on water.
        // Unsteered: vertical braking only, landing where its own fall takes it (Predict decides that this is safe).
        public static bool ArmNaturalUnit(Unit unit, MountedCargo mount)
        {
            if (unit == null || unit.rb == null || !IsRetroCargo(mount)) return false;
            var controller = unit.GetComponent<RetroLandingController>() ?? unit.gameObject.AddComponent<RetroLandingController>();
            controller.SetSizing(mount.GetComponent<RetroCargoMarker>().Sizing);
            controller.Guided = false;
            controller.WaterLanding = mount.GetComponent<RetroCargoMarker>().WaterLanding;
            controller.ArmUnit(unit);
            return controller.Armed;
        }

        public static bool ArmGuidedUnit(Unit unit, MountedCargo mount, GlobalPosition target, Vector3 heading)
        {
            if (unit == null || unit.rb == null || !IsRetroCargo(mount)) return false;
            var controller = unit.GetComponent<RetroLandingController>() ?? unit.gameObject.AddComponent<RetroLandingController>();
            controller.SetSizing(mount.GetComponent<RetroCargoMarker>().Sizing);
            controller.SetLandingTarget(target,heading);
            controller.WaterLanding = mount.GetComponent<RetroCargoMarker>().WaterLanding;
            controller.ArmUnit(unit);
            return controller.Armed;
        }

        private static bool PredictCore(MountedCargo mount, Vector3 start, Vector3 velocity, Quaternion rotation,
            GlobalPosition? target, Vector3 direction, out Vector3 point, out float impact, out bool safe, out float seconds)
        {
            point = start; impact = 0f; safe = false; seconds = 0f;
            if (!IsRetroCargo(mount) || mount.cargo == null || mount.cargo.unitPrefab == null) return false;
            var unit = mount.cargo.unitPrefab.GetComponent<Unit>();
            if (unit == null) return false;
            var sizing = mount.GetComponent<RetroCargoMarker>().Sizing;
            float mass=unit.GetPrefabMass(),fuel=sizing.PropellantMass;
            var rb = mount.cargo.unitPrefab.GetComponent<Rigidbody>();
            float drag = rb != null ? rb.drag : 0f;
            float angularDrag = rb != null ? rb.angularDrag : 0f;
            float maxTurnRate = rb != null ? rb.maxAngularVelocity : 7f;
            var marker = mount.GetComponent<RetroCargoMarker>();
            bool waterLanding = marker.WaterLanding;
            // Native Container adds its own quadratic air drag (airDragCoef x height^2) in FixedUpdate.
            float quadratic = 0f;
            var box = unit as Container;
            if (box != null)
            {
                float coef = ContainerDrag != null ? (float)ContainerDrag.GetValue(box) : 0f;
                float tall = ContainerHeight != null ? (float)ContainerHeight.GetValue(box) : 0f;
                quadratic = coef * tall * tall;
            }
            const float dt = 0.02f;
            Vector3 p = start, v = velocity;
            // The native rail spawns the cargo with the mount's rotation.
            Vector3 heading = Vector3.ProjectOnPlane(target.HasValue ? direction : rotation * Vector3.forward, Vector3.up).normalized;
            if (heading.sqrMagnitude < 0.1f) heading = Vector3.forward;
            Vector3 rate = Vector3.zero;
            Vector3 normal = Vector3.up;
            bool water = false;
            float surface = Datum.LocalSeaY;
            var ignition=default(RetroIgnitionState);
            Vector3 last = p;
            for(int step = 0; step < (int)(RetroGuidancePolicy.MaximumSeconds / dt); step++)
            {
                if (step % 5 == 0)
                {
                    float sampled = Height(p, mount.cargo.spawnOffset.y, out normal, out water);
                    surface = p.y - mount.cargo.spawnOffset.y - sampled;
                }
                float h = Mathf.Max(0f, p.y - mount.cargo.spawnOffset.y - surface);
                if (h <= 0.05f)
                {
                    point = p; impact = Mathf.Max(0f, -Vector3.Dot(v, normal)); seconds = step * dt;
                    if (water && waterLanding)
                    {
                        safe = Mathf.Abs(v.y) <= 3f && fuel > 0f;
                        if (target.HasValue)
                            safe &= Vector3.ProjectOnPlane(p-target.Value.ToLocalPosition(),Vector3.up).magnitude <= 15f;
                        return true;
                    }
                    safe = !water && normal.y > 0.94f && Mathf.Abs(Vector3.Dot(v, normal)) <= 2f &&
                        Vector3.ProjectOnPlane(v, normal).magnitude < 4f && fuel > 0f &&
                        Vector3.Dot(rotation * Vector3.up, normal) >= 0.9f && rate.magnitude <= 0.5f;
                    float miss = target.HasValue ? Vector3.ProjectOnPlane(p-target.Value.ToLocalPosition(),Vector3.up).magnitude : 0f;
                    if (target.HasValue)
                        safe &= miss <= 8f;
                    LastPrediction = "water=" + water + " slope=" + normal.y.ToString("F2") + " vNormal=" + Vector3.Dot(v, normal).ToString("F1") +
                        " vSlide=" + Vector3.ProjectOnPlane(v, normal).magnitude.ToString("F1") + " fuel=" + fuel.ToString("F0") +
                        " upright=" + Vector3.Dot(rotation * Vector3.up, normal).ToString("F2") + " rate=" + rate.magnitude.ToString("F2") +
                        " miss=" + miss.ToString("F0") + " t=" + seconds.ToString("F0");
                    return true;
                }
                float totalMass = mass + sizing.DryMass + fuel;
                var burn = RetroIgnitionPolicy.Step(ref ignition,h,v.x,v.y,v.z,totalMass,fuel,step*dt,dt);
                Vector3 demand = new Vector3(burn.X,burn.Y,burn.Z);
                if (target.HasValue && ignition.Ignited)
                {
                    Vector3 error = target.Value.ToLocalPosition()-p;
                    RetroGuidancePolicy.Guide(error.x,error.z,v.x,v.z,h,ref demand.x,ref demand.y,ref demand.z);
                }
                Vector3 thrust = RetroFlightControl.Thrust(rotation,demand,totalMass,dt,ref fuel);
                if (ignition.Ignited && fuel > 0f)
                    rate += RetroFlightControl.Steer(rotation,rate,heading,normal,demand,h,v.y,
                        mass+sizing.DryMass+fuel,dt,ref fuel,out _,sizing.AttitudeLever) * dt;
                rate = Vector3.ClampMagnitude(rate / (1f+angularDrag*dt), maxTurnRate);
                float turn = rate.magnitude;
                if (turn > 0.0001f)
                    rotation = Quaternion.AngleAxis(turn * dt * Mathf.Rad2Deg,rate / turn) * rotation;
                Vector3 airDrag = quadratic > 0f ? -v * v.magnitude * quadratic / Mathf.Max(1f, mass + sizing.DryMass + fuel) : Vector3.zero;
                v = (v + (Physics.gravity + thrust + airDrag)*dt)/(1f+drag*dt);
                p += v*dt;
                if (step % 5 == 0)
                {
                    if (h > 3f && Physics.Linecast(last-Vector3.up*mount.cargo.spawnOffset.y,
                        p-Vector3.up*mount.cargo.spawnOffset.y,PhysicsLayers.StaticsMask,QueryTriggerInteraction.Ignore))
                    { LastPrediction = "terrain in the path at height " + h.ToString("F0"); return false; }
                    last=p;
                }
            }
            return false;
        }
    }
}

