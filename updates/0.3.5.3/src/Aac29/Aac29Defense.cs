using System;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29Defense
    {
        internal const string HeavyKey = "jp_superheavy_ciws35", FlankKey = "jp_superheavy_ciws20";
        private static readonly Type FamilyDefense = CurrentAirframeCompatibility.Family("SuperheavyGroundDefense");

        internal static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(RecognizeTurret)).Patch();
            harmony.CreateClassProcessor(typeof(AttachVisuals)).Patch();
        }

        [HarmonyPatch]
        private static class RecognizeTurret
        {
            private static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(FamilyDefense, "GetDefenseGun");

            private static void Postfix(Turret __0, ref Gun __result)
            {
                if (!Aac29Carrier.Is(__0.GetAttachedUnit() as Aircraft) || !(__0.GetWeapon() is Gun gun) || !gun.info) return;
                if (gun.info.name == "SuperheavyCIWS35_Info" || gun.info.name == "SuperheavyCIWS20_Info") __result = gun;
            }
        }

        [HarmonyPatch(typeof(Hardpoint), nameof(Hardpoint.SpawnMount))]
        private static class AttachVisuals
        {
            private static void Postfix(Aircraft __0, global::NuclearOption.SavedMission.Loadout.Mount __1, GameObject __result)
            {
                var railMount=__1.WeaponMount;
                if (!Aac29Carrier.Is(__0) || !railMount || !__result || (railMount.jsonKey != HeavyKey && railMount.jsonKey != FlankKey) ||
                    __result.GetComponent(FamilyDefense)) return;
                var visuals = __result.AddComponent(FamilyDefense);
                NativePartitionIntegration.Set(visuals, "aircraft", __0);
                NativePartitionIntegration.Set(visuals, "flank", railMount.jsonKey == FlankKey);
            }
        }
    }
}
