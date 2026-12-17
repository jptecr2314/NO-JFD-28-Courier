using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29Equipment
    {
        private static readonly AccessTools.FieldRef<Aircraft, Loadout> AircraftLoadout =
            AccessTools.FieldRefAccess<Aircraft, Loadout>("loadout");

        internal static void Install(Harmony harmony)
        {
            foreach (var type in new[] { typeof(SavedSelection), typeof(Spawn), typeof(NetworkLoadout) })
                harmony.CreateClassProcessor(type).Patch();
        }

        internal static void Configure(Aircraft aircraft, AircraftParameters parameters)
        {
            var manager = aircraft.weaponManager;
            var inherited = manager.hardpointSets;
            manager.hardpointSets = new[]
            {
                DefenseSet("Ventral front", "Ventral Forward Defense", Aac29Defense.HeavyKey, 0, 1),
                DefenseSet("Ventral aft", "Ventral Aft Defense", Aac29Defense.HeavyKey, 1, 1),
                DefenseSet("Flanks", null, Aac29Defense.FlankKey, 2, 2)
            };
            // Native initialization uses a separate fallback loadout at index 1.
            parameters.DefaultPlayerLoadout = Clean(manager.hardpointSets.Length);
            parameters.StandardLoadouts = new[]
            {
                new StandardLoadout
                {
                    Name = "Clean",
                    FuelRatio = parameters.DefaultFuelLevel,
                    loadout = Clean(manager.hardpointSets.Length)
                }
            };
            CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_EQUIPMENT native={manager.hardpointSets.Length} ciwsOnly=true inheritedRemoved={inherited.Length - manager.hardpointSets.Length}");

            HardpointSet DefenseSet(string label, string donorName, string key, int index, int count)
            {
                var source = inherited.Single(s => (donorName == null || s.name == donorName) &&
                    s.weaponOptions.Any(m => m && m.jsonKey == key));
                if (source.hardpoints.Count != count) throw new InvalidOperationException("AAC-29 CIWS donor points changed: " + label);
                foreach (var point in source.hardpoints) point.HardpointIndex = index;
                return new HardpointSet
                {
                    name = label,
                    hardpoints = source.hardpoints,
                    weaponOptions = new List<WeaponMount> { null, source.weaponOptions.Single(m => m && m.jsonKey == key) },
                    precludingHardpointSets = new List<byte>(),
                    SymmetryName = string.Empty
                };
            }
        }

        private static Loadout Clean(int count)
        {
            var loadout = new Loadout();
            for (int i = 0; i < count; i++) loadout.CourierWeapons().Add(null);
            return loadout;
        }

        // Earlier previews stored either no native slots or the Courier's original store indices.
        private static Loadout Normalize(Aircraft aircraft, Loadout source)
        {
            var sets = aircraft.weaponManager.hardpointSets;
            if (source?.CourierWeapons()?.Count != sets.Length) return Clean(sets.Length);
            for (int i = 0; i < sets.Length; i++)
                if (source.CourierWeapons()[i] && !sets[i].weaponOptions.Contains(source.CourierWeapons()[i])) return Clean(sets.Length);
            return source;
        }

        [HarmonyPatch(typeof(LoadoutSelector), "LoadDefaults")]
        private static class SavedSelection
        {
            private static void Prefix(Aircraft ___aircraft)
            {
                if (!Aac29Carrier.Is(___aircraft) ||
                    !GameManager.aircraftCustomization.TryGetValue(___aircraft.definition, out var saved)) return;
                saved.loadout = Normalize(___aircraft, saved.loadout);
                GameManager.aircraftCustomization[___aircraft.definition] = saved;
            }
        }

        [HarmonyPatch(typeof(Spawner), nameof(Spawner.SpawnAircraft))]
        private static class Spawn
        {
            [HarmonyPriority(Priority.First + 500)]
            [HarmonyBefore("com.minec.bote")]
            private static void Prefix(GameObject __1, ref Loadout __2)
            {
                if (__1 && __1.TryGetComponent<Aircraft>(out var aircraft) && Aac29Carrier.Is(aircraft))
                    __2 = Normalize(aircraft, __2);
            }
        }

        [HarmonyPatch(typeof(WeaponManager), "SpawnWeapons")]
        private static class NetworkLoadout
        {
            private static void Prefix(Aircraft ___aircraft)
            {
                if (Aac29Carrier.Is(___aircraft))
                    AircraftLoadout(___aircraft) = Normalize(___aircraft, AircraftLoadout(___aircraft));
            }
        }
    }
}
