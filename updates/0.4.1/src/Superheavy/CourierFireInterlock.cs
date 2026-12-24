using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner report for 0.1.8 (23/11/2026): the Courier's guns can shoot the Courier itself. Native bullets are a plain
    // linecast against every collider; native turrets only refuse to fire outside their prefab's firing cones, and the
    // Courier's turrets have none. This is a firing cut-out like a real turret's: before the native gun queues rounds,
    // a thin sweep (same layers as a native bullet) runs from each muzzle along its barrel. In the aircraft's frame the round leaves straight
    // along the barrel, so if the sweep meets any part of the same Courier (other than the gun's own turret) within
    // ReachMeters, the trigger counts as released for that physics step: no round, recoil, sound or ammunition use.
    // The gun fires again as soon as the barrel clears. Other aircraft and units are untouched.
    internal static class CourierFireInterlock
    {
        // Radius: a thin ray, just wider than the round, so dispersion alone cannot graze the hull next to the turret.
        internal const float ReachMeters = 120f, Radius = .12f;
        private static readonly AccessTools.FieldRef<Gun, Transform[]> Muzzles = AccessTools.FieldRefAccess<Gun, Transform[]>("muzzles");
        private static readonly AccessTools.FieldRef<Gun, int> TriggerTicks = AccessTools.FieldRefAccess<Gun, int>("ticksSinceTriggerPull");
        private static readonly AccessTools.FieldRef<Gun, float> Queued = AccessTools.FieldRefAccess<Gun, float>("queuedBullets");
        private static readonly RaycastHit[] Hits = new RaycastHit[64];
        private sealed class Guard { public Guard(){} public Transform Root; public string Last; public bool Failed; }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Gun,Guard> Guards=new System.Runtime.CompilerServices.ConditionalWeakTable<Gun,Guard>();
        private static readonly Collider[] Contacts=new Collider[64];
        internal static int BlockedSteps;

        internal static void Install(Harmony h)
        {
            var step = AccessTools.Method(typeof(Gun), "FixedUpdate");
            if (step == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier fire interlock: Gun.FixedUpdate not found."); return; }
            h.Patch(step, prefix: new HarmonyMethod(typeof(CourierFireInterlock), nameof(BeforeGunStep)));
        }

        private static void BeforeGunStep(Gun __instance)
        {
            try
            {
                if (TriggerTicks(__instance) > 2 && Queued(__instance) <= 0f)
                    return; // trigger not held: nothing to cut out
                var unit = __instance.attachedUnit as Aircraft;
                if (!CourierHandling.InheritsCourier(unit)) // Courier and, in the family build, the Bastion (also its bay batteries)
                    return;
                if (!Blocked(__instance, unit, out var what))
                    return;
                TriggerTicks(__instance) = int.MaxValue / 2;
                Queued(__instance) = 0f;
                BlockedSteps++;
                var state=Guards.GetOrCreateValue(__instance);
                if(state.Last!=what){
                    state.Last=what;
                    CurrentAirframeDamagePlugin.Log.LogInfo($"Courier interlock: {Path(__instance.transform)} blocked by {what}.");
                }
            }
            catch (Exception error) {
                var state=Guards.GetOrCreateValue(__instance);
                if(!state.Failed){state.Failed=true;CurrentAirframeDamagePlugin.Log.LogError("Gun clearance check failed: "+error);}
            }
        }

        private static string Path(Transform t) => t.parent == null ? t.name : (t.parent.parent == null ? t.parent.name : t.parent.parent.name + "/" + t.parent.name) + "/" + t.name;

        private static bool Blocked(Gun gun, Aircraft aircraft, out string what)
        {
            what = null;
            var state=Guards.GetOrCreateValue(gun);var own=state.Root;
            if (!own || !gun.transform.IsChildOf(own))
            {
                var turret = gun.GetComponentInParent<Turret>();
                state.Root = own = turret != null ? turret.transform : gun.transform;
            }
            var muzzles = Muzzles(gun);
            if (muzzles == null || muzzles.Length == 0)
                muzzles = new[] { gun.transform };
            bool OnAirframe(Collider col) {
                if(!col||col.transform.IsChildOf(own))return false;
                var part=col.GetComponentInParent<UnitPart>();
                return (part&&part.parentUnit==aircraft)||col.GetComponentInParent<Aircraft>()==aircraft;
            }
            foreach (var muzzle in muzzles)
            {
                if (muzzle == null) continue;
                // A sweep alone cannot see the collider in which the muzzle starts.
                int layerMask=~(int)PhysicsLayers.ExclusionZonesMask;
                int contacts=Physics.OverlapSphereNonAlloc(muzzle.position,Radius,Contacts,layerMask,QueryTriggerInteraction.Ignore);
                if(contacts==Contacts.Length){what="crowded muzzle";return true;}
                for(int i=0;i<contacts;i++)if(OnAirframe(Contacts[i])){what=Contacts[i].name;return true;}
                int count=Physics.SphereCastNonAlloc(muzzle.position,Radius,muzzle.forward,Hits,ReachMeters,layerMask,QueryTriggerInteraction.Ignore);
                if(count==Hits.Length){what="crowded firing path";return true;}
                for(int i=0;i<count;i++)if(OnAirframe(Hits[i].collider)){what=Hits[i].collider.name;return true;}
            }
            return false;
        }
    }
}
