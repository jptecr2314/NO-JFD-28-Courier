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

        private const int DefaultFuelPercent = 60;
        internal const int MinimumFuelPercent = 10;
        internal const int MaximumFuelPercent = 100;

        private sealed class FlightSettings
        {
            internal readonly ConfigEntry<int> Fuel;
            internal int? Preview;
            internal readonly ConfigEntry<string> Livery;

            internal FlightSettings(string key)
            {
                var config = CurrentAirframeDamagePlugin.Instance.Config;
                Fuel = config.Bind("AAC-29 aircraft fuel", key, DefaultFuelPercent,
                    new ConfigDescription("Fuel at launch, as a percentage of tank capacity.",
                        new AcceptableValueRange<int>(MinimumFuelPercent, MaximumFuelPercent)));
                Livery = config.Bind("AAC-29 aircraft livery", key, "", "Native livery key. A blank value uses the faction default.");
            }
        }

        private static readonly Dictionary<string, FlightSettings> flightSettings = new Dictionary<string, FlightSettings>();

        private static FlightSettings FlightFor(Aac29Slots.Slot slot, AircraftDefinition fighter)
        {
            string key = slot.Key + "." + fighter.jsonKey;
            if (!flightSettings.TryGetValue(key, out var settings))
            {
                settings = new FlightSettings(key);
                flightSettings.Add(key, settings);
            }
            return settings;
        }

        internal static int FuelPercent(Aac29Slots.Slot slot, AircraftDefinition fighter)
        {
            var flight = FlightFor(slot, fighter);
            return flight.Preview ?? flight.Fuel.Value;
        }

        // The hangar and the aircraft see the preview immediately. Persist only
        // after the gesture, on idle keyboard input, or when the editor closes.
        internal static void PreviewFuel(Aac29Slots.Slot slot, AircraftDefinition fighter, int percent) =>
            FlightFor(slot, fighter).Preview = Math.Min(MaximumFuelPercent, Math.Max(MinimumFuelPercent, percent));

        internal static void CommitFuel()
        {
            foreach (var flight in flightSettings.Values)
            {
                if (!flight.Preview.HasValue) continue;
                int value = flight.Preview.Value;
                flight.Preview = null;
                flight.Fuel.Value = value;
            }
        }
        internal static float FuelFraction(Aac29Slots.Slot slot, AircraftDefinition fighter) => FuelPercent(slot, fighter) / 100f;
        internal static void SaveFuel(Aac29Slots.Slot slot, AircraftDefinition fighter, int percent) => FlightFor(slot, fighter).Fuel.Value = percent;
        internal static string LiveryText(Aac29Slots.Slot slot, AircraftDefinition fighter) => FlightFor(slot, fighter).Livery.Value ?? "";
        internal static void SaveLivery(Aac29Slots.Slot slot, AircraftDefinition fighter, string key) => FlightFor(slot, fighter).Livery.Value = key;

        internal static void CopyFlightSettings(Aac29Slots.Slot source, Aac29Slots.Slot target, AircraftDefinition fighter)
        {
            SaveFuel(target, fighter, FuelPercent(source, fighter));
            SaveLivery(target, fighter, LiveryText(source, fighter));
        }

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
            => ResolveSelection(fighter, For(slot, fighter).Value ?? "", player, airbase, hq);

        // Shared by both single-cradle carriers and the AAC-29 deck. Reject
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

        internal static void Reset(Aac29Slots.Slot slot, AircraftDefinition fighter) => For(slot, fighter).Value = "";

        internal static void Save(Aac29Slots.Slot slot, AircraftDefinition fighter, Loadout loadout) =>
            For(slot, fighter).Value = string.Join("|", loadout.CourierWeapons().Select(weapon => weapon ? weapon.jsonKey : "-"));
    }
}
