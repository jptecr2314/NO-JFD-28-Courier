using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Japensou.NuclearOption.Superheavy
{
    // BG armament only. Native application/persistence belongs to the runtime;
    // opening, dragging or cancelling this panel never changes the real loadout.
    internal static class SuperheavyWeaponsOrganizerMenu
    {
        private const string OrganizerName = "BGWeaponsOrganizer";
        private const float PanelWidth = 1176f, PanelHeight = 700f, SnapMeters = .1f;
        private static readonly Color PanelColor = new Color32(10,27,24,255);
        private static readonly Color DeckColor = new Color32(6,19,17,255);
        private static readonly Color BayColor = SuperheavyNativeMenuStyle.Control;
        private static readonly Color LabelColor = new Color32(230,248,234,255);
        private static readonly Color ActiveColor = SuperheavyNativeMenuStyle.Selected;
        private static readonly Color ErrorColor = new Color(1f, .65f, .57f, 1f);
        private static readonly Color WarningColor = new Color(.98f, .79f, .45f, 1f);
        private static readonly Regex IndexedIssue = new Regex(@"(?:placement|routing)\[(\d+)(?:,\d+)?\]", RegexOptions.CultureInvariant);
        private static readonly Regex OtherItem = new Regex(@"(?:envelope|array|gun)\[(\d+)\]", RegexOptions.CultureInvariant);

        internal static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(NativeLoadoutPatch)).Patch();
        }

        [HarmonyPatch(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft))]
        private static class NativeLoadoutPatch
        {
            private static void Postfix(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
                List<WeaponSelector> ___weaponSelectors, TMP_Dropdown ___liveryDropdown)
            {
                if (___backgroundTransform == null) return;
                var old = ___backgroundTransform.Find(OrganizerName);
                if (old != null)
                {
                    var previousVisibility = old.GetComponent<LegacyVisibility>();
                    if (previousVisibility != null) previousVisibility.Restore();
                    foreach (var pump in old.GetComponentsInChildren<ValidationPump>(true)) pump.Stop();
                    old.gameObject.SetActive(false); old.name += " (closing)";
                    UnityEngine.Object.Destroy(old.gameObject);
                }
                if (GameManager.gameState != GameState.SinglePlayer || ___aircraft == null ||
                    ___aircraft.definition?.jsonKey != "jp_bg280_bomber" || ___liveryDropdown == null) return;
                RectTransform row = null;
                try
                {
                    if (SuperheavySpatialWeaponsRuntime.UsesNativeBaySelectors(___aircraft))
                    {
                        // Keep the real Forward/Mid/Rear armament cards usable.
                        // Removed ventral stations stay hidden, with restoration
                        // handled identically when another aircraft is selected.
                        row = At(OrganizerName, ___backgroundTransform, 0f, 0f, 0f, 0f);
                        row.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                        row.gameObject.AddComponent<LegacyVisibility>().Hide(___weaponSelectors?
                            .Where((s,i) => s != null && (i == 5 || i == 6)).Select(s => s.gameObject));
                        return;
                    }
                    // Runtime explicitly grants ownership of just the three
                    // former chamber controls. Defense/wing/livery controls stay native.
                    if (!SuperheavySpatialWeaponsRuntime.CanManage(__instance, ___aircraft)) return;
                    row = At(OrganizerName, ___backgroundTransform, 0f, 0f, 180f, 80f);
                    row.SetAsFirstSibling();
                    var sizing = row.gameObject.AddComponent<LayoutElement>(); sizing.minWidth = 160f; sizing.flexibleWidth = 3f;
                    var manage = Button(Rect("ManageArmamentButton", row, Vector2.zero, Vector2.one,
                        new Vector2(4f, 14f), new Vector2(-4f, -14f)), ___liveryDropdown.captionText, "Manage armament");
                    var panel = Rect("WeaponBayPanel", row, Vector2.up, Vector2.up, new Vector2(0f, 8f), new Vector2(PanelWidth, PanelHeight + 8f));
                    var view = new Hold(__instance, ___aircraft, panel, ___liveryDropdown);
                    manage.onClick.AddListener(view.Toggle); panel.gameObject.SetActive(false);
                    var hidden = row.gameObject.AddComponent<LegacyVisibility>();
                    // Preserve native indices for save compatibility, but do
                    // not expose the removed BG ventral stations as cards.
                    hidden.Hide(___weaponSelectors?.Where((s,i) => s != null && (i < 3 || i == 5 || i == 6)).Select(s => s.gameObject));
                }
                catch (Exception error)
                {
                    if (row != null) { row.gameObject.SetActive(false); UnityEngine.Object.Destroy(row.gameObject); }
                    Debug.LogWarning("BG armament organizer could not be displayed: " + error);
                }
            }
        }

        private sealed class LegacyVisibility : MonoBehaviour
        {
            private readonly List<GameObject> controls = new List<GameObject>();
            internal void Hide(IEnumerable<GameObject> cards)
            {
                if (cards == null) return;
                foreach (var card in cards) if (card != null && card.activeSelf) { controls.Add(card); card.SetActive(false); }
            }
            internal void Restore() { foreach (var card in controls) if (card != null) card.SetActive(true); controls.Clear(); }
            private void LateUpdate() { foreach (var card in controls) if (card != null && card.activeSelf) card.SetActive(false); }
            private void OnDestroy() { Restore(); }
        }

        // Unity only polls a pure-data worker. It never renders from a task or
        // calls a native game API there. Disabling/destroying the panel also
        // invalidates its generation before a completed task can publish.
        private sealed class ValidationPump : MonoBehaviour
        {
            internal Hold View;
            private void Update() { View?.PumpValidation(); }
            internal void Stop() { View?.CancelValidation(); }
            private void OnDisable() { Stop(); }
            private void OnDestroy() { Stop(); View = null; }
        }

        private sealed class ValidationProgress
        {
            private int done, total;
            internal void Report(int current, int count) { Volatile.Write(ref done, current); Volatile.Write(ref total, count); }
            internal int Done => Volatile.Read(ref done);
            internal int Total => Volatile.Read(ref total);
        }

        private sealed class ValidationJob
        {
            internal int Generation;
            internal bool Full;
            internal string GoodMessage, FailureNote;
            internal WeaponPlacement[] Items;
            internal WeaponPlanGeometry Geometry;
            internal CancellationTokenSource Cancellation;
            internal ValidationProgress Progress;
            internal Task<WeaponPlanValidation> Task;
        }

        private sealed class ResolveJob
        {
            internal int Generation;
            internal WeaponPlanGeometry Geometry;
            internal CancellationTokenSource Cancellation;
            internal ValidationProgress Progress;
            internal Task<WeaponPlanResolveResult> Task;
        }

        private sealed class Hold
        {
            private readonly LoadoutSelector selector;
            private readonly Aircraft aircraft;
            private readonly RectTransform panel, viewport, content, deck;
            private readonly ScrollRect scroll;
            private readonly TMP_Text style, title, dimensions, catalogDetails, selectionDetails, mass, status, zoomLabel;
            private readonly TMP_Dropdown catalogDropdown, loadedDropdown, heightDropdown;
            private readonly TMP_InputField quantity, across, along, height;
            private readonly Button add, remove, rotate, earlier, later, apply, focus, fillBay, clearBay, resolve;
            private bool batchBusy;
            private readonly Button[] loadButtons=new Button[3],saveButtons=new Button[3];
            private readonly TMP_Text[] presetNames=new TMP_Text[3];
            private readonly Image preview,volumeBar;
            private readonly TMP_Text stats,guide;
            private readonly BayManifestRows manifest;
            private readonly Dictionary<string,int> byId=new Dictionary<string,int>(StringComparer.Ordinal);
            private const string Instructions="Select to edit   /   Drag to move   /   Right-click to remove one";
            private void Tip(string text){guide.text=text??Instructions;}
            private void SelectGroupItem(int i){
                heightDropdown.value=0;Select(i);FocusSelected(false);
            }
            private void AddOne(int index){
                if(index<0||index>=draft.Count||!byId.TryGetValue(draft[index].Spec.Id,out int pos))return;
                catalogDropdown.value=pos;StartBatch(1);
            }
            private void RemoveOne(int index){
                if(index<0||index>=draft.Count||batchBusy||resolveJob!=null||dragging)return;
                CancelValidation();draft.RemoveAt(index);dirty=true;
                selected=Math.Min(selected>index?selected-1:selected,draft.Count-1);
                RebuildDeck();ValidateAndReport("Removed one item.");
            }
            private readonly Button nextIssue;
            private int problem=-1;
            private static readonly Color Mint=new Color32(142,235,175,255);
            private void Preset(int slot,bool store)
            {
                if(batchBusy||dragging||resolveJob!=null)return;
                var runtime=SuperheavySpatialWeaponsRuntime.Presets[slot];
                if(store){
                    if(validationJob!=null||validation==null||!fullValidation||!validation.CanApplyNative||draft.Count==0)return;
                    runtime.Value=SuperheavySpatialWeaponsRuntime.Encode(draft);
                    RefreshControls();Report($"Saved local plan {slot+1}. Apply to equip the aircraft.");return;
                }
                if(!SuperheavySpatialWeaponsRuntime.Recall(aircraft,slot,out var restored,out var reason)){
                    Report("Preset unavailable. "+Friendly(reason),true);return;
                }
                CancelValidation();draft.Clear();draft.AddRange(restored);dirty=true;selected=draft.Count-1;
                RebuildDeck();ValidateAndReport($"Plan {slot+1} loaded. Apply to equip.");
            }
            private void FocusProblem(){
                if(validation==null)return;
                var bad=validation.Issues.Select(x=>IndexedIssue.Match(x)).Where(x=>x.Success)
                    .Select(x=>int.Parse(x.Groups[1].Value,CultureInfo.InvariantCulture)).Where(i=>i>=0&&i<draft.Count).Distinct().OrderBy(x=>x).ToList();
                if(bad.Count==0)return;
                problem=bad.FirstOrDefault(i=>i>problem);
                if(!bad.Contains(problem))problem=bad[0];
                heightDropdown.value=0;Select(problem);FocusSelected();
            }
            private void UpdateSummary(bool busy){
                var spec=catalog.Count==0?null:catalog[Mathf.Clamp(catalogDropdown.value,0,catalog.Count-1)];
                var mount=SuperheavyArmamentCatalog.ResolveMount(spec?.Id);
                preview.sprite=mount&&mount.info?mount.info.weaponIcon:null;
                preview.enabled=preview.sprite!=null;
                
                double volume=0,cost=0;bool known=true;
                foreach(var item in draft){
                    var a=item.Spec;
                    volume+=a.Length*a.Width*a.Height;
                    var m=SuperheavyArmamentCatalog.ResolveMount(a.Id);
                    if(!m||!m.info){known=false;continue;}
                    // WeaponChecker.GetMountCost, one station per placement, in millions.
                    cost+=m.emptyCost+(m.Cargo?0d:(double)m.info.costPerRound*m.ammo);
                }
                double fraction=volume/(geometry.Width*geometry.Length*geometry.Height);
                volumeBar.rectTransform.sizeDelta=new Vector2(329*Mathf.Clamp01((float)fraction),4);
                string value=!known?"--":cost>0&&cost<.01?"$"+(cost*1000).ToString("0.##")+"k":"$"+cost.ToString("0.##")+"M";
                stats.text=$"Volume ~{fraction:P0}     /     Est. {value}";
                bool usable=!busy&&!dragging;
                nextIssue.interactable=usable&&validation!=null&&validation.Issues.Any(x=>IndexedIssue.IsMatch(x));
                for(int i=0;i<3;i++){
                    bool occupied=!string.IsNullOrEmpty(SuperheavySpatialWeaponsRuntime.Presets[i]?.Value);
                    presetNames[i].text=$"Plan {i+1}  /  "+(occupied?"saved":"empty");
                    loadButtons[i].interactable=usable&&occupied;
                    saveButtons[i].interactable=usable&&draft.Count>0&&validationJob==null&&fullValidation&&validation!=null&&validation.CanApplyNative;
                }
            }
            private ResolveJob batchJob;
            private readonly List<WeaponItemSpec> catalog = new List<WeaponItemSpec>();
            private readonly List<WeaponPlacement> draft = new List<WeaponPlacement>();
            // A row lives as long as the panel. Event handlers capture the row index once,
            // never a placement from a previous draft.
            private readonly List<RectTransform> blocks = new List<RectTransform>();
            private readonly List<Image> outlines = new List<Image>();
            private readonly List<Image> grid = new List<Image>();
            private int activeGrid;
            private readonly List<List<Image>> physicalShapes = new List<List<Image>>();
            private readonly List<TMP_Text> numbers = new List<TMP_Text>();
            private readonly List<float> shownHeights = new List<float>();
            private WeaponPlanGeometry geometry;
            private WeaponPlanValidation validation;
            private ValidationJob validationJob;
            private ResolveJob resolveJob;
            private int validationGeneration;
            private bool fullValidation;
            private float nextProgressUpdate;
            private int selected = -1;
            private bool dirty, updating, dragging;
            private float pixelsPerMeter;
            // Pointer coordinates are already in deck-local units after the
            // inverse transform. Keep item geometry stable across zoom levels.
            private const float MapUnits = 22f;
            private Vector2 dragOffset;

            internal Hold(LoadoutSelector selector, Aircraft aircraft, RectTransform panel, TMP_Dropdown template)
            {
                this.selector = selector; this.aircraft = aircraft; this.panel = panel; style = template.captionText;
                geometry = SuperheavySpatialWeaponsRuntime.GetGeometry(aircraft);
                if (!GeometryAvailable(geometry))
                    throw new InvalidOperationException("Measured BG weapons bay geometry is unavailable.");
                Fill(panel, PanelColor).raycastTarget = true;
                var section=new Color32(17,41,35,255);
                Fill(At("LoadSummary",panel,18,80,355,295),section);
                Fill(At("CatalogPanel",panel,387,80,368,295),section);
                Fill(At("EditPanel",panel,769,80,389,295),section);
                guide=Label(At("BayHint",panel,18,379,790,28),style,Instructions,16f,TextAlignmentOptions.MidlineLeft);guide.color=Mint;
                var groupRoot=At("WeaponGroups",panel,18,199,355,176);
                title = Label(At("ArmamentTitle", panel, 18f, 648f, 510f, 37f), style, "Armament Organizer 2.0  /  BG-280", 25f, TextAlignmentOptions.MidlineLeft);
                Button(At("CloseArmamentButton", panel, 1125f, 648f, 33f, 34f), style, "×").onClick.AddListener(Close);
                dimensions = Label(At("BayDimensions", panel, 542f, 648f, 245f, 34f), style, "", 16f, TextAlignmentOptions.MidlineLeft);
                Button(At("ZoomOut", panel, 804f, 648f, 36f, 34f), style, "-").onClick.AddListener(() => Zoom(.75f));
                Button(At("ZoomFit", panel, 845f, 648f, 55f, 34f), style, "Fit").onClick.AddListener(Fit);
                Button(At("ZoomIn", panel, 905f, 648f, 36f, 34f), style, "+").onClick.AddListener(() => Zoom(1.333333f));
                zoomLabel = Label(At("ZoomScale", panel, 823f, 379f, 335f, 28f), style, "", 14f, TextAlignmentOptions.MidlineLeft);
                focus = Button(At("FocusSelected", panel, 950f, 648f, 165f, 34f), style, "Show selected"); focus.onClick.AddListener(FocusSelected);
                var map = At("WeaponsMapScroll", panel, 18f, 414f, 1140f, 219f); Fill(map, DeckColor).raycastTarget = true;
                scroll = map.gameObject.AddComponent<ScrollRect>(); scroll.horizontal = true; scroll.vertical = true; scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 28f;
                viewport = Rect("WeaponsMapViewport", map, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));
                Fill(viewport, DeckColor); viewport.gameObject.AddComponent<RectMask2D>();
                content = Rect("WeaponsMapContent", viewport, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero); content.pivot = Vector2.up;
                deck = Rect("WeaponBayMap", content, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero); deck.pivot = Vector2.up;
                scroll.viewport = viewport; scroll.content = content;

                Label(At("ChooseArmamentLabel", panel, 399f, 331f, 77f, 32f), style, "ADD", 17f, TextAlignmentOptions.MidlineLeft);
                catalogDropdown = Dropdown(template, panel, "WeaponsCatalogDropdown", 476f, 331f, 267f, 34f);
                catalogDropdown.onValueChanged.AddListener(_ =>
                {
                    if (updating) return;
                    RefreshControls();
                    if (catalog.Count > 0 && !batchBusy && resolveJob == null && validationJob == null &&
                        (validation == null || validation.CanApplyNative))
                        Report("Choose Add or Fill available, then Apply to loadout.");
                });
                catalogDetails = Label(At("ArmamentCatalogDetails", panel, 399f, 271f, 215f, 49f), style, "", 14f, TextAlignmentOptions.TopLeft);
                fillBay = Button(At("FillWeaponBayButton", panel, 602f, 232f, 141f, 32f), style, "Fill available"); fillBay.onClick.AddListener(FillAvailable);
                clearBay = Button(At("ClearWeaponBayButton", panel, 264f, 153f, 97f, 32f), style, "Clear all"); clearBay.onClick.AddListener(ClearAll);
                resolve = Button(At("ResolveWeaponConflictsButton", panel, 959f, 89f, 187f, 33f), style, "Resolve conflicts"); resolve.onClick.AddListener(ResolveConflicts);
                Label(At("QuantityLabel", panel, 399f, 236f, 66f, 25f), style, "Quantity", 15f, TextAlignmentOptions.MidlineLeft);
                quantity = Input(At("WeaponsQuantity", panel, 468f, 232f, 50f, 32f), style, "1", true);
                add = Button(At("AddWeaponButton", panel, 524f, 232f, 72f, 32f), style, "Add"); add.onClick.AddListener(Add);
                remove = Button(At("RemoveWeaponButton", panel, 1057f, 169f, 89f, 32f), style, "Remove"); remove.onClick.AddListener(Remove);
                Label(At("LoadedArmamentLabel", panel, 781f, 331f, 62f, 32f), style, "EDIT", 17f, TextAlignmentOptions.MidlineLeft);
                loadedDropdown = Dropdown(template, panel, "LoadedWeaponsDropdown", 843f, 331f, 303f, 34f);
                loadedDropdown.onValueChanged.AddListener(value => { if (!updating) Select(value); });
                selectionDetails = Label(At("SelectedWeaponDetails", panel, 781f, 266f, 365f, 58f), style, "", 17f, TextAlignmentOptions.TopLeft);
                Label(At("AcrossLabel", panel, 781f, 241f, 117f, 20f), style, "Across bay (m)", 14f, TextAlignmentOptions.MidlineLeft);
                Label(At("AlongLabel", panel, 904f, 241f, 117f, 20f), style, "From nose (m)", 14f, TextAlignmentOptions.MidlineLeft);
                Label(At("HeightLabel", panel, 1027f, 241f, 119f, 20f), style, "Above floor (m)", 14f, TextAlignmentOptions.MidlineLeft);
                across = Input(At("WeaponAcrossInput", panel, 781f, 209f, 117f, 29f), style, "0.0");
                along = Input(At("WeaponAlongInput", panel, 904f, 209f, 117f, 29f), style, "0.0");
                height = Input(At("WeaponHeightInput", panel, 1027f, 209f, 119f, 29f), style, "0.0");
                across.onEndEdit.AddListener(_ => EditCoordinates(0)); along.onEndEdit.AddListener(_ => EditCoordinates(1)); height.onEndEdit.AddListener(_ => EditCoordinates(2));
                rotate = Button(At("RotateWeaponButton", panel, 781f, 169f, 87f, 32f), style, "Turn 90°"); rotate.onClick.AddListener(Rotate);
                earlier = Button(At("EarlierWeaponButton", panel, 874f, 169f, 87f, 32f), style, "Earlier"); earlier.onClick.AddListener(() => Reorder(-1));
                later = Button(At("LaterWeaponButton", panel, 967f, 169f, 84f, 32f), style, "Later"); later.onClick.AddListener(() => Reorder(1));
                heightDropdown = Dropdown(template, panel, "WeaponsHeightView", 781f, 129f, 365f, 32f);
                heightDropdown.onValueChanged.AddListener(_ => { if (!updating) RefreshColors(); });
                mass = Label(At("WeaponsMass", panel, 30f, 153f, 229f, 32f), style, "", 17f, TextAlignmentOptions.MidlineLeft);
                status = Label(At("WeaponsPlanStatus", panel, 18f, 9f, 774f, 60f), style, "", 16f, TextAlignmentOptions.TopLeft);
                selectionDetails.enableAutoSizing=true;selectionDetails.fontSizeMin=10f;selectionDetails.fontSizeMax=17f;
                catalogDetails.enableAutoSizing=true;catalogDetails.fontSizeMin=10f;catalogDetails.fontSizeMax=16f;
                apply = Button(At("ApplyWeaponsButton", panel, 928f, 18f, 230f, 43f), style, "Apply to loadout"); apply.onClick.AddListener(Apply);
                Button(At("CancelWeaponsButton", panel, 798f, 18f, 119f, 43f), style, "Cancel").onClick.AddListener(Close);
                preview=Fill(At("WeaponProfile",panel,614,270,129,54),Mint);preview.preserveAspect=true;preview.raycastTarget=false;
                Fill(At("VolumeTrack",panel,30,98,329,5),BayColor).raycastTarget=false;
                volumeBar=Fill(At("Volume",panel,30,98,329,5),Mint);
                volumeBar.rectTransform.pivot=Vector2.zero;volumeBar.rectTransform.anchoredPosition=new Vector2(30,98);
                stats=Label(At("PlanTotals",panel,30,109,329,33),style,"",16,TextAlignmentOptions.MidlineLeft);
                Label(At("Presets",panel,399,199,340,26),style,"LOCAL PRESETS",15,TextAlignmentOptions.MidlineLeft).color=Mint;
                for(int i=0;i<3;i++){
                    int slot=i;float y=161-36*i;
                    presetNames[i]=Label(At("Slot"+i,panel,399,y,174,30),style,"",15,TextAlignmentOptions.MidlineLeft);
                    loadButtons[i]=Button(At("LoadPlan"+i,panel,579,y,79,30),style,"Load");
                    saveButtons[i]=Button(At("SavePlan"+i,panel,664,y,79,30),style,"Save");
                    loadButtons[i].onClick.AddListener(()=>Preset(slot,false));
                    saveButtons[i].onClick.AddListener(()=>Preset(slot,true));
                }
                nextIssue=Button(At("NextConflict",panel,781,89,171,33),style,"Next conflict");
                nextIssue.onClick.AddListener(FocusProblem);
                panel.gameObject.AddComponent<ValidationPump>().View = this;
                SuperheavyNativeMenuStyle.Apply(panel, template);
                manifest=new BayManifestRows(groupRoot,style.font,true,SelectGroupItem,RemoveOne,AddOne,
                    i=>draft.Count<SuperheavySpatialWeaponsRuntime.MaximumItems&&byId.ContainsKey(draft[i].Spec.Id),Tip);
                Fit();
            }

            internal void Toggle()
            {
                if (panel.gameObject.activeSelf) { Close(); return; }
                CancelValidation();
                geometry = SuperheavySpatialWeaponsRuntime.GetGeometry(aircraft);
                if (!GeometryAvailable(geometry))
                { Debug.LogWarning("BG armament organizer: measured bay geometry is unavailable."); return; }
                draft.Clear(); draft.AddRange(SuperheavySpatialWeaponsRuntime.GetPlan(aircraft) ?? Array.Empty<WeaponPlacement>());
                catalog.Clear();
                catalog.AddRange(SuperheavySpatialWeaponsRuntime.GetCatalog(aircraft)
                    .Where(s => s.Kind == SpatialWeaponKind.Gun || s.MountedRounds == 1));
                selected = draft.Count > 0 ? 0 : -1; dirty = false; dragging = false;
                byId.Clear();for(int i=0;i<catalog.Count;i++)byId[catalog[i].Id]=i;
                catalogDropdown.ClearOptions(); catalogDropdown.AddOptions(catalog.Select(CatalogName).ToList()); catalogDropdown.SetValueWithoutNotify(0); catalogDropdown.RefreshShownValue();
                FitPanel(); panel.gameObject.SetActive(true); Fit(); DrawBay(); RebuildDeck();
                ValidateAndReport("Add an item or drag one to a new position. Apply to use this plan.");
            }
            private void Close()
            {
                CancelValidation();
                dragging = false; catalogDropdown.Hide(); loadedDropdown.Hide(); heightDropdown.Hide(); panel.gameObject.SetActive(false);
            }
            private void FitPanel()
            {
                var canvas = panel.parent.GetComponentInParent<Canvas>(true); var root = canvas == null ? null : canvas.rootCanvas.transform as RectTransform;
                float factor = root == null ? 1f : Mathf.Min(1f, (root.rect.width - 32f) / PanelWidth, (root.rect.height - 32f) / PanelHeight);
                panel.localScale = Vector3.one * Mathf.Clamp(factor, .15f, 1.4f);
                if(root!=null){
                    var canvasLayer=panel.GetComponent<Canvas>()??panel.gameObject.AddComponent<Canvas>();
                    canvasLayer.overrideSorting=true;canvasLayer.sortingOrder=root.GetComponent<Canvas>().sortingOrder+40;
                    if(!panel.GetComponent<GraphicRaycaster>())panel.gameObject.AddComponent<GraphicRaycaster>();
                    panel.position=root.TransformPoint(root.rect.center);
                }
            }
            private void Fit()
            {
                if (geometry == null) return;
                SetScale(Mathf.Min(201f / geometry.Width, 1100f / geometry.Length));
                scroll.horizontalNormalizedPosition = .5f; scroll.verticalNormalizedPosition = 1f;
            }
            private void Zoom(float factor) { SetScale(pixelsPerMeter * factor); if (selected >= 0) FocusSelected(false); }
            private void SetScale(float value)
            {
                pixelsPerMeter = Mathf.Clamp(value, 8f, 120f);
                float w = geometry.Width * pixelsPerMeter, h = geometry.Length * pixelsPerMeter;
                content.sizeDelta = new Vector2(Mathf.Max(1132f, h + 24f), Mathf.Max(211f, w + 10f));
                var logicalSize = new Vector2(geometry.Width, geometry.Length) * MapUnits;
                deck.sizeDelta = logicalSize;
                deck.localScale = new Vector3(pixelsPerMeter / MapUnits, pixelsPerMeter / MapUnits, 1f);
                // Keep the solver and pointer conversion in native bay coordinates.
                deck.localRotation=Quaternion.Euler(0,0,90);
                deck.anchoredPosition=new Vector2((content.sizeDelta.x-h)*.5f,-(content.sizeDelta.y+w)*.5f);
                zoomLabel.text="Red: placement   /   Gold: exit path";
            }
            private void DrawBay()
            {
                if (!deck.TryGetComponent<Image>(out var image)) image = Fill(deck, BayColor); image.color = BayColor;
                float w = geometry.Width * MapUnits, h = geometry.Length * MapUnits;
                activeGrid = 0;
                for (int m = 1; m < geometry.Length; m++) GridLine("LengthGrid", 0, m * MapUnits, w, m % 5 == 0 ? 1.2f : .55f, new Color(.36f, .48f, .54f, m % 5 == 0 ? .65f : .3f));
                for (int m = 1; m < geometry.Width; m++) GridLine("WidthGrid", m * MapUnits, 0, .6f, h, new Color(.36f, .48f, .54f, .35f));
                foreach (var exit in geometry.ExitZones ?? Array.Empty<WeaponExitZone>())
                {
                    float left = (exit.Left - geometry.LeftX) * MapUnits, top = (geometry.FrontZ - exit.Front) * MapUnits;
                    float width = (exit.Right - exit.Left) * MapUnits, length = (exit.Front - exit.Aft) * MapUnits;
                    GridLine("ReleaseOpening", left, top, width, length, new Color(.10f, .36f, .38f, .38f));
                }
                GridLine("BayEdgeTop", 0, 0, w, 2, LabelColor); GridLine("BayEdgeAft", 0, h - 2, w, 2, LabelColor);
                GridLine("BayEdgePort", 0, 0, 2, h, LabelColor); GridLine("BayEdgeStarboard", w - 2, 0, 2, h, LabelColor);
                for (int i = activeGrid; i < grid.Count; i++) grid[i].gameObject.SetActive(false);
                dimensions.text = $"{geometry.Length:0.00} × {geometry.Width:0.00} m · nose left";
            }
            private void GridLine(string name, float x, float y, float width, float height, Color tint)
            {
                if (activeGrid == grid.Count)
                {
                    var line = Top(name, deck, x, y, width, height);
                    line.SetSiblingIndex(activeGrid);
                    grid.Add(Fill(line, tint));
                }
                var entry = grid[activeGrid++];
                if (!entry.gameObject.activeSelf) entry.gameObject.SetActive(true);
                entry.color = tint;
                Place(entry.rectTransform, Vector2.up, Vector2.up, new Vector2(x, -y - height), new Vector2(x + width, -y));
            }
            private void FocusSelected() { FocusSelected(true); }
            private void FocusSelected(bool zoom)
            {
                if (selected < 0 || selected >= draft.Count) return;
                if (zoom && pixelsPerMeter < 45f) SetScale(45f);
                var p = draft[selected];
                float x=deck.anchoredPosition.x+(p.Z+Length(p)*.5f)*pixelsPerMeter;
                float y=-deck.anchoredPosition.y-(p.X+Width(p)*.5f)*pixelsPerMeter;
                float overflowX = content.sizeDelta.x - viewport.rect.width, overflowY = content.sizeDelta.y - viewport.rect.height;
                scroll.horizontalNormalizedPosition = overflowX <= 0f ? .5f : Mathf.Clamp01((x - viewport.rect.width * .5f) / overflowX);
                scroll.verticalNormalizedPosition = overflowY <= 0f ? 1f : 1f - Mathf.Clamp01((y - viewport.rect.height * .5f) / overflowY);
            }

            private bool BatchSize(out int count)
            {
                if (int.TryParse(quantity.text, NumberStyles.Integer, CultureInfo.InvariantCulture, out count) && count >= 1 && count <= 999) return true;
                Report("Choose an item quantity from 1 to 999.", true); return false;
            }
            private void Add()
            {
                if (batchBusy || !BatchSize(out int count)) return;
                StartBatch(count);
            }
            private void FillAvailable() { if (!batchBusy) StartBatch(SuperheavySpatialWeaponsRuntime.MaximumItems - draft.Count); }
            private void StartBatch(int count)
            {
                if (batchBusy || resolveJob != null || dragging || catalog.Count == 0 || catalogDropdown.value >= catalog.Count) return;
                int requested = Math.Min(count, SuperheavySpatialWeaponsRuntime.MaximumItems - draft.Count);
                if (requested <= 0) { Report("No free entries remain. The current draft is unchanged.", warning: true); return; }
                if (!SuperheavySpatialWeaponsRuntime.PrepareValidation(aircraft, draft, out var items, out var snapshot, out var reason))
                { RefreshControls(); Report(Friendly(reason), true); return; }
                CancelValidation();
                var spec = catalog[catalogDropdown.value];
                var cancellation = new CancellationTokenSource(); var progress = new ValidationProgress();
                snapshot.ValidationCancellation = cancellation.Token; snapshot.ValidationProgress = progress.Report;
                var work = new ResolveJob { Generation = validationGeneration, Geometry = snapshot, Cancellation = cancellation, Progress = progress };
                // Immutable pure data only. Large autofills do not execute a
                // full 3-D route search from Update/the game render thread.
                work.Task = Task.Run(() => SuperheavySpatialWeaponsPlan.TryFillAvailable(items, spec, snapshot,
                    requested, SuperheavySpatialWeaponsRuntime.MaximumItems, 10000), cancellation.Token);
                batchJob = work; batchBusy = true; nextProgressUpdate = 0f;
                RefreshControls(); Report("Packing the complete draft; reserving gun lifts and ordering lower layers first...");
            }
            private void PumpBatch()
            {
                var work = batchJob; if (!batchBusy || work == null) return;
                if (panel == null || !panel.gameObject.activeInHierarchy || aircraft == null || selector == null) { CancelValidation(); return; }
                if (!work.Task.IsCompleted)
                {
                    if (Time.unscaledTime >= nextProgressUpdate)
                    { nextProgressUpdate = Time.unscaledTime + .12f; Report("Packing safe positions... " + work.Progress.Done + "/" + work.Progress.Total); }
                    return;
                }
                batchJob = null; batchBusy = false; work.Cancellation.Dispose();
                if (work.Generation != validationGeneration) { var ignored = work.Task.Exception; return; }
                if (work.Task.IsCanceled) { RecheckDraft("Packing cancelled; the draft was preserved."); return; }
                if (work.Task.IsFaulted)
                { Debug.LogWarning("BG armament packing failed: " + work.Task.Exception); RecheckDraft("Packing could not finish; no items were changed."); return; }
                var result = work.Task.Result;
                if (!result.Success || result.Validation == null || !result.Validation.CanApplyNative)
                { RecheckDraft("Draft preserved. " + result.Reason); return; }
                if (!SuperheavySpatialWeaponsRuntime.RecordValidation(aircraft, result.Items, work.Geometry, result.Validation))
                { RecheckDraft("The aircraft changed during packing. Repeat the batch."); return; }
                draft.Clear(); draft.AddRange(result.Items); selected = draft.Count - 1; dirty |= result.ItemsAdded > 0;
                validation = result.Validation; fullValidation = true; RebuildDeck();
                ReportValidation("Added " + result.ItemsAdded + ". Complete layout and release sequence checked. Apply to commit." +
                    (result.BudgetExhausted ? " Repeat Fill available to continue packing." : ""), true);
            }
            private void ClearAll()
            {
                CancelValidation(); draft.Clear(); selected = -1; dirty = true;
                RebuildDeck(); ValidateAndReport("Bay cleared in this draft. Apply to commit, or Cancel to restore.");
            }
            private void Remove()
            {
                if (batchBusy || resolveJob != null || dragging || selected < 0 || selected >= draft.Count || !BatchSize(out int count)) return;
                var spec = draft[selected].Spec;
                if (spec == null) return;
                CancelValidation();
                // The catalog is for additions only. Start at the highlighted item.
                draft.RemoveAt(selected);
                int removed = 1;
                for (int i = draft.Count - 1; i >= 0 && removed < count; i--)
                    if (draft[i].Spec.Id == spec.Id) { draft.RemoveAt(i); removed++; }
                selected = Math.Min(selected, draft.Count - 1); dirty |= removed > 0;
                RebuildDeck(); ValidateAndReport("Removed " + removed + " matching item(s).");
            }
            private void Rotate()
            {
                if (selected < 0 || !draft[selected].Spec.AllowRotation90) return;
                var p = draft[selected]; draft[selected] = new WeaponPlacement(p.Spec, p.X, p.Z, p.Y, !p.Rotation90);
                var next = draft[selected]; draft[selected] = p;
                if (RejectGunConflict(next)) return;
                CancelValidation(); draft[selected] = next;
                dirty = true; RebuildDeck(); ValidateAndReport("Orientation changed.");
            }
            private void Reorder(int shift)
            {
                int next = selected + shift; if (selected < 0 || next < 0 || next >= draft.Count) return;
                CancelValidation();
                var p = draft[selected]; draft.RemoveAt(selected); draft.Insert(next, p); selected = next; dirty = true;
                RebuildDeck(); ValidateAndReport("Release/deployment order changed.");
            }
            private void EditCoordinates(int axis)
            {
                if (updating || selected < 0 || selected >= draft.Count) return;
                var p = draft[selected];
                var text = axis == 0 ? across.text : axis == 1 ? along.text : height.text;
                var prior=axis==0?p.X:axis==1?p.Z:p.Y;
                if(text==prior.ToString("0.####",CultureInfo.CurrentCulture))return;
                if (!Number(text, out float value))
                { RefreshControls(); Report("Enter distances in metres.", true); return; }
                // Numeric coordinates preserve explicit precision and the two
                // untouched axes. Only pointer dragging uses the 0.1 m grid.
                var next = new WeaponPlacement(p.Spec, axis == 0 ? value : p.X,
                    axis == 1 ? value : p.Z, p.Spec.HeightAdjustable ? axis == 2 ? value : p.Y : p.Spec.DefaultY, p.Rotation90);
                if (RejectGunConflict(next)) { RefreshControls(); return; }
                CancelValidation(); draft[selected] = next;
                dirty = true; RebuildDeck(); ValidateAndReport("Position changed.");
            }
            private void Apply()
            {
                if (batchBusy || resolveJob != null || dragging || !dirty || validationJob != null || !fullValidation || validation == null || !validation.CanApplyNative) return;
                // The current completed generation was recorded on the main
                // thread. TryApply verifies that exact proof and does not run
                // the route solver again inside the button callback.
                CancelValidation();
                RefreshControls();
                try
                {
                    if (!SuperheavySpatialWeaponsRuntime.TryApply(selector, aircraft, draft.ToArray(), out var reason))
                    { RecheckDraft(Friendly(reason)); return; }
                    dirty = false;
                    if (panel == null || !panel.gameObject.activeInHierarchy) return;
                    draft.Clear(); draft.AddRange(SuperheavySpatialWeaponsRuntime.GetPlan(aircraft) ?? Array.Empty<WeaponPlacement>());
                    selected = Math.Min(selected, draft.Count - 1); dirty = false; RebuildDeck();
                    ValidateAndReport("Armament plan applied to this loadout.");
                }
                catch (Exception error) { Debug.LogWarning("BG armament plan apply failed: " + error); RecheckDraft("The loadout could not be updated."); }
            }

            private void RebuildDeck()
            {
                selected = draft.Count == 0 ? -1 : Mathf.Clamp(selected, 0, draft.Count - 1);
                manifest.Reset();
                for(int i=0;i<draft.Count;i++){
                    var spec=draft[i].Spec;
                    manifest.Include(spec.Id,spec.Label,spec.MassKg,i);
                }
                LayoutBlocks();
                RefreshLists(); RefreshControls(); RefreshColors();
            }
            private void CreateBlock(int index)
            {
                var b = Top("WeaponItem" + index, deck, 0, 0, 1, 1);
                outlines.Add(Fill(b, Color.clear));
                var number = Label(Rect("WeaponNumber", b, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), style, (index + 1).ToString(), 12f);
                number.enableWordWrapping=false; number.enableAutoSizing = true; number.fontSizeMin = 7f; number.fontSizeMax = 13f;
                var trigger = b.gameObject.AddComponent<EventTrigger>();
                Bind(trigger,EventTriggerType.PointerEnter,_=>{
                    if(index<draft.Count&&!dragging)Tip($"{draft[index].Spec.Label}   /   Item {index+1} of {draft.Count}   /   Right-click to remove");
                });
                Bind(trigger,EventTriggerType.PointerExit,_=>Tip(null));
                Bind(trigger,EventTriggerType.PointerClick,e=>{
                    if(e.button==PointerEventData.InputButton.Right)RemoveOne(index);
                    else if(e.button==PointerEventData.InputButton.Left)Select(index);
                });
                Bind(trigger, EventTriggerType.BeginDrag, p => BeginDrag(index, p));
                Bind(trigger, EventTriggerType.Drag, Drag); Bind(trigger, EventTriggerType.EndDrag, EndDrag);
                blocks.Add(b); physicalShapes.Add(new List<Image>()); numbers.Add(number);
            }
            private void LayoutBlocks()
            {
                for (int i = draft.Count; i < blocks.Count; i++)
                    if (blocks[i].gameObject.activeSelf) blocks[i].gameObject.SetActive(false);
                for (int i = 0; i < draft.Count; i++)
                {
                    if (i == blocks.Count) CreateBlock(i);
                    var b = blocks[i];
                    if (!b.gameObject.activeSelf) b.gameObject.SetActive(true);
                    var volumes = SuperheavySpatialWeaponsPlan.ReservedVolumes(draft[i], geometry);
                    var union = SuperheavySpatialWeaponsPlan.Union(volumes);
                    PlaceBounds(b, union);
                    var numberRect=numbers[i].rectTransform;
                    bool along=(union.Max.Z-union.Min.Z)>(union.Max.X-union.Min.X)*1.5f;
                    numberRect.localRotation=along?Quaternion.Euler(0,0,-90):Quaternion.identity;
                    numberRect.anchorMin=numberRect.anchorMax=new Vector2(.5f,.5f);
                    numberRect.sizeDelta=along?new Vector2(b.rect.height,b.rect.width):b.rect.size;
                    numberRect.anchoredPosition=Vector2.zero;
                    numbers[i].fontSizeMax=Mathf.Clamp(Mathf.Min(b.rect.width,b.rect.height)*.85f,7f,13f);
                    numbers[i].enabled=Mathf.Min(b.rect.width,b.rect.height)>=6f;
                    var shapes = physicalShapes[i];
                    for (int n = 0; n < volumes.Length; n++)
                    {
                        if (n == shapes.Count)
                        {
                            var shape = Fill(Top("PhysicalVolume" + n, b, 0, 0, 1, 1), ItemColor(draft[i].Spec));
                            shape.raycastTarget = true;
                            shapes.Add(shape);
                            numbers[i].rectTransform.SetAsLastSibling();
                        }
                        if (!shapes[n].gameObject.activeSelf) shapes[n].gameObject.SetActive(true);
                        var volume = volumes[n];
                        float left = (volume.Min.X - union.Min.X) * MapUnits;
                        float top = (union.Max.Z - volume.Max.Z) * MapUnits;
                        float width = (volume.Max.X - volume.Min.X) * MapUnits;
                        float length = (volume.Max.Z - volume.Min.Z) * MapUnits;
                        Place(shapes[n].rectTransform, Vector2.up, Vector2.up, new Vector2(left, -top - length), new Vector2(left + width, -top));
                    }
                    for (int n = volumes.Length; n < shapes.Count; n++) shapes[n].gameObject.SetActive(false);
                }
                if (selected >= 0) blocks[selected].SetAsLastSibling();
            }
            private void RefreshLists()
            {
                updating = true;
                loadedDropdown.ClearOptions(); loadedDropdown.AddOptions(draft.Select((p, i) => (i + 1) + ". " + CatalogName(p.Spec)).ToList());
                loadedDropdown.SetValueWithoutNotify(Math.Max(0, selected)); loadedDropdown.RefreshShownValue();
                float? oldHeight = heightDropdown.value > 0 && heightDropdown.value - 1 < shownHeights.Count ? shownHeights[heightDropdown.value - 1] : (float?)null;
                shownHeights.Clear(); shownHeights.AddRange(draft.Select(p => p.Y).Distinct().OrderBy(y => y));
                heightDropdown.ClearOptions(); heightDropdown.AddOptions(new[] { "Show all heights" }.Concat(shownHeights.Select(y => $"Height {y:+0.0;-0.0;0.0} m above floor")).ToList());
                int h = oldHeight.HasValue ? shownHeights.FindIndex(y => Mathf.Abs(y - oldHeight.Value) < .05f) : -1;
                heightDropdown.SetValueWithoutNotify(h + 1); heightDropdown.RefreshShownValue(); updating = false;
            }
            private void Select(int index)
            {
                if (index < 0 || index >= draft.Count || batchBusy || resolveJob != null) return; selected = index; loadedDropdown.SetValueWithoutNotify(index); loadedDropdown.RefreshShownValue();
                blocks[index].SetAsLastSibling(); RefreshControls(); RefreshColors();
            }
            private void BeginDrag(int index, PointerEventData pointer)
            {
                if (batchBusy || resolveJob != null || pointer.button != PointerEventData.InputButton.Left || !PointerMeters(pointer, out var p)) return;
                CancelValidation();
                Select(index);manifest.Show(draft.Count,index,false); var item = draft[index]; dragOffset = p - new Vector2(item.X, item.Z); dragging = true;
            }
            private void Drag(PointerEventData pointer)
            {
                if (!dragging || selected < 0 || !PointerMeters(pointer, out var mouse)) return;
                var p = draft[selected]; var point = mouse - dragOffset;
                var next = new WeaponPlacement(p.Spec, Snap(point.x), Snap(point.y), p.Y, p.Rotation90);
                if (Mathf.Approximately(next.X, p.X) && Mathf.Approximately(next.Z, p.Z)) return;
                if (RejectGunConflict(next)) return;
                draft[selected] = next; dirty = true; PlaceBlock(blocks[selected], next);
                // Avoid running the whole physical path solver every pointer
                // frame. Native validation runs on release before Apply can arm.
                foreach (var shape in physicalShapes[selected]) shape.color = WarningColor;
                Report("Release to check this position.");
                RefreshControls();
            }
            private void EndDrag(PointerEventData pointer)
            {
                if (!dragging) return; Drag(pointer); dragging = false; RefreshLists(); ValidateAndReport("Position changed.");
            }
            private bool PointerMeters(PointerEventData pointer, out Vector2 p)
            {
                p = default; if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(deck, pointer.position, pointer.pressEventCamera, out var local)) return false;
                p = new Vector2(local.x - deck.rect.xMin, deck.rect.yMax - local.y) / MapUnits; return true;
            }
            private bool RejectGunConflict(WeaponPlacement next)
            {
                if (!SuperheavySpatialWeaponsPlan.ConflictsWithGun(draft, selected, next, geometry)) return false;
                Report("This space is reserved for a complete gun module and its lift. Move the item elsewhere or use Resolve conflicts.", true);
                return true;
            }
            private void PlaceBlock(RectTransform rect, WeaponPlacement p)
                => PlaceBounds(rect, SuperheavySpatialWeaponsPlan.Union(SuperheavySpatialWeaponsPlan.ReservedVolumes(p, geometry)));
            private void PlaceBounds(RectTransform rect, BomberFeedPlan.Box b)
            {
                float left = (b.Min.X - geometry.LeftX) * MapUnits, top = (geometry.FrontZ - b.Max.Z) * MapUnits;
                Place(rect, Vector2.up, Vector2.up, new Vector2(left, -top - (b.Max.Z - b.Min.Z) * MapUnits),
                    new Vector2(left + (b.Max.X - b.Min.X) * MapUnits, -top));
            }
            private void ResolveConflicts()
            {
                if (batchBusy || resolveJob != null || dragging || draft.Count == 0) return;
                if (!SuperheavySpatialWeaponsRuntime.PrepareValidation(aircraft, draft, out var items, out var snapshot, out var reason))
                { RefreshControls(); Report(Friendly(reason), true); return; }
                CancelValidation();
                var cancellation = new CancellationTokenSource(); var progress = new ValidationProgress();
                snapshot.ValidationCancellation = cancellation.Token; snapshot.ValidationProgress = progress.Report;
                var work = new ResolveJob { Generation = validationGeneration, Geometry = snapshot, Cancellation = cancellation, Progress = progress };
                work.Task = Task.Run(() => SuperheavySpatialWeaponsPlan.TryResolveConflicts(items, snapshot, 25000, 15000), cancellation.Token);
                resolveJob = work; nextProgressUpdate = 0f; RefreshControls();
                Report("Resolving conflicts; all items and quantities will be preserved...");
            }
            private void PumpResolve()
            {
                var work = resolveJob; if (work == null) return;
                if (panel == null || !panel.gameObject.activeInHierarchy || aircraft == null || selector == null) { CancelValidation(); return; }
                if (!work.Task.IsCompleted)
                {
                    if (Time.unscaledTime >= nextProgressUpdate)
                    { nextProgressUpdate = Time.unscaledTime + .12f; Report("Resolving conflicts... " + work.Progress.Done + "/" + work.Progress.Total); }
                    return;
                }
                resolveJob = null; work.Cancellation.Dispose();
                if (work.Generation != validationGeneration) { var ignored = work.Task.Exception; return; }
                if (work.Task.IsCanceled) { RecheckDraft("Resolution cancelled; the draft was preserved."); return; }
                if (work.Task.IsFaulted)
                { Debug.LogWarning("BG conflict resolution failed: " + work.Task.Exception); RecheckDraft("Unable to resolve this draft; no items were changed."); return; }
                var result = work.Task.Result;
                if (!result.Success || result.Validation == null || !result.Validation.CanApplyNative)
                { RecheckDraft("No complete arrangement found. No items were removed. " + result.Reason); return; }
                if (!SuperheavySpatialWeaponsRuntime.RecordValidation(aircraft, result.Items, work.Geometry, result.Validation))
                { RecheckDraft("The aircraft changed during resolution. Run Resolve conflicts again."); return; }
                draft.Clear(); draft.AddRange(result.Items); selected = Math.Min(selected, draft.Count - 1); dirty = true;
                validation = result.Validation; fullValidation = true; RebuildDeck();
                ReportValidation("Conflicts resolved; " + result.ItemsMoved + " item(s) moved. Apply to use this arrangement.", true);
            }
            // A failed edit must never revive a stale validation or strand a valid draft.
            // Capture the unchanged draft again, including its current geometry and catalog.
            private void RecheckDraft(string message) => StartValidation(null, message);
            private void ValidateAndReport(string goodMessage = null) => StartValidation(goodMessage, null);
            private void StartValidation(string goodMessage, string failureNote)
            {
                CancelValidation();
                if (panel == null || !panel.gameObject.activeInHierarchy || aircraft == null || selector == null) return;
                // Prepare/canonicalize while Unity is on its main thread. The
                // returned snapshot has only immutable measured arrays/data.
                if (!SuperheavySpatialWeaponsRuntime.PrepareValidation(aircraft, draft, out var items, out var snapshot, out var reason))
                { Report(Friendly(reason), true); RefreshControls(); return; }
                var cancellation = new CancellationTokenSource();
                var progress = new ValidationProgress();
                snapshot.ValidationCancellation = cancellation.Token;
                snapshot.ValidationProgress = progress.Report;
                var work = new ValidationJob { Generation = validationGeneration, Full = dirty, GoodMessage = goodMessage, FailureNote = failureNote,
                    Items = items, Geometry = snapshot, Cancellation = cancellation, Progress = progress };
                bool full = work.Full;
                // Capture local pure values only. No Hold/Unity object or
                // runtime API is dereferenced by the worker closure.
                work.Task = Task.Run(() => SuperheavySpatialWeaponsPlan.TryValidate(items, snapshot, full), cancellation.Token);
                validationJob = work; nextProgressUpdate = 0f;
                RefreshColors(); RefreshControls(); ShowProgress(work);
            }
            internal void CancelValidation()
            {
                validationGeneration++; batchBusy = false;
                var packing = batchJob; batchJob = null;
                if (packing != null)
                {
                    packing.Cancellation.Cancel();
                    packing.Task.ContinueWith(task => { var ignored = task.Exception; packing.Cancellation.Dispose(); }, TaskScheduler.Default);
                }
                var resolving = resolveJob; resolveJob = null;
                if (resolving != null)
                {
                    resolving.Cancellation.Cancel();
                    resolving.Task.ContinueWith(task => { var ignored = task.Exception; resolving.Cancellation.Dispose(); }, TaskScheduler.Default);
                }
                var work = validationJob; validationJob = null; validation = null; fullValidation = false;
                if (work == null) return;
                work.Cancellation.Cancel();
                // Observe exceptions even after the view is gone. The
                // continuation owns no Unity object and never publishes UI.
                work.Task.ContinueWith(task => { var ignored = task.Exception; work.Cancellation.Dispose(); }, TaskScheduler.Default);
            }
            internal void PumpValidation()
            {
                if (resolveJob != null) { PumpResolve(); return; }
                if (batchBusy) { PumpBatch(); return; }
                var work = validationJob;
                if (work == null) return;
                if (panel == null || !panel.gameObject.activeInHierarchy || aircraft == null || selector == null)
                { CancelValidation(); return; }
                if (!work.Task.IsCompleted)
                {
                    if (Time.unscaledTime >= nextProgressUpdate) { nextProgressUpdate = Time.unscaledTime + .12f; ShowProgress(work); }
                    return;
                }
                validationJob = null;
                work.Cancellation.Dispose();
                if (work.Generation != validationGeneration) { var ignored = work.Task.Exception; return; }
                if (work.Task.IsCanceled) { RefreshControls(); Report("Check cancelled. Move an item to check it again."); return; }
                if (work.Task.IsFaulted)
                {
                    Debug.LogWarning("BG armament validation failed: " + work.Task.Exception);
                    RefreshControls(); Report("The arrangement could not be checked. Change it or reopen the panel.", true); return;
                }
                validation = work.Task.Result; fullValidation = work.Full;
                if (work.Full && validation != null && validation.CanApplyNative &&
                    !SuperheavySpatialWeaponsRuntime.RecordValidation(aircraft, work.Items, work.Geometry, validation))
                { validation = null; fullValidation = false; RefreshControls(); Report("The aircraft changed during the check. Move an item to check the new arrangement.", true); return; }
                RefreshColors(); RefreshControls();
                if (work.FailureNote != null && validation != null && validation.CanApplyNative)
                    Report(work.FailureNote + (dirty ? "\nPrevious draft checked. Apply to keep it." : ""), warning: true);
                else ReportValidation(work.GoodMessage, work.Full);
            }
            private void ShowProgress(ValidationJob work)
            {
                string text = work.Full ? "Checking fit and release routes..." : "Checking the current bay layout...";
                int total = work.Progress.Total; if (total > 0) text += " " + work.Progress.Done + "/" + total;
                Report(work.FailureNote == null ? text : work.FailureNote + "\n" + text);
            }
            private void ReportValidation(string goodMessage, bool full)
            {
                if (validation == null) { Report("The bay could not be checked. Reopen this panel.", true); return; }
                if (validation.Issues.Count > 0)
                {
                    string text = string.Join("\n", validation.Issues.Take(2).Select(Friendly));
                    if (validation.Issues.Count > 2) text += "\n+" + (validation.Issues.Count - 2) + " more issues";
                    Report(text, !validation.PlacementValid, full && !validation.CanApplyNative && validation.PlacementValid);
                }
                else if (validation.OverNominalMass)
                    Report((goodMessage == null ? "Plan fits." : goodMessage) + "\nWeapon load is above the nominal takeoff budget.", warning: true);
                else Report(goodMessage ?? (dirty ? "Plan fits. Apply to update the loadout." : "Current armament plan. Move an item to check a changed release route."));
            }
            private void RefreshControls()
            {
                bool busy = batchBusy || resolveJob != null;
                if(!dragging){
                    UpdateSummary(busy);
                    manifest.Show(draft.Count,selected,!busy);
                }
                bool have = !busy && selected >= 0 && selected < draft.Count; catalogDropdown.interactable = !busy && catalog.Count > 0; add.interactable = !busy && !dragging && catalog.Count > 0 && draft.Count < SuperheavySpatialWeaponsRuntime.MaximumItems;
                fillBay.interactable = add.interactable; clearBay.interactable = draft.Count > 0 || busy; quantity.interactable = !busy;
                loadedDropdown.interactable = !busy && draft.Count > 0; remove.interactable = have && !dragging; focus.interactable = have;
                across.interactable = along.interactable = have; height.interactable = have && draft[selected].Spec.HeightAdjustable;
                rotate.interactable = have && draft[selected].Spec.AllowRotation90; earlier.interactable = have && selected > 0; later.interactable = have && selected < draft.Count - 1;
                apply.interactable = !busy && dirty && !dragging && validationJob == null && fullValidation && validation != null && validation.CanApplyNative;
                resolve.interactable = !busy && !dragging && draft.Count > 0;
                title.text = "Armament Organizer 2.0  /  BG-280" + (dirty ? " *" : "");
                catalogDetails.text = catalog.Count == 0 ? "No measured armament is available." : Details(catalog[Mathf.Clamp(catalogDropdown.value, 0, catalog.Count - 1)]);
                selectionDetails.text = have ? $"{selected + 1}. {draft[selected].Spec.Label}\n{Details(draft[selected].Spec)}\nTop above floor: {draft[selected].Y + draft[selected].Spec.Height:0.00} m" +
                    (draft[selected].Spec.HeightAdjustable ? "" : " · fixed height") : draft.Count == 0
                        ? "Bay empty. Choose a weapon and press Add or Fill available.\nApply to loadout saves your changes."
                        : "Select an item on the map or in the list.\nDrag to move it or edit its height.";
                updating = true;
                across.SetTextWithoutNotify(have ? draft[selected].X.ToString("0.####", CultureInfo.CurrentCulture) : "");
                along.SetTextWithoutNotify(have ? draft[selected].Z.ToString("0.####", CultureInfo.CurrentCulture) : "");
                height.SetTextWithoutNotify(have ? draft[selected].Y.ToString("0.####", CultureInfo.CurrentCulture) : ""); updating = false;
                double kg = validation?.TotalMassKg ?? draft.Sum(p => (double)p.Spec.MassKg);
                mass.text = $"Armament mass   {kg / 1000d:0.0} t";
                mass.color = LabelColor;
            }
            private void RefreshColors()
            {
                var invalid = new HashSet<int>(); var route = new HashSet<int>();
                foreach (string issue in validation?.Issues ?? new List<string>())
                {
                    var match = IndexedIssue.Match(issue); if (!match.Success) continue;
                    int index = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    if (issue.StartsWith("placement", StringComparison.Ordinal)) invalid.Add(index); else route.Add(index);
                }
                float? level = heightDropdown.value > 0 && heightDropdown.value - 1 < shownHeights.Count ? shownHeights[heightDropdown.value - 1] : (float?)null;
                for (int i = 0; i < draft.Count; i++)
                {
                    var color = invalid.Contains(i) ? new Color(.72f, .26f, .24f, 1f) : route.Contains(i) ? new Color(.67f, .49f, .21f, 1f) : i == selected ? ActiveColor : ItemColor(draft[i].Spec);
                    if (level.HasValue && Mathf.Abs(draft[i].Y - level.Value) > .05f) color.a = .20f;
                    foreach (var image in physicalShapes[i])
                    {
                        image.color = color;
                        image.raycastTarget = !level.HasValue || Mathf.Abs(draft[i].Y - level.Value) <= .05f;
                    }
                    var outline = color; outline.a = i == selected ? .22f : .07f; outlines[i].color = outline;
                    numbers[i].color = level.HasValue && Mathf.Abs(draft[i].Y - level.Value) > .05f ? new Color(1, 1, 1, .3f) : LabelColor;
                }
            }
            private void Report(string text, bool error = false, bool warning = false)
            { status.text = text; status.color = error ? ErrorColor : warning ? WarningColor : LabelColor; }
        }

        private static string CatalogName(WeaponItemSpec spec) => spec.Label + (spec.MountedRounds > 1 ? spec.Kind == SpatialWeaponKind.Gun ? " · " + spec.MountedRounds + " rounds" :
            Regex.IsMatch(spec.Label ?? "", @"(?:x|×)\s*" + spec.MountedRounds + @"\s*$", RegexOptions.IgnoreCase) ? "" : " x" + spec.MountedRounds : "");
        private static string Details(WeaponItemSpec spec) => $"{spec.Length:0.00} × {spec.Width:0.00} × {spec.Height:0.00} m · {spec.MassKg / 1000f:0.00} t" + (spec.MountedRounds > 1 ? $"\n{spec.MountedRounds} rounds, complete rack/installation" : "");
        private static float Width(WeaponPlacement p) => p.Rotation90 ? p.Spec.Length : p.Spec.Width;
        private static float Length(WeaponPlacement p) => p.Rotation90 ? p.Spec.Width : p.Spec.Length;
        private static float Snap(float value) => Mathf.Round(value / SnapMeters) * SnapMeters;
        private static float CeilSnap(float value) => Mathf.Ceil(value / SnapMeters) * SnapMeters;
        private static bool GeometryAvailable(WeaponPlanGeometry g) => g != null && g.Width > 0f && g.Length > 0f &&
            !float.IsInfinity(g.Width) && !float.IsInfinity(g.Length);
        private static bool Number(string text, out float value) => (float.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) || float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) && !float.IsNaN(value) && !float.IsInfinity(value);
        private static Color ItemColor(WeaponItemSpec spec) => spec.Kind == SpatialWeaponKind.Gun ? new Color(.46f, .39f, .24f, 1f) : spec.Kind == SpatialWeaponKind.Missile ? new Color(.21f, .40f, .55f, 1f) : new Color(.24f, .43f, .34f, 1f);
        private static string Friendly(string issue)
        {
            if (string.IsNullOrEmpty(issue)) return "The plan could not be applied. Check the selected item's clearance.";
            var match = IndexedIssue.Match(issue); string item = match.Success ? "Item " + (int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) + 1) : "The plan";
            var other = OtherItem.Match(issue); string second = other.Success ? "item " + (int.Parse(other.Groups[1].Value, CultureInfo.InvariantCulture) + 1) : "another item";
            string s = issue.ToLowerInvariant();
            if (s.Contains("mass exceeds") || s.Contains("mass capacity") || s.Contains("mass exceeds bay capacity")) return "The weapons and ammunition exceed the bay's load limit.";
            if (s.Contains("stow height") || s.Contains("gun storage height")) return item + " must keep its mounting height; move it across or along the bay instead.";
            if (s.Contains("outside measured chamber")) return item + " is outside the bay or too tall.";
            if (s.Contains("overlaps complete")) return item + " overlaps " + second + ".";
            if (s.Contains("door opening sweep")) return item + " touches a wall, structure, fuel tank or a bay door's opening path.";
            if (s.Contains("actual wall") || s.Contains("hits structure")) return item + " touches a wall, structure or fuel tank.";
            if (s.Contains("cannot move through")) return item + " needs a clear route past " + second + ".";
            if (s.Contains("retained launcher hardware")) return item + " would cross another item's launcher after release. Change their order or position.";
            if (s.Contains("earlier deployed gun")) return item + " would cross " + second + " after deployment. Change their order or position.";
            if (s.Contains("no measured deployment profile")) return item + " cannot deploy from this position.";
            if (s.Contains("crosses hull")) return item + " must pass through an open bay exit.";
            if (s.Contains("no complete physical clearance")) return item + " does not fully clear the aircraft.";
            if (s.Contains("no complete clearance below hull")) return item + " does not fully clear the underside of the aircraft.";
            if (s.Contains("internal manoeuvre")) return item + " cannot turn inside the bay.";
            if (s.Contains("unsupported rotation")) return item + " cannot use that orientation.";
            if (s.Contains("path is pending") || s.Contains("disconnected")) return item + " has no clear deployment or release route.";
            if (s.Contains("search budget exhausted")) return item + " needs a simpler release route; this arrangement could not be checked completely.";
            if (s.Contains("no retained round") || s.Contains("no continuous route")) return item + " has no clear route to an opening past the remaining weapons, walls or doors. Change its position or release order.";
            if (s.Contains("starts intersecting retained")) return item + " starts against remaining weapons, a wall or an open door.";
            if (s.Contains("missing/invalid measured bay")) return "The bay measurements are unavailable. Reopen the loadout.";
            if (s.Contains("armament unavailable") || s.Contains("native mount") || s.Contains("unavailable mount")) return "A selected weapon is unavailable. Check that its required mod is enabled and reopen the loadout.";
            if (s.Contains("slot capacity")) return "This plan contains more separate items than the loadout supports. Use a rack for groups of stores.";
            if (s.Contains("solo native hangar")) return "Open this aircraft's loadout in a solo mission to manage its armament.";
            if (s.Contains("initialization") || s.Contains("preview did not retain")) return "The aircraft loadout is still being prepared. Reopen it and apply the plan again.";
            if (s.StartsWith("native:", StringComparison.Ordinal) || s.Contains("capability") || s.Contains("fingerprint")) return "This arrangement cannot be applied. Check the release route and supported weapon positions.";
            if (s.Contains("invalid measured item")) return item + " has incomplete dimensions or an unsupported orientation.";
            if (s.StartsWith("routing[", StringComparison.Ordinal) || s.StartsWith("placement[", StringComparison.Ordinal)) return item + " cannot fit or move safely in this arrangement.";
            return issue;
        }

        private static void Bind(EventTrigger trigger, EventTriggerType type, Action<PointerEventData> callback)
        { var entry = new EventTrigger.Entry { eventID = type }; entry.callback.AddListener(data => callback((PointerEventData)data)); trigger.triggers.Add(entry); }
        private static Button Button(RectTransform rect, TMP_Text style, string text)
        {
            var button = rect.gameObject.AddComponent<Button>(); var image = Fill(rect, BayColor); image.raycastTarget = true; button.targetGraphic = image;
            Label(Rect("Label", rect, Vector2.zero, Vector2.one, new Vector2(3, 0), new Vector2(-3, 0)), style, text, text.Length>=7?15f:18f); return button;
        }
        private static TMP_InputField Input(RectTransform rect, TMP_Text style, string text, bool integer = false)
        {
            Fill(rect, DeckColor).raycastTarget = true; var input = rect.gameObject.AddComponent<TMP_InputField>();
            var view = Rect("TextViewport", rect, Vector2.zero, Vector2.one, new Vector2(6f, 1f), new Vector2(-6f, -1f)); view.gameObject.AddComponent<RectMask2D>();
            var label = (TextMeshProUGUI)Label(Rect("Text", view, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), style, text, 18f, TextAlignmentOptions.MidlineLeft);
            input.textViewport = view; input.textComponent = label; input.lineType = TMP_InputField.LineType.SingleLine; input.characterLimit = integer ? 3 : 12;
            input.contentType = integer ? TMP_InputField.ContentType.IntegerNumber : TMP_InputField.ContentType.Standard; input.text = text; input.caretColor = LabelColor; return input;
        }
        private static TMP_Dropdown Dropdown(TMP_Dropdown template, Transform parent, string name, float x, float y, float w, float h)
        {
            var dropdown = UnityEngine.Object.Instantiate(template, parent, false); dropdown.name = name;
            foreach (Transform child in dropdown.transform) if (child.name == "Dropdown List") { child.gameObject.SetActive(false); UnityEngine.Object.Destroy(child.gameObject); }
            dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent(); dropdown.navigation = Navigation.defaultNavigation;
            Place((RectTransform)dropdown.transform, Vector2.zero, Vector2.zero, new Vector2(x, y), new Vector2(x + w, y + h)); dropdown.gameObject.SetActive(true); return dropdown;
        }
        private static TMP_Text Label(RectTransform rect, TMP_Text style, string text, float size, TextAlignmentOptions alignment = TextAlignmentOptions.Midline)
        {
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>(); if (style != null) { label.font = style.font; label.fontSharedMaterial = style.fontSharedMaterial; }
            label.text = text; label.fontSize = size; label.alignment = alignment; label.color = LabelColor; label.raycastTarget = false; return label;
        }
        private static RectTransform At(string name, Transform parent, float x, float y, float w, float h) => Rect(name, parent, Vector2.zero, Vector2.zero, new Vector2(x, y), new Vector2(x + w, y + h));
        private static RectTransform Top(string name, Transform parent, float x, float top, float w, float h) => Rect(name, parent, Vector2.up, Vector2.up, new Vector2(x, -top - h), new Vector2(x + w, -top));
        private static RectTransform Rect(string name, Transform parent, Vector2 min, Vector2 max, Vector2 a, Vector2 b)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform; r.gameObject.layer = parent.gameObject.layer; r.SetParent(parent, false); Place(r, min, max, a, b); return r;
        }
        private static void Place(RectTransform r, Vector2 min, Vector2 max, Vector2 a, Vector2 b) { r.anchorMin = min; r.anchorMax = max; r.offsetMin = a; r.offsetMax = b; }
        private static Image Fill(RectTransform rect, Color color) { var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image; }
    }
}
