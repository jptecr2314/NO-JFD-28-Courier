using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 29/11/2026: "acho q o ideal seria um radial menu pra mexer nisso, tipo, aperta "." pra abrir" / "Sim, fazer" /
    // "pra câmera de target tu deveria usar a do jogo msm".
    //  - "." opens the game's own radial wheel (RadialMenuMain) with a Courier page: ADAPT camera (AUTO / TAXI / CARGO /
    //    TARGET) and NAV scope range. Holding "." keeps the wheel open, the mouse picks a wedge and releasing "." selects it,
    //    exactly like the stock wheel key. The page is swapped into actionsMain only while it is open (WingCommand pattern)
    //    and the stock page is rebuilt by the game on its next open.
    //  - The ADAPT override follows the family convention: moving the gear (or Ctrl+F9) returns to AUTO.
    //  - TARGET always shows the game's TargetCam render target. With a selection the native camera tracks it as before;
    //    without one the same native camera (its mount, overlay, IR rule and exposure) looks along the nose. The HUD is not
    //    told (no onCamToggle), and the native selection logic takes the camera back the moment a target is selected.
    internal static class CourierCockpitMenu
    {
        internal enum AdaptChoice { Auto, Taxi, Cargo, Target }
        internal static AdaptChoice Camera = AdaptChoice.Auto;
        internal static float NavRange; // metres; 0 = sensor range

        // Owner, 29/11/2026: "A tecla '.' está fixa no código [...] resolve isso". Bound in the plugin's own .cfg
        // ([Cockpit] Radial menu key). The owner's saved Rewired keyboard map has nothing on the main "." (only the
        // keypad "." is assigned, a different key), so the default does not collide with the game's controls.
        private static BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut> menuShortcut;
        private static BepInEx.Configuration.KeyboardShortcut Shortcut =>
            menuShortcut != null ? menuShortcut.Value : new BepInEx.Configuration.KeyboardShortcut(KeyCode.Period);
        private static KeyCode MenuKey => Shortcut.MainKey;

        internal static void BindConfig()
        {
            if (menuShortcut != null) return;
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("br.japensou.nuclearoption.currentdamage", out var info) || info.Instance == null) return;
            menuShortcut = info.Instance.Config.Bind("Cockpit", "Radial menu key", new BepInEx.Configuration.KeyboardShortcut(KeyCode.Period),
                "Opens the Courier page on the game's radial wheel (ADAPT camera and NAV range). Hold, point with the mouse, release to pick. " +
                "Set to None to disable.");
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier cockpit menu: key " + menuShortcut.Value + ".");
        }
        private static Type familyType;
        private static FieldInfo menuActions, menuState, menuAircraft, actionIcon, actionText, actionDefault, actionSprite,
            actionBackground, actionBgInactive, actionBgActive, actionType;
        private static FieldInfo gearUpField, cargoField, adaptModeField, adaptOutputField, cameraIndexField, nextFrameField, feedsField,
            shortcutField;
        private static FieldInfo selectedText;
        private static MethodInfo setupMain,targetTextureMethod, feedTextureMethod, showMethod;
        private static FieldInfo feedName;
        private static CourierMenuAction[] page;
        private static bool pageBastion, pageCarrier;
        private static RadialMenuAction[] stock;
        private static bool open;
        private static int openFrame;

        internal static void Install(Harmony h, Type family)
        {
            familyType = family;
            var main = typeof(RadialMenuMain); var action = typeof(RadialMenuAction);
            menuActions = AccessTools.Field(main, "actionsMain"); menuState = AccessTools.Field(main, "currentState");
            menuAircraft = AccessTools.Field(main, "aircraft"); setupMain = AccessTools.Method(main, "SetupMain");
            selectedText = AccessTools.Field(main, "selectedActionText");
            actionIcon = AccessTools.Field(action, "iconImage"); actionText = AccessTools.Field(action, "ammoText");
            actionDefault = AccessTools.Field(action, "defaultColor"); actionSprite = AccessTools.Field(action, "iconSprite");
            actionBackground = AccessTools.Field(action, "backgroundSprite");
            actionBgInactive = AccessTools.Field(action, "backgroundColorInactive"); actionBgActive = AccessTools.Field(action, "backgroundColorActive");
            actionType = AccessTools.Field(action, "actionType");
            FieldInfo F(string n) => AccessTools.Field(familyType, n);
            gearUpField = F("gearUp"); cargoField = F("cargoCamera"); adaptModeField = F("adaptMode"); adaptOutputField = F("adaptOutput");
            cameraIndexField = F("cameraIndex"); nextFrameField = F("nextCameraFrame"); feedsField = F("feeds"); shortcutField = F("cameraShortcut");
            targetTextureMethod = AccessTools.Method(familyType, "TargetTexture"); feedTextureMethod = AccessTools.Method(familyType, "FeedTexture");
            showMethod = AccessTools.Method(familyType, "Show");
            var feedType = AccessTools.Inner(familyType, "Feed"); feedName = feedType == null ? null : AccessTools.Field(feedType, "Name");
            var player = AccessTools.TypeByName("Rewired.Player"); // no compile-time reference to Rewired_Core
            var getButton = player == null ? null : AccessTools.Method(player, "GetButton", new[] { typeof(string) });
            var missing = new object[] { menuActions, menuState, menuAircraft, setupMain, actionIcon, actionText, actionDefault, actionSprite,
                actionBackground, actionBgInactive, actionBgActive, actionType, gearUpField, cargoField, adaptModeField, adaptOutputField,
                cameraIndexField, nextFrameField, feedsField, shortcutField, targetTextureMethod, feedTextureMethod, showMethod, feedName,
                getButton }.Count(x => x == null);
            if (missing > 0)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning($"Courier cockpit menu: {missing} native/family members not found; menu disabled.");
                return;
            }
            var self = typeof(CourierCockpitMenu);
            h.Patch(AccessTools.Method(action, nameof(RadialMenuAction.AllowedOnAircraft)), prefix: new HarmonyMethod(self, nameof(BeforeAllowed)));
            h.Patch(AccessTools.Method(action, nameof(RadialMenuAction.TriggerAction)), prefix: new HarmonyMethod(self, nameof(BeforeTrigger)));
            h.Patch(AccessTools.Method(action, nameof(RadialMenuAction.Flash)), prefix: new HarmonyMethod(self, nameof(BeforeFlash)));
            h.Patch(getButton, prefix: new HarmonyMethod(self, nameof(BeforeGetButton)));
            h.Patch(AccessTools.Method(familyType, "UpdateAdapt"), prefix: new HarmonyMethod(self, nameof(BeforeUpdateAdapt)));
            CourierNativeTargetView.Install(h);
            var runner = new GameObject("Courier cockpit menu") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(runner);
            runner.AddComponent<CourierCockpitMenuRunner>();
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier cockpit menu: the configured key (default '.') opens the native radial wheel with ADAPT camera and NAV range.");
        }

        private static int Count(this object[] values, Func<object, bool> test) { int n = 0; foreach (var v in values) if (test(v)) n++; return n; }

        // ---- input and page swap
        internal static void Tick()
        {
            var menu = SceneSingleton<RadialMenuMain>.i;
            if (open)
            {
                if (menu == null) { open = false; stock = null; return; }
                if (Convert.ToInt32(menuState.GetValue(menu)) == 0 && Time.frameCount > openFrame) Restore(menu);
                return;
            }
            // IsDown also refuses extra modifiers (Ctrl+".", Alt+"." stay free unless they are the configured key).
            if (MenuKey == KeyCode.None || !Shortcut.IsDown() || Typing()) return;
            if (!GameManager.GetLocalAircraft(out var aircraft) || !CourierMfdPages.HasFamilyDisplays(aircraft) || aircraft.disabled) return;
            // The wheel only runs while its own object is live (the map screen, for one, switches it off).
            if (menu == null || !menu.isActiveAndEnabled || Convert.ToInt32(menuState.GetValue(menu)) != 0 || RadialMenuMain.IsInUse()) return;
            Open(menu);
        }

        internal static bool Open(RadialMenuMain menu)
        {
            try
            {
                if (menu == null || !menu.isActiveAndEnabled) return false;
                menuState.SetValue(menu, Enum.ToObject(menuState.FieldType, 1));
                menu.OpenMenu();
                if (menuAircraft.GetValue(menu) as Aircraft == null) { menuState.SetValue(menu, Enum.ToObject(menuState.FieldType, 0)); return false; }
                stock = menuActions.GetValue(menu) as RadialMenuAction[];
                var aircraft = menuAircraft.GetValue(menu) as Aircraft;
                bool bastion = CourierMfdPages.IsBastion(aircraft);
#if AAC29_CARRIER
                bool carrier = Aac29Carrier.Is(aircraft);
#else
                const bool carrier = false;
#endif
                if (page == null || pageBastion != bastion || pageCarrier != carrier)
                {
                    if (page != null) foreach (var old in page) if (old != null) UnityEngine.Object.Destroy(old);
                    page = BuildPage(bastion, carrier); pageBastion = bastion; pageCarrier = carrier;
                }
                // Appearance from a plain stock wedge (Eject is a red "caution" one).
                RadialMenuAction template = null;
                if (stock != null) foreach (var s in stock) if (s != null && !s.Caution && !(s is CourierMenuAction)) { template = s; break; }
                if (template == null && stock != null && stock.Length > 0) template = stock[0];
                foreach (var a in page) CopyAppearance(a, template);
                menuActions.SetValue(menu, Array.ConvertAll<CourierMenuAction, RadialMenuAction>(page, a => a));
                open = true; openFrame = Time.frameCount;
                setupMain.Invoke(menu, null);
                Decorate(menu);
                return true;
            }
            catch (Exception e)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier cockpit menu: open failed, stock wheel kept: " + e.Message);
                if (open) Restore(menu);
                menuState.SetValue(menu, Enum.ToObject(menuState.FieldType, 0));
                return false;
            }
        }

        private static void Restore(RadialMenuMain menu)
        {
            open = false;
            if (stock != null) menuActions.SetValue(menu, stock);
            stock = null;
            // The game rebuilds its own page (and weapons) on the next open because the cached aircraft changed.
            menuAircraft.SetValue(menu, null);
        }

        internal static bool IsOpen => open;

        private static bool Typing()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && (selected.GetComponent<InputField>() != null || selected.GetComponent<TMPro.TMP_InputField>() != null);
        }

        private static CourierMenuAction[] BuildPage(bool bastion, bool carrier)
        {
            bool metric = PlayerSettings.unitSystem.ToString().IndexOf("Metric", StringComparison.OrdinalIgnoreCase) >= 0;
            float unit = metric ? 1000f : 1852f;
            float[] steps = metric ? new[] { 10f, 25f, 50f, 100f } : new[] { 5f, 10f, 25f, 50f };
            string suffix = metric ? " km" : " nm";
            string cargoLabel = bastion ? "BAY" : "CARGO";
            string cargoCamera = bastion ? "ADAPT CAMERA: BOMB BAY" : "ADAPT CAMERA: CARGO BAY";
#if AAC29_CARRIER
            if (carrier) { cargoLabel = "DECK"; cargoCamera = "ADAPT CAMERA: CARRIER WING"; }
#endif
            var list = new System.Collections.Generic.List<CourierMenuAction>
            {
                Make("AUTO", "ADAPT CAMERA: AUTO (GEAR)", () => Camera == AdaptChoice.Auto, () => SetCamera(AdaptChoice.Auto)),
                Make("TAXI", "ADAPT CAMERA: TAXI", () => Camera == AdaptChoice.Taxi, () => SetCamera(AdaptChoice.Taxi)),
                Make(cargoLabel, cargoCamera, () => Camera == AdaptChoice.Cargo, () => SetCamera(AdaptChoice.Cargo)),
                Make("TARGET", "ADAPT CAMERA: TARGET (GAME CAMERA)", () => Camera == AdaptChoice.Target, () => SetCamera(AdaptChoice.Target)),
            };
            foreach (float s in steps)
            {
                float metres = s * unit; string label = s.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + suffix;
                list.Add(Make(label.ToUpperInvariant(), "NAV RANGE: " + label.ToUpperInvariant(), () => Mathf.Approximately(NavRange, metres),
                    () => SetRange(metres, label)));
            }
            list.Add(Make("MAX", "NAV RANGE: SENSOR MAXIMUM", () => NavRange <= 0f, () => SetRange(0f, "sensor maximum")));
            return list.ToArray();
        }

        private static CourierMenuAction Make(string label, string name, Func<bool> current, Action run)
        {
            var a = ScriptableObject.CreateInstance<CourierMenuAction>();
            a.hideFlags = HideFlags.HideAndDontSave;
            a.DisplayName = name; a.Label = label; a.Current = current; a.Run = run; a.weapon_number = -1;
            // NavLights is the stock no-op fallback if another prefix ever claims TriggerAction first.
            actionType.SetValue(a, Enum.ToObject(actionType.FieldType, 3));
            return a;
        }

        private static void CopyAppearance(RadialMenuAction target, RadialMenuAction template)
        {
            if (template == null) return;
            actionBackground.SetValue(target, actionBackground.GetValue(template));
            actionBgInactive.SetValue(target, actionBgInactive.GetValue(template));
            actionBgActive.SetValue(target, actionBgActive.GetValue(template));
            actionSprite.SetValue(target, null);
        }

        private static readonly Color Selected = new Color(.30f, 1f, .40f), Idle = new Color(.78f, .80f, .80f);

        private static bool decorateLogged;

        private static void Decorate(RadialMenuMain menu)
        {
            // The wheel's own centre caption (TMP) gives the font; each wedge gets that font in place of a stock icon.
            var caption = selectedText?.GetValue(menu) as TMPro.TMP_Text;
            foreach (var a in page)
            {
                var icon = actionIcon.GetValue(a) as Image;
                if (icon == null) continue;
                icon.enabled = false; // no stock icon fits these choices; the wedge shows a word instead
                if (actionText.GetValue(a) is Text ammo && ammo != null) ammo.text = "";
                var label = new GameObject("Courier wedge label", typeof(RectTransform)).AddComponent<TMPro.TextMeshProUGUI>();
                label.transform.SetParent(icon.transform, false);
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(.5f, .5f);
                label.rectTransform.sizeDelta = new Vector2(110f, 40f);
                label.rectTransform.anchoredPosition = Vector2.zero;
                if (caption != null) { label.font = caption.font; label.fontSharedMaterial = caption.fontSharedMaterial; }
                label.fontSize = 19f; label.fontStyle = TMPro.FontStyles.Bold;
                label.alignment = TMPro.TextAlignmentOptions.Center; label.enableWordWrapping = false; label.raycastTarget = false;
                label.text = a.Label;
                bool current = a.Current();
                label.color = current ? Selected : Idle;
                actionDefault.SetValue(a, current ? Selected : Idle);
                a.UnHover();
                if (!decorateLogged)
                {
                    decorateLogged = true;
                    CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cockpit menu: wedge '{icon.name}' size={icon.rectTransform.rect.size} font={(caption != null && caption.font != null ? caption.font.name : "default")}.");
                }
            }
        }

        private static void SetCamera(AdaptChoice choice)
        {
            Camera = choice;
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier cockpit menu: ADAPT camera " + choice.ToString().ToUpperInvariant() + ".");
        }

        private static void SetRange(float metres, string label)
        {
            NavRange = metres;
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier cockpit menu: NAV range " + label + ".");
        }

        // ---- native wheel dispatch (only for this page's actions)
        private static bool BeforeAllowed(RadialMenuAction __instance, ref bool __result)
        {
            if (!(__instance is CourierMenuAction)) return true;
            __result = true; return false;
        }

        private static bool BeforeTrigger(RadialMenuAction __instance)
        {
            if (!(__instance is CourierMenuAction a)) return true;
            try { a.Run?.Invoke(); } catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cockpit menu: " + e.Message); }
            return false;
        }

        // FlashSelection keeps flashing the chosen wedge for a while; skip it once the wedge objects are gone.
        private static bool BeforeFlash(RadialMenuAction __instance) =>
            !(__instance is CourierMenuAction) || actionIcon.GetValue(__instance) as Image != null;

        // The stock wheel stays open while its key is held; our page uses "." instead.
        private static bool BeforeGetButton(string __0, ref bool __result)
        {
            if (!open || __0 != "Radial Menu" || !BepInEx.UnityInput.Current.GetKey(MenuKey)) return true;
            __result = true; return false;
        }

        // ---- ADAPT camera override (family SuperheavyGroundMfds.UpdateAdapt, replicated with the chosen mode)
        private static bool BeforeUpdateAdapt(Component __instance)
        {
            if (Camera == AdaptChoice.Auto) return true;
            try
            {
                var aircraft = CourierMfdPages.AircraftField.GetValue(__instance) as Aircraft;
                if (!CourierMfdPages.HasFamilyDisplays(aircraft)) return true;
                var displays = CourierMfdPages.DisplaysField.GetValue(__instance) as System.Collections.Generic.Dictionary<string, MeshRenderer>;
                if (displays == null || !displays.TryGetValue("ADAPT", out var display)) return true;

                var gear = aircraft.gearState;
                bool selectTarget = gear == LandingGear.GearState.Retracting || gear == LandingGear.GearState.LockedRetracted ||
                    (gear == LandingGear.GearState.Uninitialized && !aircraft.gearDeployed);
                var shortcut = shortcutField.GetValue(null) as BepInEx.Configuration.ConfigEntry<BepInEx.Configuration.KeyboardShortcut>;
                if (selectTarget != (bool)gearUpField.GetValue(__instance) || (shortcut != null && shortcut.Value.IsDown()))
                {
                    SetCamera(AdaptChoice.Auto); // the family resets the cargo view and handles Ctrl+F9 itself
                    return true;
                }

                string feed = Camera == AdaptChoice.Cargo ? "CargoCamera" : "ADAPT";
                if (Camera != AdaptChoice.Target && feedTextureMethod.Invoke(__instance, new object[] { feed }) == null) return true;
                cargoField.SetValue(__instance, Camera == AdaptChoice.Cargo);
                int mode = Camera == AdaptChoice.Taxi ? 0 : Camera == AdaptChoice.Target ? 1 : 2; // family AdaptMode { Taxi, Target, Cargo }
                if (Convert.ToInt32(adaptModeField.GetValue(__instance)) != mode)
                {
                    adaptModeField.SetValue(__instance, Enum.ToObject(adaptModeField.FieldType, mode));
                    int index = FeedIndex(__instance, feed);
                    if (mode != 1 && index >= 0) { cameraIndexField.SetValue(__instance, index); nextFrameField.SetValue(__instance, 0f); }
                }
                var output = mode == 1 ? targetTextureMethod.Invoke(__instance, null) as Texture
                    : feedTextureMethod.Invoke(__instance, new object[] { feed }) as Texture;
                if (output != adaptOutputField.GetValue(__instance) as Texture)
                {
                    adaptOutputField.SetValue(__instance, output);
                    showMethod.Invoke(null, new object[] { display, output });
                }
                return false;
            }
            catch (Exception e)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier ADAPT override: " + e.Message);
                Camera = AdaptChoice.Auto;
                return true;
            }
        }

        private static int FeedIndex(object family, string name)
        {
            if (!(feedsField.GetValue(family) is IList feeds)) return -1;
            for (int i = 0; i < feeds.Count; i++) if (feedName.GetValue(feeds[i]) as string == name) return i;
            return -1;
        }
    }

    internal sealed class CourierMenuAction : RadialMenuAction
    {
        internal string Label;
        internal Func<bool> Current;
        internal Action Run;
    }

    internal sealed class CourierCockpitMenuRunner : MonoBehaviour
    {
        // The plugin instance is registered by the chainloader after its Awake, so the key is bound here.
        private void Start()
        {
            try { CourierCockpitMenu.BindConfig(); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cockpit menu: key config unavailable, '.' kept: " + e.Message); }
        }

        private void Update()
        {
            try { CourierCockpitMenu.BindConfig(); CourierCockpitMenu.Tick(); CourierNativeTargetView.Tick(); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cockpit menu: " + e.Message); }
        }
    }

    // The game's TargetCam, held along the nose while ADAPT shows TARGET and nothing is selected.
    internal static class CourierNativeTargetView
    {
        private static readonly AccessTools.FieldRef<TargetCam, Camera> Cam = AccessTools.FieldRefAccess<TargetCam, Camera>("cam");
        private static readonly AccessTools.FieldRef<TargetCam, Camera> UiCam = AccessTools.FieldRefAccess<TargetCam, Camera>("UICam");
        private static readonly AccessTools.FieldRef<TargetCam, Transform> MountForward = AccessTools.FieldRefAccess<TargetCam, Transform>("camMountForward");
        private static readonly AccessTools.FieldRef<TargetCam, Transform> CurrentMount = AccessTools.FieldRefAccess<TargetCam, Transform>("currentMount");
        private static readonly AccessTools.FieldRef<TargetCam, TargetCam.CamMode> Mode = AccessTools.FieldRefAccess<TargetCam, TargetCam.CamMode>("currentMode");
        private static readonly AccessTools.FieldRef<TargetCam, GameObject> CanvasTarget = AccessTools.FieldRefAccess<TargetCam, GameObject>("canvasObjectTarget");
        private static readonly AccessTools.FieldRef<TargetCam, GameObject> CanvasLanding = AccessTools.FieldRefAccess<TargetCam, GameObject>("canvasObjectLanding");
        private static readonly AccessTools.FieldRef<TargetCam, TargetScreenUI> ScreenUi = AccessTools.FieldRefAccess<TargetCam, TargetScreenUI>("targetScreenUI");
        private static readonly FieldInfo ScreenVolume = AccessTools.Field(typeof(TargetCam), "screenVolume"); // URP Volume (a Behaviour)
        private static readonly AccessTools.FieldRef<TargetCam, bool> IrMode = AccessTools.FieldRefAccess<TargetCam, bool>("IRMode");
        private static readonly AccessTools.FieldRef<TargetCam, float> LastExposure = AccessTools.FieldRefAccess<TargetCam, float>("lastExposureUpdate");
        private static MethodInfo switchIr, updateExposure;

        private static TargetCam owner;
        private static Camera camera;
        private static int wantFrame = -10;
        internal static bool Active => owner != null;

        internal static void Install(Harmony h)
        {
            var t = typeof(TargetCam); var self = typeof(CourierNativeTargetView);
            switchIr = AccessTools.Method(t, "SwitchIRState"); updateExposure = AccessTools.Method(t, "UpdateExposure");
            h.Patch(AccessTools.Method(t, "Update"), prefix: new HarmonyMethod(self, nameof(BeforeUpdate)));
            h.Patch(AccessTools.Method(t, "SetTargetCam"), prefix: new HarmonyMethod(self, nameof(BeforeNative)));
            h.Patch(AccessTools.Method(t, "SetLandingCam"), prefix: new HarmonyMethod(self, nameof(BeforeNative)));
            h.Patch(AccessTools.Method(t, "OnDestroy"), prefix: new HarmonyMethod(self, nameof(BeforeNative)));
        }

        // Called from the family TargetTexture postfix when it fell back to its standby page.
        internal static Texture View(Aircraft aircraft, int selected)
        {
            var native = aircraft != null ? aircraft.targetCam : null;
            var cam = native != null ? Cam(native) : null;
            if (cam == null || cam.targetTexture == null || selected > 0) { Release(); return null; }
            if (Mode(native) == TargetCam.CamMode.landingMode)
            {
                Release();
                return cam.enabled ? cam.targetTexture : null; // the game's own landing view
            }
            if (owner != native && !Engage(native, cam, aircraft)) return null;
            wantFrame = Time.frameCount;
            var mount = CurrentMount(native);
            if (mount != null) mount.rotation = aircraft.transform.rotation;
            if (Time.timeSinceLevelLoad - LastExposure(native) > 1f) updateExposure?.Invoke(native, null);
            return cam.targetTexture;
        }

        private static bool Engage(TargetCam native, Camera cam, Aircraft aircraft)
        {
            Release();
            if (cam.enabled) return false; // something native is already using it
            var mount = MountForward(native);
            if (mount == null) return false;
            CurrentMount(native) = mount;
            Mode(native) = TargetCam.CamMode.targetForward;
            cam.transform.SetParent(mount, false);
            cam.transform.localPosition = Vector3.zero; cam.transform.localEulerAngles = Vector3.zero;
            mount.rotation = aircraft.transform.rotation;
            // Same optics the game uses when it frames a target (SetTargetCam), at its widest field.
            cam.fieldOfView = 20f; cam.nearClipPlane = 2f; cam.farClipPlane = 60000f;
            if (ScreenVolume?.GetValue(native) is Behaviour volume && volume != null) volume.enabled = true;
            var landing = CanvasLanding(native); if (landing != null && landing.activeSelf) landing.SetActive(false);
            var overlay = CanvasTarget(native);
            if (overlay == null && GameAssets.i != null && GameAssets.i.targetScreenCanvas != null)
            {
                overlay = UnityEngine.Object.Instantiate(GameAssets.i.targetScreenCanvas);
                CanvasTarget(native) = overlay;
                var ui = overlay.GetComponent<TargetScreenUI>();
                ScreenUi(native) = ui;
                ui?.SetupCamera(cam, UiCam(native), aircraft);
            }
            else if (overlay != null && !overlay.activeSelf) overlay.SetActive(true);
            var level = NetworkSceneSingleton<LevelInfo>.i;
            bool ir = level != null && (level.timeOfDay < 6f || level.timeOfDay > 18f) || PlayerSettings.tacScreenIR;
            if (switchIr != null && IrMode(native) != ir) switchIr.Invoke(native, new object[] { ir });
            cam.enabled = true;
            owner = native; camera = cam;
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier ADAPT: native target camera held along the nose (no target selected).");
            return true;
        }

        internal static void Release()
        {
            if (owner == null) return;
            if (camera != null && Mode(owner) != TargetCam.CamMode.landingMode) camera.enabled = false;
            owner = null; camera = null;
        }

        internal static void Tick()
        {
            if (owner != null && wantFrame < Time.frameCount - 1) Release();
        }

        // While held, the native Update would aim at the empty target position and time the camera out.
        private static bool BeforeUpdate(TargetCam __instance) => __instance != owner || owner == null;

        // Any native camera request takes it back first, so SetTargetCam / SetLandingCam run their full setup and HUD event.
        private static void BeforeNative(TargetCam __instance)
        {
            if (owner != null && __instance == owner) Release();
        }
    }
}
