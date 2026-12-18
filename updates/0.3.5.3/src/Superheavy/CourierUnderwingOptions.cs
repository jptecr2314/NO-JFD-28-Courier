using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 30/11/2026: "esse underwing strike pair é muito fraco, ele deveria ter muitas opções disponíveis". The bundle's
    // "Underwing Strike Pair" (two heavy pylons, one under each wing) offers only AGM-99 and AGM-68. Its option list is
    // extended at runtime with native wing-pylon mounts that the game's own heavy pylons carry (dump flight-mounts-20261130:
    // FastBomber1, EW1, Fighter1/SmallFighter1/Multirole1, CAS1, VTOLTrainer1 wing and centre pylons). Bundle and set count
    // are unchanged; options are only appended, so old loadouts keep their indexes and keys.
    // Read sites (Cecil, Assembly-CSharp): WeaponChecker.GetAvailableWeaponsNonAlloc (hangar cards), WeaponChecker
    // .MountAllowedHardpoint via VetLoadout (server validation) and SavedLoadout.CreateLoadout (missions); the list is ensured
    // on the definition prefab and on the instance before each of them (idempotent, by jsonKey).
    internal static class CourierUnderwingOptions
    {
        private const string SetName = "Underwing Strike Pair";

        private static readonly string[] Extra =
        {
            // anti-ship
            "AShM2_double", "AShM1_single", "AShM1x2", "AShM3_single",
            // air-to-ground missiles and anti-radiation
            "AGM_heavyx2", "AGM_heavy_triple", "ARM1_single", "ARM1_double",
            // tactical ballistic missiles (FastBomber1 wing pylons)
            "BallisticMissile1_single", "BallisticMissile1_tacNuke_single",
            // bombs
            "bomb_500_single", "bomb_500_double", "bomb_500_glide_single", "bomb_250_triple", "bomb_250_glide_double",
            "bomb_glide1_triple", "bomb_penetrator1_mount", "bomb_cluster1_single",
            "nuclearBomb1_external", "nuclearBomb1_strategic_external",
            // rockets
            "Rocket2_4Pod", "Rocket2_4Podx3",
            // air-to-air
            "AAM2_double", "AAM4_single", "AAM4_double", "AIR-2_Genie_single",
            // electronic warfare
            "JammingPod1", "ECMPod1",
        };

        private static bool reported;

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft)),
                prefix: new HarmonyMethod(typeof(CourierUnderwingOptions), nameof(BeforeAssign)));
            h.Patch(AccessTools.Method(typeof(WeaponChecker), "VetLoadout"),
                prefix: new HarmonyMethod(typeof(CourierUnderwingOptions), nameof(BeforeVet)));
            foreach (var m in AccessTools.GetDeclaredMethods(typeof(SavedLoadout)).Where(x => x.Name == "CreateLoadout"))
            {
                var p = m.GetParameters();
                if (p.Length == 1 && p[0].ParameterType == typeof(WeaponManager))
                    h.Patch(m, prefix: new HarmonyMethod(typeof(CourierUnderwingOptions), nameof(BeforeCreateFromManager)));
                else if (p.Length == 1 && p[0].ParameterType == typeof(GameObject))
                    h.Patch(m, prefix: new HarmonyMethod(typeof(CourierUnderwingOptions), nameof(BeforeCreateFromObject)));
            }
        }

        private static void BeforeAssign(Aircraft aircraft)
        {
            try { if (aircraft != null) { Ensure(aircraft.weaponManager); Ensure(aircraft.definition); } }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier underwing options: " + e.Message); }
        }

        private static void BeforeVet(AircraftDefinition __0)
        {
            try { Ensure(__0); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier underwing options: " + e.Message); }
        }

        private static void BeforeCreateFromManager(WeaponManager __0)
        {
            try { Ensure(__0); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier underwing options: " + e.Message); }
        }

        private static void BeforeCreateFromObject(GameObject __0)
        {
            try { if (__0 != null) Ensure(__0.GetComponentInChildren<WeaponManager>(true)); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier underwing options: " + e.Message); }
        }

        internal static void Ensure(AircraftDefinition d)
        {
            if (d != null && d.unitPrefab != null) Ensure(d.unitPrefab.GetComponent<Aircraft>()?.weaponManager);
        }

        internal static void Ensure(WeaponManager wm)
        {
            if (wm == null || wm.hardpointSets == null) return;
            var a = wm.GetComponent<Aircraft>() ?? wm.GetComponentInParent<Aircraft>();
            if (a == null || !CourierMfdPages.IsCourier(a)) return;
            var set = wm.hardpointSets.FirstOrDefault(s => s != null && s.name == SetName);
            if (set == null) return;
            if (set.weaponOptions == null) set.weaponOptions = new List<WeaponMount>();
            var have = new HashSet<string>(set.weaponOptions.Where(m => m != null).Select(m => m.jsonKey));
            int added = 0; var missing = new List<string>();
            foreach (var key in Extra)
            {
                if (have.Contains(key)) continue;
                if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out var mount) && mount != null)
                { set.weaponOptions.Add(mount); have.Add(key); added++; }
                else missing.Add(key);
            }
            if (added > 0 && !reported)
            {
                reported = true;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier underwing options: {SetName} now offers {set.weaponOptions.Count(m => m != null)} weapons (+{added})" +
                                                       (missing.Count > 0 ? $"; not installed: {string.Join(", ", missing)}" : "") + ".");
            }
        }
    }
}
