using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;
using NuclearOption.SavedMission.ConvertVersions;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    // Keep the 0.32 identity and positional saves readable without registering
    // another aircraft. Lookup aliases never enter the native aircraft/index lists.
    internal sealed class SuperheavyFamilyCompatibility : MonoBehaviour
    {
        internal const string BomberKey = "jp_bg280_bomber";
        internal const string LegacyGunshipKey = "jp_bg280_gunship";
        private const string LegacyRackKey = "jp_bg280_gbm32";
        private const string AftLightRackKey = "jp_bg280_gbm_magazine3_32";
        private static ManualLogSource log;
        private float nextCheck;
        private static readonly System.Reflection.FieldInfo SelectedAircraft = AccessTools.Field(typeof(LoadoutSelector), "aircraft");
        private static readonly AccessTools.FieldRef<LoadoutSelector, List<WeaponSelector>> Controls =
            AccessTools.FieldRefAccess<LoadoutSelector, List<WeaponSelector>>("weaponSelectors");

        internal static void Install(GameObject host, Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            host.AddComponent<SuperheavyFamilyCompatibility>();
            harmony.CreateClassProcessor(typeof(LegacyPrefabPatch)).Patch();
            harmony.CreateClassProcessor(typeof(RepairLegacyEmpties)).Patch();
            harmony.CreateClassProcessor(typeof(SavedSelectionPatch)).Patch();
            harmony.CreateClassProcessor(typeof(DefaultSelectionPatch)).Patch();
            harmony.CreateClassProcessor(typeof(PhysicalSelectionPatch)).Patch();
            harmony.CreateClassProcessor(typeof(PhysicalSpawnPatch)).Patch();
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            EnsureAlias();
        }

        internal static void EnsureAlias()
        {
            var lookup = Encyclopedia.Lookup;
            if (lookup == null || !lookup.TryGetValue(BomberKey, out var canonical) || !(canonical is AircraftDefinition)) return;
            if (lookup.TryGetValue(LegacyGunshipKey, out var previous) && previous == canonical) return;
            lookup[LegacyGunshipKey] = canonical;
            log?.LogInfo("BG-280 legacy gunship key now resolves to the unified aircraft; no extra catalogue entry.");
        }

        [HarmonyPatch(typeof(Encyclopedia), nameof(Encyclopedia.TryGetPrefab))]
        private static class LegacyPrefabPatch
        {
            private static void Prefix(string __0)
            {
                // Saved missions can ask for the old key in the same frame that
                // Blueprinter finishes, before this component's next Update.
                if (__0 == LegacyGunshipKey) EnsureAlias();
            }
        }

        private static bool IsBomber(WeaponManager manager)
        {
            if (manager == null) return false;
            var owner = SuperheavyNativeDamage.Owner(manager);
            if (owner?.definition?.jsonKey == BomberKey) return true;
            return Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(BomberKey, out var definition) &&
                definition.unitPrefab?.GetComponent<Aircraft>()?.weaponManager == manager;
        }

        // 0.35.1 reads SavedWeaponMount.Key into a dictionary during mission upgrade,
        // before the preview is built. Older versions of the mod could write a weapon
        // with no key instead of the native Empty discriminator.
        private static bool RepairEmptySlots(List<SavedMount> slots)
        {
            if (slots == null) return false;
            bool changed = false;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] == null || (slots[i] is SavedWeaponMount weapon && string.IsNullOrEmpty(weapon.Key)))
                {
                    slots[i] = SavedMount.Empty;
                    changed = true;
                }
            }
            return changed;
        }

        [HarmonyPatch(typeof(MissionVersionUpgrade), nameof(MissionVersionUpgrade.Upgrade))]
        private static class RepairLegacyEmpties
        {
            private static void Prefix(Mission __0)
            {
                if (__0?.aircraft == null) return;
                foreach (var record in __0.aircraft)
                    if (record != null && (record.type == BomberKey || record.type == LegacyGunshipKey))
                        RepairEmptySlots(record.savedLoadout?.Selected);
            }
        }

        private static bool IsHeavy(string key) => key == "jp_bg280g_155" || key == "jp_bg280g_155n" || key == "jp_bg280g_203n";

        [HarmonyPatch(typeof(WeaponSelector), nameof(WeaponSelector.DropdownChanged), new[] { typeof(int) })]
        private static class PhysicalSelectionPatch
        {
            private static void Prefix(WeaponSelector __instance, Aircraft ___aircraft)
            {
                if (___aircraft?.definition?.jsonKey != BomberKey) return;
                var selector = UnityEngine.Object.FindObjectsOfType<LoadoutSelector>(true)
                    .FirstOrDefault(s => (SelectedAircraft.GetValue(s) as Aircraft) == ___aircraft && Controls(s)?.Contains(__instance) == true);
                if (selector == null) return;
                var controls = Controls(selector);
                if (controls.Count < 3) return;
                int changed = controls.IndexOf(__instance);
                string chosen = __instance.GetValue()?.jsonKey;
                int clear = changed == 2 && IsHeavy(chosen) && controls[1].GetValue()?.jsonKey == "jp_bg280_gbm_magazine2" ? 1 :
                    changed == 1 && chosen == "jp_bg280_gbm_magazine2" && IsHeavy(controls[2].GetValue()?.jsonKey) ? 2 : -1;
                if (clear < 0) return;
                // Native SetValue uses SetValueWithoutNotify: the original
                // DropdownChanged then performs one consistent UpdateWeapons.
                controls[clear].SetValue(null);
                log?.LogInfo("BG-280 loadout: previous overlapping " + (clear == 1 ? "centre bomb rack" : "heavy gun") +
                    " cleared for the selected equipment; both occupy the same internal volume.");
            }
        }

        [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
        private static class PhysicalSpawnPatch
        {
            private static void Prefix(WeaponManager __instance)
            {
                var aircraft = SuperheavyNativeDamage.Owner(__instance);
                var weapons = aircraft?.loadout?.CourierWeapons();
                if (aircraft?.definition?.jsonKey != BomberKey || weapons == null || weapons.Count < 3 ||
                    !IsHeavy(weapons[2]?.jsonKey) || weapons[1]?.jsonKey != "jp_bg280_gbm_magazine2") return;
                weapons[1] = null;
                log?.LogWarning("BG-280 legacy loadout corrected before spawn: centre rack overlaps the stowed heavy gun.");
            }
        }

        internal static bool NormalizeSaved(SavedLoadout saved, WeaponManager manager)
        {
            if (!IsBomber(manager) || saved?.Selected == null) return false;
            var slots = saved.Selected;
            int count = manager.hardpointSets.Length;
            bool changed = RepairEmptySlots(slots);
            // Preserve typed mounts. Projecting via CargoKey loses the Empty/Cargo
            // discriminator and the payload of a SavedCargoMount.
            if (slots.Count == 8 && count >= 9)
            {
                // Old 64-round layouts have no centre magazine.
                slots.Insert(1, SavedMount.Empty);
                if (slots[2].CargoKey() == LegacyRackKey)
                    slots[2] = new SavedWeaponMount(AftLightRackKey);
                changed = true;
            }
            if (slots.Count != count)
            {
                // The authoring catalog can appear as a tenth position in old editor
                // saves. The live layout only contains physical hardpoints. SavedPlanPatch
                // extracts the layout metadata before this normalization and restores it.
                if (slots.Count > count) slots.RemoveRange(count, slots.Count - count);
                while (slots.Count < count) slots.Add(SavedMount.Empty);
                changed = true;
            }
            if (slots.Count > 2 && IsHeavy(slots[2].CargoKey()) && slots[1].CargoKey() == "jp_bg280_gbm_magazine2")
            {
                slots[1] = SavedMount.Empty;
                changed = true;
            }
            return changed;
        }

        private static Loadout Resolve(SavedLoadout saved, WeaponManager manager)
        {
            var resolved = new Loadout();
            for (int i = 0; i < manager.hardpointSets.Length; i++)
            {
                var slot = i < saved.Selected.Count ? saved.Selected[i] : SavedMount.Empty;
                if (slot is SavedCargoMount cargo)
                {
                    var native = cargo.GetWeaponMount(manager.hardpointSets[i]);
                    resolved.mounts.Add(native.WeaponMount && native.WeaponMount.NotAllowed(MissionManager.AllowEventContent)
                        ? Loadout.Mount.Empty : native);
                    continue;
                }
                string key = slot.CargoKey();
                var mount = string.IsNullOrEmpty(key) ? null : manager.hardpointSets[i].weaponOptions
                    .FirstOrDefault(m => m != null && m.jsonKey == key);
                if (mount != null && mount.NotAllowed(MissionManager.AllowEventContent)) mount = null;
                resolved.CourierWeapons().Add(mount);
            }
            return resolved;
        }

        [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) })]
        private static class SavedSelectionPatch
        {
            [HarmonyPriority(Priority.First)]
            private static void Prefix(SavedLoadout __instance, WeaponManager __0)
            {
                EnsureAlias();
                NormalizeSaved(__instance, __0);
            }

            [HarmonyPriority(Priority.Last)]
            private static void Postfix(SavedLoadout __instance, WeaponManager __0, ref Loadout __result)
            {
                if (!IsBomber(__0) || __instance?.Selected == null) return;
                // QoL may have returned an index-based result before another
                // prefix ran. Resolve the actual final keys against each new slot.
                NormalizeSaved(__instance, __0);
                __result = Resolve(__instance, __0);
            }
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.LoadDefaults))]
        private static class DefaultSelectionPatch
        {
            private static void Prefix(LoadoutSelector __instance)
            {
                var aircraft = SelectedAircraft?.GetValue(__instance) as Aircraft;
                if (aircraft?.definition?.jsonKey != BomberKey ||
                    !GameManager.aircraftCustomization.TryGetValue(aircraft.definition, out var custom) || custom.loadout?.CourierWeapons() == null) return;
                var saved = new SavedLoadout();
                saved.Selected = custom.loadout.mounts.Select(SavedMount.FromMount).ToList();
                if (NormalizeSaved(saved, aircraft.weaponManager)) custom.loadout = Resolve(saved, aircraft.weaponManager);
            }
        }
    }
}
