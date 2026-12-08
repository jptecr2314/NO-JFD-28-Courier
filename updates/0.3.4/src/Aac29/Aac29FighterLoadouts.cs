using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Configuration;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29FighterLoadouts
    {
        private static readonly Dictionary<string, ConfigEntry<string>> saved = new Dictionary<string, ConfigEntry<string>>();

        private static ConfigEntry<string> For(Aac29Slots.Slot slot, AircraftDefinition fighter)
        {
            string key = slot.Key + "." + fighter.jsonKey;
            if (!saved.TryGetValue(key, out var entry))
            {
                entry = CurrentAirframeDamagePlugin.Instance.Config.Bind("AAC-29 fighter armament", key, "",
                    "Mount keys by hardpoint. A blank value uses the fighter default; '-' leaves a hardpoint empty.");
                saved.Add(key, entry);
            }
            return entry;
        }

        internal static Loadout Resolve(Aac29Slots.Slot slot, AircraftDefinition fighter, Player player, Airbase airbase, FactionHQ hq)
        {
            var sets = CourierParasiteFighter.Sets(fighter);
            var selection = For(slot, fighter).Value;
            var defaults = selection.Length == 0 ? CourierParasiteFighter.DefaultLoadout(fighter) : null;
            var keys = selection.Split('|');
            var loadout = new Loadout();
            for (int i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                var candidate = defaults != null ? defaults.weapons[i] :
                    i < keys.Length && keys[i] != "-" ? set?.weaponOptions?.FirstOrDefault(m => m && m.jsonKey == keys[i]) : null;
                var allowed = candidate && !IsBlocked(sets, loadout, i) &&
                    WeaponChecker.MountAllowedHQ(candidate, hq) && WeaponChecker.MountAllowedAirbase(candidate, airbase) &&
                    WeaponChecker.MountAllowedNuclear(candidate, set, airbase, player, hq);
                loadout.weapons.Add(allowed ? candidate : null);
            }
            return loadout;
        }

        internal static bool IsBlocked(HardpointSet[] sets, Loadout loadout, int index)
        {
            if (sets[index] == null) return true;
            for (int i = 0; i < loadout.weapons.Count; i++)
            {
                if (i == index || !loadout.weapons[i]) continue;
                if (sets[index].precludingHardpointSets?.Contains((byte)i) == true ||
                    sets[i]?.precludingHardpointSets?.Contains((byte)index) == true) return true;
            }
            return false;
        }

        internal static WeaponMount[] Options(HardpointSet set, Player player, Airbase airbase, FactionHQ hq)
        {
            var available = new List<WeaponMount>();
            if (set?.weaponOptions != null)
                WeaponChecker.GetAvailableWeaponsNonAlloc(player, set, airbase, hq, false, available);
            return new WeaponMount[] { null }.Concat(available.Where(m => m).OrderBy(m => m.mountName)).ToArray();
        }

        internal static void Save(Aac29Slots.Slot slot, AircraftDefinition fighter, Loadout loadout) =>
            For(slot, fighter).Value = string.Join("|", loadout.weapons.Select(weapon => weapon ? weapon.jsonKey : "-"));
    }
}
