using System;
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
            private const float ViewHeight = 330f, RowHeight = 41f, StoreHeight = 32f, RowWidth = 462f;

            private sealed class FighterRow
            {
                internal Slot Slot;
                internal RectTransform Frame, Header, Details, Arrow;
                internal TMP_Dropdown Variant;
                internal Button Toggle;
            }

            internal readonly RectTransform Root;
            private readonly TMP_Dropdown style;
            private readonly AircraftSelectionMenu menu;
            private readonly Airbase airbase;
            private readonly FactionHQ hq;
            private readonly AircraftDefinition[] variants;
            private readonly RectTransform content;
            private readonly ScrollRect scroll;
            private readonly FighterRow[] rows;
            private FighterRow expanded;

            internal FighterPanel(Transform row, TMP_Dropdown style, AircraftSelectionMenu menu, Airbase airbase, FactionHQ hq)
            {
                this.style = style;
                this.menu = menu;
                this.airbase = airbase;
                this.hq = hq;
                variants = Available();

                Root = Panel("AAC-29 fighter slots", row, new Vector2(504, 398));
                Text("AAC-29 fighter slots", Root, new Vector2(16, 354), new Vector2(330, 34), style);
                Button("Close", Root, new Vector2(410, 356), new Vector2(80, 32), style)
                    .onClick.AddListener(() => Root.gameObject.SetActive(false));

                var view = Rect("Fighter slot viewport", Root, new Vector2(12, 14), new Vector2(478, ViewHeight));
                view.gameObject.AddComponent<Image>().color = Color.clear;
                view.gameObject.AddComponent<RectMask2D>();
                content = Rect("Fighter slot rows", view, Vector2.zero, new Vector2(RowWidth, ViewHeight));
                content.anchorMin = content.anchorMax = content.pivot = Vector2.up;
                scroll = view.gameObject.AddComponent<ScrollRect>();
                scroll.viewport = view;
                scroll.content = content;
                scroll.horizontal = false;
                scroll.movementType = ScrollRect.MovementType.Clamped;
                scroll.scrollSensitivity = 30f;
                scroll.verticalScrollbar = Scrollbar(view);
                scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

                rows = Positions.Select(AddRow).ToArray();
                Arrange(null);
                Root.gameObject.SetActive(false);
            }

            private static Scrollbar Scrollbar(RectTransform view)
            {
                var track = Rect("Scroll fighter slots", view, new Vector2(467, 0), new Vector2(9, ViewHeight));
                var image = track.gameObject.AddComponent<Image>();
                image.color = new Color(.10f, .17f, .18f);
                var handle = Rect("Handle", track, Vector2.zero, Vector2.zero);
                var grip = handle.gameObject.AddComponent<Image>();
                grip.color = new Color(.38f, .58f, .56f);
                var bar = track.gameObject.AddComponent<Scrollbar>();
                bar.direction = UnityEngine.UI.Scrollbar.Direction.BottomToTop;
                bar.handleRect = handle;
                bar.targetGraphic = grip;
                return bar;
            }

            private FighterRow AddRow(Slot slot)
            {
                var row = new FighterRow { Slot = slot };
                row.Frame = Rect("AAC29 slot " + slot.Key, content, Vector2.zero, new Vector2(RowWidth, RowHeight));
                row.Header = Rect("Slot header", row.Frame, Vector2.zero, new Vector2(RowWidth, RowHeight));
                Text(slot.Label, row.Header, new Vector2(4, 4), new Vector2(188, 34), style);
                row.Variant = Dropdown("AAC29 fighter " + slot.Key, row.Header, new Vector2(193, 4), new Vector2(229, 34));
                row.Variant.AddOptions(new[] { "Empty" }.Concat(variants.Select(Label)).ToList());
                row.Variant.SetValueWithoutNotify(Array.FindIndex(variants, d => d.jsonKey == Chosen(slot)) + 1);
                row.Variant.RefreshShownValue();

                row.Toggle = Button("AAC29 armament toggle " + slot.Key, row.Header, new Vector2(428, 4), new Vector2(32, 34), style, false);
                row.Arrow = Rect("Chevron", row.Toggle.transform, new Vector2(16, 17), Vector2.zero);
                AddChevronStroke(row.Arrow, -1f, style.captionText.color);
                AddChevronStroke(row.Arrow, 1f, style.captionText.color);
                UpdateToggle(row);
                row.Toggle.onClick.AddListener(() => Open(expanded == row ? null : row));
                row.Variant.onValueChanged.AddListener(index =>
                {
                    config[slot.Key].Value = index == 0 ? "" : variants[index - 1].jsonKey;
                    UpdateToggle(row);
                    if (expanded == row) Open(row.Toggle.interactable ? row : null);
                    RefreshWeight();
                });
                return row;
            }

            private AircraftDefinition Fighter(FighterRow row) => row.Variant.value > 0 ? variants[row.Variant.value - 1] : null;

            private static void AddChevronStroke(RectTransform arrow, float side, Color color)
            {
                var stroke = Rect("Stroke", arrow, Vector2.zero, new Vector2(9, 2));
                stroke.pivot = new Vector2(.5f, .5f);
                stroke.anchoredPosition = new Vector2(side * 3.2f, 0);
                stroke.localRotation = Quaternion.Euler(0, 0, side * 40f);
                var image = stroke.gameObject.AddComponent<Image>();
                image.color = color;
                image.raycastTarget = false;
            }

            private void UpdateToggle(FighterRow row)
            {
                row.Toggle.interactable = CourierParasiteFighter.Sets(Fighter(row)).Any(set => set?.weaponOptions?.Any(m => m) == true);
                row.Arrow.localRotation = expanded == row ? Quaternion.Euler(0, 0, 180) : Quaternion.identity;
            }

            private TMP_Dropdown Dropdown(string name, Transform parent, Vector2 position, Vector2 size)
            {
                var dropdown = Object.Instantiate(style, parent, false);
                dropdown.name = name;
                dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
                dropdown.navigation = Navigation.defaultNavigation;
                SetRect((RectTransform)dropdown.transform, position, size);
                dropdown.ClearOptions();
                dropdown.gameObject.SetActive(true);
                return dropdown;
            }

            private void Open(FighterRow row)
            {
                var previous = expanded;
                expanded = row;
                if (previous != null)
                {
                    previous.Details.name += " (closing)";
                    previous.Details.gameObject.SetActive(false);
                    Object.Destroy(previous.Details.gameObject);
                    previous.Details = null;
                    UpdateToggle(previous);
                }
                if (row != null)
                {
                    BuildArmament(row);
                    UpdateToggle(row);
                }
                Arrange(row);
            }

            private void BuildArmament(FighterRow row)
            {
                var fighter = Fighter(row);
                var sets = CourierParasiteFighter.Sets(fighter);
                float height = sets.Length * StoreHeight + 10;
                row.Details = Rect("AAC29 armament " + row.Slot.Key, row.Frame, Vector2.zero, new Vector2(RowWidth, height));
                row.Details.gameObject.AddComponent<Image>().color = new Color(.08f, .14f, .15f, 1f);
                GameManager.GetLocalPlayer(out Player player);
                var loadout = Aac29FighterLoadouts.Resolve(row.Slot, fighter, player, airbase, hq);
                var options = sets.Select(set => Aac29FighterLoadouts.Options(set, player, airbase, hq)).ToArray();
                var controls = new TMP_Dropdown[sets.Length];

                for (int i = 0; i < sets.Length; i++)
                {
                    int index = i;
                    float y = height - 5 - (i + 1) * StoreHeight;
                    var label = Text(sets[i]?.name ?? "Hardpoint " + (i + 1), row.Details, new Vector2(12, y), new Vector2(174, 28), style);
                    label.fontSize = 15;
                    label.enableWordWrapping = false;
                    label.overflowMode = TextOverflowModes.Ellipsis;
                    var dropdown = controls[i] = Dropdown("AAC29 store " + i, row.Details, new Vector2(193, y), new Vector2(257, 28));
                    dropdown.AddOptions(options[i].Select(m => m ? m.mountName : "Empty").ToList());
                    dropdown.onValueChanged.AddListener(selection =>
                    {
                        if (!dropdown.interactable) return;
                        loadout.weapons[index] = options[index][selection];
                        Aac29FighterLoadouts.Save(row.Slot, fighter, loadout);
                        UpdateStores(sets, loadout, options, controls);
                        RefreshWeight();
                    });
                }
                UpdateStores(sets, loadout, options, controls);
            }

            private static void UpdateStores(HardpointSet[] sets, Loadout loadout, WeaponMount[][] options, TMP_Dropdown[] controls)
            {
                for (int i = 0; i < controls.Length; i++)
                {
                    controls[i].SetValueWithoutNotify(Math.Max(0, Array.IndexOf(options[i], loadout.weapons[i])));
                    controls[i].RefreshShownValue();
                    controls[i].interactable = options[i].Length > 1 && !Aac29FighterLoadouts.IsBlocked(sets, loadout, i);
                }
            }

            private void Arrange(FighterRow focus)
            {
                float height = rows.Sum(r => RowHeight + (r.Details ? r.Details.rect.height : 0));
                content.sizeDelta = new Vector2(RowWidth, height);
                float top = 0f, focusTop = 0f;
                foreach (var row in rows)
                {
                    float detailsHeight = row.Details ? row.Details.rect.height : 0f;
                    float rowHeight = RowHeight + detailsHeight;
                    if (row == focus) focusTop = top;
                    SetRect(row.Frame, new Vector2(0, height - top - rowHeight), new Vector2(RowWidth, rowHeight));
                    row.Header.anchoredPosition = new Vector2(0, detailsHeight);
                    top += rowHeight;
                }
                scroll.StopMovement();
                content.anchoredPosition = new Vector2(0, Mathf.Clamp(focusTop, 0, Mathf.Max(0, height - ViewHeight)));
            }

            private void RefreshWeight()
            {
                if (menu) SelectionWeight.Refresh.Invoke(menu, null);
            }
        }
    }
}
