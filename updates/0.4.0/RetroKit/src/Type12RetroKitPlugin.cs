using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;
namespace Japensou.NuclearOption.Type12Retro
{
    [BepInPlugin(Guid, "Type-12 Retro Landing Kit", Version)]
    [BepInDependency("com.nikkorap.blueprinter")]
    public sealed class Type12RetroKitPlugin : BaseUnityPlugin
    {
        public const string Guid = "br.japensou.nuclearoption.type12retro";
        public const string Version = "0.5.1";
        internal const string ProvidedCargoPrefix = "jp_ground_units_cargo_";
        private const string RetroPrefix = "JP_RDK_";
        private const string ParachuteLabel = " [Parachute]";
        private static readonly HashSet<string> CourierBaseCargo = new HashSet<string>(StringComparer.Ordinal)
        {
            "6x6_1_AAx1", "6x6_1_APCx1", "6x6_1_ATx1", "6x6_1_IFVx1", "FuelContainer1x1",
            "NavalSupplyContainerx1", "MunitionsContainerx1", "RadarContainerx1", "SAMTurret1x1", "MunitionsSmallPallet2x1",
            "jp_superheavy_cargo_hlt-ft", "jp_superheavy_cargo_hlt-m", "jp_superheavy_cargo_hlt-mart",
            "jp_superheavy_cargo_lcv45", "jp_superheavy_cargo_lighttruck1_aa", "jp_superheavy_cargo_lighttruck1_at",
            "jp_superheavy_cargo_linebreaker_apc", "jp_superheavy_cargo_linebreaker_ifv", "jp_superheavy_cargo_linebreaker_sam",
            "jp_superheavy_cargo_mbt", "jp_superheavy_cargo_spaag1", "jp_superheavy_cargo_spaag2",
            "jp_superheavy_cargo_truck2-mrap", "jp_superheavy_cargo_ugv1_grenade", "jp_superheavy_cargo_ugv1_sam",
            "jp_superheavy_cargo_ugvdozer1"
        };
        // WeaponInfo prices use millions; the kit adds 12,000 currency units,
        // not 12,000 million. Keep the original cargo's per-unit price.
        private const float KitCostMillions = 12000f / 1000000f;
        internal static Type12RetroKitPlugin Instance;
        internal static readonly FieldInfo Chutes = AccessTools.Field(typeof(CargoDeploymentSystem), "listParachutes");
        internal static readonly FieldInfo Attached = AccessTools.Field(typeof(CargoDeploymentSystem), "attachedUnit");
        internal static readonly MethodInfo Landed = AccessTools.Method(typeof(CargoDeploymentSystem), "LandSequence");
        private static GameObject templates;
        private readonly Dictionary<WeaponMount, WeaponMount> variants = new Dictionary<WeaponMount, WeaponMount>();
        private Harmony patches;
        private Encyclopedia encyclopedia;
        private float nextCheck;
        private bool courierPatched;
        private bool courierPatchFailureReported;
        private bool courierMassPatched;
        private bool courierMassFailureReported;
        private readonly OptionalTypeCache optionalCourierTypes = new OptionalTypeCache();
        private static FieldInfo courierMeasurementItem;
        private static FieldInfo[] courierItemFields;
        private static ConstructorInfo courierItemConstructor;
        private readonly HashSet<WeaponMount> reportedSources = new HashSet<WeaponMount>();
        private readonly HashSet<WeaponManager> courierManagers = new HashSet<WeaponManager>();

        void Awake()
        {
            Instance = this;
            patches = new Harmony(Guid);
            patches.Patch(AccessTools.Method(AccessTools.TypeByName("Blueprinter.PatchRunner"), "ApplyAllOps"),
                postfix: new HarmonyMethod(typeof(Type12RetroKitPlugin), nameof(Loaded)));
            patches.PatchAll(typeof(SingleRail)); patches.PatchAll(typeof(CargoHud)); patches.PatchAll(typeof(MountAttach)); patches.PatchAll(typeof(MountRemove));
            patches.PatchAll(typeof(MountMass)); patches.PatchAll(typeof(CargoActivate));
            patches.PatchAll(typeof(DeploymentInitialize));
            patches.PatchAll(typeof(CourierLoadout));
            patches.PatchAll(typeof(CourierSavedLoadout));
            patches.PatchAll(typeof(CourierSavedSelection));
            InstallCourierBridge();
            InstallCourierMassBridge();
            Logger.LogInfo("Type-12 Retro Kit " + Version + " loaded; original Type-12 cargo is unchanged.");
        }
        void OnDestroy() { optionalCourierTypes.Dispose(); if (patches != null) patches.UnpatchSelf(); }
        static void Loaded(Encyclopedia __0)
        {
            Instance.encyclopedia = __0;
            try { Instance.RegisterVariants(); } catch(Exception e) { Instance.Logger.LogError(e); }
        }
        void Update()
        {
            if (encyclopedia == null || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 3f;
            InstallCourierBridge();
            InstallCourierMassBridge();
            try { RegisterVariants(); } catch(Exception e) { Logger.LogError("Retro cargo registration: " + e); }
        }
        internal static bool IsType12(UnitDefinition d)
        {
            if (d == null) return false;
            string id = (d.jsonKey + " " + d.unitName + " " + d.code).Replace("-", "").Replace(" ", "");
            return id.IndexOf("type12", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsCourier(UnitDefinition definition)
        {
            string code = (definition.code ?? "").Replace("-", "").Replace(" ", "");
            return code.Equals("JFD28", StringComparison.OrdinalIgnoreCase) ||
                code.Equals("JFD82", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsGroundCargo(MountedCargo cargo)
        {
            return cargo != null && cargo.cargo != null && cargo.cargo.unitPrefab != null &&
                cargo.cargo.unitPrefab.GetComponent<GroundVehicle>() != null;
        }

        // Retro Kit 0.4: the Courier's supply containers (native Container units) get a kit as well.
        private const float ContainerKitFactor = 1.5f;
        private static bool IsContainerCargo(MountedCargo cargo)
        {
            return cargo != null && cargo.cargo != null && cargo.cargo.unitPrefab != null &&
                cargo.cargo.unitPrefab.GetComponent<Container>() != null;
        }

        private static bool Kitted(MountedCargo cargo) => IsGroundCargo(cargo) || IsContainerCargo(cargo);

        private static float UnitMass(MountedCargo cargo)
        {
            return cargo.cargo.unitPrefab.GetComponent<Unit>().GetPrefabMass();
        }

        private HashSet<WeaponMount> CourierCargoOptions()
        {
            var result = new HashSet<WeaponMount>();
            foreach (var definition in encyclopedia.aircraft)
            {
                if (definition == null || !IsCourier(definition) || definition.unitPrefab == null) continue;
                var aircraft = definition.unitPrefab.GetComponent<Aircraft>();
                if (aircraft == null || aircraft.weaponManager == null) continue;
                courierManagers.Add(aircraft.weaponManager);
            }
            courierManagers.RemoveWhere(manager => manager == null);
            foreach (var manager in courierManagers)
            {
                foreach (var set in manager.hardpointSets)
                    if (set != null && set.weaponOptions != null)
                        foreach (var option in set.weaponOptions)
                            if (option != null) result.Add(option);
            }
            return result;
        }
        void RegisterVariants()
        {
            if (encyclopedia == null || Encyclopedia.WeaponLookup == null || encyclopedia.IndexLookup == null) return;
            var courierOptions = CourierCargoOptions();
            foreach (var source in encyclopedia.weaponMounts.ToArray())
            {
                if (source == null || source.prefab == null || source.info == null || variants.ContainsKey(source) ||
                    !CourierBaseCargo.Contains(source.jsonKey) || !courierOptions.Contains(source)) continue;
                if (!source.prefab.GetComponentsInChildren<MountedCargo>(true).Any(Kitted)) continue;
                try { RegisterVariant(source); }
                catch (Exception error)
                {
                    if (reportedSources.Add(source))
                        Logger.LogWarning("Retro cargo " + source.jsonKey + " could not be registered: " + error.Message);
                }
            }

            // Base-game cargo keeps the Courier's RK preference. Providers own both pack choices.
            foreach (var manager in courierManagers)
                foreach (var set in manager.hardpointSets)
                    if (set != null && set.weaponOptions != null)
                        foreach (var pair in variants)
                            if (CourierBaseCargo.Contains(pair.Key.jsonKey))
                                PreferRetro(set, pair.Key, pair.Value);
        }

        internal WeaponMount RegisterProviderVariant(WeaponMount source)
        {
            if (encyclopedia == null || Encyclopedia.WeaponLookup == null || encyclopedia.IndexLookup == null ||
                source == null || source.ammo != 1 || !source.Cargo || !source.prefab || !source.info ||
                source.jsonKey?.StartsWith(ProvidedCargoPrefix, StringComparison.Ordinal) != true ||
                !Encyclopedia.WeaponLookup.TryGetValue(source.jsonKey, out var registered) || registered != source)
                return null;
            var mounts = source.prefab.GetComponentsInChildren<MountedCargo>(true);
            if (mounts.Length != 1 || !IsGroundCargo(mounts[0]) ||
                source.jsonKey != ProvidedCargoPrefix + mounts[0].cargo.jsonKey.ToLowerInvariant())
                return null;
            return RegisterVariant(source);
        }

        private static void PreferRetro(HardpointSet set, WeaponMount source, WeaponMount retro)
        {
            int index = set.weaponOptions.IndexOf(source);
            if (index < 0) return;
            // Retain the source definition in the encyclopedia and on other
            // aircraft. Courier's cargo menu needs one usable choice per vehicle.
            if (!set.weaponOptions.Contains(retro)) set.weaponOptions[index] = retro;
            while ((index = set.weaponOptions.IndexOf(source)) >= 0) set.weaponOptions.RemoveAt(index);
        }

        private bool IsCourierManager(WeaponManager manager)
        {
            if (manager == null) return false;
            if (courierManagers.Contains(manager)) return true;
            var aircraft = manager.GetComponentInParent<Aircraft>(true);
            return aircraft != null && aircraft.definition != null && IsCourier(aircraft.definition);
        }

        private int UpgradeCourierLoadout(Loadout loadout)
        {
            if (loadout?.mounts == null) return 0;
            int upgraded = 0;
            for (int i = 0; i < loadout.mounts.Count; i++)
                if (loadout.mounts[i].WeaponMount != null && CourierBaseCargo.Contains(loadout.mounts[i].WeaponMount.jsonKey) &&
                    variants.TryGetValue(loadout.mounts[i].WeaponMount, out var retro))
                {
                    loadout.mounts[i] = new Loadout.Mount(retro,new CargoLoad());
                    upgraded++;
                }
            return upgraded;
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft))]
        private static class CourierLoadout
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(Aircraft __0)
            {
                if (Instance == null || __0 == null || __0.definition == null || !IsCourier(__0.definition)) return;
                Instance.courierManagers.Add(__0.weaponManager);
                Instance.RegisterVariants();
                Instance.UpgradeCourierLoadout(__0.loadout);
            }
        }

        [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.VetLoadout))]
        private static class CourierSavedLoadout
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(AircraftDefinition __0, Loadout __1)
            {
                if (Instance == null || __0 == null || !IsCourier(__0)) return;
                Instance.RegisterVariants();
                Instance.UpgradeCourierLoadout(__1);
            }
        }

        [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) })]
        private static class CourierSavedSelection
        {
            [HarmonyPriority(Priority.Last)]
            private static void Prefix(SavedLoadout __instance, WeaponManager __0)
            {
                if (Instance == null || !Instance.IsCourierManager(__0)) return;
                Instance.courierManagers.Add(__0);
                Instance.RegisterVariants();
                if (__instance.Selected == null) return;
                for (int i = 0; i < __instance.Selected.Count; i++)
                {
                    if (!(__instance.Selected[i] is SavedWeaponMount selected)) continue;
                    if (!string.IsNullOrEmpty(selected.Key) && Encyclopedia.WeaponLookup.TryGetValue(selected.Key, out var source) &&
                        CourierBaseCargo.Contains(source.jsonKey) && Instance.variants.TryGetValue(source, out var retro))
                    {
                        selected = new SavedWeaponMount(retro.jsonKey);
                        __instance.Selected[i] = selected;
                    }
                }
            }

            private static void Postfix(WeaponManager __0, Loadout __result)
            {
                if (Instance == null || !Instance.IsCourierManager(__0)) return;
                // QoL replaces this native method in a prefix and may resolve
                // its result before our saved-key prefix runs. Upgrade the real
                // returned list as well, including a skipped native original.
                int upgraded = Instance.UpgradeCourierLoadout(__result);
                if (upgraded > 0) Instance.Logger.LogInfo("Courier legacy cargo saved loadout upgraded: " + upgraded + " Retro Kit mounts.");
            }
        }

        private WeaponMount RegisterVariant(WeaponMount source)
        {
            string key = RetroPrefix + source.jsonKey;
            if (Encyclopedia.WeaponLookup.TryGetValue(key, out var existing)) return existing;
            if (templates == null)
            {
                templates = new GameObject("Cargo retro templates");
                templates.SetActive(false);
                DontDestroyOnLoad(templates);
            }
            var originalCargo = source.prefab.GetComponentsInChildren<MountedCargo>(true);
            var first = originalCargo.First(Kitted);
            bool container = IsContainerCargo(first);
            float payloadMass = 0f;
            // Validate physical masses before creating persistent templates.
            foreach (var cargo in originalCargo)
            {
                var unit = cargo.cargo != null && cargo.cargo.unitPrefab != null
                    ? cargo.cargo.unitPrefab.GetComponent<Unit>() : null;
                if (unit != null) payloadMass += unit.GetPrefabMass();
                if (Kitted(cargo))
                    RetroKitSizing.ForMass(UnitMass(cargo), IsType12(cargo.cargo));
            }
            string label;
            if (IsType12(first.cargo))
            {
                string kind = (first.cargo.unitName + " " + first.cargo.code).ToUpperInvariant().Contains("CEV") ? "CEV" : "MBT";
                label = "Type-12 " + kind;
                if (source.jsonKey.StartsWith("jp_superheavy_", StringComparison.OrdinalIgnoreCase))
                    label += " (Courier)";
            }
            else
            {
                string name = string.IsNullOrWhiteSpace(source.mountName) ? first.cargo.unitName : source.mountName;
                label = name.EndsWith(ParachuteLabel, StringComparison.Ordinal)
                    ? name.Substring(0, name.Length - ParachuteLabel.Length) : name;
            }
            label += " [RK]";
            var variant = Instantiate(source);
            variant.name = variant.jsonKey = key;
            variant.info = Instantiate(source.info);
            variant.info.name = key + "_info";
            variant.info.weaponName = label;
            variant.info.shortName = first.cargo.code + " [RK]";
            variant.info.description = container
                ? "Supply container with a sized retro-rocket landing frame and finite propellant. Released in the air, it steers to the nearest friendly unit it can safely reach from the release height (a naval container to a friendly ship), or lands in the nearest clear spot. Select [RK] cargo and release normally."
                : "Vehicle with a sized retro-rocket landing frame, finite propellant, body-axis braking and ground control after landing. Select [RK] cargo and release normally.";
            variant.prefab = Instantiate(source.prefab, templates.transform, false);
            variant.prefab.name = key + "_prefab";
            variant.prefab.SetActive(true);
            float totalScale = 0f;
            int count = 0;
            foreach (var mount in variant.prefab.GetComponentsInChildren<MountedCargo>(true))
            {
                if (!Kitted(mount)) continue;
                float mass = UnitMass(mount);
                // Containers steer to a friendly unit or a clearing after a long rail run; the plain mass-proportional kit left a
                // 1,500 L fuel container with 27 kg of propellant at touchdown (Courier 0.1.9 test). Containers get a 1.5x kit.
                if (IsContainerCargo(mount)) mass *= ContainerKitFactor;
                var sizing = RetroKitSizing.ForMass(mass, IsType12(mount.cargo));
                var marker = mount.gameObject.AddComponent<RetroCargoMarker>();
                marker.KitScale = sizing.Scale;
                var box = mount.cargo.unitPrefab.GetComponent<Container>();
                marker.IsContainer = box != null;
                // naval supply containers are delivered on the water beside a friendly ship
                marker.WaterLanding = box != null && (bool)AccessTools.Field(typeof(Container), "buoyant").GetValue(box) &&
                    ((mount.cargo.unitName ?? "") + " " + (mount.cargo.jsonKey ?? "")).IndexOf("naval", StringComparison.OrdinalIgnoreCase) >= 0;
                var info = Instantiate(mount.info != null ? mount.info : source.info);
                info.name = key + "_cargo_" + count;
                info.weaponName = mount.cargo.unitName + " [RK]";
                info.shortName = mount.cargo.code + " [RK]";
                info.SetMassPerRound((info.massPerRound > 0f ? info.massPerRound : mass) + sizing.KitMass);
                info.SetCostPerRound(info.costPerRound + sizing.CostMillions);
                mount.info = info;
                RetroKitVisual.Create(mount.transform, mount.cargo);
                totalScale += sizing.Scale;
                count++;
            }
            float perRoundScale = totalScale / Math.Max(1, source.ammo);
            variant.mountName = label;
            variant.mass = (source.mass > 0f ? source.mass : source.emptyMass + payloadMass) +
                RetroDescentLaw.KitMass * totalScale;
            float originalPerRound = source.info.massPerRound > 0f ? source.info.massPerRound
                : payloadMass / Math.Max(1, source.ammo);
            variant.info.SetMassPerRound(originalPerRound + RetroDescentLaw.KitMass * perRoundScale);
            variant.info.SetCostPerRound(source.info.costPerRound + KitCostMillions * perRoundScale);
            Encyclopedia.WeaponLookup.Add(key, variant);
            encyclopedia.weaponMounts.Add(variant);
            INetworkDefinition net = variant;
            net.LookupIndex = encyclopedia.IndexLookup.Count;
            encyclopedia.IndexLookup.Add(net);
            variants.Add(source, variant);
            Logger.LogInfo("Registered cargo " + key + ": " + label + "; vehicles=" + count +
                "; total kit mass=" + (RetroDescentLaw.KitMass * totalScale).ToString("F1") +
                "kg; surcharge (millions)=" + (KitCostMillions * perRoundScale));
            return variant;
        }

        private void InstallCourierBridge()
        {
            if (courierPatched) return;
            var type = optionalCourierTypes.Find("Japensou.NuclearOption.Superheavy.SuperheavyAirdrop");
            if (type != null && AccessTools.Method(type,"TryPlanRetro") != null)
            {
                courierPatched = true;
                Logger.LogInfo("Courier terrain planner owns retro delivery; legacy release bypass disabled.");
                return;
            }
            var method = type == null ? null : AccessTools.Method(type, "TryArm",
                new[] { typeof(Aircraft), typeof(MountedCargo), typeof(Vector3), typeof(Vector3), typeof(float), typeof(string).MakeByRefType() });
            if (method == null) return;
            try
            {
                patches.Patch(method, prefix: new HarmonyMethod(typeof(Type12RetroKitPlugin), nameof(CourierRetroRelease)));
                courierPatched = true;
                Logger.LogInfo("Courier retro cargo bridge ready; marked loads use the Retro Kit controller and shared predictor.");
            }
            catch (Exception error)
            {
                if (!courierPatchFailureReported)
                    Logger.LogWarning("Courier retro cargo bridge unavailable: " + error.Message);
                courierPatchFailureReported = true;
            }
        }

        private static bool CourierRetroRelease(Aircraft __0, MountedCargo __1, Vector3 __2,
            Vector3 __3, float __4, ref string __5, ref bool __result)
        {
            if (!RetroKitApi.IsRetroCargo(__1)) return true;
            var marker = __1.GetComponent<RetroCargoMarker>();
            marker.CourierAirRelease = false;
            __result = false;
            __5 = "Retro Kit â€” sem margem segura para este lanÃ§amento.";
            if (__0 == null || __0.rb == null || float.IsNaN(__4) || float.IsInfinity(__4) || __4 < 0f)
                return false;
            Vector3 release = __2 + __0.rb.GetPointVelocity(__2) * __4;
            if (RetroKitApi.Predict(__1, release, __3, out _, out _, out bool safe, out _) && safe)
            {
                __result = true;
                __5 = null;
                marker.CourierAirRelease = true;
            }
            return false;
        }

        private void InstallCourierMassBridge()
        {
            if (courierMassPatched) return;
            var plan = optionalCourierTypes.Find("Japensou.NuclearOption.Superheavy.SuperheavySpatialCargoPlan");
            var itemType = optionalCourierTypes.Find("Japensou.NuclearOption.Superheavy.CargoItem");
            var measure = plan == null ? null : AccessTools.Method(plan, "Measure", new[] { typeof(WeaponMount) });
            if (measure == null || itemType == null) return;
            courierMeasurementItem = AccessTools.Field(measure.ReturnType, "Item");
            courierItemFields = new[] { "Id", "Label", "Length", "Width", "Height" }
                .Select(name => AccessTools.Field(itemType, name)).ToArray();
            courierItemConstructor = itemType.GetConstructor(new[] {
                typeof(string), typeof(string), typeof(float), typeof(float), typeof(float), typeof(float) });
            if (courierMeasurementItem == null || courierItemConstructor == null || courierItemFields.Any(field => field == null))
                return;
            try
            {
                patches.Patch(measure, postfix: new HarmonyMethod(typeof(Type12RetroKitPlugin), nameof(CourierCargoMass)));
                courierMassPatched = true;
            }
            catch (Exception error)
            {
                if (!courierMassFailureReported)
                    Logger.LogWarning("Courier retro mass display bridge unavailable: " + error.Message);
                courierMassFailureReported = true;
            }
        }

        private static void CourierCargoMass(WeaponMount __0, object __result)
        {
            if (__0 == null || __0.prefab == null || __result == null) return;
            var cargos = __0.prefab.GetComponentsInChildren<MountedCargo>(true);
            if (!cargos.Any(cargo => cargo.GetComponent<RetroCargoMarker>() != null)) return;
            object item = courierMeasurementItem.GetValue(__result);
            if (item == null) return;
            float mass = 0f;
            foreach (var cargo in cargos)
            {
                if (cargo.cargo == null || cargo.cargo.unitPrefab == null) continue;
                var unit = cargo.cargo.unitPrefab.GetComponent<Unit>();
                if (unit == null) continue;
                mass += unit.GetPrefabMass();
                var marker = cargo.GetComponent<RetroCargoMarker>();
                if (marker != null) mass += marker.Sizing.KitMass;
            }
            object[] values = new object[6];
            for (int i = 0; i < courierItemFields.Length; i++)
                values[i] = courierItemFields[i].GetValue(item);
            values[5] = mass * 0.001f;
            courierMeasurementItem.SetValue(__result, courierItemConstructor.Invoke(values));
        }

        [HarmonyPatch(typeof(Hardpoint),nameof(Hardpoint.SpawnMount))]
        static class SingleRail
        {
            static MountType Kind(Loadout.Mount m) =>
                m.MountType==MountType.Cargo && m.WeaponMount && m.WeaponMount.prefab &&
                m.WeaponMount.prefab.GetComponentInChildren<MountedCargo>(true) ? MountType.Weapon : m.MountType;
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
            {
                var field=AccessTools.Field(typeof(Loadout.Mount),"MountType");
                foreach(var i in code) {
                    if(i.LoadsField(field)) {
                        i.opcode=System.Reflection.Emit.OpCodes.Call;
                        i.operand=AccessTools.Method(typeof(SingleRail),nameof(Kind));
                    }
                    yield return i;
                }
            }
        }

        [HarmonyPatch(typeof(WeaponStation), "GetNextCargo")]
        static class CargoHud
        {
            static bool Prefix(WeaponStation __instance, ref UnitCargo __result)
            {
                if (!__instance.Cargo || __instance.Weapons == null) return true;
                foreach (var w in __instance.Weapons)
                    if (w is MountedCargo) {
                        __result = null;
                        foreach (var entry in __instance.Weapons)
                            if (entry is UnitCargo native && native.GetAmmoLoaded()>0 && native.IsAttached()) { __result=native; break; }
                        return false;
                    }
                return true;
            }
        }

        [HarmonyPatch(typeof(MountedCargo), "AttachToHardpoint")]
        static class MountAttach
        {
            static void Postfix(MountedCargo __instance, Aircraft __0, Hardpoint __1)
            {
                var marker = __instance.GetComponent<RetroCargoMarker>();
                if (marker == null || marker.MassApplied) return;
                marker.CourierAirRelease = false;
                marker.CourierLoad = __0 != null && __0.definition != null && IsCourier(__0.definition);
                marker.Point = __1; marker.MassApplied = true;
                __1.ModifyMass(marker.Sizing.KitMass);
            }
        }
        [HarmonyPatch(typeof(MountedCargo), "RemoveFromHardpoint")]
        static class MountRemove
        {
            static void Prefix(MountedCargo __instance)
            {
                var marker = __instance.GetComponent<RetroCargoMarker>();
                if (marker == null || !marker.MassApplied) return;
                if (marker.Point != null) marker.Point.ModifyMass(-marker.Sizing.KitMass);
                marker.MassApplied = false;
            }
        }
        [HarmonyPatch(typeof(MountedCargo), "GetMass")]
        static class MountMass
        {
            static void Postfix(MountedCargo __instance, ref float __result)
            {
                var marker = __instance.GetComponent<RetroCargoMarker>();
                if (marker != null && __instance.GetAmmoLoaded() > 0)
                {
                    if (__result <= 0f && __instance.cargo != null && __instance.cargo.unitPrefab != null)
                        __result = __instance.cargo.unitPrefab.GetComponent<Unit>().GetPrefabMass();
                    __result += marker.Sizing.KitMass;
                }
            }
        }
        [HarmonyPatch(typeof(MountedCargo), "ActivateCargoVehicle")]
        static class CargoActivate
        {
            static void Prefix(MountedCargo __instance, Unit __0)
            {
                var marker = __instance.GetComponent<RetroCargoMarker>();
                if (marker == null || !(__0 is GroundVehicle)) return;
                if (marker.CourierLoad)
                {
                    bool airRelease = marker.CourierAirRelease;
                    marker.CourierAirRelease = false;
                    if (!airRelease) return;
                }
                var controller = __0.GetComponent<RetroLandingController>() ?? __0.gameObject.AddComponent<RetroLandingController>();
                controller.SetSizing(marker.Sizing);
                controller.Arm((GroundVehicle)__0);
            }
        }
        [HarmonyPatch(typeof(CargoDeploymentSystem), "Initialize")]
        static class DeploymentInitialize
        {
            static void Prefix(CargoDeploymentSystem __instance, Unit __0)
            {
                var kit = __0 != null ? __0.GetComponent<RetroLandingController>() : null;
                if (kit == null || (!kit.Armed&&!kit.HasLanded)) return;
                SuppressChutes(__instance, kit);
            }
            static void Postfix(CargoDeploymentSystem __instance,Unit __0)
            {
                var kit=__0!=null?__0.GetComponent<RetroLandingController>():null;
                if(kit!=null&&kit.HasLanded)kit.CompleteLateDeployment(__instance);
            }
        }
        internal static void SuppressChutes(CargoDeploymentSystem deployment, RetroLandingController kit)
        {
            var chutes = Chutes.GetValue(deployment) as List<Parachute>;
            if (chutes != null) foreach(var chute in chutes) if (chute != null) chute.gameObject.SetActive(false);
            Chutes.SetValue(deployment, new List<Parachute>());
            kit.Deployment = deployment;
        }
        internal static void Report(string message) { if (Instance != null) Instance.Logger.LogInfo(message); }
    }
    public sealed class RetroCargoMarker : MonoBehaviour
    {
        [SerializeField] internal float KitScale = 1f;
        internal RetroKitSizing Sizing { get { return RetroKitSizing.FromScale(KitScale); } }
        internal Hardpoint Point;
        internal bool MassApplied;
        internal bool CourierAirRelease;
        internal bool CourierLoad;
        [SerializeField] internal bool IsContainer;
        [SerializeField] internal bool WaterLanding;
    }
}



