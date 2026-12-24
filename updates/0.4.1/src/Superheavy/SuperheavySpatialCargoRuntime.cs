using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Mirage;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    internal static class SuperheavySpatialCargoRuntime
    {
        private const int LegacyCargoCount = 3;
        private const int DefenseCount = 4;
        private const int CargoCount = SuperheavySpatialCargoPlan.Capacity;
        private const int FirstNewWeaponSet = CargoCount + DefenseCount;
        private const int BombBaySetIndex = FirstNewWeaponSet + 1;
        internal const int SetCount = FirstNewWeaponSet + 3;
        private const string AnchorPrefix = "SHGT_CargoMount_";
        private const string AryxBombKey = "aryx_glidebomb400_single_internal";
        private static readonly string[] AryxCargoKeys =
        {
            "Aryx_ADLT_01x1", "Aryx_FRCV_Artillery_x1", "Aryx_CRVL_1_Recon_x1", "Aryx_CRVL_1_Mortar_x1",
            "Aryx_MC260_AAGunContainerx1", "Aryx_MC260_R9SAMLauncherx1", "Aryx_IRSAM_Turret_x1",
            "Aryx_HeavyCEV_x1", "Aryx_MC260_MunitionsContainer_50T_x1", "Aryx_MC260_HLT-M",
            "Aryx_MC260_FireControl", "MC260_RadarContainerx1", "MC260_SAMTurret1x1",
            "Aryx_MC260_Type12_x1"
        };
        private static readonly CultureInfo StorageCulture = CultureInfo.InvariantCulture;
        private static readonly IReadOnlyList<SpatialCargoLoad> Empty = Array.Empty<SpatialCargoLoad>();
        private static readonly ConditionalWeakTable<Aircraft, Layout> AircraftLayouts =
            new ConditionalWeakTable<Aircraft, Layout>();
        private static readonly ConditionalWeakTable<Loadout, Layout> LoadoutLayouts =
            new ConditionalWeakTable<Loadout, Layout>();
        private static readonly ConditionalWeakTable<WeaponManager, AnchorSet> AnchorSets =
            new ConditionalWeakTable<WeaponManager, AnchorSet>();
        private static readonly AccessTools.FieldRef<LoadoutSelector, List<WeaponSelector>> SelectorControls =
            AccessTools.FieldRefAccess<LoadoutSelector, List<WeaponSelector>>("weaponSelectors");
        private static readonly AccessTools.FieldRef<LoadoutSelector, Aircraft> SelectorAircraft =
            AccessTools.FieldRefAccess<LoadoutSelector, Aircraft>("aircraft");
        private static readonly AccessTools.FieldRef<Weapon, Hardpoint> MountedHardpoint =
            AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
        private static readonly Action<LoadoutSelector, bool> UpdateWeapons =
            AccessTools.MethodDelegate<Action<LoadoutSelector, bool>>(
                AccessTools.Method(typeof(LoadoutSelector), "UpdateWeapons", new[] { typeof(bool) }));
        private static ConfigEntry<string> savedLayout;
        // If a provider is missing, an explicit Apply affects this session only.
        // Never persist the shortened layout on top of the full one.
        private static string temporarySource, temporaryMissing, temporaryLayout;
        private static readonly ConditionalWeakTable<Aircraft, string> RestoreNotes = new ConditionalWeakTable<Aircraft, string>();
        internal static string RestoreNotice(Aircraft aircraft) =>
            aircraft != null && RestoreNotes.TryGetValue(aircraft, out var note) ? note : null;
        private static ManualLogSource log;
        private static SpawnRequest pending;

        private sealed class Layout
        {
            internal readonly IReadOnlyList<SpatialCargoLoad> Loads;

            internal Layout(IEnumerable<SpatialCargoLoad> loads)
            {
                // A mount whose lateral path intersects another mount is aft of it
                // only if its rear edge is farther aft. Load it first for ramp release.
                Loads = Array.AsReadOnly(SuperheavySpatialCargoPlan.InReleaseOrder(loads).ToArray());
            }

            internal WeaponMount MountAt(int ordinal) => ordinal < Loads.Count ? Loads[ordinal].Mount : null;
        }

        private sealed class AnchorSet
        {
            internal readonly Transform[] Anchors;
            internal readonly Vector3[] Defaults;

            internal AnchorSet(Transform[] anchors)
            {
                Anchors = anchors;
                Defaults = anchors.Select(anchor => anchor.localPosition).ToArray();
            }

            internal void Apply(Layout layout)
            {
                for (int i = 0; i < Anchors.Length; i++)
                    Anchors[i].localPosition = layout != null && i < layout.Loads.Count
                        ? SuperheavySpatialCargoPlan.GetAnchor(layout.Loads[i])
                        : Defaults[i];
            }
        }

        private sealed class SpawnRequest
        {
            internal Airbase Airbase;
            internal Player Player;
            internal WeaponMount[] Weapons;
            internal Layout Layout;
            internal float Expires;
        }

        [HarmonyPatch]
        private static class SoloLoadoutCapacityPatch
        {
            private const string LoadoutType = "NuclearOption.SavedMission.Loadout";

            private static IEnumerable<MethodBase> TargetMethods()
            {
                Type codec = typeof(Loadout).Assembly.GetType("NuclearOption.SavedMission.LoadoutWriters", true);
                yield return AccessTools.DeclaredMethod(codec, "WriteLoadout");
                yield return AccessTools.DeclaredMethod(codec, "ReadLoadout");
            }

            // The encyclopedia also serializes the Courier's 19 slots through
            // a local server. Remote sessions retain their existing limit.
            private static int Capacity() => GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Editor || GameManager.gameState == GameState.Encyclopedia
                ? Math.Max(SetCount, SuperheavySpatialWeaponsRuntime.ArmsSetCount) : FirstNewWeaponSet;

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                var code = instructions.ToList();
                int index = code.FindIndex(instruction => instruction.opcode == OpCodes.Call &&
                    instruction.operand is MethodInfo method &&
                    (method.Name=="WriteList"||method.Name=="ReadList") && method.IsGenericMethod && method.GetGenericArguments()[0]==typeof(Loadout.Mount));
                if (index < 1 || !code[index - 1].LoadsConstant(FirstNewWeaponSet))
                    throw new InvalidOperationException("The native loadout codec limit has changed.");

                // Solo uses the same patched codec at both ends of the local session.
                // The stock network format remains intact for remote sessions.
                code[index - 1].opcode = OpCodes.Call;
                code[index - 1].operand = AccessTools.DeclaredMethod(typeof(SoloLoadoutCapacityPatch), nameof(Capacity));
                return code;
            }
        }
        internal static void Install(Harmony harmony, ManualLogSource logger, ConfigFile config)
        {
            log = logger;
             harmony.CreateClassProcessor(typeof(SoloLoadoutCapacityPatch)).Patch();
             harmony.Patch(AccessTools.Method(typeof(global::Japensou.NuclearOption.Type12Retro.Type12RetroKitPlugin),"Loaded"),
                 prefix:new HarmonyMethod(typeof(SuperheavySpatialCargoRuntime),nameof(NativeBay)){priority=Priority.First});
             harmony.CreateClassProcessor(typeof(NativeSelectors)).Patch();
             retro=config.Bind("Cargo","Retro landing",false,"Use retrojets for vehicle drops from the Courier in solo play.");
             CourierManifest.Setup(config);
             foreach(var patch in new[]{ typeof(CourierManifest.Restore),typeof(CourierManifest.Pack),typeof(CourierManifest.Clear),
                 typeof(CourierManifest.Center),typeof(CourierManifest.Next),typeof(CourierManifest.Drop),typeof(DeliveryPanel)})
                 harmony.CreateClassProcessor(patch).Patch();
             harmony.CreateClassProcessor(typeof(DeliveryArm)).Patch();
             var mover=typeof(CarriedUnit).GetNestedTypes(BindingFlags.NonPublic|BindingFlags.Public)
                 .FirstOrDefault(t=>t.Name.StartsWith("<Deploy>d__",StringComparison.Ordinal));
             var step=mover?.GetMethod("MoveNext",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
             if(step!=null)harmony.Patch(step,transpiler:new HarmonyMethod(typeof(SuperheavySpatialCargoRuntime),nameof(DeckTravel)));
             else log.LogWarning("Courier ramp: native deployment used (unknown deployment state).");
             harmony.CreateClassProcessor(typeof(DeliveryMass)).Patch();
              harmony.CreateClassProcessor(typeof(IncludeKit)).Patch();
              harmony.CreateClassProcessor(typeof(WeightLabel)).Patch();
              harmony.CreateClassProcessor(typeof(KitCapacity)).Patch();
         }
 
         internal static ConfigEntry<bool> retro;
         // Advance only the two time steps of the on-deck integration. Changing just
         // acceleration or cargoSpeed would also alter inherited velocity on release.
         static float RampStep(float dt,CarriedUnit load,bool airborne){
             if(!airborne||GameManager.gameState!=GameState.SinglePlayer||!load||
                 !load.TryGetComponent<KitWeight>(out var kit)||!kit.part||!IsDeck(kit.part.parentUnit as Aircraft))return dt;
             return dt+Mathf.Min(dt*.25f,.006f);
         }
         static IEnumerable<CodeInstruction> DeckTravel(IEnumerable<CodeInstruction> instructions,MethodBase __originalMethod){
             var code=instructions.ToList();
             var fields=__originalMethod.DeclaringType.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic);
             var owner=fields.FirstOrDefault(f=>f.FieldType==typeof(CarriedUnit));
             var airborne=fields.FirstOrDefault(f=>f.Name.StartsWith("<airdrop>")&&f.FieldType==typeof(bool));
             var dt=AccessTools.PropertyGetter(typeof(Time),"deltaTime");
             var offsets=new List<int>();
             for(int i=1;i<code.Count;i++)if(code[i].Calls(dt)&&code[i-1].operand is FieldInfo speed&&
                 speed.Name.StartsWith("<cargoSpeed>"))offsets.Add(i);
             if(owner==null||airborne==null||offsets.Count!=2){
                 log.LogWarning("Courier ramp: unrecognized motion, using stock travel.");return code;
             }
             for(int i=1;i>=0;i--)code.InsertRange(offsets[i]+1,new[]{
                 new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldfld,owner),
                 new CodeInstruction(OpCodes.Ldarg_0),new CodeInstruction(OpCodes.Ldfld,airborne),
                 new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(SuperheavySpatialCargoRuntime),nameof(RampStep)))});
             log.LogInfo("Courier ramp: matched two native on-deck integration steps.");return code;
         }
         static bool IsDeck(Aircraft a)=>a&&a.definition&&a.definition.jsonKey=="jp_superheavy_ground_test";
         [HarmonyPatch(typeof(CargoManagerUI),nameof(CargoManagerUI.Initialize))]
         static class DeliveryPanel
         {
             static void Postfix(CargoManagerUI __instance,UnitCargo __0, Airbase __1)
             {
                 var panel=__instance.GetComponent<CourierOrganizer>();
                 if(panel)panel.CloseView();
                 if(!__0||!IsDeck(__0.GetAircraft())||
                    (GameManager.gameState!=GameState.SinglePlayer && GameManager.gameState!=GameState.Editor))return;
                 if(!panel)panel=__instance.gameObject.AddComponent<CourierOrganizer>();
                 try{panel.Open(__instance,__0,__1);}
                 catch(Exception ex){panel.CloseView();log.LogError("Courier organizer initialization failed: "+ex);}
             }
         }
         [HarmonyPatch(typeof(GroundVehicle),nameof(GroundVehicle.RpcAirdrop))]
         static class DeliveryArm
         {
             static void Prefix(GroundVehicle __instance, Unit __0)
             {
                 if(GameManager.gameState!=GameState.SinglePlayer||!IsDeck(__0 as Aircraft)||__instance.definition.mass<=0)return;
                 var cargo=__0.weaponStations.SelectMany(s=>s.Weapons).OfType<UnitCargo>().FirstOrDefault();
                 var deploying=cargo?AccessTools.Field(typeof(UnitCargo),"currentlyDeployingUnit").GetValue(cargo) as CarriedUnit:null;
                 var tag=deploying?deploying.GetComponent<KitWeight>():null;
                 if(!(tag?tag.retro:retro.Value))return;
                 var kit=__instance.GetComponent<global::Japensou.NuclearOption.Type12Retro.RetroLandingController>()??
                     __instance.gameObject.AddComponent<global::Japensou.NuclearOption.Type12Retro.RetroLandingController>();
                 kit.ArmNative(__instance);
             }
         }
         internal static float Kit(UnitDefinition unit) =>
              unit is VehicleDefinition&&unit.mass>0?global::Japensou.NuclearOption.Type12Retro.RetroLandingController.NativeKitMass(unit):0;
 
          sealed class KitWeight : MonoBehaviour
          {
              internal bool retro; internal UnitPart part;
              internal float mass;
              internal void Apply(float next)
              {
                  if(part&&mass!=next)part.ModifyMass(next-mass);
                  mass=next;
              }
              void OnDisable()=>Apply(0);
          }
 
          [HarmonyPatch(typeof(CarriedUnit),nameof(CarriedUnit.Initialize))]
          static class IncludeKit
          {
              static void Postfix(CarriedUnit __instance,UnitDefinition __0,UnitPart __1,UnitCargo __2)
              {
                  if((GameManager.gameState!=GameState.SinglePlayer&&GameManager.gameState!=GameState.Editor)||!__1||!IsDeck(__1.parentUnit as Aircraft)||!(__0 is VehicleDefinition))return;
                  var marker=__instance.gameObject.AddComponent<KitWeight>();marker.part=__1;
                  marker.retro=CourierManifest.KitFor(__2);if(marker.retro)marker.Apply(Kit(__0));
              }
          }
 
          [HarmonyPatch(typeof(UnitCargo),nameof(UnitCargo.GetMass))]
          static class DeliveryMass
          {
              static void Postfix(UnitPart ___part,List<CarriedUnit> ___carriedUnits,ref float __result)
              {
                  if(!___part||!IsDeck(___part.parentUnit as Aircraft)||___carriedUnits==null)return;
                  foreach(var unit in ___carriedUnits)if(unit&&unit.TryGetComponent<KitWeight>(out var marker))__result+=marker.mass;
              }
          }
          [HarmonyPatch(typeof(UnitCargo),nameof(UnitCargo.TryAddUnit))]
          static class KitCapacity
          {
              static bool Prefix(UnitCargo __instance,UnitPart ___part,UnitDefinition __0)
              {
                  if(CourierManifest.Custom(__instance)||!retro.Value||GameManager.gameState!=GameState.SinglePlayer||!___part||!IsDeck(___part.parentUnit as Aircraft))return true;
                  return __instance.GetMass()+__0.mass+Kit(__0)<=__instance.CargoLimits.massLimit;
              }
          }
          [HarmonyPatch(typeof(CargoManagerUI),nameof(CargoManagerUI.DisplayCargo))]
          static class WeightLabel
          {
              static void Postfix(UnitCargo ___unitCargo,TMPro.TMP_Text ___weightReading)
              {
                  if(___unitCargo&&IsDeck(___unitCargo.GetAircraft())&&GameManager.gameState==GameState.SinglePlayer)
                      ___weightReading.text=global::UnitConverter.WeightReading(___unitCargo.GetMass())+" / "+global::UnitConverter.WeightReading(___unitCargo.CargoLimits.massLimit);
              }
          }
          static void NativeBay(Encyclopedia __0)
         {
             if(!Encyclopedia.WeaponLookup.TryGetValue("UnitCargo",out var stock))return;
             foreach(var d in __0.aircraft){
                 if(!d||d.jsonKey!="jp_superheavy_ground_test"||!d.unitPrefab)continue;
                 var plane=d.unitPrefab.GetComponent<Aircraft>();
                 var sets=plane.weaponManager.hardpointSets;
                 for(int i=0;i<CargoCount;i++){
                     var set=sets[SetIndex(i)];
                     set.weaponOptions.Clear();
                     if(i!=0)
                     {
                         // These positions retain their historical indices but no longer carry
                         // cargo. CheckCargoDoors visits every set, including empty ones. Only
                         // the active bay may command the common ramp or the final empty slot
                         // would immediately close the loaded aircraft's editor preview.
                         foreach(var point in set.hardpoints)
                             if(point.bayDoors!=null)
                                 point.bayDoors=Array.FindAll(point.bayDoors,
                                     door=>!(door is CargoRamp && door && door.name=="SHGT_CargoReleaseGate"));
                         continue;
                     }
                     set.name="Cargo Bay";
                     // 0.35.1 SavedCargoMount.GetWeaponMount starts scanning at index 1.
                     // The native selector filters the empty entry itself.
                     set.weaponOptions.Add(null);
                     set.weaponOptions.Add(stock);
                     set.dimensions=new Vector3(6.10f,4.10f,31.98f);
                     set.massLimit=200000f;
                     var anchor=set.hardpoints[0].transform;
                     anchor.position=plane.transform.TransformPoint(new Vector3(0,4.44f,1.51f));
                     anchor.rotation=plane.transform.rotation;
                 }
                 log.LogInfo("Courier native bay "+stock.jsonKey+" "+sets[0].dimensions);
             }
         }
 
         [HarmonyPatch(typeof(LoadoutSelector),nameof(LoadoutSelector.AssignAircraft))]
         static class NativeSelectors
         {
             static void Postfix(Aircraft ___aircraft,List<WeaponSelector> ___weaponSelectors)
             {
                 if(!___aircraft||___aircraft.definition?.jsonKey!="jp_superheavy_ground_test"||
                     ___weaponSelectors.Count!=___aircraft.weaponManager.hardpointSets.Length)return;
                 for(int i=1;i<CargoCount;i++)___weaponSelectors[SetIndex(i)].gameObject.SetActive(false);
             }
         }
 
         internal static IReadOnlyList<SpatialCargoLoad> GetPlan(Aircraft preview) =>
            preview != null && AircraftLayouts.TryGetValue(preview, out var layout) ? layout.Loads : Empty;

        internal static bool TryGetLoad(Aircraft aircraft, MountedCargo cargo, out SpatialCargoLoad load)
        {
            load = default;
            if (!AircraftLayouts.TryGetValue(aircraft, out var layout) || MountedHardpoint(cargo) is not Hardpoint point)
                return false;
            int index = point.HardpointIndex;
            if (index < 0 || index >= FirstNewWeaponSet ||
                (index >= LegacyCargoCount && index < LegacyCargoCount + DefenseCount))
                return false;
            int ordinal = index < LegacyCargoCount ? index : index - DefenseCount;
            if (ordinal >= layout.Loads.Count)
                return false;
            load = layout.Loads[ordinal];
            return true;
        }

        internal static bool TryApply(LoadoutSelector selector, Aircraft preview,
            IReadOnlyList<SpatialCargoLoad> loads, out string reason)
        {
            if (!SuperheavySpatialCargoPlan.TryValidate(loads, out reason))
                return false;
            return ApplyToPreview(selector, preview, new Layout(loads), true, out reason);
        }

        private static bool ApplyToPreview(LoadoutSelector selector, Aircraft preview, Layout layout,
            bool save, out string reason)
        {
            if (selector == null || !IsCourier(preview) || SelectorAircraft(selector) != preview ||
                !TryGetAnchors(preview.weaponManager, out var anchors) ||
                SelectorControls(selector).Count != SetCount)
            {
                reason = "This Courier does not have the spatial cargo mounts.";
                return false;
            }

            var controls = SelectorControls(selector);
            var previous = new WeaponMount[CargoCount];
            for (int i = 0; i < CargoCount; i++)
                previous[i] = controls[SetIndex(i)].GetValue();

            for (int i = 0; i < CargoCount; i++)
            {
                WeaponMount mount = layout.MountAt(i);
                var control = controls[SetIndex(i)];
                control.SetValue(mount);
                if (control.GetValue() == mount)
                    continue;

                for (int j = 0; j <= i; j++)
                    controls[SetIndex(j)].SetValue(previous[j]);
                reason = $"{mount?.mountName ?? "Cargo"} is unavailable from this airbase.";
                return false;
            }

            AircraftLayouts.TryGetValue(preview, out var oldLayout);
            Bind(preview, layout);
            try
            {
                UpdateWeapons(selector, true);
                if (save)
                {
                    string encoded = Encode(layout);
                    if (RestoreNotice(preview) != null)
                    {
                        // Recheck against the current selector in case the catalog changed.
                        if (!TryReadLayout(preview, savedLayout.Value, out _, out var missing) || missing.Count == 0)
                            throw new InvalidOperationException("The cargo catalog changed. Reopen the Courier loadout.");
                        temporarySource = savedLayout.Value;
                        temporaryMissing = string.Join("|", missing);
                        temporaryLayout = encoded;
                    }
                    else
                    {
                        selector.SaveDefaults();
                        savedLayout.Value = encoded;
                        temporarySource = temporaryMissing = temporaryLayout = null;
                    }
                }
            }
            catch (Exception error)
            {
                Bind(preview, oldLayout);
                anchors.Apply(oldLayout);
                for (int i = 0; i < CargoCount; i++)
                    controls[SetIndex(i)].SetValue(previous[i]);
                UpdateWeapons(selector, true);
                log.LogError(error);
                reason = "The game could not apply this cargo layout.";
                return false;
            }

            reason = null;
            return true;
        }

        private static int SetIndex(int ordinal) => ordinal < LegacyCargoCount ? ordinal : ordinal + DefenseCount;

        private static bool IsFrontOnly(WeaponMount mount)
        {
            if (mount == null)
                return false;
            switch (SuperheavySpatialCargoPlan.SourceCargoKey(mount.jsonKey))
            {
                case "jp_superheavy_cargo_hlt-m":
                case "jp_superheavy_cargo_hlt-ft":
                case "jp_superheavy_cargo_hlt-mart":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsCourier(Aircraft aircraft) =>
            GameManager.gameState == GameState.SinglePlayer && aircraft != null && IsCourier(aircraft.definition);

        private static bool IsCourier(AircraftDefinition definition) =>
            definition != null && definition.jsonKey == SuperheavyGroundPhysicsPlugin.AircraftKey;

        private static void AddAryxCargoOptions(WeaponManager manager, IDictionary<string, WeaponMount> mounts)
        {
            if (mounts == null || !TryGetAnchors(manager, out _))
                return;

            foreach (string key in AryxCargoKeys)
            {
                if (!mounts.TryGetValue(key, out var mount) ||
                    !SuperheavySpatialCargoPlan.TryMeasure(mount, out var item))
                    continue;

                var centered = new SpatialCargoLoad(mount, item, SuperheavySpatialCargoPlan.CenterlineX(mount),
                    SuperheavyCargoPacking.EndClearance);
                if (!SuperheavySpatialCargoPlan.TryValidate(new[] { centered }, out _))
                    continue;

                // Use the registered mount so Solo loadout serialization, the
                // native vehicle definition and the addon's scripts share its ID.
                for (int i = 0; i < CargoCount; i++)
                {
                    var options = manager.hardpointSets[SetIndex(i)].weaponOptions;
                    if (options != null && !options.Contains(mount))
                        options.Add(mount);
                }
            }
        }

        private static void AddAryxBombOption(WeaponManager manager)
        {
            if (manager == null || manager.hardpointSets?.Length != SetCount ||
                manager.hardpointSets[BombBaySetIndex] is not HardpointSet bay ||
                bay.hardpoints == null || bay.hardpoints.Count < 2 || bay.hardpoints[0]?.transform == null ||
                bay.hardpoints[0].transform.name != "SHGT_BombBayRail_1" ||
                bay.weaponOptions == null || Encyclopedia.WeaponLookup == null ||
                !Encyclopedia.WeaponLookup.TryGetValue(AryxBombKey, out var mount) || mount == null ||
                mount.prefab == null || mount.info == null || !mount.info.useWeaponDoors || mount.ammo != 1 ||
                bay.weaponOptions.Contains(mount))
                return;

            SuperheavyMountedStores.RestoreOptionalBomb(mount, log);
            bay.weaponOptions.Add(mount);
        }

        [HarmonyPatch(typeof(global::Japensou.NuclearOption.Type12Retro.Type12RetroKitPlugin),"CourierCargoOptions")]
         static class RestoreCargo
         {
             static void Prefix()
             {
                 if(!Encyclopedia.i)return;
                 foreach(var d in Encyclopedia.i.aircraft)
                     if(d&&d.jsonKey=="jp_superheavy_ground_test"&&d.unitPrefab)
                         SuperheavyQolStores.RestoreRails(d.unitPrefab.GetComponent<Aircraft>().weaponManager,SetIndex,CargoCount,log);
             }
         }
 
         private static void PrepareOptionalStores(WeaponManager manager)
        {
            if (!TryGetAnchors(manager, out _))
                return;
            SuperheavyQolStores.AddGroundUnitsCargo(manager, SetIndex, CargoCount, log);
            AddAryxBombOption(manager);
            SuperheavyQolStores.Populate(manager, BombBaySetIndex, SetIndex, CargoCount, log);
            SuperheavyCargoIcons.Populate(manager);
        }

        private static void Bind(Aircraft aircraft, Layout layout)
        {
            AircraftLayouts.Remove(aircraft);
            if (layout != null)
                AircraftLayouts.Add(aircraft, layout);
        }

        private static bool TryGetAnchors(WeaponManager manager, out AnchorSet anchors)
        {
            anchors = null;
            if (manager == null || manager.hardpointSets?.Length != SetCount)
                return false;
            if (AnchorSets.TryGetValue(manager, out anchors))
                return true;

            var transforms = new Transform[CargoCount];
            for (int i = 0; i < CargoCount; i++)
            {
                var points = manager.hardpointSets[SetIndex(i)]?.hardpoints;
                if (points == null || points.Count != 1 || points[0] == null || points[0].transform == null ||
                    points[0].transform.name != AnchorPrefix + i || points[0].HardpointIndex != SetIndex(i))
                    return false;
                transforms[i] = points[0].transform;
            }

            anchors = new AnchorSet(transforms);
            AnchorSets.Add(manager, anchors);
            return true;
        }

        private static bool Matches(Loadout loadout, Layout layout)
        {
            if (loadout?.CourierWeapons() == null)
                return false;
            for (int i = 0; i < CargoCount; i++)
            {
                int index = SetIndex(i);
                var mount = index < loadout.CourierWeapons().Count ? loadout.CourierWeapons()[index] : null;
                if (mount != layout.MountAt(i))
                    return false;
            }
            return true;
        }

        private static string Encode(Layout layout) => "2" + string.Concat(layout.Loads.Select(load =>
            "|" + Uri.EscapeDataString(load.Mount.jsonKey) + "," + load.X.ToString("R", StorageCulture) +
            "," + load.Y.ToString("R", StorageCulture)));

        private static bool TryRestore(Aircraft aircraft, out Layout layout)
        {
            return TryRestoreAvailable(aircraft, out layout, out _);
        }

        private static bool TryRestoreAvailable(Aircraft aircraft, out Layout layout, out string notice)
        {
            notice = null;
            if (!TryReadLayout(aircraft, savedLayout.Value, out layout, out var missing)) return false;
            if (missing.Count == 0) return true;
            string first = missing[0].Replace("JP_RDK_", "").Replace(SuperheavyQolStores.GroundUnitsCargoPrefix, "");
            string more = missing.Count == 1 ? "" : $" (+{missing.Count - 1})";
            notice = $"Unavailable cargo: {first}{more}. Your saved plan is intact. Apply changes for this session only.";
            if (temporarySource == savedLayout.Value && temporaryMissing == string.Join("|", missing) &&
                TryReadLayout(aircraft, temporaryLayout, out var temporary, out var unavailable) && unavailable.Count == 0)
                layout = temporary;
            return true;
        }

        // Native saved loadouts may leave null slots when an optional mod is absent.
        // Match the remaining cargo in order, without changing IDs or re-packing positions.
        private static bool RestoreSlotGaps(Aircraft aircraft, Loadout loadout, Dictionary<int, object> positions)
        {
            if (GameManager.gameState != GameState.SinglePlayer || loadout?.CourierWeapons() == null ||
                !TryRestoreAvailable(aircraft, out var layout, out var notice) || notice == null)
                return false;
            int next = 0;
            for (int i = 0; i < CargoCount; i++)
            {
                int slot = SetIndex(i);
                if (slot >= loadout.CourierWeapons().Count) break;
                var mount = loadout.CourierWeapons()[slot];
                if (mount == null) continue;
                if (mount != layout.MountAt(next)) return false;
                positions.Add(slot, layout.Loads[next++]);
            }
            return next > 0 && next == layout.Loads.Count;
        }

        private static bool TryReadLayout(Aircraft aircraft, string encoded, out Layout layout, out List<string> missing)
        {
            layout = null;
            missing = new List<string>();
            if (string.IsNullOrEmpty(encoded)) return false;
            string[] data = encoded.Split('|');
            bool legacy = data[0] == "1";
            if (!legacy && data[0] != "2")
                return false;
            if (data.Length > CargoCount + 1)
            {
                log.LogWarning($"The saved Courier layout contains {data.Length - 1} loads. " +
                    $"The Courier has {CargoCount} cargo positions. The saved layout was kept.");
                return false;
            }

            var loads = new List<SpatialCargoLoad>();
            var catalog = aircraft.weaponManager.hardpointSets[SetIndex(CargoCount - 1)].weaponOptions;
            for (int i = 1; i < data.Length; i++)
            {
                string[] fields = data[i].Split(',');
                if (fields.Length != 3 ||
                    !float.TryParse(fields[1], NumberStyles.Float, StorageCulture, out float x) ||
                    !float.TryParse(fields[2], NumberStyles.Float, StorageCulture, out float y))
                    return false;
                string key = SuperheavyQolStores.RestoreGroundUnitsCargoKey(Uri.UnescapeDataString(fields[0]));
                var mount = catalog.FirstOrDefault(candidate => candidate != null && candidate.jsonKey == key);
                // Older Courier layouts stored unmodified ground cargo. The
                // selectable catalog now prefers its Retro Kit counterpart.
                if (mount == null && !key.StartsWith("JP_RDK_", StringComparison.Ordinal))
                    mount = catalog.FirstOrDefault(candidate => candidate != null && candidate.jsonKey == "JP_RDK_" + key);
                if (string.IsNullOrEmpty(key) || float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y))
                    return false;
                if (mount == null || !SuperheavySpatialCargoPlan.TryMeasure(mount, out var item))
                {
                    missing.Add(key);
                    continue;
                }
                var position = legacy ? SuperheavySpatialCargoPlan.MigrateLegacyPosition(mount, x, y) : new Vector2(x, y);
                loads.Add(new SpatialCargoLoad(mount, item, position.x, position.y));
            }

            if (!SuperheavySpatialCargoPlan.TryValidate(loads, out _))
                return false;
            layout = new Layout(loads);
            return true;
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft))]
        private static class RestorePreviewPatch
        {
            private static void Prefix(Aircraft __0)
            {
                if (IsCourier(__0))
                {
                    AddAryxCargoOptions(__0.weaponManager, Encyclopedia.WeaponLookup);
                    PrepareOptionalStores(__0.weaponManager);
                }
            }

            [HarmonyPriority(Priority.First)]
            private static void Postfix(LoadoutSelector __instance, Aircraft __0)
            {
                if (__0 == null || !IsCourier(__0.definition) || !TryGetAnchors(__0.weaponManager, out _))
                    return;

                if (GameManager.gameState == GameState.SinglePlayer)
                {
                    RestoreNotes.Remove(__0);
                    if (TryRestoreAvailable(__0, out var layout, out var notice))
                    {
                        if (notice != null)
                        {
                            RestoreNotes.Add(__0, notice);
                            log.LogWarning(notice);
                        }
                        if (!ApplyToPreview(__instance, __0, layout, false, out string reason))
                            log.LogWarning($"Could not restore the saved Courier cargo layout: {reason}");
                    }
                    return;
                }

                var controls = SelectorControls(__instance);
                if (controls.Count != SetCount)
                    return;
                bool changed = false;
                for (int i = LegacyCargoCount; i < CargoCount; i++)
                {
                    var control = controls[SetIndex(i)];
                    control.gameObject.SetActive(false);
                    if (control.GetValue() == null)
                        continue;
                    control.SetValue(null);
                    changed = true;
                }
                if (changed)
                    UpdateWeapons(__instance, true);
            }
        }

        [HarmonyPatch(typeof(WeaponChecker), nameof(WeaponChecker.VetLoadout))]
        private static class PrepareBayForValidationPatch
        {
            private static void Prefix(AircraftDefinition __0)
            {
                if (GameManager.gameState == GameState.SinglePlayer && IsCourier(__0) &&
                    __0.unitPrefab != null && __0.unitPrefab.TryGetComponent<Aircraft>(out var aircraft))
                    PrepareOptionalStores(aircraft.weaponManager);
            }
        }

        [HarmonyPatch(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) })]
        private static class PrepareBayForSavedLoadoutPatch
        {
            private static void Prefix(WeaponManager __0)
            {
                if (GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Editor)
                    PrepareOptionalStores(__0);
            }
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.GenerateLoadoutFromDropdowns))]
        private static class StampLoadoutPatch
        {
            private static void Postfix(Aircraft ___aircraft, Loadout __result)
            {
                if (IsCourier(___aircraft) && AircraftLayouts.TryGetValue(___aircraft, out var layout) &&
                    Matches(__result, layout))
                    LoadoutLayouts.GetValue(__result, _ => layout);
            }
        }

        [HarmonyPatch(typeof(Spawner), nameof(Spawner.RequestSpawnAtAirbase))]
        private static class CaptureSpawnRequestPatch
        {
            private static void Prefix(Airbase __0, AircraftDefinition __1, Loadout __3)
            {
                if (GameManager.gameState != GameState.SinglePlayer || !IsCourier(__1) || __3 == null ||
                    !LoadoutLayouts.TryGetValue(__3, out var layout) ||
                    !GameManager.GetLocalPlayer(out Player player))
                    return;

                pending = new SpawnRequest
                {
                    Airbase = __0,
                    Player = player,
                    Weapons = __3.CourierWeapons().ToArray(),
                    Layout = layout,
                    Expires = Time.realtimeSinceStartup + 30f
                };
            }
        }

        [HarmonyPatch(typeof(Spawner), "TrySpawnAircraft",
            new[] { typeof(Airbase), typeof(AircraftDefinition), typeof(LiveryKey), typeof(Loadout),
                typeof(float), typeof(INetworkPlayer) })]
        private static class ReceiveSpawnRequestPatch
        {
            private static void Prefix(Airbase __0, AircraftDefinition __1, Loadout __3, INetworkPlayer __5)
            {
                var request = pending;
                if (request == null || GameManager.gameState != GameState.SinglePlayer || !IsCourier(__1) ||
                    request.Airbase != __0 || Time.realtimeSinceStartup > request.Expires ||
                    !PlayerHelper.TryGetPlayer(__5, out Player player) || request.Player != player ||
                    __3?.CourierWeapons() == null || !request.Weapons.SequenceEqual(__3.CourierWeapons()))
                    return;

                // Mirage may deserialize a different Loadout object. The server-side
                // object is preserved through the native hangar door queue and spawn.
                LoadoutLayouts.GetValue(__3, _ => request.Layout);
                pending = null;
            }
        }

        [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons))]
        private static class ApplyAnchorsPatch
        {
            private static void Prefix(WeaponManager __instance, Aircraft ___aircraft)
            {
                if (___aircraft == null || !IsCourier(___aircraft.definition) || !TryGetAnchors(__instance, out var anchors))
                    return;

                Loadout nativeLoadout = ___aircraft.loadout;
                Layout layout = null;
                if (GameManager.gameState == GameState.SinglePlayer)
                {
                    if (!AircraftLayouts.TryGetValue(___aircraft, out layout) && nativeLoadout != null &&
                        LoadoutLayouts.TryGetValue(nativeLoadout, out layout) && Matches(nativeLoadout, layout))
                        Bind(___aircraft, layout);
                    if (layout != null && !Matches(nativeLoadout, layout))
                    {
                        Bind(___aircraft, null);
                        layout = null;
                    }
                }
                anchors.Apply(layout);
                if (nativeLoadout?.CourierWeapons() != null)
                {
                    for (int i = 0; i < nativeLoadout.CourierWeapons().Count; i++)
                    {
                        var mount = nativeLoadout.CourierWeapons()[i];
                        if (mount == null || !mount.Cargo)
                            continue;
                        string sourceKey = SuperheavySpatialCargoPlan.SourceCargoKey(mount.jsonKey);
                        bool legacyBay = i < LegacyCargoCount && !(i < 2 && IsFrontOnly(mount)) &&
                            !AryxCargoKeys.Contains(sourceKey) && !SuperheavyQolStores.IsOptionalCargo(sourceKey);
                        if (i < FirstNewWeaponSet && (layout != null || legacyBay))
                            continue;

                        // Reject cargo from retired virtual slots in older saves.
                        nativeLoadout.CourierWeapons()[i] = null;
                        log.LogWarning("Skipped a Courier spatial cargo mount without a matching layout.");
                    }
                }
            }
        }
    }
}

internal static class CourierLoadoutAccess {
    internal static CourierMountView CourierWeapons(this NuclearOption.SavedMission.Loadout load)=>new CourierMountView(load);
    internal static string CargoKey(this NuclearOption.SavedMission.SavedMount m)=>(m as NuclearOption.SavedMission.SavedWeaponMount)?.Key;
}
internal sealed class CourierMountView : System.Collections.Generic.IReadOnlyList<WeaponMount>{
    private readonly NuclearOption.SavedMission.Loadout load;
    internal CourierMountView(NuclearOption.SavedMission.Loadout l){load=l;}
    public int Count=>load.mounts.Count;
    public WeaponMount this[int i]{get=>load.mounts[i].WeaponMount;set{if(load.mounts[i].WeaponMount!=value)load.mounts[i]=NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(value);}}
    public void Add(WeaponMount m)=>load.mounts.Add(NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(m));
    public void AddRange(System.Collections.Generic.IEnumerable<WeaponMount> ms){foreach(var m in ms)Add(m);}
    public System.Collections.Generic.IEnumerator<WeaponMount> GetEnumerator(){foreach(var m in load.mounts)yield return m.WeaponMount;}
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
}
