using System;
using System.Collections.Generic;
using HarmonyLib;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Keep carrier and preview options synchronized for saved loadouts.
    // Pack mounts keep their explicit delivery method.
    internal static class CourierRetroOnlyCargo
    {
        private const string RetroPrefix = "JP_RDK_";
        private const string GroundUnitsCargoPrefix = "jp_ground_units_cargo_";
        private static Action<WeaponManager> prepareOptional;
        internal static void Install(Harmony h)
        {
            h.CreateClassProcessor(typeof(MenuOpen)).Patch();
            var vet = AccessTools.Method(typeof(WeaponChecker), nameof(WeaponChecker.VetLoadout));
            var runtime = CurrentAirframeCompatibility.Family("SuperheavySpatialCargoRuntime");
            addOptional = runtime == null ? null : AccessTools.Method(runtime, "AddAryxCargoOptions");
            if (vet != null)
                h.Patch(vet, prefix: new HarmonyMethod(typeof(CourierRetroOnlyCargo), nameof(BeforeVet)) { priority = Priority.Last });

            var optional = runtime == null ? null : AccessTools.Method(runtime, "PrepareOptionalStores");
            if (optional != null)
                prepareOptional = AccessTools.MethodDelegate<Action<WeaponManager>>(optional);
        }

        private static bool IsGroundUnitsCargo(string key) =>
            key?.StartsWith(GroundUnitsCargoPrefix, StringComparison.Ordinal) == true ||
            key?.StartsWith(RetroPrefix + GroundUnitsCargoPrefix, StringComparison.Ordinal) == true;

        private static System.Reflection.MethodInfo addOptional;
        private static readonly Dictionary<HardpointSet, HardpointSet> Shown = new Dictionary<HardpointSet, HardpointSet>();

        private static void BeforeVet(AircraftDefinition __0)
        {
            try
            {
                if (__0 == null || __0.jsonKey != "jp_superheavy_ground_test" || __0.unitPrefab == null) return;
                var prefab = __0.unitPrefab.GetComponent<Aircraft>();
                if (prefab == null || prefab.weaponManager == null) return;
                int added = Prepare(prefab.weaponManager);
                if (added > 0) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cargo check: {added} menu cargo options added to the Courier prefab before the spawn check.");
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo check: " + e.Message); }
        }

        private static int Prepare(WeaponManager manager)
        {
            var sets = manager.hardpointSets;
            if (sets == null) return 0;
            int before = 0;
            foreach (var set in sets) before += set?.weaponOptions?.Count ?? 0;
            if (addOptional != null && Encyclopedia.WeaponLookup != null)
                addOptional.Invoke(null, new object[] { manager, Encyclopedia.WeaponLookup });
            prepareOptional?.Invoke(manager);
            PreferRetro(manager);
            int added = 0;
            foreach (var set in sets)
            {
                if (set?.weaponOptions == null || !Shown.TryGetValue(set, out var shown) || shown?.weaponOptions == null) continue;
                foreach (var mount in shown.weaponOptions)
                    if (mount != null && mount.Cargo && !set.weaponOptions.Contains(mount))
                    { set.weaponOptions.Add(mount); added++; }
            }
            int after = 0;
            foreach (var set in sets) after += set?.weaponOptions?.Count ?? 0;
            return Math.Max(added, after - before);
        }

        private static bool IsCourier(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey == "jp_superheavy_ground_test";

        internal static int PreferRetro(WeaponManager manager)
        {
            if (manager == null || manager.hardpointSets == null || Encyclopedia.WeaponLookup == null) return 0;
            int changed = 0;
            foreach (var set in manager.hardpointSets)
            {
                var options = set?.weaponOptions;
                if (options == null) continue;
                for (int i = 0; i < options.Count; i++)
                {
                    var normal = options[i];
                    if (normal == null || string.IsNullOrEmpty(normal.jsonKey) ||
                        IsGroundUnitsCargo(normal.jsonKey) || normal.jsonKey.StartsWith(RetroPrefix, StringComparison.Ordinal))
                        continue;
                    if (!Encyclopedia.WeaponLookup.TryGetValue(RetroPrefix + normal.jsonKey, out var retro) || retro == null)
                        continue;
                    if (options.Contains(retro)) { options.RemoveAt(i); i--; }
                    else options[i] = retro;
                    changed++;
                }
            }
            return changed;
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft))]
        private static class MenuOpen
        {
            [HarmonyPriority(Priority.Last - 1)]
            [HarmonyAfter("br.japensou.nuclearoption.type12retro")]
            private static void Prefix(Aircraft __0)
            {
                try
                {
                    if (!IsCourier(__0)) return;
                    int changed = PreferRetro(__0.weaponManager);
                    var prefab = __0.definition.unitPrefab != null ? __0.definition.unitPrefab.GetComponent<Aircraft>() : null;
                    if (prefab != null && prefab != __0)
                    {
                        changed += PreferRetro(prefab.weaponManager);
                        // remember which shown set belongs to which prefab set (same index) for the spawn check
                        var shown = __0.weaponManager?.hardpointSets; var own = prefab.weaponManager?.hardpointSets;
                        if (shown != null && own != null && shown.Length == own.Length)
                            for (int i = 0; i < own.Length; i++) if (own[i] != null && shown[i] != null && own[i] != shown[i]) Shown[own[i]] = shown[i];
                    }
                    if (changed > 0) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cargo menu: {changed} normal loads replaced by their Retro Kit versions.");
                }
                catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo menu (retro only): " + e.Message); }
            }
        }
    }
}
