using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // HeavyHangar spawns immediately and then opens its leaves. A human can
    // reach them before they clear a 72 m wing, unlike the ground AI's wait.
    // Hold only this initial departure; collisions, joints and damage stay native.
    internal static class CourierHangarDeparture
    {
        private static bool NativeLarge(Hangar hangar) =>
            hangar && hangar.attachedUnit && hangar.attachedUnit.definition?.jsonKey == "hangar_large1";

        private static bool FamilyHangar(Hangar hangar) => NativeLarge(hangar) ||
            (hangar && hangar.attachedUnit && hangar.attachedUnit.definition?.jsonKey == "hangar_heavy");

        // OnStartServer can run before Blueprinter has finished registering the variants.
        // Resolve lazily for both the airbase catalog and the direct spawn path.
        private static readonly string[] FamilyKeys = {
            "jp_superheavy_ground_test", "jp_bg280_bomber",
#if AAC29_CARRIER
            Aac29Carrier.Key,
#endif
        };

        [HarmonyPriority(Priority.First)]
        private static void IncludeFamily(Hangar __instance, ref AircraftDefinition[] ___availableAircraft)
        {
            if (GameManager.gameState != GameState.SinglePlayer || !NativeLarge(__instance) ||
                ___availableAircraft == null || Encyclopedia.Lookup == null) return;
            foreach (string key in FamilyKeys)
            {
                if (!Encyclopedia.Lookup.TryGetValue(key, out var item) ||
                    !(item is AircraftDefinition plane) || !plane || !plane.unitPrefab ||
                    Array.IndexOf(___availableAircraft, plane) >= 0) continue;
                Array.Resize(ref ___availableAircraft, ___availableAircraft.Length + 1);
                ___availableAircraft[___availableAircraft.Length - 1] = plane;
            }
        }

        private sealed class State
        {
            internal Hangar Hangar;internal Transform Spawn;internal BoxCollider[] Leaves;
            internal bool Done,Blocked;internal float Started,NextCheck,NextNotice,ClearSince=-1f;
        }
        private static readonly ConditionalWeakTable<Aircraft,State> States=new ConditionalWeakTable<Aircraft,State>();
        private static readonly AccessTools.FieldRef<Hangar,Transform> Spawn=AccessTools.FieldRefAccess<Hangar,Transform>("spawnTransform");
        internal static void Install(Harmony harmony)
        {
            foreach (var api in new[] { nameof(Hangar.GetAvailableAircraft), nameof(Hangar.CanSpawnAircraft) })
                harmony.Patch(AccessTools.Method(typeof(Hangar), api), prefix: new HarmonyMethod(typeof(CourierHangarDeparture), nameof(IncludeFamily)));
            harmony.CreateClassProcessor(typeof(Inputs)).Patch();
            harmony.CreateClassProcessor(typeof(TailClearance)).Patch();
#if AAC29_CARRIER
            harmony.CreateClassProcessor(typeof(Aac29PilotInputs)).Patch();
#endif
        }
        // The stock close condition follows the root. The tail can still be
        // inside a sliding leaf when a large aircraft stops just beyond it.
        // Change only this one departure's wait argument, not the shared
        // hangar, collision masks, or the native destruction/cancellation path.
        [HarmonyPatch(typeof(Hangar),"WaitForUnitToLeave")]
        private static class TailClearance
        {
            private static void Prefix(Hangar __instance, GameObject ___spawnedObject, Transform ___spawnTransform, ref float __0)
            {
                if (GameManager.gameState != GameState.SinglePlayer || !___spawnedObject || !___spawnTransform ||
                    !FamilyHangar(__instance) ||
                    !___spawnedObject.TryGetComponent<Aircraft>(out var plane) || !plane.definition) return;
                var key = plane.definition.jsonKey;
                if (key != "jp_superheavy_ground_test" && key != "jp_bg280_bomber"
#if AAC29_CARRIER
                    && key != Aac29Carrier.Key
#endif
                ) return;
                var forward = ___spawnTransform.forward;
                var abs = new Vector3(Mathf.Abs(forward.x),Mathf.Abs(forward.y),Mathf.Abs(forward.z));
                float door = 0f;
                foreach (var leaf in __instance.attachedUnit.GetComponentsInChildren<BoxCollider>())
                {
                    if (!leaf.enabled || leaf.isTrigger || !leaf.name.StartsWith("door_",StringComparison.OrdinalIgnoreCase)) continue;
                    var bounds = leaf.bounds;
                    door = Mathf.Max(door, Vector3.Dot(bounds.center - ___spawnTransform.position, forward)
                                         + Vector3.Dot(abs,bounds.extents));
                }
                if (door <= 0f) return;
                // Project the hardware in the spawn frame only once. The half-length
                // also covers uninitialised parts. Allow a few metres for a turn.
                float aft = plane.definition.length * .5f;
                foreach (var col in plane.GetComponentsInChildren<Collider>())
                {
                    if (!col.enabled || col.isTrigger || !col.attachedRigidbody) continue;
                    var bounds = col.bounds;
                    float extent = Vector3.Dot(plane.transform.position - bounds.center, forward)
                                 + Vector3.Dot(abs,bounds.extents);
                    if (extent <= plane.definition.length) aft = Mathf.Max(aft, extent);
                }
                float old = __0;
                __0 = Mathf.Max(old, door + aft + 4f);
                CurrentAirframeDamagePlugin.Log.LogInfo($"Hangar {key}: departure radius {old:F1} -> {__0:F1} m (door {door:F1}, aft {aft:F1}).");
            }
        }

        private static State Initial(Aircraft a)
        {
            var s=new State{Done=true};if(a.speed>1.5f)return s;
            var hangar=UnityEngine.Object.FindObjectsOfType<Hangar>().Where(h=>FamilyHangar(h)&&Spawn(h))
                .OrderBy(h=>(a.transform.position-Spawn(h).position).sqrMagnitude).FirstOrDefault();
            if(!hangar||(a.transform.position-Spawn(hangar).position).sqrMagnitude>400)return s;
            var leaves=hangar.attachedUnit.GetComponentsInChildren<BoxCollider>(true).Where(c=>c&&c.enabled&&!c.isTrigger&&c.name.StartsWith("door_",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(leaves.Length==0)return s;
            s.Done=false;s.Hangar=hangar;s.Spawn=Spawn(hangar);s.Leaves=leaves;s.Started=Time.time;
            return s;
        }
        private static bool WingPassageBlocked(Aircraft a,State s)
        {
            float halfWidth=a.definition.width*.5f+1f;
            foreach(var leaf in s.Leaves)
            {
                if(!leaf||!leaf.enabled)continue;
                var toAircraft=a.transform.worldToLocalMatrix*leaf.transform.localToWorldMatrix;
                float left=float.PositiveInfinity,right=float.NegativeInfinity;
                for(int n=0;n<8;n++)
                {
                    var v=leaf.center+Vector3.Scale(leaf.size*.5f,new Vector3((n&1)==0?-1:1,(n&2)==0?-1:1,(n&4)==0?-1:1));
                    float x=toAircraft.MultiplyPoint3x4(v).x;left=Mathf.Min(left,x);right=Mathf.Max(right,x);
                }
                if(left<halfWidth&&right>-halfWidth)return true;
            }
            return false;
        }
        [HarmonyPatch(typeof(Aircraft),nameof(Aircraft.GetInputs))]
        private static class Inputs
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Aircraft __instance,ControlInputs __result)=>Hold(__instance,__result);
        }

#if AAC29_CARRIER
        private static readonly System.Reflection.FieldInfo DoorState = AccessTools.Field(typeof(Hangar),"doorState");
        private static readonly System.Reflection.FieldInfo DoorOpenAmount = AccessTools.Field(DoorState.FieldType,"openAmount");

        [HarmonyPatch]
        private static class Aac29PilotInputs
        {
            private static System.Reflection.MethodBase TargetMethod()=>AccessTools.Method(AccessTools.TypeByName("PilotPlayerState"),"PlayerAxisControls");
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Pilot ___pilot,ControlInputs ___controlInputs)
            {
                if(___pilot&&Aac29Carrier.Is(___pilot.aircraft))Hold(___pilot.aircraft,___controlInputs);
            }
        }
#endif

        private static void Hold(Aircraft a,ControlInputs input)
        {
            string key=a?.definition?.jsonKey;
            bool carrier=false;
#if AAC29_CARRIER
            carrier=key==Aac29Carrier.Key;
#endif
            if(input==null||(!carrier&&key!="jp_superheavy_ground_test"&&key!="jp_bg280_bomber")||
                GameManager.gameState!=GameState.SinglePlayer||!a.networked||!a.LocalSim||!GameManager.IsLocalAircraft(a))return;
            var s=States.GetValue(a,Initial);if(s.Done)return;
            if(!s.Hangar||!s.Hangar.IsFunctional()||!s.Spawn||a.disabled||
                (!carrier&&(Time.time-s.Started>40f||(a.transform.position-s.Spawn.position).sqrMagnitude>625f)))
            {s.Done=true;return;}
            if(Time.time>=s.NextCheck)
            {
                s.NextCheck=Time.time+.05f;
                bool obstruction=WingPassageBlocked(a,s);
#if AAC29_CARRIER
                // The heavy hangar can start the player before the door job
                // advances. Require its open state as well as physical clearance.
                if(carrier)
                    obstruction|=(float)DoorOpenAmount.GetValue(DoorState.GetValue(s.Hangar))<.995f;
#endif
                if(obstruction)s.ClearSince=-1f;
                else if(s.ClearSince<0)s.ClearSince=Time.time;
                s.Blocked=obstruction||(carrier&&Time.time-s.ClearSince<.2f);
                if(!s.Blocked)
                {
                    s.Done=true;CurrentAirframeDamagePlugin.Log.LogInfo(
                        (carrier?"AAC-29":"Courier")+" hangar departure: real door leaves clear the wings; controls released.");
                    return;
                }
            }
            if(!s.Blocked)return;
            if(input.throttle>.05f&&Time.time>=s.NextNotice)
            {s.NextNotice=Time.time+2f;SceneSingleton<AircraftActionsReport>.i?.ReportText("Waiting for hangar doors to clear the wings",2f);}
            input.throttle=0f;input.brake=Mathf.Max(input.brake,carrier?1f:.8f);
        }
    }
}
