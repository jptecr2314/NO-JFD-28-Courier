using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class CourierFighterLoadouts
    {
        private static readonly System.Reflection.MethodInfo Refresh =
            AccessTools.Method(typeof(AircraftSelectionMenu), "UpdateReadouts");

        internal static void RefreshSelection(AircraftSelectionMenu menu)
        {
            if (menu) Refresh.Invoke(menu, null);
        }

        // Shared single-cradle and multi-position selection rules. Reject
        // missing, restricted and mutually exclusive entries without overwriting
        // saved preferences for a mission where they may be available again.
        internal static Loadout ResolveSelection(AircraftDefinition fighter, string selection, Player player, Airbase airbase, FactionHQ hq)
        {
            var sets = CourierParasiteFighter.Sets(fighter);
            var defaults = selection.Length == 0 ? CourierParasiteFighter.DefaultLoadout(fighter) : null;
            var keys = selection.Split('|');
            var loadout = new Loadout();
            for (int i = 0; i < sets.Length; i++)
            {
                var set = sets[i];
                var candidate = defaults != null ? defaults.CourierWeapons()[i] :
                    i < keys.Length && keys[i] != "-" ? set?.weaponOptions?.FirstOrDefault(m => m && m.jsonKey == keys[i]) : null;
                var allowed = candidate && !IsBlocked(sets, loadout, i) &&
                    WeaponChecker.MountAllowedHQ(candidate, hq) && WeaponChecker.MountAllowedAirbase(candidate, airbase) &&
                    WeaponChecker.MountAllowedNuclear(candidate, set, airbase, player, hq);
                loadout.CourierWeapons().Add(allowed ? candidate : null);
            }
            return loadout;
        }

        internal static bool IsBlocked(HardpointSet[] sets, Loadout loadout, int index)
        {
            if (sets[index] == null) return true;
            for (int i = 0; i < loadout.CourierWeapons().Count; i++)
            {
                if (i == index || !loadout.CourierWeapons()[i]) continue;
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
    }
}
