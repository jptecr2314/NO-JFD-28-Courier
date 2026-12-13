using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Japensou.NuclearOption.AirframeData;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29Carrier
    {
        internal const string Key = "JP_AAC29";
        private const string Donor = "jp_superheavy_ground_test";
        private const int PrefabHash = 0x6AAC2901;
        private static GameObject templates;
        private static bool registrationFailed;
        internal static AircraftDefinition Definition { get; private set; }
        internal static bool Is(Aircraft aircraft) => aircraft && aircraft.definition && aircraft.definition.jsonKey == Key;

        internal static void Install(Harmony harmony)
        {
            foreach (var type in new[] { typeof(Catalog), typeof(HangarPolicy), typeof(AirbasePolicy), typeof(Supply) })
                harmony.CreateClassProcessor(type).Patch();
            Aac29Slots.Install(harmony);
            Aac29Equipment.Install(harmony);
            Aac29FlightSystems.Install(harmony);
            Aac29Defense.Install(harmony);
            Aac29DisplayArt.Install(harmony);
            CurrentAirframeDamagePlugin.Instance.StartCoroutine(WaitForCourier());
        }

        private static IEnumerator WaitForCourier()
        {
            var interval = new WaitForSecondsRealtime(.25f);
            while (!Definition && !registrationFailed)
            {
                yield return interval;
                TryRegister(Encyclopedia.i);
            }
        }

        [HarmonyPatch(typeof(Encyclopedia), "AfterLoad", new Type[0])]
        private static class Catalog
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Encyclopedia __instance) => TryRegister(__instance);
        }

        private static void TryRegister(Encyclopedia encyclopedia)
        {
            if (!encyclopedia || registrationFailed || Encyclopedia.Lookup == null || encyclopedia.IndexLookup == null ||
                Encyclopedia.Lookup.ContainsKey(Key)) return;
            if (!Encyclopedia.Lookup.TryGetValue(Donor, out var unit) || !(unit is AircraftDefinition donor) || !donor.unitPrefab)
                return;
            if (!donor.unitPrefab.GetComponent<BakedAirframe>())
            {
                registrationFailed = true;
                CurrentAirframeDamagePlugin.Log.LogError("AAC-29 requires the baked Courier 0.3.3 airframe.");
                return;
            }
            try { Register(encyclopedia, donor); }
            catch (Exception error)
            {
                registrationFailed = true;
                CurrentAirframeDamagePlugin.Log.LogError("AAC-29 registration: " + error);
            }
        }

        private static void Register(Encyclopedia encyclopedia, AircraftDefinition donor)
        {
            if (encyclopedia.IndexLookup.OfType<UnitDefinition>().Any(d => d && d.unitPrefab &&
                d.unitPrefab.TryGetComponent<NetworkIdentity>(out var identity) && identity.PrefabHash == PrefabHash))
                throw new InvalidOperationException("AAC-29 network prefab identifier already in use.");

            var holder = new GameObject("AAC-29 offline template");
            holder.SetActive(false);
            Object.DontDestroyOnLoad(holder);
            AircraftDefinition definition = null;
            AircraftParameters parameters = null;
            try
            {
                var prefab = Object.Instantiate(donor.unitPrefab, holder.transform, false);
                prefab.name = Key;
                var aircraft = prefab.GetComponent<Aircraft>();
                var network = prefab.GetComponent<NetworkIdentity>();
                definition = Object.Instantiate(donor);
                parameters = Object.Instantiate(donor.aircraftParameters);
                parameters.airfoils = donor.aircraftParameters.airfoils;
                parameters.aircraftName = "AAC-29";
                definition.name = definition.jsonKey = Key;
                definition.unitName = "AAC-29";
                definition.code = "AAC-29";
                definition.description = "The Courier silhouette is familiar until you count the canopies. With eight FS-20s riding its wings and spine, the AAC-29 climbs through the cloud deck on two enormous turbofans. Somewhere below, a radar operator watches one contact become nine.";
                definition.unitPrefab = prefab;
                definition.aircraftParameters = parameters;
                ((Unit)aircraft).definition = definition;
                network.PrefabHash = PrefabHash;
                Aac29Equipment.Configure(aircraft, parameters);
                var engines = Aac29Engines.Configure(aircraft);
                definition.mass = engines.DryMass;
                definition.aircraftInfo = new AircraftInfo {
                    emptyWeight = engines.DryMass,
                    maxWeight = donor.aircraftInfo.maxWeight,
                    maxSpeed = donor.aircraftInfo.maxSpeed,
                    stallSpeed = donor.aircraftInfo.stallSpeed,
                    maneuverability = donor.aircraftInfo.maneuverability
                };
                prefab.AddComponent<Aac29NosePaint>();
                prefab.SetActive(true);
                encyclopedia.aircraft.Add(definition);
                ((INetworkDefinition)definition).LookupIndex = encyclopedia.IndexLookup.Count;
                encyclopedia.IndexLookup.Add(definition);
                Encyclopedia.Lookup.Add(Key, definition);
                var list = AccessTools.Field(typeof(Encyclopedia), "aircraftAndVehiclesCache").GetValue(encyclopedia) as IList;
                if (list != null && !list.Contains(definition)) list.Add(definition);
                var old = templates;
                templates = holder;
                Definition = definition;
                if (old) Object.Destroy(old);
                CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_REGISTERED dry={engines.DryMass:F0} thrust={engines.StockThrust:F0}->{engines.TotalThrust:F0}");
            }
            catch
            {
                if (definition)
                {
                    if (Encyclopedia.Lookup.TryGetValue(Key, out var entry) && entry == definition) Encyclopedia.Lookup.Remove(Key);
                    encyclopedia.aircraft.Remove(definition);
                    encyclopedia.IndexLookup.Remove(definition);
                    Object.Destroy(definition);
                }
                if (parameters) Object.Destroy(parameters);
                Object.Destroy(holder);
                throw;
            }
        }

        internal static bool Solo => GameManager.gameState == GameState.SinglePlayer;

        [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
        private static class HangarPolicy
        {
            private static void Prefix(Hangar __instance, AircraftDefinition __0, ref AircraftDefinition[] ___availableAircraft)
            {
                if (!Solo || !Definition || ___availableAircraft == null || ___availableAircraft.Contains(Definition)) return;
                if (___availableAircraft.Any(d => d && d.jsonKey == Donor) ||
                    __instance.attachedUnit && __instance.attachedUnit.definition?.jsonKey == "hangar_heavy")
                    ___availableAircraft = ___availableAircraft.Concat(new[] { Definition }).ToArray();
            }
        }

        [HarmonyPatch(typeof(Airbase), nameof(Airbase.GetAvailableAircraft))]
        private static class AirbasePolicy
        {
            private static void Postfix(Airbase __instance, ref List<AircraftDefinition> __result)
            {
                if (!Solo || !Definition || __result == null ||
                    !__result.Any(d => d && d.jsonKey == Donor)) return;
                SeedSupply(__instance.CurrentHQ, true);
                if (!__result.Contains(Definition))
                    __result = new List<AircraftDefinition>(__result) { Definition };
            }
        }

        [HarmonyPatch(typeof(FactionHQ), "OnMissionLoad")]
        private static class Supply
        {
            private static void Postfix(FactionHQ __instance) => SeedSupply(__instance, false);
        }

        private static void SeedSupply(FactionHQ hq, bool compatibleBase)
        {
            if (!Solo || !Definition || !hq || !hq.IsServer || hq.preventJoin || hq.AircraftSupply.ContainsKey(Definition)) return;
            var restricted = NativePartitionIntegration.Get(hq, "restrictedAircraft") as List<string>;
            if (restricted != null && (restricted.Contains(Donor) || restricted.Contains(Key))) return;
            if (compatibleBase || (Encyclopedia.Lookup.TryGetValue(Donor, out var donor) && hq.GetUnitSupply(donor) > 0))
                hq.AddSupplyUnit(Definition, 1);
        }
    }
}
