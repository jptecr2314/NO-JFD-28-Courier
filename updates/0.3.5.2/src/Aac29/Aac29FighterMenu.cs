using System;
using System.Collections.Generic;
using System.Linq;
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
        private sealed class FighterPanel
        {
            private static readonly Vector2 PanelSize = new Vector2(1184f, 710f);
            private static readonly Color Surface = new Color32(18, 27, 34, 255);
            private static readonly Color MapSurface = new Color32(22, 30, 37, 255);
            private static readonly Color Raised = new Color32(30, 44, 52, 255);
            private static readonly Color Active = new Color32(46, 79, 79, 255);
            private static readonly Color Rule = new Color32(48, 65, 73, 255);
            private static readonly Color Ink = new Color32(232, 240, 237, 255);
            private static readonly Color Muted = new Color32(170, 192, 193, 255);
            private static readonly Color Accent = new Color32(144, 212, 192, 255);
            private static readonly Color Saved = new Color32(244, 199, 124, 255);

            private sealed class Marker
            {
                internal Slot Slot;
                internal Button Button;
                internal TMP_Text Status;
                internal Image Dot;
            }

            private readonly RectTransform overlay;
            private readonly RectTransform modal;
            private readonly RectTransform inspector;
            private readonly TMP_Dropdown style;
            private readonly Material typography;
            private readonly AircraftSelectionMenu menu;
            private readonly Airbase airbase;
            private readonly FactionHQ hq;
            private readonly Dictionary<Slot, AircraftDefinition[]> choices;
            private readonly List<Marker> markers = new List<Marker>();
            private readonly TMP_Text deckStatus;
            private readonly Button fill;
            private Slot selected;
            private RectTransform editor;
            private List<DeckAircraft> deck;

            internal FighterPanel(Transform row, TMP_Dropdown style, AircraftSelectionMenu menu, Airbase airbase, FactionHQ hq)
            {
                this.style = style;
                typography = FlatTextMaterial(style.captionText.fontSharedMaterial);
                this.menu = menu;
                this.airbase = airbase;
                this.hq = hq;
                var fighters = Available(Positions[0]);
                choices = Positions.ToDictionary(slot => slot, slot => fighters);
                choices.Add(Bomber, Available(Bomber));
                selected = SelectedFighter(Bomber) ? Bomber : Positions.FirstOrDefault(slot => SelectedFighter(slot)) ?? Positions[0];

                var canvas = row.GetComponentInParent<Canvas>().rootCanvas;
                overlay = Panel("AAC-29 Carrier Wing", canvas.transform, Vector2.zero);
                Stretch(overlay, Vector2.zero, Vector2.zero);
                overlay.GetComponent<Image>().raycastTarget = false;
                overlay.GetComponent<Image>().color = Color.clear;
                var backdrop = Box("Carrier Wing backdrop", overlay, Vector2.zero, Vector2.zero, new Color(.018f, .029f, .038f, .73f), true);
                Stretch(backdrop, Vector2.zero, Vector2.zero);
                var shade = backdrop.GetComponent<Image>();
                var dismiss = backdrop.gameObject.AddComponent<Button>();
                dismiss.targetGraphic = shade;
                dismiss.transition = Selectable.Transition.None;
                dismiss.navigation = new Navigation { mode = Navigation.Mode.None };
                dismiss.onClick.AddListener(Close);

                modal = Box("Carrier Wing panel", overlay, Vector2.zero, PanelSize, Surface, true);
                modal.anchorMin = modal.anchorMax = modal.pivot = new Vector2(.5f, .5f);
                modal.anchoredPosition = Vector2.zero;
                var owner = row.gameObject.AddComponent<Aac29WingOverlay>();
                owner.Bind(overlay, modal, PanelSize, typography);

                Caption("Carrier Wing", modal, new Vector2(24, 644), new Vector2(400, 48), 29, Ink).fontStyle = FontStyles.Bold;
                var done = Action("Done", modal, new Vector2(1067, 653), new Vector2(94, 35));
                done.onClick.AddListener(Close);
                Box("Header divider", modal, new Vector2(24, 632), new Vector2(1136, 1), Rule);

                var deck = Box("Flight deck", modal, new Vector2(24, 73), new Vector2(684, 538), MapSurface);
                var art = Rect("AAC-29 deck plan", deck, new Vector2(93, 4), new Vector2(498, 498));
                var view = art.gameObject.AddComponent<RawImage>();
                view.texture = Aac29DisplayArt.DeckTexture;
                view.color = new Color(.73f, .73f, .73f);
                view.raycastTarget = false;

                Caption("Flight deck", deck, new Vector2(15, 499), new Vector2(170, 29), 19, Ink);
                deckStatus = Caption("", deck, new Vector2(254, 499), new Vector2(414, 29), 15, Muted, TextAlignmentOptions.MidlineRight);
                foreach (var slot in Positions) AddMarker(slot, deck, new Vector2(342, 250) + new Vector2(slot.Position.x, slot.Position.z) * 6.18f);
                AddBomberMarker();

                fill = Action("Fill empty cradles", modal, new Vector2(543, 24), new Vector2(165, 37));
                fill.onClick.AddListener(FillEmpty);
                inspector = Box("Slot inspector", modal, new Vector2(732, 24), new Vector2(428, 587), MapSurface);
                overlay.gameObject.SetActive(false);
            }

            internal void Toggle()
            {
                if (overlay.gameObject.activeSelf) { Close(); return; }
                overlay.SetAsLastSibling();
                overlay.gameObject.SetActive(true);
                Canvas.ForceUpdateCanvases();
                overlay.GetComponent<Aac29WingLayout>().Fit();
                ShowSlot(selected);
            }

            internal void Close()
            {
                if (overlay) overlay.gameObject.SetActive(false);
            }

            private void AddMarker(Slot slot, RectTransform deck, Vector2 at)
            {
                var control = Button("Carrier Wing cradle " + slot.Key, deck, at - new Vector2(35, 17), new Vector2(70, 35), style, false);
                var label = slot.Label.Substring(3)
                    .Replace("Forward centre", "Fwd centre").Replace("Rear centre", "Aft centre")
                    .Replace("Forward dorsal", "Forward").Replace("Aft dorsal", "Aft")
                    .Replace("Starboard", "Stbd");
                Caption(label, control.transform, new Vector2(1, 17), new Vector2(68, 16), 11, Muted, TextAlignmentOptions.Center);
                var state = Caption("", control.transform, new Vector2(10, 1), new Vector2(57, 17), 12, Ink, TextAlignmentOptions.Center);
                var dot = Box("Cradle status", control.transform, new Vector2(6, 7), new Vector2(4, 4), Muted).GetComponent<Image>();
                AddMarkerActions(slot, control, state, dot);
            }

            private void AddBomberMarker()
            {
                var control = Button("Carrier Wing cradle " + Bomber.Key, modal, new Vector2(24, 24), new Vector2(252, 37), style, false);
                Caption("Dorsal bomber", control.transform, new Vector2(13, 0), new Vector2(130, 37), 15, Ink);
                var state = Caption("", control.transform, new Vector2(145, 0), new Vector2(94, 37), 14, Muted, TextAlignmentOptions.MidlineRight);
                var dot = Box("Cradle status", control.transform, new Vector2(242, 16), new Vector2(4, 4), Muted).GetComponent<Image>();
                AddMarkerActions(Bomber, control, state, dot);
            }

            private void AddMarkerActions(Slot slot, Button control, TMP_Text status, Image dot)
            {
                markers.Add(new Marker { Slot = slot, Button = control, Status = status, Dot = dot });
                control.onClick.AddListener(() => ShowSlot(slot));
            }

            private void ShowSlot(Slot slot)
            {
                Aac29FighterLoadouts.CommitFuel();
                selected = slot;
                if (editor)
                {
                    editor.gameObject.SetActive(false);
                    Object.Destroy(editor.gameObject);
                }
                editor = Rect("Selected cradle", inspector, Vector2.zero, inspector.sizeDelta);
                var title = PositionName(slot);
                Caption(title, editor, new Vector2(16, 537), new Vector2(394, 38), 23, Ink).fontStyle = FontStyles.Bold;
                var slotMass = Caption("", editor, new Vector2(16, 510), new Vector2(390, 26), 15, Muted);

                Caption("Aircraft", editor, new Vector2(16, 478), new Vector2(394, 22), 14, Muted);
                var variants = choices[slot];
                var variant = Dropdown("Carrier Wing aircraft", editor, new Vector2(16, 436), new Vector2(396, 38));
                variant.AddOptions(new[] { "Empty" }.Concat(variants.Select(Label)).ToList());
                int previousIndex = Array.FindIndex(variants, d => d.jsonKey == Chosen(slot)) + 1;
                bool missing = previousIndex == 0 && !IsEmpty(slot);
                if (missing)
                {
                    previousIndex = variants.Length + 1;
                    variant.AddOptions(new List<string> { "Unavailable · " + Chosen(slot) });
                }
                variant.SetValueWithoutNotify(previousIndex);
                variant.RefreshShownValue();
                variant.interactable = missing || variants.Length > 0;
                variant.onValueChanged.AddListener(index =>
                {
                    if (index > variants.Length) return;
                    var next = index == 0 ? null : variants[index - 1];
                    if (next && slot != Bomber)
                    {
                        GameManager.GetLocalPlayer(out Player player);
                        var load = Aac29FighterLoadouts.Resolve(slot, next, player, airbase, hq);
                        var candidate = new DeckAircraft(slot, next, load);
                        var blocker = Obstruction(deck, candidate);
                        if (blocker != null || !candidate.HasGeometry)
                        {
                            variant.SetValueWithoutNotify(previousIndex);
                            variant.RefreshShownValue();
                            slotMass.text = ClearanceMessage(blocker);
                            return;
                        }
                    }
                    config[slot.Key].Value = next ? next.jsonKey : "";
                    ShowSlot(slot);
                    RefreshWeight();
                });

                var fighter = SelectedFighter(slot);
                if (fighter)
                {
                    GameManager.GetLocalPlayer(out Player player);
                    var loadout = Aac29FighterLoadouts.Resolve(slot, fighter, player, airbase, hq);
                    BuildFlightSettings(slot, fighter, () => UpdateMass(slotMass, slot, false));
                    BuildArmament(slot, fighter, loadout, player, slotMass);
                }
                else
                {
                    slotMass.color = missing ? Saved : Muted;
                    slotMass.text = missing ? "Saved aircraft unavailable · not loaded" : "Empty cradle";
                    Caption(missing ? "Restore its mod or choose Empty to clear." : "Select an aircraft to configure this cradle.",
                        editor, new Vector2(16, 323), new Vector2(394, 30), 14, Muted);
                }
                RefreshDeck();
                if (fighter) ShowMass(slotMass, deck.Find(item => item.Slot == slot));
            }

            private void BuildFlightSettings(Slot slot, AircraftDefinition fighter, System.Action updateMass)
            {
                Caption("Fuel", editor, new Vector2(16, 411), new Vector2(76, 20), 14, Muted);
                var percentage = Caption("", editor, new Vector2(128, 411), new Vector2(62, 20),
                    14, Ink, TextAlignmentOptions.MidlineRight);
                var sliderRect = Box("Carrier Wing fuel", editor, new Vector2(16, 377), new Vector2(174, 32), Raised, true);
                var track = Box("Track", sliderRect, new Vector2(12, 14), new Vector2(150, 4), Rule);
                var fuelFill = Box("Fuel remaining", track, Vector2.zero, Vector2.zero, Accent);
                Stretch(fuelFill, Vector2.zero, Vector2.zero);
                var handle = Box("Thumb", track, Vector2.zero, new Vector2(10, 16), Ink);
                handle.anchorMin = handle.anchorMax = handle.pivot = new Vector2(.5f, .5f);
                handle.anchoredPosition = Vector2.zero;
                var slider = sliderRect.gameObject.AddComponent<Slider>();
                slider.targetGraphic = handle.GetComponent<Image>();
                slider.fillRect = fuelFill;
                slider.handleRect = handle;
                slider.minValue = Aac29FighterLoadouts.MinimumFuelPercent;
                slider.maxValue = Aac29FighterLoadouts.MaximumFuelPercent;
                slider.wholeNumbers = true;
                slider.SetValueWithoutNotify(Aac29FighterLoadouts.FuelPercent(slot, fighter));
                percentage.text = $"{slider.value:0}%";
                slider.onValueChanged.AddListener(value =>
                {
                    Aac29FighterLoadouts.PreviewFuel(slot, fighter, Mathf.RoundToInt(value));
                    overlay.GetComponent<Aac29WingLayout>().FuelChanged();
                    percentage.text = $"{value:0}%";
                    updateMass();
                });

                Caption("Livery", editor, new Vector2(204, 411), new Vector2(208, 20), 14, Muted);
                var faction = hq?.faction?.factionName ?? CourierParasiteFighter.LocalFaction();
                var liveries = CourierParasiteFighter.Liveries(fighter, faction);
                var keys = liveries.Select(option => CourierParasiteFighter.Encode(option.key)).ToList();
                var livery = Dropdown("Carrier Wing livery", editor, new Vector2(204, 377), new Vector2(208, 32));
                livery.AddOptions(new[] { "Faction default" }.Concat(liveries.Select(option => option.name)).ToList());
                livery.SetValueWithoutNotify(keys.IndexOf(Aac29FighterLoadouts.LiveryText(slot, fighter)) + 1);
                livery.RefreshShownValue();
                livery.interactable = keys.Count > 0;
                livery.onValueChanged.AddListener(index => Aac29FighterLoadouts.SaveLivery(slot, fighter, index == 0 ? "" : keys[index - 1]));
            }

            private void BuildArmament(Slot slot, AircraftDefinition fighter, Loadout loadout, Player player, TMP_Text massText)
            {
                Box("Loadout divider", editor, new Vector2(16, 361), new Vector2(396, 1), Rule);
                Caption("Armament", editor, new Vector2(16, 322), new Vector2(230, 34), 18, Ink);
                var sets = CourierParasiteFighter.Sets(fighter);
                var options = sets.Select(set => Aac29FighterLoadouts.Options(set, player, airbase, hq)).ToArray();
                var controls = new TMP_Dropdown[sets.Length];
                var reset = Action("Reset", editor, new Vector2(342, 324), new Vector2(70, 29));
                reset.onClick.AddListener(() =>
                {
                    Aac29FighterLoadouts.Reset(slot, fighter);
                    ShowSlot(slot);
                    RefreshWeight();
                });
                if (sets.Length == 0)
                    Caption("No configurable hardpoints", editor, new Vector2(16, 286), new Vector2(394, 30), 14, Muted);

                const float rowHeight = 59f;
                var viewport = Box("Armament viewport", editor, new Vector2(16, 18), new Vector2(396, 300), Color.clear, true);
                viewport.gameObject.AddComponent<RectMask2D>();
                float height = sets.Length * rowHeight;
                var content = Rect("Armament rows", viewport, Vector2.zero, new Vector2(384, height));
                content.anchorMin = content.anchorMax = content.pivot = Vector2.up;
                content.anchoredPosition = Vector2.zero;
                var scroll = viewport.gameObject.AddComponent<ScrollRect>();
                scroll.viewport = viewport;
                scroll.content = content;
                scroll.horizontal = false;
                scroll.movementType = ScrollRect.MovementType.Clamped;
                scroll.scrollSensitivity = 32f;
                if (height > viewport.sizeDelta.y) scroll.verticalScrollbar = MakeScrollbar(viewport);

                for (int i = 0; i < sets.Length; i++)
                {
                    int index = i;
                    float y = height - (index + 1) * rowHeight;
                    Caption(sets[i]?.name ?? "Hardpoint " + (i + 1), content, new Vector2(1, y + 38), new Vector2(377, 20), 13, Muted);
                    var dropdown = controls[i] = Dropdown("Carrier Wing store " + i, content, new Vector2(0, y + 5), new Vector2(381, 33));
                    dropdown.AddOptions(options[i].Select(m => m ? m.mountName : "Empty").ToList());
                    dropdown.onValueChanged.AddListener(selection =>
                    {
                        if (!dropdown.interactable) return;
                        var previous = loadout.CourierWeapons()[index];
                        loadout.CourierWeapons()[index] = options[index][selection];
                        var candidate = new DeckAircraft(slot, fighter, loadout);
                        var blocker = Obstruction(deck, candidate);
                        if (slot != Bomber && blocker != null && DeckReady(deck.Find(item => item.Slot == slot)))
                        {
                            loadout.CourierWeapons()[index] = previous;
                            UpdateStores(sets, loadout, options, controls);
                            massText.text = ClearanceMessage(blocker);
                            return;
                        }
                        Aac29FighterLoadouts.Save(slot, fighter, loadout);
                        UpdateStores(sets, loadout, options, controls);
                        UpdateMass(massText, slot, true);
                    });
                }
                UpdateStores(sets, loadout, options, controls);
            }

            private void UpdateMass(TMP_Text text, Slot slot, bool recheck)
            {
                RefreshDeck(recheck);
                ShowMass(text, deck.Find(item => item.Slot == slot));
                RefreshWeight();
            }

            private static string ClearanceMessage(DeckAircraft blocker) =>
                blocker == null ? "Aircraft geometry unavailable" : $"Blocked by {PositionName(blocker.Slot)}";

            private static void ShowMass(TMP_Text text, DeckAircraft aircraft)
            {
                bool ready = DeckReady(aircraft);
                text.color = ready ? Muted : Saved;
                text.text = ready
                    ? $"{CarriedMass(aircraft.Definition, aircraft.Loadout, Aac29FighterLoadouts.FuelFraction(aircraft.Slot, aircraft.Definition)) / 1000f:F1} t loaded"
                    : ClearanceMessage(aircraft?.BlockedBy) + " · saved only";
            }

            private static bool IsEmpty(Slot slot) => string.IsNullOrEmpty(Chosen(slot));

            private void RefreshDeck(bool recheck = true)
            {
                GameManager.GetLocalPlayer(out Player player);
                if (recheck) deck = Deck(player, airbase, hq);
                var loaded = deck.Where(DeckReady).ToArray();
                int fighters = loaded.Count(item => item.Slot != Bomber);
                bool bomber = loaded.Any(item => item.Slot == Bomber);
                float mass = loaded.Sum(item => CarriedMass(item.Definition, item.Loadout, Aac29FighterLoadouts.FuelFraction(item.Slot, item.Definition)));
                deckStatus.text = $"{(bomber ? "Bomber + " : "")}{fighters} / {Positions.Length} fighters    ·    {mass / 1000f:F1} t";
                if (!recheck) return;

                foreach (var marker in markers)
                {
                    var item = deck.Find(aircraft => aircraft.Slot == marker.Slot);
                    bool blocked = item != null && !DeckReady(item);
                    bool missing = item == null && !IsEmpty(marker.Slot);
                    marker.Status.text = missing ? "Missing" : blocked ? "Blocked" : item != null ? ShortLabel(item.Definition) : "Empty";
                    marker.Status.color = blocked || missing ? Saved : item != null ? Ink : Muted;
                    marker.Dot.color = blocked || missing ? Saved : item != null ? Accent : Muted;
                    Style(marker.Button, marker.Slot == selected ? Active : Raised);
                }
                var source = loaded.FirstOrDefault(item => item.Slot == selected && selected != Bomber);
                fill.interactable = source != null && Positions.Any(slot =>
                {
                    if (!IsEmpty(slot)) return false;
                    var candidate = new DeckAircraft(slot, source.Definition, source.Loadout);
                    return candidate.HasGeometry && Obstruction(loaded, candidate) == null;
                });
            }

            private static string ShortLabel(AircraftDefinition fighter)
            {
                if (fighter.jsonKey == CourierParasiteFighter.NativeKey) return "FS-20B";
                if (!string.IsNullOrEmpty(fighter.code)) return fighter.code;
                string name = Label(fighter);
                int separator = name.IndexOf(' ');
                return separator > 0 ? name.Substring(0, separator) : name;
            }

            private void FillEmpty()
            {
                var aircraft = SelectedFighter(selected);
                if (selected == Bomber || !aircraft || !fill.interactable) return;
                GameManager.GetLocalPlayer(out Player player);
                var selection = Aac29FighterLoadouts.Resolve(selected, aircraft, player, airbase, hq);
                foreach (var slot in Positions.Where(IsEmpty))
                {
                    var candidate = new DeckAircraft(slot, aircraft, selection);
                    if (!candidate.HasGeometry || Obstruction(deck, candidate) != null) continue;
                    Aac29FighterLoadouts.Save(slot, aircraft, selection);
                    Aac29FighterLoadouts.CopyFlightSettings(selected, slot, aircraft);
                    config[slot.Key].Value = aircraft.jsonKey;
                    deck.Add(candidate);
                }
                RefreshDeck();
                RefreshWeight();
            }

            private void RefreshWeight()
            {
                if (menu) SelectionWeight.Refresh.Invoke(menu, null);
            }

            private static void UpdateStores(HardpointSet[] sets, Loadout loadout, WeaponMount[][] options, TMP_Dropdown[] controls)
            {
                for (int i = 0; i < controls.Length; i++)
                {
                    controls[i].SetValueWithoutNotify(Math.Max(0, Array.IndexOf(options[i], loadout.CourierWeapons()[i])));
                    controls[i].RefreshShownValue();
                    controls[i].interactable = options[i].Length > 1 && !Aac29FighterLoadouts.IsBlocked(sets, loadout, i);
                }
            }

            private TMP_Dropdown Dropdown(string name, Transform parent, Vector2 at, Vector2 size)
            {
                var dropdown = Object.Instantiate(style, parent, false);
                dropdown.name = name;
                dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
                dropdown.navigation = Navigation.defaultNavigation;
                SetRect((RectTransform)dropdown.transform, at, size);
                dropdown.ClearOptions();
                if (dropdown.targetGraphic) dropdown.targetGraphic.color = Raised;
                if (dropdown.captionText)
                {
                    dropdown.captionText.fontSharedMaterial = typography;
                    dropdown.captionText.color = Ink;
                    dropdown.captionText.fontSize = 16;
                    dropdown.captionText.enableAutoSizing = false;
                    dropdown.captionText.enableWordWrapping = false;
                    dropdown.captionText.overflowMode = TextOverflowModes.Ellipsis;
                }
                if (dropdown.itemText)
                {
                    dropdown.itemText.fontSharedMaterial = typography;
                    dropdown.itemText.color = Ink;
                    dropdown.itemText.fontSize = 15;
                    dropdown.itemText.enableAutoSizing = false;
                    dropdown.itemText.enableWordWrapping = false;
                    dropdown.itemText.overflowMode = TextOverflowModes.Ellipsis;
                }
                var list = dropdown.template;
                if (list)
                {
                    list.anchorMin = new Vector2(0f, 0f);
                    list.anchorMax = new Vector2(1f, 0f);
                    list.pivot = new Vector2(.5f, 1f);
                    list.anchoredPosition = new Vector2(0f, -4f);
                    list.sizeDelta = new Vector2(0f, 218f);
                    if (list.TryGetComponent<Image>(out var background)) background.color = Surface;
                }
                dropdown.gameObject.SetActive(true);
                return dropdown;
            }

            private Button Action(string label, Transform parent, Vector2 at, Vector2 size)
            {
                var button = Button(label, parent, at, size, style, false);
                Style(button, Raised);
                Caption(label, button.transform, Vector2.zero, size, 15, Ink, TextAlignmentOptions.Center);
                return button;
            }

            private static void Style(Button button, Color color)
            {
                button.targetGraphic.color = color;
                var states = button.colors;
                states.normalColor = Color.white;
                states.highlightedColor = new Color32(219, 247, 234, 255);
                states.selectedColor = new Color32(214, 245, 231, 255);
                states.pressedColor = new Color32(170, 211, 198, 255);
                states.disabledColor = new Color32(133, 151, 151, 235);
                states.fadeDuration = .08f;
                button.colors = states;
            }

            private TextMeshProUGUI Caption(string label, Transform parent, Vector2 at, Vector2 size, float font, Color tint,
                TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
            {
                var caption = Text(label, parent, at, size, style);
                caption.fontSharedMaterial = typography;
                caption.fontSize = font;
                caption.color = tint;
                caption.alignment = align;
                caption.enableWordWrapping = false;
                caption.overflowMode = TextOverflowModes.Ellipsis;
                return caption;
            }

            private static Material FlatTextMaterial(Material source)
            {
                var material = new Material(source) { name = "Carrier Wing text" };
                if (material.HasProperty("_FaceColor")) material.SetColor("_FaceColor", Color.white);
                if (material.HasProperty("_OutlineWidth")) material.SetFloat("_OutlineWidth", 0f);
                if (material.HasProperty("_GlowPower")) material.SetFloat("_GlowPower", 0f);
                material.DisableKeyword("GLOW_ON");
                material.DisableKeyword("UNDERLAY_ON");
                material.DisableKeyword("UNDERLAY_INNER");
                return material;
            }

            private static RectTransform Box(string name, Transform parent, Vector2 at, Vector2 size, Color color, bool blocks = false)
            {
                var rect = Rect(name, parent, at, size);
                var graphic = rect.gameObject.AddComponent<Image>();
                graphic.color = color;
                graphic.raycastTarget = blocks;
                return rect;
            }

            private static Scrollbar MakeScrollbar(RectTransform viewport)
            {
                var track = Box("Armament scrollbar", viewport, new Vector2(388, 0), new Vector2(8, viewport.sizeDelta.y), Rule, true);
                var area = Rect("Sliding area", track, Vector2.zero, track.sizeDelta);
                var handle = Box("Handle", area, Vector2.zero, track.sizeDelta, Muted, true);
                var bar = track.gameObject.AddComponent<Scrollbar>();
                bar.direction = Scrollbar.Direction.BottomToTop;
                bar.handleRect = handle;
                bar.targetGraphic = handle.GetComponent<Image>();
                return bar;
            }

            private static void Stretch(RectTransform rect, Vector2 min, Vector2 max)
            {
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = min;
                rect.offsetMax = max;
            }
        }
    }

    internal sealed class Aac29WingOverlay : MonoBehaviour
    {
        private RectTransform overlay;
        private Material typography;

        internal void Bind(RectTransform root, RectTransform modal, Vector2 size, Material textMaterial)
        {
            overlay = root;
            typography = textMaterial;
            root.gameObject.AddComponent<Aac29WingLayout>().Bind(root, modal, size);
        }

        private void OnDisable()
        {
            if (overlay) overlay.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (overlay) Destroy(overlay.gameObject);
            if (typography) Destroy(typography);
        }
    }

    internal sealed class Aac29WingLayout : MonoBehaviour
    {
        private RectTransform viewport, panel;
        private Vector2 size;
        private float commitTime = -1f;

        internal void FuelChanged() => commitTime = Time.unscaledTime + .25f;

        private void Update()
        {
            if (commitTime >= 0 && Time.unscaledTime >= commitTime) Commit();
        }

        private void OnDisable() => Commit();

        private void Commit()
        {
            if (commitTime < 0) return;
            commitTime = -1;
            Aac29FighterLoadouts.CommitFuel();
        }

        internal void Bind(RectTransform root, RectTransform modal, Vector2 dimensions)
        {
            viewport = root;
            panel = modal;
            size = dimensions;
            Fit();
        }

        internal void Fit()
        {
            if (!panel) return;
            var area = viewport.rect.size;
            float readableScale = Mathf.Clamp(950f / Mathf.Max(1, Screen.height), 1f, 1.28f);
            float scale = Mathf.Min(readableScale, (area.x - 28f) / size.x, (area.y - 28f) / size.y);
            panel.localScale = Vector3.one * Mathf.Max(.1f, scale);
        }

        private void OnRectTransformDimensionsChange() => Fit();
    }
}