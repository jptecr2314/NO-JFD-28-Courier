using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // JFD-28 Courier ground and rotation handling for the game's own AI pilot (runtime 0.8.8; hangar exit, braked pivot and per-sortie state 0.9.0).
    // The native taxi/takeoff states are tuned for fighters and measured on the 400 t Courier (real game, TC3):
    //  * taxi: steers the aircraft ORIGIN at the next waypoint (popped within 20 m) through AutoAim, targets up to
    //    15 + sqrt(d) m/s and holds it with a bang-bang brake; the main gear sits 25 m behind the nose wheel, so the
    //    mains cut every corner and speed oscillates 14-35 km/h with throttle and brake (spoilers) fighting;
    //  * line-up: throttle 1 - 0.1 v together with brake 0.1 v (spoilers out) for ~45 s at 8 km/h;
    //  * takeoff run: aims 300 m ahead and 50 m up from wherever the aircraft is (no centreline), so after the
    //    family's 4 m rotation limit the nose went to 22.9 degrees at 251 km/h.
    // The states keep every decision (route, clearance, queues, obstacles, yielding, waits, state changes); only the
    // control inputs are replaced afterwards for the Courier: pure pursuit of the route from the main-gear axle,
    // a speed plan for the corners ahead with throttle OR brake, centreline pursuit for line-up and the run, and a
    // rate-limited attitude rotation (2.5 deg/s to 9 deg on the wheels, then a speed-protected climb attitude).
    internal static class CourierGroundPilot
    {
        // Native differential braking only acts between 3 and 30 m/s ground speed, so corners stay above 4 m/s.
        private const float TaxiSpeed = 7f, CornerSpeed = 4f, Deceleration = .45f, LineUpSpeed = 4f, SteerGain = 1.4f;
        private const float RotationRate = 3f, RotationAttitude = 9f, ClimbAttitude = 12f;
        // Braked pivot: differential braking needs >= 3 m/s, so the pivot holds ~3.8 m/s (measured north3: at
        // 2.3 m/s the Courier orbited a waypoint 16.6 m away on a 30 m radius until the native AI gave up).
        private const float PivotSpeed = 3.8f;

        private static readonly AccessTools.FieldRef<AIPilotTaxiState, PathfindingAgent> Pathfinder = AccessTools.FieldRefAccess<AIPilotTaxiState, PathfindingAgent>("pathfinder");
        private static readonly AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>> Waypoints = AccessTools.FieldRefAccess<PathfindingAgent, List<GlobalPosition>>("waypoints");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> Yielding = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("yielding");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> CrossingWait = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("waitingAtRunwayCrossing");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> ClearanceWait = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("waitingForTakeoffClearance");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> Disembarking = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("disembarking");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, float> BrakeUrgency = AccessTools.FieldRefAccess<AIPilotTaxiState, float>("brakeUrgency");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, Vector3> AvoidVector = AccessTools.FieldRefAccess<AIPilotTaxiState, Vector3>("obstacleAvoidVector");
        // Native give-up: AIPilotTaxiState.IsStuck (below 1.5 m/s for 30 s, or the same yaw sign for 60 s) makes the
        // AI brake, eject the crew and park (Disembark); the ejection also clears the player HUD aircraft.
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, float> StuckSpeed = AccessTools.FieldRefAccess<AIPilotTaxiState, float>("stuckTimerSpeed");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, float> StuckYaw = AccessTools.FieldRefAccess<AIPilotTaxiState, float>("stuckTimerYaw");
        private static readonly AccessTools.FieldRef<AIPilotTakeoffState, Airbase.Runway.RunwayUsage?> Usage = AccessTools.FieldRefAccess<AIPilotTakeoffState, Airbase.Runway.RunwayUsage?>("runwayUsage");
        private static readonly AccessTools.FieldRef<AIPilotTakeoffState, bool> RunStarted = AccessTools.FieldRefAccess<AIPilotTakeoffState, bool>("startedTakeoffRun");
        private static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> Owner = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<LandingGear, bool> Steers = AccessTools.FieldRefAccess<LandingGear, bool>("steering");
        private static readonly AccessTools.FieldRef<LandingGear, float> SteeringLock = AccessTools.FieldRefAccess<LandingGear, float>("steeringLock");

        private sealed class State
        {
            internal bool Bound;
            internal float RearZ = -1.5f, Wheelbase = 25f, LockDegrees = 45f;
            internal GlobalPosition Next, Passed;
            internal bool HasNext, HasPassed;
            internal float Integral, PitchCommand, NextTrace;
            internal bool Rotating;
            internal GameObject JoinPoint;
            internal bool ExitInit, Exiting, ExitFailed, WaitingDoors;
            internal GlobalPosition ExitStart;
            internal Vector3 ExitDir;
            internal float ExitDistance, ExitCheckTime, ExitCheckDistance, ExitHoldSince = -1f;
            internal Transform HangarRoot;
            internal Transform[] DoorLeaves = Array.Empty<Transform>();
            internal float LastTaxi = -100f;
            internal string Phase = "";
        }

        // A new taxi (the first sortie, or a later one of the same aircraft) starts from a clean state.
        private static void ResetSortie(State s)
        {
            DropJoin(s, null);
            s.ExitInit = s.Exiting = s.ExitFailed = s.WaitingDoors = false;
            s.ExitHoldSince = -1f; s.HangarRoot = null; s.DoorLeaves = Array.Empty<Transform>();
            s.Rotating = false; s.PitchCommand = 0f; s.Integral = 0f; s.Phase = "";
        }

        private static void DropJoin(State s, string reason)
        {
            if (s.JoinPoint == null) return;
            UnityEngine.Object.Destroy(s.JoinPoint);
            s.JoinPoint = null;
            if (reason != null) CurrentAirframeDamagePlugin.Log.LogInfo("Courier ground pilot: runway join point removed (" + reason + ").");
        }

        private static readonly ConditionalWeakTable<Aircraft, State> States = new ConditionalWeakTable<Aircraft, State>();
        private static readonly bool Trace = Environment.GetEnvironmentVariable("COURIER_GROUND_TRACE") == "1";
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, Airbase> TaxiBase = AccessTools.FieldRefAccess<AIPilotTaxiState, Airbase>("airbase");
        private static readonly AccessTools.FieldRef<AIPilotTakeoffState, Airbase> TakeoffBase = AccessTools.FieldRefAccess<AIPilotTakeoffState, Airbase>("airbase");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, Transform> Destination = AccessTools.FieldRefAccess<AIPilotTaxiState, Transform>("destinationPoint");
        private static Airbase tracedBase;
        private static float nextTrack;
        private static int routeHash;

        // Bench-only map trace (COURIER_GROUND_TRACE=1): airbase geometry once, the route whenever it changes and
        // the aircraft track every 0.5 s, all in metres relative to the airbase centre (floating-origin safe).
        private static void Track(Aircraft a, Airbase airbase, string phase, Transform destination, List<GlobalPosition> route)
        {
            if (!Trace || airbase == null || airbase.center == null) return;
            var origin = airbase.center.position;
            string P(Vector3 w) => (w.x - origin.x).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "," + (w.z - origin.z).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            var log = CurrentAirframeDamagePlugin.Log;
            if (tracedBase != airbase)
            {
                tracedBase = airbase;
                foreach (var r in airbase.runways ?? Array.Empty<Airbase.Runway>())
                {
                    if (r == null || r.Start == null || r.End == null) continue;
                    var entries = string.Join(" ", (r.entryPoints ?? Array.Empty<Transform>()).Where(t => t).Select(t => P(t.position) + "@" + t.eulerAngles.y.ToString("F0")));
                    var exits = string.Join(" ", (r.exitPoints ?? Array.Empty<Transform>()).Where(t => t).Select(t => P(t.position)));
                    log.LogInfo($"COURIER_MAP runway {r.GetName(false)} start {P(r.Start.position)} end {P(r.End.position)} width {r.GetWidth():F0} takeoff {r.Takeoff} entries {entries} exits {exits}");
                }
            }
            if (route != null && route.Count > 0)
            {
                var here = a.GlobalPosition(); var pos = a.transform.position;
                int hash = route.Count * 397 ^ Mathf.RoundToInt(FastMath.Distance(route[route.Count - 1], here));
                var first = pos + (route[0] - here);
                hash ^= Mathf.RoundToInt(first.x) * 31 + Mathf.RoundToInt(first.z);
                if (hash != routeHash)
                {
                    routeHash = hash;
                    log.LogInfo($"COURIER_MAP route dest {(destination ? P(destination.position) : "-")} pts " + string.Join(" ", route.Select(g => P(pos + (g - here)))));
                }
            }
            if (Time.time < nextTrack) return;
            nextTrack = Time.time + .5f;
            log.LogInfo($"COURIER_MAP track {Time.time:F1} {P(a.transform.position)} hdg {a.transform.eulerAngles.y:F0} v {a.speed * 3.6f:F0} {phase}");
        }

        internal static void Install(Harmony h)
        {
            h.CreateClassProcessor(typeof(TaxiControl)).Patch();
            h.CreateClassProcessor(typeof(TakeoffControl)).Patch();
            h.CreateClassProcessor(typeof(CargoTransit)).Patch();
            h.CreateClassProcessor(typeof(CargoApproach)).Patch();
            h.CreateClassProcessor(typeof(LandingEnvelope)).Patch();
            BastionFinalApproach.Install(h);
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier AI envelope: landing-state limits installed (bank 30/35/20 deg, sink 15/10/8 m/s, climb 15/6 m/s, nose 12/10 deg, floor 350/250 m with 4-12 s terrain look-ahead (approach: 60 m over rising ground at any height), approach bank 30 deg above 150 m, approach stall guard 95% of the weight-adjusted landing speed, pattern 135/100 m/s, approach 115 m/s and 112% of landing speed below 200 m, 15 deg bank while sinking past 8 m/s).");
        }

        private static bool IsCourier(Aircraft a) => CourierHandling.InheritsCourier(a); // Courier and, in the family build, the Bastion (gear measured per aircraft)

        private static State For(Aircraft aircraft)
        {
            var s = States.GetValue(aircraft, _ => new State());
            if (s.Bound) return s;
            s.Bound = true;
            try
            {
                var root = aircraft.transform;
                var gear = aircraft.GetComponentsInChildren<LandingGear>(true)
                    .Concat(aircraft.partLookup.Where(p => p).SelectMany(p => p.GetComponentsInChildren<LandingGear>(true)))
                    .Where(g => g).Distinct().ToArray();
                var nose = gear.FirstOrDefault(g => Steers(g));
                var mains = gear.Where(g => !Steers(g)).ToArray();
                if (nose != null && mains.Length > 0)
                {
                    float noseZ = root.InverseTransformPoint(nose.transform.position).z;
                    s.RearZ = mains.Average(g => root.InverseTransformPoint(g.transform.position).z);
                    s.Wheelbase = Mathf.Max(5f, noseZ - s.RearZ);
                    s.LockDegrees = Mathf.Max(5f, Mathf.Abs(SteeringLock(nose)));
                }
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: main-gear axle z={s.RearZ:F1} m, wheelbase {s.Wheelbase:F1} m, nose-wheel lock {s.LockDegrees:F0} deg ({mains.Length} main legs).");
            }
            catch (Exception e)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier ground pilot: gear geometry unavailable (" + e.Message + "); using defaults.");
            }
            return s;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        private static Vector3 Axle(Aircraft a, State s) => a.transform.TransformPoint(new Vector3(0f, 0f, s.RearZ));
        private static float Attitude(Aircraft a) => Mathf.Asin(Mathf.Clamp(a.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        private static float NoseUpRate(Aircraft a) => -Vector3.Dot(a.rb.angularVelocity, a.transform.right) * Mathf.Rad2Deg;

        // Pure pursuit for a nose-wheel-steered vehicle referenced at the main-gear axle.
        private static float PursuitYaw(Aircraft a, State s, Vector3 target, out float alphaDegrees)
        {
            var axle = Axle(a, s);
            var to = Flat(target - axle);
            float ld = Mathf.Max(6f, to.magnitude);
            alphaDegrees = Vector3.SignedAngle(Flat(a.transform.forward), to, Vector3.up);
            // A point well behind cannot be reached by pure pursuit (it orbits it): turn at full lock instead.
            if (Mathf.Abs(alphaDegrees) > 75f) return Mathf.Sign(alphaDegrees);
            // The 12 main legs scrub in a turn, so the measured radius is larger than the geometric one.
            float steer = Mathf.Atan2(2f * s.Wheelbase * Mathf.Sin(alphaDegrees * Mathf.Deg2Rad), ld) * Mathf.Rad2Deg;
            return Mathf.Clamp(SteerGain * steer / s.LockDegrees, -1f, 1f);
        }

        // Throttle OR brake (the Courier brake axis also raises the spoilers), PI on speed.
        private static void Speed(ControlInputs c, State s, float target, float speed, float maxThrottle)
        {
            float error = target - speed;
            float dt = Time.fixedDeltaTime;
            s.Integral = Mathf.Clamp(s.Integral + error * .035f * dt, -.08f, .22f);
            float throttle = Mathf.Clamp(.1f + .1f * error + s.Integral, 0f, maxThrottle);
            float brake = error < -1.2f ? Mathf.Clamp((-error - 1.2f) * .3f, 0f, .7f) : 0f;
            if (brake > 0f) { throttle = 0f; s.Integral = Mathf.Min(s.Integral, 0f); }
            c.throttle = Mathf.Max(throttle, .01f);
            c.brake = brake;
        }

        private static float TurnRadius(Aircraft a)
        {
            float rate = Mathf.Abs(a.rb.angularVelocity.y);
            return rate > .005f ? a.speed / rate : 9999f;
        }

        private static void Log(Aircraft a, State s, string phase, float target, float offset, float alpha)
        {
            if (s.Phase != phase && (Trace || !phase.StartsWith("taxi", StringComparison.Ordinal)))
            {
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: {phase} at {a.speed * 3.6f:F0} km/h.");
                s.Phase = phase;
            }
            if (!Trace || Time.time < s.NextTrace) return;
            s.NextTrace = Time.time + 1f;
            var c = a.GetInputs();
            CurrentAirframeDamagePlugin.Log.LogInfo($"COURIER_GROUND {phase} v={a.speed * 3.6f:F1} target={target * 3.6f:F1} offset={offset:F1} alpha={alpha:F1} " +
                $"yaw={c.yaw:F2} thr={c.throttle:F2} brk={c.brake:F2} pitch={c.pitch:F2} att={Attitude(a):F1} cmd={s.PitchCommand:F1} alt={a.radarAlt:F1} R={TurnRadius(a):F0}");
        }

        // Direct runway entry. The taxi network ends each runway with a fighter turn-around: the route runs past the
        // threshold onto the turn pad and comes back through a ~20 m hairpin so the aircraft arrives aligned. The
        // Courier cannot make that hairpin; measured in TC3 (map088a) it drove an 85 m circle, reached the threshold
        // heading 281 deg against a 64 deg runway and then pivoted 160 deg for ~40 s. When the aircraft is already on
        // the extended centreline behind the threshold and the rest of the route is that detour, the route is
        // replaced by a join point 50 m down the runway (one turn onto the runway, on pavement), and the native
        // destination moves there so the native state still queues, checks clearance and hands over to take-off.
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> ToRunway = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("toRunway");
        private static readonly AccessTools.FieldRef<AIPilotTaxiState, Airbase.Runway> TakeoffRunway = AccessTools.FieldRefAccess<AIPilotTaxiState, Airbase.Runway>("takeoffRunway");
        private static readonly System.Reflection.FieldInfo AgentNodes = AccessTools.Field(typeof(PathfindingAgent), "nodes");
        private static readonly System.Reflection.FieldInfo AgentNext = AccessTools.Field(typeof(PathfindingAgent), "nextWaypoints");
        private const float JoinDistance = 50f;

        private static void JoinRunway(AIPilotTaxiState state, Aircraft a, State s, PathfindingAgent agent, List<GlobalPosition> list, Func<GlobalPosition, Vector3> local)
        {
            if (s.JoinPoint != null || !ToRunway(state)) return;
            var runway = TakeoffRunway(state); var destination = Destination(state);
            if (runway == null || runway.Start == null || runway.End == null || destination == null) return;
            var threshold = Flat(destination.position);
            bool fromEnd = (Flat(runway.End.position) - threshold).sqrMagnitude < (Flat(runway.Start.position) - threshold).sqrMagnitude;
            var dir = (Flat(fromEnd ? runway.Start.position : runway.End.position) - Flat(fromEnd ? runway.End.position : runway.Start.position)).normalized;
            var p = Flat(a.transform.position);
            float along = Vector3.Dot(p - threshold, dir);
            float lateral = Vector3.Cross(dir, p - threshold).y;
            float halfWidth = Mathf.Max(15f, runway.GetWidth() * .5f);
            if (along > 5f || along < -120f || Mathf.Abs(lateral) > halfWidth + 5f) return;
            float route = 0f; var previous = p;
            foreach (var g in list) { var q = local(g); route += (q - previous).magnitude; previous = q; }
            float direct = (threshold - p).magnitude;
            if (route < direct * 1.5f + 40f) return; // already a direct entry
            var join = threshold + dir * JoinDistance;
            join.y = destination.position.y;
            var marker = new GameObject("CourierRunwayJoin").transform;
            marker.SetParent(destination.parent, true);
            marker.position = join;
            marker.rotation = Quaternion.LookRotation(dir, Vector3.up);
            s.JoinPoint = marker.gameObject;
            Destination(state) = marker;
            list.Clear();
            list.Add(join.ToGlobalPosition());
            list.Add((join + dir * 100f).ToGlobalPosition());
            (AgentNodes?.GetValue(agent) as System.Collections.IList)?.Clear();
            (AgentNext?.GetValue(agent) as System.Collections.IList)?.Clear();
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: direct entry onto {runway.GetName(false)} ({route:F0} m turn-around route replaced by {direct + JoinDistance:F0} m; {-along:F0} m behind the threshold, {lateral:F0} m off the centreline).");
        }

        // Route hairpins. Some taxi routes run past a junction node and come straight back (Heartland city base,
        // fx-h-city 23/11: ~150 deg reversal 32 m ahead); a fighter turns on the spot, the 400 t Courier drove a ~30 s
        // loop around the node. When the next point is close, lies behind a reversal of more than 120 deg and the
        // point after it is nearer than going via the hairpin, the hairpin point is dropped and the aircraft turns
        // straight for the next one (a braked pivot when needed). The last two points (runway entry) are never touched.
        private static void SkipHairpin(Aircraft a, List<GlobalPosition> list, Func<GlobalPosition, Vector3> local)
        {
            if (list == null || list.Count < 3) return;
            var pos = Flat(a.transform.position);
            var p0 = local(list[0]); var p1 = local(list[1]);
            var inDir = p0 - pos; var outDir = p1 - p0;
            if (inDir.magnitude > 45f || inDir.sqrMagnitude < 1f || outDir.sqrMagnitude < 1f) return;
            float reversal = Vector3.Angle(inDir, outDir);
            if (reversal < 120f || (p1 - pos).magnitude > outDir.magnitude + 5f) return;
            list.RemoveAt(0);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: route hairpin skipped ({reversal:F0} deg reversal {inDir.magnitude:F0} m ahead; next point {(p1 - pos).magnitude:F0} m).");
        }

        // Straight hangar exit. The native taxi turns towards the first waypoint as soon as it rolls; from the heavy
        // hangar that swung a wingtip (Heartland naval base) or an engine (Ignus airbase_SE) into the hangar walls
        // and the AI gave up. A Courier that starts its taxi stationary inside a HeavyHangar first rolls straight
        // out, holding the spawn heading, until the wing (the part that struck) has passed the door plane. The door
        // plane is the outer face of the door leaves (door_*, rails at hangar z 39.4-40.6 m, ~41 m ahead of the
        // spawned origin); the hangar_body collider also holds the 50 m apron, which made the first estimate 89 m
        // and the exit 121 m, past the first route node.
        private const float WingClearance = 17f, DoorMin = 36f, DoorMax = 46f, ExitMin = 45f, ExitMax = 75f;
        private const float DoorHalfWidth = 42f, LeafOpenX = 47f, StallSeconds = 20f, HoldLimitSeconds = 40f;

        private static void StartHangarExit(Aircraft a, State s)
        {
            if (s.ExitInit) return;
            s.ExitInit = true;
            if (a.speed > 1f) return;
            var position = a.transform.position;
            s.ExitDir = Flat(a.transform.forward).normalized;
            Hangar nearest = null; float best = 90f;
            foreach (var h in UnityEngine.Object.FindObjectsOfType<Hangar>())
            {
                if (!h) continue;
                float d = Flat(h.transform.position - position).magnitude;
                if (d < best) { best = d; nearest = h; }
            }
            if (nearest == null) return;
            var root = nearest.attachedUnit != null ? nearest.attachedUnit.transform : nearest.transform;
            var leaves = root.GetComponentsInChildren<BoxCollider>(true)
                .Where(b => b && b.name.StartsWith("door_", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (leaves.Length == 0)
            {
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: no straight hangar exit ({root.name} has no door_* leaves).");
                return;
            }
            float door = float.MinValue, doorLocalZ = float.MinValue;
            foreach (var b in leaves)
                for (int m = 0; m < 8; m++)
                {
                    var corner = b.transform.TransformPoint(b.center + Vector3.Scale(b.size * .5f,
                        new Vector3((m & 1) == 0 ? -1f : 1f, (m & 2) == 0 ? -1f : 1f, (m & 4) == 0 ? -1f : 1f)));
                    door = Mathf.Max(door, Vector3.Dot(Flat(corner - position), s.ExitDir));
                    doorLocalZ = Mathf.Max(doorLocalZ, root.InverseTransformPoint(corner).z);
                }
            var local = root.InverseTransformPoint(position);
            if (Mathf.Abs(local.x) >= DoorHalfWidth || local.z >= doorLocalZ)
            {
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: no straight hangar exit (origin at hangar x={local.x:F1} z={local.z:F1} m is not inside {root.name}).");
                return;
            }
            if (door < DoorMin || door > DoorMax)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning($"Courier ground pilot: no straight hangar exit (door plane {door:F1} m ahead is outside {DoorMin:F0}-{DoorMax:F0} m; hangar z={local.z:F1} m).");
                return;
            }
            s.HangarRoot = root;
            s.DoorLeaves = leaves.Select(b => b.transform).ToArray();
            s.ExitStart = a.GlobalPosition();
            s.ExitDistance = Mathf.Clamp(door + WingClearance, ExitMin, ExitMax);
            s.ExitCheckTime = Time.time; s.ExitCheckDistance = 0f; s.ExitHoldSince = -1f;
            s.Exiting = true;
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: hangar exit straight ahead for {s.ExitDistance:F1} m (door plane {door:F1} m ahead; origin at hangar x={local.x:F1} z={local.z:F1} m).");
        }

        // All leaves slid into their pockets (closed at |x| 7/21/35 m, open at 49 m).
        private static bool DoorsOpen(State s)
        {
            if (s.HangarRoot == null) return true;
            foreach (var leaf in s.DoorLeaves)
                if (leaf && Mathf.Abs(s.HangarRoot.InverseTransformPoint(leaf.position).x) < LeafOpenX) return false;
            return true;
        }

        // Inside the hangar the AI never gets the controls back. Native waits and obstacles hold the aircraft
        // straight and braked. Closed leaves, or no progress for 20 s, hold it braked with the native give-up timers
        // reset for up to 40 s; after that the hold stays, the native give-up is allowed again and an error is logged.
        private static bool HangarExit(AIPilotTaxiState state, Aircraft a, State s, ControlInputs c, List<GlobalPosition> list, Func<GlobalPosition, Vector3> local, bool nativeHold)
        {
            if (!s.Exiting) return false;
            float travelled = Vector3.Dot(Flat(a.transform.position) - local(s.ExitStart), s.ExitDir);
            if (travelled >= s.ExitDistance)
            {
                s.Exiting = false;
                float next = list != null && list.Count > 0 ? Vector3.SignedAngle(Flat(a.transform.forward), local(list[0]) - Flat(a.transform.position), Vector3.up) : 0f;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: hangar exit done after {travelled:F1} m at {a.speed * 3.6f:F0} km/h; next route point {next:F0} deg off the nose.");
                return false;
            }
            float error = Vector3.SignedAngle(s.ExitDir, Flat(a.transform.forward), Vector3.up);
            c.yaw = Mathf.Clamp(-error * .1f, -.3f, .3f);
            c.pitch = 0f;
            if (nativeHold)
            {
                s.ExitCheckTime = Time.time; s.ExitCheckDistance = travelled;
                c.throttle = .01f; c.brake = Mathf.Max(c.brake, .6f);
                Log(a, s, "hangar-exit-wait", 0f, s.ExitDistance - travelled, error);
                return true;
            }
            bool open = DoorsOpen(s);
            if (travelled - s.ExitCheckDistance >= 2f || (open && s.WaitingDoors))
            {
                s.ExitCheckDistance = travelled; s.ExitCheckTime = Time.time; s.WaitingDoors = false; s.ExitHoldSince = -1f;
            }
            if (!open || Time.time - s.ExitCheckTime > StallSeconds)
            {
                if (s.ExitHoldSince < 0f)
                {
                    s.ExitHoldSince = Time.time;
                    CurrentAirframeDamagePlugin.Log.LogInfo($"Courier ground pilot: hangar exit holding at {travelled:F1} m ({(open ? "no progress for 20 s" : "door leaves not open")}).");
                }
                if (!open) s.WaitingDoors = true;
                if (Time.time - s.ExitHoldSince <= HoldLimitSeconds) { StuckSpeed(state) = 0f; StuckYaw(state) = 0f; }
                else if (!s.ExitFailed)
                {
                    s.ExitFailed = true;
                    CurrentAirframeDamagePlugin.Log.LogError($"Courier ground pilot: hangar exit blocked for {HoldLimitSeconds:F0} s at {travelled:F1} m (doors open: {open}); holding in the hangar.");
                }
                c.yaw = 0f; c.throttle = .01f; c.brake = 1f;
                Log(a, s, "hangar-exit-hold", 0f, s.ExitDistance - travelled, error);
                return true;
            }
            Speed(c, s, 3f, a.speed, .4f);
            Log(a, s, "hangar-exit", 3f, s.ExitDistance - travelled, error);
            return true;
        }

        [HarmonyPatch(typeof(AIPilotTaxiState), "FixedUpdateState")]
        private static class TaxiControl
        {
            private static void Postfix(AIPilotTaxiState __instance)
            {
                try { Run(__instance); }
                catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier ground pilot (taxi): " + e.Message); }
            }

            private static void Run(AIPilotTaxiState state)
            {
                var a = Owner(state);
                if (!IsCourier(a) || a.rb == null || a.disabled || !a.LocalSim) return;
                var s = For(a);
                if (Time.time - s.LastTaxi > 5f) ResetSortie(s);
                s.LastTaxi = Time.time;
                var agent = Pathfinder(state);
                var list = agent != null ? Waypoints(agent) : null;
                Track(a, TaxiBase(state), "taxi", Destination(state), list);
                if (s.JoinPoint != null && Destination(state) != s.JoinPoint.transform) DropJoin(s, "the native taxi chose another destination");
                StartHangarExit(a, s);
                if (Disembarking(state)) return;
                var c = a.GetInputs();
                var here = a.GlobalPosition();
                var origin = a.transform.position;
                Vector3 Local(GlobalPosition g) => Flat(origin + (g - here));
                // Waits, yielding, obstacles, clearance and the end of the route stay with the native state (inside
                // the hangar they only hold the aircraft straight and braked).
                bool nativeHold = list == null || list.Count == 0 || Yielding(state) || CrossingWait(state) || ClearanceWait(state) ||
                    BrakeUrgency(state) > .05f || AvoidVector(state).sqrMagnitude > .01f;
                if (HangarExit(state, a, s, c, list, Local, nativeHold)) return;
                if (nativeHold) return;
                if (c.throttle <= .011f && c.brake >= .5f && a.speed < 1f) return; // native hold
                JoinRunway(state, a, s, agent, list, Local);
                SkipHairpin(a, list, Local);
                // Steering stays native (it follows re-planned routes and turns around reliably); the Courier gets a
                // speed plan for the corners ahead instead of the 15-30 m/s target held with a bang-bang brake.
                float v = a.speed, distance = 0f, plan = TaxiSpeed;
                var previous = Flat(origin);
                var heading = Flat(a.transform.forward);
                for (int i = 0; i < list.Count && distance < 160f; i++)
                {
                    var point = Local(list[i]);
                    var leg = point - previous;
                    distance += leg.magnitude;
                    if (i + 1 < list.Count)
                    {
                        var outDir = Local(list[i + 1]) - point;
                        var inDir = leg.sqrMagnitude > 1f ? leg : heading;
                        if (outDir.sqrMagnitude > .01f)
                        {
                            float turn = Vector3.Angle(inDir, outDir);
                            float corner = Mathf.Lerp(TaxiSpeed, CornerSpeed, Mathf.InverseLerp(10f, 90f, turn));
                            plan = Mathf.Min(plan, Mathf.Sqrt(corner * corner + 2f * Deceleration * Mathf.Max(0f, distance - 15f)));
                        }
                    }
                    previous = point;
                }
                // End of the route (runway entry / hold) and any turn the nose still has to make now.
                plan = Mathf.Min(plan, Mathf.Sqrt(CornerSpeed * CornerSpeed + 2f * Deceleration * Mathf.Max(0f, distance - 15f)));
                float alpha = Vector3.SignedAngle(heading, Local(list[0]) - Flat(origin), Vector3.up);
                // Tight turns stay fully native: the 12 main legs only let the Courier pivot with the brakes on
                // (measured: without them it orbits a waypoint 20-30 m away at full lock), and the native state
                // keeps throttle above zero while braking, so the spoilers stay closed.
                if (Mathf.Abs(alpha) > 25f || Mathf.Abs(c.yaw) > .45f)
                {
                    s.Integral = 0f;
                    c.pitch = 0f; // as in the line-up pivot
                    // ...but not at the native corner speed (up to ~28 km/h measured, the 400 t aircraft then runs
                    // ~20 m wide of the taxiway): above 1.3x corner speed lift the throttle and brake firmly.
                    if (v > CornerSpeed * 1.3f) { c.throttle = .01f; c.brake = Mathf.Max(c.brake, Mathf.Clamp01((v - CornerSpeed) * .25f + .3f)); }
                    // A waypoint well off the nose (it fell inside the turning circle) makes the native state orbit
                    // it at full lock. Pivot instead: power against the brakes as in the native line-up, held at
                    // ~3.8 m/s so the differential braking (3-30 m/s) acts; the throttle stays above zero so the
                    // spoilers stay closed.
                    else if (Mathf.Abs(alpha) > 45f && Mathf.Abs(c.yaw) > .8f)
                    {
                        c.throttle = Mathf.Clamp(.8f + .4f * (PivotSpeed - v), .1f, 1f);
                        c.brake = Mathf.Clamp01(.1f * v);
                        Log(a, s, "taxi-pivot", PivotSpeed, distance, alpha);
                        return;
                    }
                    Log(a, s, "taxi-turn", CornerSpeed, distance, alpha);
                    return;
                }
                Speed(c, s, plan, v, .45f);
                Log(a, s, "taxi", plan, distance, alpha);
            }
        }

        [HarmonyPatch(typeof(AIPilotTakeoffState), "FixedUpdateState")]
        private static class TakeoffControl
        {
            private static void Postfix(AIPilotTakeoffState __instance)
            {
                try { Run(__instance); }
                catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier ground pilot (takeoff): " + e.Message); }
            }

            private static void Run(AIPilotTakeoffState state)
            {
                var a = Owner(state);
                if (!IsCourier(a) || a.rb == null || a.disabled || !a.LocalSim) return;
                var usage = Usage(state);
                Track(a, TakeoffBase(state), RunStarted(state) ? "run" : "line-up", null, null);
                if (!usage.HasValue || usage.Value.Runway == null || a.radarAlt > 75f) return;
                var s = For(a);
                DropJoin(s, null);
                var c = a.GetInputs();
                var runway = usage.Value.Runway;
                var dir = Flat(runway.GetDirection(usage.Value.Reverse)).normalized;
                float v = a.speed;
                bool wheels = a.radarAlt < 1f;
                float offset = 0f, alpha = 0f;
                if (wheels)
                {
                    var axle = Axle(a, s);
                    // Lateral distance from the centreline (the nearest runway point is clamped to the threshold
                    // while the aircraft is still on the turn pad behind it).
                    var near = runway.GetNearestPoint(axle, false);
                    var along = Vector3.Dot(Flat(axle - near), dir);
                    var line = near + dir * along;
                    offset = Flat(axle - line).magnitude;
                    if (!RunStarted(state) && v < 20f)
                    {
                        // Line-up turn stays native (braked pivot onto the runway).
                        alpha = Vector3.SignedAngle(Flat(a.transform.forward), dir, Vector3.up);
                        s.Rotating = false; s.PitchCommand = Attitude(a);
                        c.pitch = 0f;
                        Log(a, s, "line-up", LineUpSpeed, offset, alpha);
                        return;
                    }
                    // On the runway, hold the centreline (pursuit from the main-gear axle, lookahead growing with
                    // speed); the native run only keeps the heading from wherever the run started.
                    if (offset < 25f && v > 8f)
                    {
                        float yaw = PursuitYaw(a, s, line + dir * Mathf.Clamp(40f + 3f * v, 60f, 300f), out alpha);
                        c.yaw = Mathf.Clamp(yaw, -.35f, .35f);
                    }
                }
                // Rotation and initial climb: attitude command rate-limited at 2.5 deg/s.
                float mass = a.rb.mass;
                foreach (var part in a.partLookup) if (part && part.rb && part.rb != a.rb && !part.rb.isKinematic && !part.IsDetached()) mass += part.rb.mass;
                float rotate = Mathf.Clamp(58f * Mathf.Sqrt(mass / 400000f), 40f, 66f);
                float safe = rotate * 1.15f;
                float attitude = Attitude(a);
                if (!s.Rotating && !RunStarted(state)) return;
                if (!s.Rotating)
                {
                    s.PitchCommand = attitude;
                    if (wheels && v < rotate) { c.pitch = 0f; Log(a, s, "takeoff-run", rotate, offset, alpha); return; }
                    s.Rotating = true;
                }
                float goal = wheels ? RotationAttitude : Mathf.Clamp(ClimbAttitude - 1.2f * Mathf.Max(0f, safe - v), 5f, ClimbAttitude);
                s.PitchCommand = Mathf.MoveTowards(s.PitchCommand, goal, RotationRate * Time.fixedDeltaTime);
                float noseUp = .2f * (s.PitchCommand - attitude) - .12f * NoseUpRate(a);
                c.pitch = -Mathf.Clamp(noseUp, -.6f, 1f); // negative native pitch raises the nose
                if (!wheels) c.yaw = Mathf.Clamp(c.yaw, -.3f, .3f);
                Log(a, s, wheels ? "rotation" : "initial-climb", goal, offset, alpha);
            }
        }

        // AI circuit and approach envelope (owner, 02/12/2026: "Arruma a questão do ... pouso"). The native landing state
        // flies the pattern with AutoAim tuned for fighters: measured on the Bastion (old engines and GE-87 alike) it
        // rolled to 75 deg, pitched to -22 deg and spiralled from 1.5 km to the ground at 93 m/s sink and 870 km/h
        // ("Joining Pattern"), and on approach it oscillated +22/-31 deg (Courier baseline 01/12). Every decision
        // (airbase, runway, modes, aim points, gear, flare, touchdown) stays native; afterwards the family gets limits on
        // bank, sink rate, nose-down attitude and pattern speed. Inputs are only replaced while a limit is reached.
        private static readonly System.Reflection.FieldInfo LandingModeField = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");

        private sealed class Envelope { internal string Mode; internal int Bank, Sink, Speed; internal float NextLog; }
        private static readonly ConditionalWeakTable<Aircraft, Envelope> Envelopes = new ConditionalWeakTable<Aircraft, Envelope>();

        // QA040C47. On the transition to cargo delivery the stock pilot can
        // ask for a dive the loaded Courier cannot arrest before the ground.
        // Leave the stock destination, release logic and evasive decisions intact.
        [HarmonyPatch(typeof(AIPilotCombatModes), "FixedUpdateState")]
        private static class CargoTransit
        {
            // Private Int32 enums in build 27516728. Resolve the labels once.
            private static readonly int NoTarget = Convert.ToInt32(Enum.Parse(
                AccessTools.Field(typeof(AIPilotCombatModes), "attackMode").FieldType, "NoTarget"));
            private static readonly int NoEvasion = Convert.ToInt32(Enum.Parse(
                AccessTools.Field(typeof(AIPilotCombatModes), "evadeMode").FieldType, "None"));

            private static void Postfix(AIPilotCombatModes __instance, int ___attackMode, int ___evadeMode)
            {
                if (___attackMode != NoTarget || ___evadeMode != NoEvasion) return;
                var a = Owner(__instance);
                if (!CourierMfdPages.IsCourier(a) || a.weaponStations == null) return;
                foreach (var station in a.weaponStations)
                {
                    if (station == null || !station.Cargo || station.Ammo <= 0) continue;
                    // Hold a shallower descent until the transport pilot has a destination.
                    CargoApproach.Guard(a, 200f, 8f);
                    break;
                }
            }
        }

        [HarmonyPatch(typeof(AIPilotTransportState), "FixedUpdateState")]
        private static class CargoApproach
        {
            private static void Postfix(AIPilotTransportState __instance,
                AIPilotTransportState.TransportMode ___transportMode, float ___targetAlt,
                bool ___reactingToIncomingMissile)
            {
                if (___reactingToIncomingMissile || ___transportMode != AIPilotTransportState.TransportMode.AirdropCargo) return;
                var a = Owner(__instance);
                if (CourierMfdPages.IsCourier(a)) Guard(a, ___targetAlt, 17f);
            }

            internal static void Guard(Aircraft a, float targetAlt, float maxSink)
            {
                if (!a.LocalSim || a.disabled || !a.rb || a.speed < 75f || a.IsLanded()) return;
                var inputs = a.GetInputs();
                if (inputs == null) return;
                inputs.throttle = Mathf.Clamp01(inputs.throttle);

                // Slow the descent progressively as we reach the game's requested
                // height. Retain room for the native pilot to line up for the drop.
                float minVs = Mathf.Clamp((.8f * targetAlt - a.radarAlt) * .075f, -maxSink, 9f);
                float vs = a.rb.linearVelocity.y;
                float attitude = Attitude(a);
                bool recovering = vs < minVs || attitude < -8f;
                if (recovering)
                {
                    float aim = Mathf.Clamp(attitude + .4f * (minVs - vs), -5f, 9f);
                    float pull = .12f * (aim - attitude) - .08f * NoseUpRate(a);
                    inputs.pitch = Mathf.Min(inputs.pitch, -Mathf.Clamp01(pull));
                }

                // Anticipate roll momentum. Preserve any stronger native command
                // already bringing the wings back towards level.
                var t = a.transform;
                float bank = Mathf.Atan2(t.right.y, t.up.y);
                float rate = Vector3.Dot(a.rb.angularVelocity, t.forward);
                float projected = bank + .55f * rate;
                float limit = (recovering ? 30f : 40f) * Mathf.Deg2Rad;
                float correction = Mathf.Clamp((Mathf.Abs(projected) - limit) * 2f, 0f, 1f);
                if (correction > 0f)
                    inputs.roll = projected > 0f ? Mathf.Max(inputs.roll, correction) : Mathf.Min(inputs.roll, -correction);
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), "FixedUpdateState")]
        private static class LandingEnvelope
        {
            private static readonly System.Reflection.FieldInfo AdjustedLandingSpeedField = AccessTools.Field(typeof(AIPilotLandingState), "adjustedLandingSpeed");
            // Highest ground 4-12 s ahead relative to the ground under the aircraft, and the lowest clearance there.
            private static float GroundRiseAhead(Aircraft a, float agl, out float clearance)
            {
                Vector3 p = a.rb.position, v = a.rb.velocity;
                float below = p.y - agl, rise = float.NegativeInfinity; clearance = float.MaxValue;
                for (int i = 1; i <= 3; i++)
                {
                    Vector3 q = p + v * (4f * i);
                    if (Physics.Raycast(q + Vector3.up * 3000f, Vector3.down, out RaycastHit hit, 6000f, ~0, QueryTriggerInteraction.Ignore))
                    { rise = Mathf.Max(rise, hit.point.y - below); clearance = Mathf.Min(clearance, q.y - hit.point.y); }
                }
                return rise;
            }
            private static float ClearanceAhead(Aircraft a, int steps = 3)
            {
                Vector3 p = a.rb.position, v = a.rb.velocity;
                float best = float.MaxValue;
                for (int i = 1; i <= steps; i++)
                {
                    Vector3 q = p + v * (4f * i);
                    if (Physics.Raycast(q + Vector3.up * 3000f, Vector3.down, out RaycastHit hit, 6000f, ~0, QueryTriggerInteraction.Ignore))
                        best = Mathf.Min(best, q.y - hit.point.y);
                }
                return best;
            }

            private static void Postfix(AIPilotLandingState __instance)
            {
                try { Run(__instance); }
                catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier AI envelope: " + e.Message); }
            }

            private static void Run(AIPilotLandingState state)
            {
                var a = Owner(state);
#if AAC29_CARRIER
                // Share only the landing envelope. The AAC keeps its own powertrain,
                // player controls, takeoff handling and native choice of runway.
                if ((!IsCourier(a) && !Aac29Carrier.Is(a)) || a.rb == null || a.disabled || !a.LocalSim) return;
#else
                if (!IsCourier(a) || a.rb == null || a.disabled || !a.LocalSim) return;
#endif
                string mode = LandingModeField?.GetValue(state)?.ToString() ?? "";
                bool pattern = mode == "Joining_Pattern" || mode == "Turning_to_Final" || mode == "Aborting_Landing";
                bool approach = mode == "Stabilized_Approach";
                var e = Envelopes.GetOrCreateValue(a);
                if (e.Mode != mode)
                {
                    if (e.Mode != null && (e.Bank + e.Sink + e.Speed) > 0)
                        CurrentAirframeDamagePlugin.Log.LogInfo($"Courier AI envelope: {e.Mode} held bank {e.Bank}, sink {e.Sink}, speed {e.Speed} frames.");
                    e.Mode = mode; e.Bank = e.Sink = e.Speed = 0;
                }
                if (BastionFinalApproach.Fly(a, state, mode)) return;
                if (!pattern && !approach) return;
                float agl = a.radarAlt;
                if (approach && agl < 25f) return; // flare and touchdown stay native
                // Terrain ahead: radar altitude only sees the ground below; c8 entered the final turn at 221 m AGL and
                // 487 km/h and struck a rising ridge 4 s later (engine 3, right wingtip). The pattern uses the lowest
                // clearance along the next 4-12 s of the flight path.
                if (pattern) agl = Mathf.Min(agl, ClearanceAhead(a));
                // Approach: c10 bomber descended at -11 m/s and 33 deg bank to 55 m over rising ground short of the
                // runway and the outer engine struck the slope (the whole airframe failed from that impulse, then the
                // native 12% detached-parts rule ejected). Above 40 m the approach keeps 30 m over the ground 4-8 s ahead.
                float approachFloorDemand = float.NegativeInfinity;
                // c12: 40 km out on the long native glideslope the ground rose ~7 m/s under a +5..8 m/s climb, and the
                // approach climb limit (6 m/s) held it into the slope at 32 m. Rising ground ahead (more than 10 m above
                // the ground below, so the flat runway never triggers it) now demands a climb at any height.
                if (approach)
                {
                    float rise = GroundRiseAhead(a, agl, out float ahead);
                    if (rise > 10f && ahead < 60f) approachFloorDemand = Mathf.Min(12f, (60f - ahead) * .2f);
                }
                var c = a.GetInputs();
                var rb = a.rb;
                float v = a.speed, vs = rb.velocity.y, att = Attitude(a);
                // Bank: the bench's measured convention (atan2(right.y, up.y); roll input (bank - target) * 0.9 + local z rate * 0.5).
                var up = a.transform.up; var right = a.transform.right;
                float bank = Mathf.Atan2(right.y, up.y);
                // Final turn: the native plan assumes the 1500 m turning radius of the parameters; 35 deg at <= 100 m/s
                // gives ~1460 m (at 30 deg and 115 m/s it needed ~2300 m and circled the final turn for 20 min, c7).
                // Approach: 20 deg everywhere kept c9 circling 384 s without aligning (the native alignment needs ~25-30 deg);
                // the tighter limit applies only below 150 m.
                // c13: descending at -11..-14 m/s with 30-38 deg in the approach spiralled into the ground; while the sink
                // exceeds 8 m/s the approach bank comes down to 15 deg to give the lift back to the vertical.
                float bankLimit = (approach ? (rb.velocity.y < -8f ? 15f : agl > 150f ? 30f : 20f) : mode == "Turning_to_Final" ? 35f : 30f) * Mathf.Deg2Rad;
                if (Mathf.Abs(bank) > bankLimit)
                {
                    var ang = Quaternion.Inverse(a.transform.rotation) * rb.angularVelocity;
                    float target = Mathf.Sign(bank) * bankLimit;
                    // c10: the .9 gain clamped at .6 held only ~10% of the approach frames against the native roll
                    // command (33 deg at 55 m against a 20 deg limit).
                    c.roll = Mathf.Clamp((bank - target) * 2f + ang.z * .6f, -1f, 1f);
                    e.Bank++;
                }
                // Sink rate and nose-down attitude: an attitude hold that raises the nose; the native command is kept
                // whenever it already asks for more nose-up (negative native pitch raises the nose).
                float vsMin = approach ? -8f : (agl > 600f ? -15f : -10f);
                // Height floor: after take-off the native pattern was flown at 80-90 m AGL and 500 km/h, and the final
                // turn started from 48 m (then pitched to +22 deg to climb to the glideslope). Below the floor the
                // sink limit becomes a climb demand.
                float floor = mode == "Joining_Pattern" || mode == "Aborting_Landing" ? 350f : mode == "Turning_to_Final" ? 250f : 0f;
                if (agl < floor) vsMin = Mathf.Max(vsMin, Mathf.Min(12f, (floor - agl) * .08f));
                vsMin = Mathf.Max(vsMin, approachFloorDemand);
                float attMin = approach ? -6f : -10f;
                // Stall guard: the approach sink hold raised the nose until 248 km/h at 77 m (c8, already damaged).
                // Relative to the native weight-adjusted landing speed (sqrt(mass/maxWeight) * landingSpeed): a fixed 72 m/s
                // let the loaded 422 t bomber (c11) bleed to 273 km/h with full flaps, stall and drop a wing to 88 deg.
                float vRef = AdjustedLandingSpeedField != null ? (float)AdjustedLandingSpeedField.GetValue(state) : 72f;
                bool slow = approach && a.speed < Mathf.Max(60f, vRef * .95f);
                if (slow) c.throttle = 1f;
                if (!slow && (vs < vsMin || att < attMin))
                {
                    float goal = Mathf.Clamp(Mathf.Max(att + .6f * (vsMin - vs), attMin + 2f), attMin + 2f, 12f);
                    float noseUp = .2f * (goal - att) - .12f * NoseUpRate(a);
                    c.pitch = Mathf.Min(c.pitch, -Mathf.Clamp(noseUp, -.6f, 1f));
                    e.Sink++;
                }
                // Nose-up: after a missed alignment the native final turn zoomed to +29 deg and 2 km (c7).
float vsMax = approach ? 6f : 15f, attMax = approach ? 10f : 12f;
                if (approachFloorDemand > 0f) { vsMax = Mathf.Max(vsMax, approachFloorDemand + 6f); attMax = 15f; }
                if (vs > vsMax || att > attMax)
                {
                    float goal = Mathf.Clamp(Mathf.Min(att - .6f * (vs - vsMax), attMax - 2f), -4f, attMax - 2f);
                    float noseUp = .2f * (goal - att) - .12f * NoseUpRate(a);
                    c.pitch = Mathf.Max(c.pitch, -Mathf.Clamp(noseUp, -.6f, 1f));
                    e.Sink++;
                }
                // Pattern speed: the native target is cornerSpeed + 2% of the distance (650+ km/h for the family) at
                // full cruise throttle, which fed the dive.
                // Approach: the native target adds 1.5% of the distance to the landing speed (550 km/h at touchdown in c13).
                float vLand = AdjustedLandingSpeedField != null ? (float)AdjustedLandingSpeedField.GetValue(state) : 90f;
                float cap = mode == "Joining_Pattern" ? 135f : mode == "Turning_to_Final" ? 100f
                    : approach ? (agl < 200f ? Mathf.Max(vLand * 1.12f, 75f) : 115f) : float.MaxValue;
                if (v > cap)
                {
                    c.throttle = Mathf.Min(c.throttle, Mathf.Clamp01(.3f - (v - cap) * .05f));
                    e.Speed++;
                }
                if (Time.time >= e.NextLog && (e.Bank + e.Sink + e.Speed) > 0)
                {
                    e.NextLog = Time.time + 10f;
                    CurrentAirframeDamagePlugin.Log.LogInfo($"Courier AI envelope ({a.definition?.jsonKey}): {mode} AGL {agl:F0} m, {v * 3.6f:F0} km/h, sink {vs:F1} m/s, pitch {att:F1}, bank {bank * Mathf.Rad2Deg:F0} deg; held bank {e.Bank}, sink {e.Sink}, speed {e.Speed} frames.");
                }
            }
        }
    }

    // BG-280 Bastion final approach (owner, 02/12/2026: "Faz" the own approach controller). Candidates 8-14 limited the
    // native landing state and still lost every landing: its join/final-turn/stabilised plan (AutoAim at a touchdown
    // aimpoint, turns sized for fighters) never aligned the 300-420 t Bastion; it circled on "Stabilized Approach",
    // then hit rising ground, stalled or touched down at 551 km/h. While a runway is reserved this flies the approach
    // itself from the runway geometry (RunwayUsage start/direction) with the bench's proven attitude laws:
    //  * Outbound: to a gate 16 km before the touchdown point and 5 km to the side, at >= 750 m over the threshold;
    //  * Final: pursuit of the centreline 4 km ahead and a 3 deg glide path to the touchdown point (300 m in), gear
    //    down from 3 km (owner 02/12: "10 km é muito"; the native SetGear is held until then), 1.3/1.2/1.08 x the native weight-adjusted landing speed; the native mode is set to
    //    Stabilized_Approach inside 8 km so its runway reservation and touchdown detection run as usual;
    //  * Flare below 40 m over the runway (c18 flared at 20 m and touched at -6.5 m/s: gear and wingtips broke; c19 at 50 m with power floated the whole runway), sink -0.05 x AGL (1.2-2.5 m/s, 2 m/s past 800 m), idle below 25 m; on Touched_Down (and taxi) everything is native again.
    // Rising ground 4-20 s ahead (120 m clearance) always wins over the plan.
    internal static class BastionFinalApproach
    {
        private sealed class Plan { internal string Phase = "Outbound"; internal float Side, SpeedI, VsBase, NextLog; internal bool Forced, Latched; internal float GearHoldUntil; internal float TurnSign; internal object Runway; internal Vector3 StartLocal, Dir; internal GlobalPosition StartGlobal; }
        private static readonly ConditionalWeakTable<Aircraft, Plan> Plans = new ConditionalWeakTable<Aircraft, Plan>();
        private static readonly System.Reflection.FieldInfo UsageField = AccessTools.Field(typeof(AIPilotLandingState), "runwayUsage");
        private static readonly System.Reflection.FieldInfo LandingSpeedField = AccessTools.Field(typeof(AIPilotLandingState), "adjustedLandingSpeed");
        private static readonly System.Reflection.MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        private const float Gate = 16000f, GateSide = 5000f, Lead = 4000f, Glide = 3f, TouchdownIn = 300f;

        internal static bool GearHeld(Aircraft a) => Applies(a) && Plans.TryGetValue(a, out var plan) && Time.time < plan.GearHoldUntil;
        internal static bool SetGearPrefix(Aircraft __instance, bool __0) => !(__0 && GearHeld(__instance));
        internal static void Install(Harmony h)
        {
            var m = AccessTools.Method(typeof(Aircraft), "SetGear", new[] { typeof(bool) });
            if (m == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Bastion approach: Aircraft.SetGear(bool) not found; gear follows the native approach."); return; }
            h.Patch(m, prefix: new HarmonyMethod(typeof(BastionFinalApproach), nameof(SetGearPrefix)));
        }

        internal static bool Applies(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey != null && a.definition.jsonKey.Contains("bg280");

        private static float Heading(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        private static float GroundAt(Vector3 q, out bool ok)
        {
            ok = Physics.Raycast(q + Vector3.up * 3000f, Vector3.down, out RaycastHit hit, 6000f, ~0, QueryTriggerInteraction.Ignore);
            return ok ? hit.point.y : float.NegativeInfinity;
        }

        // Returns true when it flew this frame (the caller then skips the envelope).
        internal static bool Fly(Aircraft a, AIPilotLandingState state, string mode)
        {
            if (!Applies(a) || UsageField == null) return false;
            if (mode == "Touched_Down" || mode == "Vertical_Touchdown" || mode == "") return false;
            Airbase.Runway.RunwayUsage usage;
            try { usage = (Airbase.Runway.RunwayUsage)UsageField.GetValue(state); } catch { return false; }
            if (usage.Runway == null) return false;
            var plan = Plans.GetOrCreateValue(a);
            // c15: the native SearchAirbase re-requests the runway every 10 s in Joining_Pattern and the reserved
            // direction flipped each time (cross-track jumped from -4.5 to +5.4 km, gate swapped sides, 20 km orbit).
            // c16: it also alternated between two runways. The plan keeps the first runway end and direction; only
            // another airbase resets it.
            if (!plan.Latched || !ReferenceEquals(plan.Runway, usage.Runway.airbase))
            {
                Transform st = usage.GetStart();
                if (st == null) return false;
                Vector3 d0 = usage.GetDirection(); d0.y = 0f;
                if (d0.sqrMagnitude < .01f) return false;
                plan.Dir = d0.normalized; plan.StartGlobal = st.position.ToGlobalPosition(); plan.Runway = usage.Runway.airbase; plan.Latched = true;
                plan.Phase = "Outbound"; plan.Side = 0f;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Bastion approach: runway {usage.GetName()} latched, heading {Heading(plan.Dir):F0} deg.");
            }
            Vector3 startPos = plan.StartGlobal.ToLocalPosition();
            Vector3 dir = plan.Dir;
            var rb = a.rb; var c = a.GetInputs();
            Vector3 p = rb.position, v = rb.velocity;
            Vector3 right = Vector3.Cross(Vector3.up, dir);
            Vector3 td = startPos + dir * TouchdownIn;
            float s = Vector3.Dot(td - p, dir);               // along-track distance to touchdown (positive before it)
            float xt = Vector3.Dot(p - td, right);            // cross-track (positive right of the centreline)
            Vector3 hv = new Vector3(v.x, 0f, v.z);
            float align = hv.sqrMagnitude > 1f ? Vector3.Angle(hv, dir) : 180f;
            float speed = v.magnitude, vs = v.y, agl = a.radarAlt;
            float vLand = LandingSpeedField != null ? Mathf.Max(60f, (float)LandingSpeedField.GetValue(state)) : 90f;

            // phase
            if (plan.Phase == "Outbound")
            {
                if (plan.Side == 0f) plan.Side = xt >= 0f ? 1f : -1f;
                Vector3 gate = td - dir * Gate + right * plan.Side * GateSide;
                float dGate = new Vector3(gate.x - p.x, 0f, gate.z - p.z).magnitude;
                if (dGate < 2500f || (s > Gate * .8f && s < Gate * 1.6f && align < 70f && Mathf.Abs(xt) < GateSide * 1.5f)) plan.Phase = "Final";
            }
            else if (plan.Phase == "Final")
            {
                if (s < -1500f || (s > 3000f && align > 110f)) { plan.Phase = "Outbound"; plan.Side = 0f; plan.Forced = false; }
                // c24 (bastion-c23-bomber-fullfuel, ~490 t): -6.6 m/s at 40 m left too little height to arrest the sink; the flare
                // starts higher when sinking faster (8 s of sink, 40 to 60 m)
                else if (s < 2500f && agl < Mathf.Clamp(-vs * 8f, 40f, 60f) && Mathf.Abs(xt) < 80f) plan.Phase = "Flare";
            }
            else if (plan.Phase == "Flare")
            {
                if (agl > 90f) plan.Phase = "Final";
                // c27: c25 (~490 t) crossed the threshold at 46 m, floated 2.2 km at ~360 km/h and hit the far end; still
                // airborne 1.3 km past the touchdown point (radar ~7 m on the wheels) means go around
                // c28: 1.7 km (c25's 433 t touched at 1.7 km in and stopped on the runway)
                else if (s < -1700f && agl > 14f) { plan.Phase = "Outbound"; plan.Side = 0f; plan.Forced = false; CurrentAirframeDamagePlugin.Log.LogInfo($"Bastion approach: go-around, still {agl:F0} m AGL {-s:F0} m past the touchdown point."); }
            }

            // lateral: target heading
            float targetHeading;
            float maxBank = 25f;
            if (plan.Phase == "Outbound")
            {
                Vector3 gate = td - dir * Gate + right * plan.Side * GateSide;
                targetHeading = Heading(gate - p);
            }
            else
            {
                Vector3 aim = td - dir * Mathf.Max(s - Lead, -3000f);
                targetHeading = Heading(aim - p);
                maxBank = s < 6000f ? 15f : 25f;
                if (plan.Phase == "Flare") { targetHeading = Heading(dir); maxBank = 5f; }
            }
            float bank = Mathf.Atan2(a.transform.right.y, a.transform.up.y);
            float err = Mathf.DeltaAngle(Heading(a.transform.forward), targetHeading);
            // c16: with the gate behind, the error sat near +-180 deg and flipped sign every frame, so the bank target
            // alternated +-25 deg and the aircraft flew straight away for 100 km. Keep the turn direction past 150 deg.
            if (Mathf.Abs(err) > 150f && plan.TurnSign != 0f) err = plan.TurnSign * Mathf.Abs(err);
            if (Mathf.Abs(err) > 20f) plan.TurnSign = Mathf.Sign(err); else plan.TurnSign = 0f;
            // atan2(right.y, up.y) is positive with the right wing UP (a left bank): c17 weaved +-25 deg and flew away
            // with the bank following the error. A heading error to the right (positive) needs a negative value.
            float targetBank = -Mathf.Clamp(err * 1.2f, -maxBank, maxBank) * Mathf.Deg2Rad;
            var ang = Quaternion.Inverse(a.transform.rotation) * rb.angularVelocity;
            c.roll = Mathf.Clamp((bank - targetBank) * .9f + ang.z * .5f, -.6f, .6f);
            c.yaw = 0f;

            // vertical
            float groundBelow = p.y - agl;
            float thresholdY = startPos.y;
            float targetVs;
            if (plan.Phase == "Outbound")
            {
                float hold = Mathf.Max(thresholdY + 750f, groundBelow + 600f);
                targetVs = Mathf.Clamp((hold - p.y) * .06f, -10f, 10f);
            }
            else if (plan.Phase == "Final")
            {
                float gsY = td.y + Mathf.Max(s, 0f) * Mathf.Tan(Glide * Mathf.Deg2Rad);
                targetVs = Mathf.Clamp(-speed * Mathf.Sin(Glide * Mathf.Deg2Rad) + (gsY - p.y) * .08f, -10f, 6f);
                // c24: high on the slope near the ground it dived at -8 m/s from 100 m; below 250 m the sink is capped
                // (c25: -9 m/s at 250 m, -4.5 at 100, -3.3 at 60; c24's -(2 + 0.035 agl) still arrived at -5.9 m/s at 60 m),
                // so a late correction lands a little longer instead
                // c27: that cap sat under the slope's own sink at 490 t (100 m/s needs 5.2 m/s on 3 deg, the cap gave 4.5 at
                // 100 m), so the heavy bomber could never get back on the slope and crossed the threshold at 46 m (c25);
                // now the slope's sink plus up to 2 m/s of correction
                if (agl < 250f) targetVs = Mathf.Max(targetVs, -(speed * Mathf.Sin(Glide * Mathf.Deg2Rad) + Mathf.Min(agl * .02f, 2f)));
            }
            // c27: c25 (433 t) kept the 2 m/s floor down to the wheels and, with the pitch lagging, touched at -4.5 m/s; the
            // floor now ends at 15 m
            // c28: c27 (~490 t) crossed at ~37 m radar after the entry balloon and, at -1.5..-2 m/s, was still at 19 m 1.3 km in
            // (two go-arounds, no landing); sink now 0.15 m/s per metre of wheel height (radar ~7 m on the wheels), 1.5 to 3.5 m/s
            else targetVs = -Mathf.Clamp((agl - 7f) * .15f, 1.5f, 3.5f);
            // terrain: rising ground ahead always wins (not over the runway itself)
            float clearance = float.MaxValue, rise = float.NegativeInfinity;
            for (int i = 1; i <= 5; i++)
            {
                Vector3 q = p + v * (4f * i);
                float g = GroundAt(q, out bool ok);
                if (ok) { clearance = Mathf.Min(clearance, q.y - g); rise = Mathf.Max(rise, g - groundBelow); }
            }
            bool overRunway = s < 3000f && s > -2500f && Mathf.Abs(xt) < 150f;
            // c27: c25 at 3.7 km on final, lined up 215 m high, took the descent to the runway for terrain (clearance 114 m) and
            // climbed 50 m, then reached the threshold at 46 m; lined up within 6 km only a 40 m clearance counts
            bool onFinal = plan.Phase != "Outbound" && s < 6000f && Mathf.Abs(xt) < 300f;
            bool terrain = !overRunway && clearance < (onFinal ? 40f : 120f) && rise > 5f;
            if (terrain) targetVs = Mathf.Max(targetVs, Mathf.Min(15f, (120f - clearance) * .2f + 4f));
            if (!overRunway && agl < 120f && plan.Phase != "Flare" && targetVs < 0f && s > 6000f) targetVs = Mathf.Max(targetVs, 2f);

            float pitch = Mathf.Asin(Mathf.Clamp(a.transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float dt = Time.fixedDeltaTime;
            plan.VsBase = Mathf.Clamp(plan.VsBase + (targetVs - vs) * .4f * dt, -3f, 8f);
            float maxPitch = plan.Phase == "Flare" ? 8f : 12f;
            float targetPitch = Mathf.Clamp(plan.VsBase + 2f + (targetVs - vs) * (plan.Phase == "Flare" ? .7f : .5f), -8f, maxPitch); // c24 .9 (490 t touched at -4.8 m/s with .5); c25 .7: .9 levelled off at 36 m
            c.pitch = plan.Phase == "Flare" ? -Mathf.Clamp((targetPitch - pitch) * .055f, -.5f, .5f) : -Mathf.Clamp((targetPitch - pitch) * .04f, -.4f, .4f); // negative stick raises the nose (measured)

            // speed
            float vTarget = plan.Phase == "Outbound" ? 115f
                : plan.Phase == "Final" ? (s > 8000f ? Mathf.Max(vLand * 1.3f, 95f) : s > 3000f ? vLand * 1.2f : vLand * 1.08f)
                : vLand * 1.02f;
            plan.SpeedI = Mathf.Clamp(plan.SpeedI + (vTarget - speed) * .01f * dt, -.3f, .3f);
            c.throttle = Mathf.Clamp(.45f + (vTarget - speed) * .08f + plan.SpeedI, 0f, 1f);
            // c19 floated 3 km at 30 m with the speed loop adding power above the landing speed; c24 (~490 t) held 0.3 while 60 km/h
            // under it, sank at -6 m/s from 30 m and the nose gear gave way. Power only below the landing speed, idle under 15 m.
            // c27: radar reads ~7 m on the wheels; c25 cut power at 15 m and dropped from 18 m to the ground at -5..-8 m/s, so idle only in the last ~3 m
            if (plan.Phase == "Flare") c.throttle = agl < 10f ? 0f : speed > vLand ? Mathf.Min(c.throttle, .3f) : c.throttle;
            if (terrain) c.throttle = 1f;

            // native bookkeeping: gear and the stabilised mode (runway reservation, touchdown detection)
            // The native Stabilized_Approach lowers the gear on its first frame (IL: gearState == 1 -> SetGear(true)), and it
            // enters that mode by itself around 14 km. The owner asked for the gear at 3 km (02/12: "10 km é muito"), so
            // SetGear(true) is refused while this plan is active and the touchdown point is still more than 3 km ahead.
            plan.GearHoldUntil = s > 3000f && plan.Phase != "Flare" ? Time.time + .5f : 0f;
            if (plan.Phase != "Outbound" && s < 3000f) { try { if ((int)a.gearState == 1) a.SetGear(true); } catch { } } // as the native approach: only from the retracted state
            if (plan.Phase != "Outbound" && s < 8000f && align < 25f && mode != "Stabilized_Approach" && SwitchModeMethod != null)
            {
                try
                {
                    var t = SwitchModeMethod.GetParameters()[0].ParameterType;
                    SwitchModeMethod.Invoke(state, new object[] { Enum.Parse(t, "Stabilized_Approach") });
                    plan.Forced = true;
                }
                catch (Exception ex) { CurrentAirframeDamagePlugin.Log.LogWarning("Bastion approach: SwitchMode failed: " + ex.Message); }
            }

            if (Time.time >= plan.NextLog)
            {
                plan.NextLog = Time.time + 5f;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Bastion approach: {plan.Phase} (native {mode}) s {s:F0} m, xt {xt:F0} m, align {align:F0} deg, AGL {agl:F0} m, " +
                    $"{speed * 3.6f:F0}/{vTarget * 3.6f:F0} km/h, vs {vs:F1}/{targetVs:F1} m/s, pitch {pitch:F1}/{targetPitch:F1}, bank {bank * Mathf.Rad2Deg:F0}/{targetBank * Mathf.Rad2Deg:F0} deg, clearance {Mathf.Min(clearance, 9999f):F0} m{(terrain ? " TERRAIN" : "")}.");
            }
            return true;
        }
    }
}
