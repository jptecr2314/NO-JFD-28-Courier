using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static partial class Aac29Slots
    {
        internal sealed class Slot
        {
            internal readonly string Key, Label, Support;
            internal readonly Vector3 Position;

            internal Slot(string key, string label, float x, float y, float z, string support)
            {
                Key = key;
                Label = label;
                Support = support;
                Position = new Vector3(x, y, z);
            }
        }

        // Positions are checked against the saved Blender scene in the build.
        internal static readonly Slot[] Positions = {
            new Slot("dorsal-1", "01 Forward dorsal", 0, 13.448699f, 22, "ForwardFuselage"),
            new Slot("dorsal-2", "02 Forward centre", 0, 14.068275f, 6, "Core"),
            new Slot("dorsal-3", "03 Rear centre", 0, 13.766047f, -10, "RearFuselage"),
            new Slot("dorsal-4", "04 Aft dorsal", 0, 14.286855f, -26, "TailSpine"),
            new Slot("wing-top-R-1", "05 Port inner", -12, 13.942810f, 1.375f, "Wing_R_Root"),
            new Slot("wing-top-L-1", "06 Starboard inner", 12, 13.942810f, 1.375f, "Wing_L_Root"),
            new Slot("wing-top-R-2", "07 Port outer", -24.25f, 13.638952f, -4.75f, "Wing_R_Mid"),
            new Slot("wing-top-L-2", "08 Starboard outer", 24.25f, 13.638952f, -4.75f, "Wing_L_Mid")
        };

        internal const string DarkreachKey = "Darkreach";
        internal const string AlkyonKey = "FastBomber1";
        internal static readonly Slot Bomber = new Slot("dorsal-bomber", "Dorsal bomber", 0, 13.2f, 2f, "Core");

        private static readonly Dictionary<string, ConfigEntry<string>> config = new Dictionary<string, ConfigEntry<string>>();
        private static readonly Dictionary<string, WeaponMount> mounts = new Dictionary<string, WeaponMount>();
        private const string RowName = "AAC-29 fighter selection";

        internal static void Install(Harmony harmony)
        {
            var plugin = CurrentAirframeDamagePlugin.Instance;
            foreach (var slot in Positions.Prepend(Bomber))
                config.Add(slot.Key, plugin.Config.Bind("AAC-29 fighters", slot.Key, "", "Aircraft definition key. An empty value leaves this cradle empty."));
            foreach (var type in new[] { typeof(Selection), typeof(SelectionWeight), typeof(PlayerSpawn) })
                harmony.CreateClassProcessor(type).Patch();
        }

        internal static AircraftDefinition[] Available(Slot slot) => Encyclopedia.Lookup.Values.OfType<AircraftDefinition>()
            .Where(d => Supports(slot, d))
            .Distinct().OrderBy(d => d.jsonKey == CourierParasiteFighter.NativeKey ? "" : d.unitName).ToArray();

        private static bool Supports(Slot slot, AircraftDefinition definition) =>
            definition && definition.unitPrefab && !string.IsNullOrEmpty(definition.jsonKey) &&
            (slot == Bomber ? definition.jsonKey == DarkreachKey || definition.jsonKey == AlkyonKey : CourierParasiteFighter.FamilyKeys.Contains(definition.jsonKey) ||
                definition.jsonKey.StartsWith("JP_FS20_", StringComparison.OrdinalIgnoreCase));

        internal static AircraftDefinition SelectedFighter(Slot slot)
        {
            var definition = CourierParasiteFighter.Definition(Chosen(slot));
            return Supports(slot, definition) ? definition : null;
        }

        internal static string Label(AircraftDefinition d) => d.jsonKey == CourierParasiteFighter.NativeKey ? "FS-20B Vortex" : d.unitName;
        internal static string Chosen(Slot slot) => config[slot.Key].Value;

        internal static float CarriedMass(AircraftDefinition fighter, Loadout load, float fuelFraction) =>
            CourierParasiteFighter.CarriedMass(fighter, load, fuelFraction);

        internal static void RefreshSelection(AircraftSelectionMenu menu)
        {
            if (menu) SelectionWeight.Refresh.Invoke(menu, null);
        }

        [HarmonyPatch(typeof(AircraftSelectionMenu), "UpdateReadouts")]
        private static class SelectionWeight
        {
            internal static readonly System.Reflection.MethodInfo Refresh = AccessTools.Method(typeof(AircraftSelectionMenu), "UpdateReadouts");
            private static readonly AccessTools.FieldRef<AircraftSelectionMenu, AircraftDefinition> Selected =
                AccessTools.FieldRefAccess<AircraftSelectionMenu, AircraftDefinition>("selectedType");
            private static readonly AccessTools.FieldRef<AircraftSelectionMenu, Airbase> MenuAirbase =
                AccessTools.FieldRefAccess<AircraftSelectionMenu, Airbase>("airbase");

            private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
            {
                var code = instructions.ToList();
                var getNativePayload = AccessTools.Method(typeof(WeaponManager), nameof(WeaponManager.GetCurrentMass));
                var gross = AccessTools.Field(typeof(AircraftSelectionMenu), "cachedGrossWeight");
                var weight = AccessTools.Method(typeof(SelectionWeight), nameof(CarriedAircraftWeight));
                int payload = code.FindIndex(i => i.Calls(getNativePayload));
                int reset = code.FindIndex(i => i.opcode == OpCodes.Stfld && Equals(i.operand, gross));
                if (payload < 0 || reset <= payload + 1 || code[reset - 1].opcode != OpCodes.Ldc_R4 ||
                    !Equals(code[reset - 1].operand, 0f))
                {
                    CurrentAirframeDamagePlugin.Log.LogWarning("AAC-29 native hangar weight readout changed.");
                    return code;
                }
                // The native readout displays payload first, then sums aircraft
                // parts for gross weight, T/W and overweight. Resolve once per call.
                var carried = generator.DeclareLocal(typeof(float));
                code.InsertRange(reset, new[] { new CodeInstruction(OpCodes.Ldloc, carried), new CodeInstruction(OpCodes.Add) });
                code.InsertRange(payload + 1, new[] {
                    new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Call, weight),
                    new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Stloc, carried),
                    new CodeInstruction(OpCodes.Add)
                });
                return code;
            }

            private static float CarriedAircraftWeight(AircraftSelectionMenu menu)
            {
                var selected = Selected(menu);
                if (!Aac29Carrier.Solo || !selected || Encyclopedia.Lookup == null) return 0f;
                bool bastion = selected.jsonKey == CourierHandling.BastionKey;
                if (!bastion && selected.jsonKey != CourierHandling.CourierKey && selected.jsonKey != Aac29Carrier.Key) return 0f;
                GameManager.GetLocalPlayer(out Player player);
                var airbase = MenuAirbase(menu);
                if (selected.jsonKey != Aac29Carrier.Key)
                    return CourierParasiteFighter.SelectedMass(bastion, player, airbase, player?.HQ);
                float mass = 0f;
                foreach (var item in Deck(player, airbase, player?.HQ).Where(DeckReady))
                    mass += CarriedMass(item.Definition, item.Loadout, Aac29FighterLoadouts.FuelFraction(item.Slot, item.Definition));
                return mass;
            }
        }

        internal static bool TryGetSupport(Aircraft carrier, Slot slot, out UnitPart support, out float top)
        {
            support = null;
            top = 0f;
            var graph = carrier.GetComponent<NativePartitionController>();
            if (!graph || !graph.Parts.TryGetValue(slot.Support, out var part) || !part || part.IsDetached()) return false;
            support = part;
            var root = carrier.transform;
            var hit = Physics.RaycastAll(root.TransformPoint(slot.Position + Vector3.up * 12f), -root.up, 25f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                .OrderBy(h => h.distance).FirstOrDefault(h =>
                {
                    var part = h.collider.GetComponentInParent<UnitPart>();
                    return part && part.parentUnit == carrier && !part.IsDetached();
                });
            if (hit.collider) top = root.InverseTransformPoint(hit.point).y;
            return true;
        }

        internal static float RestHeight(Aircraft carrier, Vector3 at, GameObject fighter, float hullTop, float lowest)
        {
            var root = carrier.transform;
            var minimum = at.y - Aac29Cradle.RestDrop;
            bool hasSkin = false;
            // Sample the underside of each visible section and store over its own
            // footprint. One box for the entire fighter puts wingtip stores above
            // the centre of the carrier even when they hang outboard of it.
            var footprint = new Dictionary<Vector2Int, float>();
            const float spacing = .5f;
            foreach (var filter in fighter.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                var local = fighter.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var bounds = filter.sharedMesh.bounds;
                var envelope = new Bounds(local.MultiplyPoint3x4(bounds.center), Vector3.zero);
                for (int i = 0; i < 8; i++)
                    envelope.Encapsulate(local.MultiplyPoint3x4(bounds.center + Vector3.Scale(bounds.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                for (int x = Mathf.FloorToInt(envelope.min.x / spacing); x <= Mathf.CeilToInt(envelope.max.x / spacing); x++)
                    for (int z = Mathf.FloorToInt(envelope.min.z / spacing); z <= Mathf.CeilToInt(envelope.max.z / spacing); z++)
                    {
                        var cell = new Vector2Int(x, z);
                        if (!footprint.TryGetValue(cell, out float bottom) || envelope.min.y < bottom)
                            footprint[cell] = envelope.min.y;
                    }
            }
            foreach (var cell in footprint)
            {
                var origin = new Vector3(at.x + cell.Key.x * spacing, at.y + 12f, at.z + cell.Key.y * spacing);
                foreach (var hit in Physics.RaycastAll(root.TransformPoint(origin), -root.up, 20f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
                {
                    var part = hit.collider.GetComponentInParent<UnitPart>();
                    if (part && part.parentUnit == carrier && !part.IsDetached())
                    {
                        hasSkin = true;
                        minimum = Mathf.Max(minimum, root.InverseTransformPoint(hit.point).y + .18f - cell.Value);
                    }
                }
            }
            return hasSkin ? minimum : Mathf.Max(at.y, hullTop + .32f - lowest);
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft))]
        private static class Selection
        {
            [HarmonyPriority(Priority.Last)]
            private static void Postfix(Aircraft ___aircraft, Transform ___backgroundTransform, TMP_Dropdown ___liveryDropdown,
                Airbase ___airbase, FactionHQ ___hq, List<WeaponSelector> ___weaponSelectors)
            {
                var strip = ___backgroundTransform;
                if (!strip) return;
                var previous = strip.Find(RowName);
                if (previous)
                {
                    previous.name += " (closing)";
                    previous.gameObject.SetActive(false);
                    Object.Destroy(previous.gameObject);
                }
                if (!Aac29Carrier.Solo || !Aac29Carrier.Is(___aircraft) || !___liveryDropdown) return;
                BuildMenu(strip, ___liveryDropdown, ___airbase, ___hq, ___weaponSelectors);
            }
        }

        private static void BuildMenu(Transform strip, TMP_Dropdown native, Airbase airbase, FactionHQ hq, List<WeaponSelector> selectors)
        {
            const float width = 264f;
            var row = Rect(RowName, strip, Vector2.zero, new Vector2(width, 70));
            row.SetAsFirstSibling();
            var layout = row.gameObject.AddComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = width;
            var fighterButton = Button("Carrier Wing", row, Vector2.zero, new Vector2(164, 55), native);
            var menu = strip.GetComponentInParent<AircraftSelectionMenu>();
            var wing = new FighterPanel(row, native, menu, airbase, hq);
            var defense = BuildDefensePanel(row, native, selectors);
            var defenseButton = Button("CIWS", row, new Vector2(172, 0), new Vector2(84, 55), native);
            fighterButton.onClick.AddListener(() => { defense.gameObject.SetActive(false); wing.Toggle(); });
            defenseButton.onClick.AddListener(() => { wing.Close(); defense.gameObject.SetActive(!defense.gameObject.activeSelf); });
        }

        private static RectTransform BuildDefensePanel(Transform row, TMP_Dropdown native, List<WeaponSelector> selectors)
        {
            var panel = Panel("AAC-29 CIWS", row, new Vector2(504, 136));
            Text("CIWS", panel, new Vector2(16, 94), new Vector2(180, 32), native);
            Button("Close", panel, new Vector2(410, 96), new Vector2(80, 28), native)
                .onClick.AddListener(() => panel.gameObject.SetActive(false));
            for (int i = 0; i < selectors.Count; i++)
            {
                var card = (RectTransform)selectors[i].transform;
                card.SetParent(panel, false);
                SetRect(card, new Vector2(12 + 162 * i, 14), new Vector2(156, 74));
                foreach (var label in card.GetComponentsInChildren<TMP_Text>(true))
                {
                    label.enableAutoSizing = true;
                    label.fontSizeMin = Mathf.Min(12, label.fontSize);
                    label.fontSizeMax = label.fontSize;
                    label.overflowMode = TextOverflowModes.Ellipsis;
                }
            }
            panel.gameObject.SetActive(false);
            return panel;
        }

        private static RectTransform Panel(string name, Transform row, Vector2 size)
        {
            var panel = Rect(name, row, new Vector2(0, 64), size);
            panel.gameObject.AddComponent<Image>().color = new Color(.035f, .055f, .06f, .99f);
            var canvas = panel.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            var parentCanvas = row.GetComponentInParent<Canvas>()?.rootCanvas;
            if (parentCanvas)
            {
                canvas.sortingLayerID = parentCanvas.sortingLayerID;
                canvas.sortingOrder = parentCanvas.sortingOrder + 32;
                canvas.worldCamera = parentCanvas.worldCamera;
            }
            panel.gameObject.AddComponent<GraphicRaycaster>();
            return panel;
        }

        private static RectTransform Rect(string name, Transform parent, Vector2 at, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            SetRect(rect, at, size);
            return rect;
        }

        private static void SetRect(RectTransform rect, Vector2 at, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.anchoredPosition = at;
            rect.sizeDelta = size;
        }

        private static TextMeshProUGUI Text(string value, Transform parent, Vector2 at, Vector2 size, TMP_Dropdown native)
        {
            var text = Rect(value, parent, at, size).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = native.captionText.font;
            text.fontSharedMaterial = native.captionText.fontSharedMaterial;
            text.color = native.captionText.color;
            text.fontSize = 18;
            text.text = value;
            text.alignment = TextAlignmentOptions.MidlineLeft;
            text.raycastTarget = false;
            return text;
        }

        private static Button Button(string label, Transform parent, Vector2 at, Vector2 size, TMP_Dropdown native, bool showCaption = true)
        {
            var rect = Rect(label, parent, at, size);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(.12f, .23f, .25f);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            if (showCaption) Text(label, rect, new Vector2(8, 0), size - new Vector2(12, 0), native);
            return button;
        }

        [HarmonyPatch(typeof(Aircraft), "OnStartClient")]
        private static class PlayerSpawn
        {
            private static void Postfix(Aircraft __instance)
            {
                if (Aac29Carrier.Solo && Aac29Carrier.Is(__instance) && !__instance.GetComponent<Aac29FighterHost>())
                    __instance.gameObject.AddComponent<Aac29FighterHost>();
            }
        }

        internal static WeaponMount Mount(Slot slot, AircraftDefinition fighter)
        {
            string key = "jp_aac29_" + slot.Key + "_" + fighter.jsonKey.ToLowerInvariant();
            if (mounts.TryGetValue(key, out var ready) && ready) return ready;
            var baseMount = CourierParasiteFighter.Mount(fighter.jsonKey);
            if (!baseMount) return null;
            var mount = Object.Instantiate(baseMount);
            mount.name = mount.jsonKey = key;
            var info = Object.Instantiate(baseMount.info);
            mount.info = info;
            info.name = key;
            info.weaponName = Label(fighter) + " | " + slot.Label;
            string code = string.IsNullOrEmpty(fighter.code) ? Label(fighter) : fighter.code;
            info.shortName = slot == Bomber ? code : slot.Label.Substring(0, 2) + " " + code;
            mount.mountName = info.weaponName;
            ((INetworkDefinition)mount).LookupIndex = Encyclopedia.i.IndexLookup.Count;
            Encyclopedia.i.IndexLookup.Add(mount);
            Encyclopedia.i.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup[key] = mount;
            mounts.Add(key, mount);
            return mount;
        }
    }

    internal sealed class Aac29FighterHost : MonoBehaviour
    {
        private IEnumerator Start()
        {
            var carrier = GetComponent<Aircraft>();
            for (int i = 0; i < 120 && carrier && !GameManager.IsLocalAircraft(carrier); i++) yield return null;
            if (!carrier || !GameManager.IsLocalAircraft(carrier)) yield break;
            yield return new WaitForFixedUpdate();
            int count = 0;
            GameManager.GetLocalPlayer(out Player player);
            var deck = Aac29Slots.Deck(player, carrier.NetworkspawningHangar?.parentAirbase, carrier.NetworkHQ);
            bool heavy = deck.Any(aircraft => aircraft.Slot == Aac29Slots.Bomber && Aac29Slots.DeckReady(aircraft));
            foreach (var slot in Aac29Slots.Positions.Prepend(Aac29Slots.Bomber))
            {
                var item = deck.Find(aircraft => aircraft.Slot == slot);
                if (item != null && !Aac29Slots.DeckReady(item))
                {
                    CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_SLOT_BLOCKED {slot.Key} by {item.BlockedBy?.Slot.Key ?? "missing geometry"}");
                    continue;
                }
                if (item == null)
                {
                    if (!heavy && slot != Aac29Slots.Bomber && Aac29Slots.TryGetSupport(carrier, slot, out var support, out _))
                        new Aac29Cradle(slot, carrier.transform, support.transform).SetRest(0);
                    continue;
                }
                var definition = item.Definition;
                GameObject go = null;
                try
                {
                    var mount = Aac29Slots.Mount(slot, definition);
                    if (!mount) continue;
                    go = Object.Instantiate(mount.prefab);
                    go.name = "AAC-29 " + slot.Label;
                    var weapon = go.GetComponent<CourierDorsalFighter>();
                    if (!weapon.Setup(carrier, mount, slot, item.Loadout)) { Destroy(go); continue; }
                    carrier.weaponManager.RegisterWeapon(weapon, mount, weapon.Point);
                    count++;
                    CurrentAirframeDamagePlugin.Log.LogInfo("AAC29_SLOT_READY " + slot.Key + " " + definition.jsonKey);
                }
                catch (Exception error)
                {
                    if (go) Destroy(go);
                    CurrentAirframeDamagePlugin.Log.LogError("AAC-29 " + slot.Key + ": " + error);
                }
                yield return null;
            }
            AccessTools.Method(typeof(WeaponManager), "OrganizeWeaponStations").Invoke(carrier.weaponManager, null);
            carrier.GetComponent<OwnedAirframePaint>()?.RefreshAttachedVisuals();
            (AccessTools.Field(typeof(WeaponManager), "OnWeaponsLoaded").GetValue(carrier.weaponManager) as Action)?.Invoke();
            CurrentAirframeDamagePlugin.Log.LogInfo("AAC29_SLOTS_READY " + count);
        }
    }

    internal sealed class Aac29Cradle
    {
        internal const float StrokeScale = .72f;
        internal const float RestDrop = .47f;
        private readonly Transform fixedStage, middle, beam, seats;
        private readonly Transform root;

        internal Aac29Cradle(Aac29Slots.Slot slot, Transform root, Transform owner)
        {
            this.root = root;
            fixedStage = Aac29Meshes.Attach(slot.Key + "/fixed", root, owner);
            middle = Aac29Meshes.Attach(slot.Key + "/middle", root, owner);
            beam = Aac29Meshes.Attach(slot.Key + "/beam", root, owner);
            seats = Aac29Meshes.Attach(slot.Key + "/seats", root, owner);
            if (!fixedStage || !middle || !beam || !seats) throw new InvalidOperationException("Missing AAC-29 cradle meshes: " + slot.Key);
        }

        private Vector3 midRest, beamRest;

        internal void SetRest(float correction)
        {
            midRest = middle.localPosition;
            beamRest = beam.localPosition;
            if (correction <= .0001f) return;
            midRest += middle.parent.InverseTransformVector(root.up * (correction * .5f));
            beamRest += beam.parent.InverseTransformVector(root.up * correction);
            Lift(0);
        }

        internal void Lift(float movement)
        {
            if (middle) middle.localPosition = midRest + middle.parent.InverseTransformVector(root.up * (movement * .5f));
            if (beam) beam.localPosition = beamRest + beam.parent.InverseTransformVector(root.up * movement);
        }

        internal void Destroy()
        {
            foreach (var stage in new[] { fixedStage, middle, beam, seats }) if (stage) Object.Destroy(stage.gameObject);
        }
    }
}
