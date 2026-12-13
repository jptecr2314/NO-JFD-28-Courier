using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // 25/11/2026 (owner, "Eu quero que o Manage Cargo funcione pra tudo relacionado ao JFD", "Faz os 2 logo"): the
    // family cargo organizer (free placement on the deck) existed only in the Solo hangar. Runtime only, family DLLs
    // frozen; the family's own organizer UI, plan validation, Layout and anchors are reused by reflection.
    //  - Mission editor: the aircraft loadout panel of a Courier gets the same "Manage Cargo" button; the 12 cargo
    //    cards go behind it. The plan is stored in the mission file inside each cargo slot's mount key
    //    ("<key>~shgt@x,y"), the only per-slot text the mission format keeps; GetWeaponMount strips it.
    //  - Any session: a loadout created from such keys carries its plan, and when the family's SpawnWeapons prefix
    //    (Solo only) does not bind it, the plan is bound here and the anchors moved, so the cargo is not discarded.
    internal static class CourierCargoEverywhere
    {
        private static readonly Func<string, string> NormalizeGroundUnitsKey =
            GroundUnitsKeyNormalizer();

        private static Func<string, string> GroundUnitsKeyNormalizer()
        {
            var stores = CurrentAirframeCompatibility.Family("SuperheavyQolStores");
            var method = stores == null ? null : AccessTools.Method(stores, "RestoreGroundUnitsCargoKey");
            return method == null ? key => key : AccessTools.MethodDelegate<Func<string, string>>(method);
        }

        internal const string Marker = "~shgt@";
        private const int LegacyCargo = 3, Defense = 4, Cargo = 12, Sets = 19;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---- family handles ------------------------------------------------------------------------------------
        private static Type runtimeT, planT, loadT, layoutT, menuT;
        private static object aircraftLayouts, loadoutLayouts;
        private static MethodInfo cwtTryGet, cwtRemove, cwtAdd, bind, tryGetAnchors, anchorApply, tryMeasure, tryValidate,
            buildOrganizer, findCargo, tryFindSpot;
        private static FieldInfo layoutLoads, loadMount, loadX, loadY;
        private static ConstructorInfo layoutCtor, loadCtor;
        private static bool ready;

        internal static void Install(Harmony h)
        {
            const string ns = "Japensou.NuclearOption.Superheavy.";
            runtimeT = AccessTools.TypeByName(ns + "SuperheavySpatialCargoRuntime");
            planT = AccessTools.TypeByName(ns + "SuperheavySpatialCargoPlan");
            loadT = AccessTools.TypeByName(ns + "SpatialCargoLoad");
            menuT = AccessTools.TypeByName(ns + "SuperheavyCargoOrganizerMenu");
            layoutT = runtimeT?.GetNestedType("Layout", BindingFlags.NonPublic);
            var anchorT = runtimeT?.GetNestedType("AnchorSet", BindingFlags.NonPublic);
            if (runtimeT == null || planT == null || loadT == null || menuT == null || layoutT == null || anchorT == null)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo organizer (editor/network): family types not found; not installed.");
                return;
            }
            aircraftLayouts = AccessTools.Field(runtimeT, "AircraftLayouts").GetValue(null);
            loadoutLayouts = AccessTools.Field(runtimeT, "LoadoutLayouts").GetValue(null);
            var cwtA = aircraftLayouts.GetType();
            cwtTryGet = AccessTools.Method(cwtA, "TryGetValue");
            cwtRemove = AccessTools.Method(cwtA, "Remove");
            cwtAdd = AccessTools.Method(cwtA, "Add");
            bind = AccessTools.Method(runtimeT, "Bind");
            tryGetAnchors = AccessTools.Method(runtimeT, "TryGetAnchors");
            anchorApply = AccessTools.Method(anchorT, "Apply");
            tryMeasure = AccessTools.Method(planT, "TryMeasure");
            tryValidate = AccessTools.Method(planT, "TryValidate");
            tryFindSpot = AccessTools.Method(planT, "TryFindSpot");
            buildOrganizer = AccessTools.Method(menuT, "BuildOrganizer");
            findCargo = AccessTools.Method(menuT, "FindCargoSelectors");
            layoutLoads = AccessTools.Field(layoutT, "Loads");
            loadMount = AccessTools.Field(loadT, "Mount");
            loadX = AccessTools.Field(loadT, "X");
            loadY = AccessTools.Field(loadT, "Y");
            layoutCtor = AccessTools.FirstConstructor(layoutT, c => c.GetParameters().Length == 1);
            loadCtor = AccessTools.FirstConstructor(loadT, c => c.GetParameters().Length == 4);
            ready = new object[] { cwtTryGet, cwtRemove, cwtAdd, bind, tryGetAnchors, anchorApply, tryMeasure, tryValidate,
                buildOrganizer, findCargo, tryFindSpot, layoutLoads, loadMount, loadX, loadY, layoutCtor, loadCtor }.All(x => x != null);
            if (!ready)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo organizer (editor/network): family members not found; not installed.");
                return;
            }

            var selected = typeof(SavedLoadout.SelectedMount);
            h.Patch(AccessTools.Method(selected, "GetWeaponMount", new[] { typeof(HardpointSet) }),
                prefix: new HarmonyMethod(typeof(CourierCargoEverywhere), nameof(StripMarker)));
            h.Patch(AccessTools.Method(typeof(SavedLoadout), nameof(SavedLoadout.CreateLoadout), new[] { typeof(WeaponManager) }),
                postfix: new HarmonyMethod(typeof(CourierCargoEverywhere), nameof(AfterCreateLoadout)));
            var spawn = AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.SpawnWeapons));
            h.Patch(spawn, prefix: new HarmonyMethod(AccessTools.Method(typeof(CourierCargoEverywhere), nameof(BeforeFamilySpawn))) { priority = Priority.First });
            h.Patch(spawn, prefix: new HarmonyMethod(AccessTools.Method(typeof(CourierCargoEverywhere), nameof(AfterFamilySpawn))) { priority = Priority.Last });
            h.Patch(AccessTools.Method(runtimeT, "TryApply"),
                prefix: new HarmonyMethod(typeof(CourierCargoEverywhere), nameof(EditorApply)));
            var options = AccessTools.TypeByName("NuclearOption.MissionEditorScripts.AircraftOptions");
            if (options != null)
            {
                // SetupWeaponOptions fills a new unit's defaults itself and then rebuilds: place before every rebuild
                h.Patch(AccessTools.Method(options, "RebuildAircraftLoadout"),
                    prefix: new HarmonyMethod(typeof(CourierCargoEverywhere), nameof(BeforeEditorRebuild)));
                h.Patch(AccessTools.Method(options, "SetupWeaponOptions"),
                    postfix: new HarmonyMethod(typeof(CourierCargoEverywhere), nameof(AfterEditorWeapons)));
            }
        }

        internal static bool IsCourierManager(WeaponManager m) => m != null && m.hardpointSets?.Length == Sets && Anchors(m) != null;
        private static int SetIndex(int ordinal) => ordinal < LegacyCargo ? ordinal : ordinal + Defense;

        // ---- family wrappers -----------------------------------------------------------------------------------
        private static object Anchors(WeaponManager m)
        {
            var args = new object[] { m, null };
            return (bool)tryGetAnchors.Invoke(null, args) ? args[1] : null;
        }

        private static object Get(object table, object key)
        {
            if (key == null) return null;
            // AircraftLayouts and LoadoutLayouts are different closed generic types: resolve on the table itself
            var args = new[] { key, null };
            return (bool)AccessTools.Method(table.GetType(), "TryGetValue").Invoke(table, args) ? args[1] : null;
        }

        private static void Put(object table, object key, object layout)
        {
            var t = table.GetType();
            AccessTools.Method(t, "Remove").Invoke(table, new[] { key });
            if (layout != null) AccessTools.Method(t, "Add").Invoke(table, new[] { key, layout });
        }

        private static object NewLoad(WeaponMount mount, float x, float y)
        {
            var args = new object[] { mount, null };
            if (mount == null || !(bool)tryMeasure.Invoke(null, args)) return null;
            return loadCtor.Invoke(new object[] { mount, args[1], x, y });
        }

        private static IList TypedList(IEnumerable<object> loads)
        {
            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(loadT));
            foreach (var l in loads) list.Add(l);
            return list;
        }

        private static bool Validate(IList loads, out string reason)
        {
            var args = new object[] { loads, null };
            bool ok = (bool)tryValidate.Invoke(null, args);
            reason = args[1] as string;
            return ok;
        }

        private static object NewLayout(IList loads) => layoutCtor.Invoke(new object[] { loads });
        private static IList LayoutLoads(object layout) => (IList)layoutLoads.GetValue(layout);
        private static WeaponMount MountAt(object layout, int i) { var l = LayoutLoads(layout); return i < l.Count ? (WeaponMount)loadMount.GetValue(l[i]) : null; }

        private static bool Matches(IList<WeaponMount> weapons, object layout)
        {
            if (weapons == null) return false;
            for (int i = 0; i < Cargo; i++)
            {
                int index = SetIndex(i);
                var mount = index < weapons.Count ? weapons[index] : null;
                if (mount != MountAt(layout, i)) return false;
            }
            return true;
        }

        internal static object LayoutOf(Aircraft a) => Get(aircraftLayouts, a);
        internal static object LayoutOf(Loadout l) => Get(loadoutLayouts, l);
        internal static void AttachToLoadout(Loadout l, object layout) => Put(loadoutLayouts, l, layout);

        // the plan as text: "<key>~shgt@x,y" per loaded slot, in slot order (empty slots stay empty)
        internal static string EncodeSlot(object load) =>
            ((WeaponMount)loadMount.GetValue(load)).jsonKey + Marker +
            ((float)loadX.GetValue(load)).ToString("R", Inv) + "," + ((float)loadY.GetValue(load)).ToString("R", Inv);

        internal static bool TrySplit(string key, out string bare, out float x, out float y)
        {
            bare = key; x = y = 0f;
            int at = key?.IndexOf(Marker, StringComparison.Ordinal) ?? -1;
            if (at < 0) return false;
            bare = key.Substring(0, at);
            var xy = key.Substring(at + Marker.Length).Split(',');
            return xy.Length == 2 && float.TryParse(xy[0], NumberStyles.Float, Inv, out x) &&
                float.TryParse(xy[1], NumberStyles.Float, Inv, out y);
        }

        // positions of a layout in release order (slot i of the plan = Loads[i])
        internal static List<Vector2> PositionsOf(object layout)
        {
            var list = new List<Vector2>();
            if (layout == null) return list;
            foreach (var l in LayoutLoads(layout)) list.Add(new Vector2((float)loadX.GetValue(l), (float)loadY.GetValue(l)));
            return list;
        }

        // layout from a loadout plus the plan positions (network); null unless valid and matching
        internal static object LayoutFromPositions(IList<WeaponMount> weapons, IList<Vector2> positions)
        {
            if (!ready || weapons == null || positions == null || positions.Count == 0 || positions.Count > Cargo) return null;
            var keys = new Dictionary<int, string>();
            for (int i = 0; i < positions.Count; i++)
            {
                int index = SetIndex(i);
                var mount = index < weapons.Count ? weapons[index] : null;
                if (mount == null) return null;
                keys[index] = mount.jsonKey + Marker + positions[i].x.ToString("R", Inv) + "," + positions[i].y.ToString("R", Inv);
            }
            return LayoutFromSlots(weapons, index => keys.TryGetValue(index, out var k) ? k : null);
        }

        internal static bool Ready => ready;

        // Builds the family Layout from per-slot keys; null unless every loaded cargo slot carries a valid position.
        internal static object LayoutFromSlots(IList<WeaponMount> weapons, Func<int, string> keyAt)
        {
            var loads = new List<object>();
            for (int i = 0; i < Cargo; i++)
            {
                int index = SetIndex(i);
                var mount = index < weapons.Count ? weapons[index] : null;
                string key = keyAt(index);
                if (mount == null) continue;
                if (!TrySplit(key, out _, out float x, out float y)) return null;
                var load = NewLoad(mount, x, y);
                if (load == null) return null;
                loads.Add(load);
            }
            if (loads.Count == 0) return null;
            var list = TypedList(loads);
            if (!Validate(list, out _)) return null;
            var layout = NewLayout(list);
            return Matches(weapons, layout) ? layout : null;
        }

        // ---- mission keys --------------------------------------------------------------------------------------
        private static bool StripMarker(ref SavedLoadout.SelectedMount __instance, HardpointSet __0, ref WeaponMount __result)
        {
            if (!TrySplit(__instance.Key, out string bare, out _, out _)) return true;
            bare = NormalizeGroundUnitsKey(bare);
            __result = __0?.weaponOptions?.FirstOrDefault(m => m != null && m.jsonKey == bare);
            if (__result == null && Encyclopedia.WeaponLookup != null) Encyclopedia.WeaponLookup.TryGetValue(bare, out __result);
            return false;
        }

        private static void AfterCreateLoadout(SavedLoadout __instance, WeaponManager __0, Loadout __result)
        {
            try
            {
                if (__result?.weapons == null || __instance?.Selected == null || !IsCourierManager(__0)) return;
                var selected = __instance.Selected;
                var layout = LayoutFromSlots(__result.weapons, i => i < selected.Count ? selected[i].Key : null);
                if (layout != null) AttachToLoadout(__result, layout);
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier mission cargo plan: " + e.Message); }
        }

        // ---- spawn outside Solo: the family prefix drops spatial cargo without its (Solo-only) binding ------------
        private static Loadout snapLoadout;
        private static WeaponMount[] snapWeapons;

        private static void BeforeFamilySpawn(WeaponManager __instance)
        {
            snapLoadout = null; snapWeapons = null;
            try
            {
                if (GameManager.gameState == GameState.SinglePlayer) return;
                var a = __instance != null ? __instance.GetComponentInParent<Aircraft>() : null;
                var l = a?.loadout;
                if (l?.weapons == null || !IsCourierManager(__instance)) return;
                snapLoadout = l;
                snapWeapons = l.weapons.ToArray();
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo plan (spawn snapshot): " + e.Message); }
        }

        private static void AfterFamilySpawn(WeaponManager __instance)
        {
            var l = snapLoadout; var weapons = snapWeapons;
            snapLoadout = null; snapWeapons = null;
            try
            {
                if (l == null || weapons == null || GameManager.gameState == GameState.SinglePlayer) return;
                var a = __instance.GetComponentInParent<Aircraft>();
                if (a == null || a.loadout != l) return;
                var layout = LayoutOf(l) ?? LayoutOf(a);
                if (layout == null || !Matches(weapons, layout)) return;
                for (int i = 0; i < weapons.Length && i < l.weapons.Count; i++) l.weapons[i] = weapons[i];
                bind.Invoke(null, new[] { a, layout });
                var anchors = Anchors(__instance);
                if (anchors != null) anchorApply.Invoke(anchors, new[] { layout });
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo plan (spawn): " + e.Message); }
        }

        // ---- mission editor ------------------------------------------------------------------------------------
        private sealed class EditorContext
        {
            internal Component Options;
            internal Aircraft Preview;
            internal List<SavedAircraft> Targets;
            internal List<WeaponSelector> Cards;
        }
        private static EditorContext editor;

        private static List<SavedAircraft> EditorTargets(Component options)
        {
            var targetsObj = AccessTools.Field(options.GetType().BaseType, "targets")?.GetValue(options);
            var list = targetsObj == null ? null : AccessTools.Property(targetsObj.GetType(), "Targets")?.GetValue(targetsObj) as IEnumerable;
            return list?.Cast<object>().OfType<SavedAircraft>().ToList();
        }

        // Before the panel rebuilds the preview: every loaded cargo slot of a Courier gets a position. Slots that
        // already carry one keep it; the others (a new unit's defaults, a mission saved before the organizer) are
        // placed by the family's own spot finder in slot order; what does not fit the hold is emptied. Without this
        // a new unit (twelve default vehicles) makes the hold validation throw inside the native panel setup.
        private static void BeforeEditorRebuild(Component __instance)
        {
            try
            {
                if (GameManager.gameState != GameState.Editor) return;
                foreach (var s in EditorTargets(__instance) ?? new List<SavedAircraft>()) PlaceSlots(s);
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo organizer (editor slots): " + (e.InnerException ?? e).Message); }
        }

        internal static void PlaceSlots(SavedAircraft saved)
        {
            var manager = (saved?.Unit as Aircraft)?.weaponManager;
            var keys = saved?.savedLoadout?.Selected;
            if (keys == null || !IsCourierManager(manager)) return;
            var loads = new List<object>();
            int moved = 0, cleared = 0;
            var pending = new List<(int index, WeaponMount mount)>();
            for (int i = 0; i < Cargo; i++)
            {
                int index = SetIndex(i);
                if (index >= keys.Count || string.IsNullOrEmpty(keys[index].Key)) continue;
                var mount = keys[index].GetWeaponMount(manager.hardpointSets[index]);
                if (mount == null || !mount.Cargo) { cleared++; continue; }
                if (TrySplit(keys[index].Key, out _, out float x, out float y))
                {
                    var load = NewLoad(mount, x, y);
                    if (load != null && Validate(TypedList(loads.Concat(new[] { load })), out _)) { loads.Add(load); continue; }
                }
                pending.Add((index, mount));
            }
            foreach (var p in pending)
            {
                var item = new object[] { p.mount, null };
                if (!(bool)tryMeasure.Invoke(null, item)) { cleared++; continue; }
                var find = new object[] { TypedList(loads), p.mount, item[1], null };
                if ((bool)tryFindSpot.Invoke(null, find) && find[3] != null) { loads.Add(find[3]); moved++; }
                else cleared++;
            }
            var ordered = loads.Count == 0 ? new List<object>() : LayoutLoads(NewLayout(TypedList(loads))).Cast<object>().ToList();
            while (keys.Count < Sets) keys.Add(new SavedLoadout.SelectedMount { Key = "" });
            bool changed = false;
            for (int i = 0; i < Cargo; i++)
            {
                string key = i < ordered.Count ? EncodeSlot(ordered[i]) : "";
                if (keys[SetIndex(i)].Key == key) continue;
                keys[SetIndex(i)] = new SavedLoadout.SelectedMount { Key = key };
                changed = true;
            }
            if (changed)
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cargo organizer (editor): {(saved.Unit ? saved.Unit.name : "aircraft")} hold plan {ordered.Count} loads ({moved} placed automatically, {cleared} did not fit and were removed).");
        }

        private static void AfterEditorWeapons(Component __instance, SavedAircraft __0)
        {
            editor = null;
            try
            {
                if (GameManager.gameState != GameState.Editor) return;
                var t = __instance.GetType();
                var targets = EditorTargets(__instance);
                var preview = (__0 as SavedUnit)?.Unit as Aircraft;
                if (targets == null || targets.Count == 0 || preview == null || !IsCourierManager(preview.weaponManager) ||
                    targets.Any(s => !((s.Unit as Aircraft) is Aircraft u && IsCourierManager(u.weaponManager)))) return;

                var cards = (List<WeaponSelector>)AccessTools.Field(t, "weaponSelectors").GetValue(__instance);
                var strip = (Transform)AccessTools.Field(t, "loadoutPanel").GetValue(__instance);
                var style = (TMP_Dropdown)AccessTools.Field(t, "liverySelection").GetValue(__instance);
                var cargo = findCargo.Invoke(null, new object[] { preview.weaponManager, cards }) as IList;
                if (cards == null || strip == null || style == null || cargo == null || cargo.Count != Cargo) return;

                // the deck shows the plan stored in the (first) target's keys
                var loadout = __0.savedLoadout;
                var weapons = loadout?.CreateLoadout(preview.weaponManager)?.weapons;
                var layout = weapons == null ? null : LayoutFromSlots(weapons, i => i < loadout.Selected.Count ? loadout.Selected[i].Key : null);
                bind.Invoke(null, new object[] { preview, layout });

                editor = new EditorContext { Options = __instance, Preview = preview, Targets = targets, Cards = cards };
                var previous = strip.Find("CourierCargoOrganizer");
                if (previous != null) { previous.gameObject.SetActive(false); UnityEngine.Object.Destroy(previous.gameObject); }
                buildOrganizer.Invoke(null, new object[] { null, preview, strip, cargo, style });
                var row = strip.Find("CourierCargoOrganizer");
                if (row != null) EditorPanelPlacement(row);
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo organizer (editor): " + (e.InnerException ?? e).Message); }
        }

        // the family panel opens upward from its row (made for the hangar's bottom strip); in the editor's side
        // panel it is moved to the canvas centre so the whole deck is visible
        private static void EditorPanelPlacement(Transform row)
        {
            var panel = row.Find("CargoHoldPanel") as RectTransform;
            var canvas = row.GetComponentInParent<Canvas>()?.rootCanvas;
            if (panel == null || canvas == null) return;
            panel.SetParent(canvas.transform, false);
            panel.anchorMin = panel.anchorMax = new Vector2(.5f, .5f);
            panel.pivot = new Vector2(.5f, .5f);
            panel.sizeDelta = new Vector2(615f, 637f);
            panel.anchoredPosition = Vector2.zero;
            panel.SetAsLastSibling();
            var follow = row.gameObject.AddComponent<OwnedPanel>();
            follow.Panel = panel.gameObject;
        }

        private sealed class OwnedPanel : MonoBehaviour
        {
            internal GameObject Panel;
            private void OnDisable() { if (Panel != null) Panel.SetActive(false); }
            private void OnDestroy() { if (Panel != null) Destroy(Panel); }
        }

        private static bool EditorApply(object __1, object __2, ref string __3, ref bool __result)
        {
            var ctx = editor;
            if (GameManager.gameState != GameState.Editor || ctx == null || !ReferenceEquals(__1, ctx.Preview)) return true;
            try
            {
                var loads = (IList)__2;
                if (!Validate(loads, out string reason)) { __3 = reason; __result = false; return false; }
                var layout = NewLayout(loads);
                // hidden cards first (their events may rewrite the saved keys), then the keys with positions
                for (int i = 0; i < Cargo; i++)
                {
                    var card = i < ctx.Cards.Count ? ctx.Cards[SetIndex(i)] : null;
                    card?.SetValue(MountAt(layout, i));
                }
                var ordered = LayoutLoads(layout);
                foreach (var target in ctx.Targets)
                {
                    var manager = (target.Unit as Aircraft)?.weaponManager;
                    if (target.savedLoadout == null) target.savedLoadout = new SavedLoadout();
                    var keys = target.savedLoadout.Selected;
                    while (keys.Count < Sets) keys.Add(new SavedLoadout.SelectedMount { Key = "" });
                    for (int i = 0; i < Cargo; i++)
                        keys[SetIndex(i)] = new SavedLoadout.SelectedMount { Key = i < ordered.Count ? EncodeSlot(ordered[i]) : "" };
                }
                AccessTools.Method(ctx.Options.GetType(), "RebuildAircraftLoadout").Invoke(ctx.Options, null);
                bind.Invoke(null, new[] { ctx.Preview, layout });
                var anchors = Anchors(ctx.Preview.weaponManager);
                if (anchors != null) anchorApply.Invoke(anchors, new[] { layout });
                __3 = null; __result = true;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cargo organizer (editor): plan of {ordered.Count} loads stored in {ctx.Targets.Count} mission aircraft.");
            }
            catch (Exception e)
            {
                __3 = "The editor could not store this cargo plan.";
                __result = false;
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier cargo organizer (editor apply): " + (e.InnerException ?? e));
            }
            return false;
        }
    }
}
