using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 29/11/2026: "pegue oq foi feito no MFD do FS-20 Family mod e no q foi feito no do CH-52 Monarch [...] e faz um
    // redesign das telas dos MFDs desse avião".
    //  - CH-52 Monarch (src/AFV6Carrier/CarrierInstruments*.cs): uGUI pages on isolated render textures, the game's own
    //    TMP font, dark gasket with a dim frame, header lamp + title + rule, framed values, state colours (green / amber /
    //    red), circular attitude with gradient sky and ground, tapes with graduations, engine gauges, a compass scope that
    //    shows only the native detector's contacts, and "---" / STBY when a value is not available.
    //  - FS-20 MFD (packaging/fs20-publication, 25/11/2026): the owner rejected an invented redesign and asked to start from
    //    the game's own reference; the accepted version reuses native font/colours, keeps everything that exists in its
    //    real order (pairs side by side) and dims what is not selected instead of hiding it.
    // The frozen family runtime (SuperheavyGroundMfds) keeps binding the screens, power, the camera feeds and the gear lamps;
    // for the Courier it no longer draws its pixel pages (DrawPage is skipped) and this runtime shows its own pages on the
    // same renderers. Colours come from the native theme (AllClear / Warning / Alert / unit friendly / hostile), so the
    // player's accessibility colours apply. Pages render only for the local aircraft in the cockpit view.
    internal static class CourierMfdPages
    {
        private static Type familyType;
        internal static FieldInfo AircraftField, DisplaysField, PoweredField, StartedField, GlassField, EnginesField, RampField,
            LastWarningField, WarningBearingField, MissileLockField, StandbyField, StandbyCountField, StandbyMessageField;
        internal static MethodInfo GearLabelMethod, ClearanceMethod, GroundSpeedMethod;
        internal static PropertyInfo CanvasTexture, ApuRunning, ReverseReadout, ReverseSelected;
        internal static Type ApuType, ControlsType;

        internal static void Install(Harmony h)
        {
            familyType = CurrentAirframeCompatibility.Family("SuperheavyGroundMfds");
            var canvas = CurrentAirframeCompatibility.Family("SuperheavyMfdCanvas");
            var plugin = CurrentAirframeCompatibility.Family("SuperheavyGroundPhysicsPlugin");
            if (familyType == null || canvas == null || plugin == null)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier MFD pages: family MFD types not found; family pages kept.");
                return;
            }
            FieldInfo F(string n) => AccessTools.Field(familyType, n);
            AircraftField = F("aircraft"); DisplaysField = F("displays"); PoweredField = F("powered"); StartedField = F("started");
            GlassField = F("interiorGlass"); EnginesField = F("engines"); RampField = F("ramp"); LastWarningField = F("lastWarning");
            WarningBearingField = F("warningBearing"); MissileLockField = F("missileLock"); StandbyField = F("targetStandby");
            StandbyCountField = F("standbyTargetCount"); StandbyMessageField = F("standbyMessage");
            GearLabelMethod = AccessTools.Method(familyType, "GearLabel");
            ClearanceMethod = AccessTools.Method(plugin, "SurfaceClearance");
            GroundSpeedMethod = AccessTools.Method(plugin, "HorizontalSpeed");
            CanvasTexture = AccessTools.Property(canvas, "Texture");
            ApuType = CurrentAirframeCompatibility.Family("SuperheavyGroundApu");
            ControlsType = CurrentAirframeCompatibility.Family("SuperheavyGroundFlightControls");
            ApuRunning = ApuType == null ? null : AccessTools.Property(ApuType, "Running");
            ReverseReadout = ControlsType == null ? null : AccessTools.Property(ControlsType, "ReverseReadout");
            ReverseSelected = ControlsType == null ? null : AccessTools.Property(ControlsType, "ReverseSelected");
            var missing = new object[] { AircraftField, DisplaysField, PoweredField, StartedField, GlassField, EnginesField, RampField,
                LastWarningField, WarningBearingField, MissileLockField, StandbyField, StandbyCountField, StandbyMessageField,
                GearLabelMethod, ClearanceMethod, GroundSpeedMethod, CanvasTexture }.Count(x => x == null);
            if (missing > 0)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning($"Courier MFD pages: {missing} family members not found; family pages kept.");
                return;
            }
            h.Patch(AccessTools.Method(familyType, "DrawPage"), prefix: new HarmonyMethod(typeof(CourierMfdPages), nameof(SkipFamilyPage)));
            h.Patch(AccessTools.Method(familyType, "LateUpdate"), postfix: new HarmonyMethod(typeof(CourierMfdPages), nameof(AfterLateUpdate)));
            h.Patch(AccessTools.Method(familyType, "TargetTexture"), postfix: new HarmonyMethod(typeof(CourierMfdPages), nameof(AfterTargetTexture)));
            h.Patch(AccessTools.Method(typeof(Aircraft), "SetupLocalPlayerAndUI"),
                prefix: new HarmonyMethod(typeof(CourierMfdPages), nameof(BindNativeHud)),
                finalizer: new HarmonyMethod(typeof(CourierMfdPages), nameof(RestoreNativeHud)));
            CourierCockpitMenu.Install(h, familyType);
        }

        // Let the stock setup instantiate and own the physical apps. Do not persist
        // the donor reference on a definition that a sibling variant can reuse.
        private static void BindNativeHud(Aircraft __instance, out AircraftParameters __state)
        {
            __state = null;
            if (!HasFamilyDisplays(__instance)) return;
            var p = __instance.GetAircraftParameters();
            if (!p || p.physicalHUDExtras || !Encyclopedia.Lookup.TryGetValue("CargoJet1", out var donor)) return;
            var source = donor.unitPrefab.GetComponent<Aircraft>().GetAircraftParameters();
            if (!source) return;
            var extras = source.physicalHUDExtras;
            if (!extras && !string.IsNullOrEmpty(source.aircraftName))
            {
                string key = source.aircraftName + "_PhysicalHUDExtras";
                extras = Resources.Load<GameObject>(key) ?? Resources.Load<GameObject>("PhysicalHUDExtras/" + key);
            }
            if (!extras) return;
            __state = p;
            p.physicalHUDExtras = extras;
        }

        private static void RestoreNativeHud(AircraftParameters __state)
        {
            if (__state) __state.physicalHUDExtras = null;
        }

        internal static bool IsCourier(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey == "jp_superheavy_ground_test";
        // Owner, 02/12/2026, on the Courier cabin for the BG-280 Bastion: "Eu quero q aplique, acho q só n precisa da parte do
        // para-brisas". The Bastion carries the same family screens (SHGT_MFD_*), so the pages, the radial menu and the display
        // brightness apply to both; the Courier-only cabin mesh work (bezel title, GE87 lenses) stays Courier-only.
        internal static bool IsBastion(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey == "jp_bg280_bomber";
        internal static bool HasCourierCabin(Aircraft a) => IsCourier(a) || IsBastion(a);
        // HasCourierCabin is also the predicate for the single dorsal fighter.
#if AAC29_CARRIER
        // AAC uses the same glass, but its stations belong to Carrier Wing.
        internal static bool HasFamilyDisplays(Aircraft a) => HasCourierCabin(a) || Aac29Carrier.Is(a);
#else
        internal static bool HasFamilyDisplays(Aircraft a) => HasCourierCabin(a);
#endif

        private static bool SkipFamilyPage(object __instance) => !HasFamilyDisplays(AircraftField.GetValue(__instance) as Aircraft);

        private static CourierMfdDisplay Display(Component family, bool create)
        {
            var aircraft = AircraftField.GetValue(family) as Aircraft;
            if (!HasFamilyDisplays(aircraft) || aircraft.disabled) return null;
            var display = aircraft.GetComponent<CourierMfdDisplay>();
            if (display == null && create) { display = aircraft.gameObject.AddComponent<CourierMfdDisplay>(); display.Bind(aircraft, family); }
            return display;
        }

        private static void AfterLateUpdate(Component __instance)
        {
            try
            {
                if (__instance == null || !(bool)StartedField.GetValue(__instance)) return;
                var aircraft = AircraftField.GetValue(__instance) as Aircraft;
                if (!HasFamilyDisplays(aircraft)) return;
                if (aircraft.disabled || aircraft.rb == null || !GameManager.GetLocalAircraft(out var local) || local != aircraft)
                {
                    aircraft.GetComponent<CourierMfdDisplay>()?.Idle();
                    return;
                }
                Display(__instance, true)?.Tick();
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier MFD pages: " + e.Message); }
        }

        private static void AfterTargetTexture(Component __instance, ref Texture __result)
        {
            try
            {
                var standby = StandbyField.GetValue(__instance);
                if (standby == null || __result == null || __result != CanvasTexture.GetValue(standby) as Texture) return;
                // Owner: "pra câmera de target tu deveria usar a do jogo msm" - without a selection, the game's own target
                // camera looks along the nose; this page only covers a missing camera or the instant before it takes over.
                var native = CourierNativeTargetView.View(AircraftField.GetValue(__instance) as Aircraft, (int)StandbyCountField.GetValue(__instance));
                if (native != null) { __result = native; return; }
                var display = Display(__instance, true);
                if (display == null) return;
                var replacement = display.Standby((int)StandbyCountField.GetValue(__instance), StandbyMessageField.GetValue(__instance) as string);
                if (replacement != null) __result = replacement;
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier MFD standby: " + e.Message); }
        }
    }

    internal sealed class CourierMfdDisplay : MonoBehaviour
    {
        private const int Layer = 5;
        private const float PxPerDeg = 3f;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap"), BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly string[] Rotation = { "NAV", "SYS", "ESM", "CARGO", "AUX" };
        private static TMP_FontAsset font;
        private static bool fontLogged;

        private Color green = new Color(.55f, 1f, .35f), amber = new Color(1f, .65f, .15f), red = new Color(1f, .25f, .15f),
            friendly = new Color(.25f, .6f, 1f), hostile = new Color(1f, .25f, .15f);
        private Color dim, soft = new Color(.80f, .88f, .84f), back = new Color(.004f, .008f, .006f), panel = new Color(.007f, .018f, .011f);

        private Aircraft aircraft;
#if AAC29_CARRIER
        private bool isCarrier;
#endif
        private Component family;
        private GameObject rig;
        private readonly Dictionary<string, Page> pages = new Dictionary<string, Page>();
        private Page standbyPage;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private Sprite ring, disc, skyGradient, groundGradient;
        private bool lastPowered;
        private float nextFast, nextSlow;
        private int rotation;
        private Component apu, controls;
        private CourierBlownFlaps blown;

        private sealed class Page
        {
            internal string Name;
            internal RectTransform Root;
            internal Camera Camera;
            internal RenderTexture Target;
            internal MaterialPropertyBlock Block;
            internal float W, H;
        }

        // ---------------------------------------------------------------- lifecycle

        internal void Bind(Aircraft a, Component f)
        {
            aircraft = a; family = f;
#if AAC29_CARRIER
            isCarrier = Aac29Carrier.Is(a);
            if (isCarrier)
            {
                // Reuse the native family feed and its render budget, including the
                // bound ADAPT shortcut. There is no cargo hold on the AAC.
                var camera = a.transform.Find("SHGT_Feed_CargoCamera");
                if (camera)
                {
                    camera.localPosition = new Vector3(0f, 19.5f, -32f);
                    camera.localRotation = Quaternion.LookRotation(new Vector3(0f, -.21f, 1f));
                    if (camera.TryGetComponent<Camera>(out var feed)) feed.fieldOfView = 86f;
                }
            }
#endif
            apu = CourierMfdPages.ApuType == null ? null : a.GetComponent(CourierMfdPages.ApuType);
            controls = CourierMfdPages.ControlsType == null ? null : a.GetComponent(CourierMfdPages.ControlsType);
            blown = a.GetComponent<CourierBlownFlaps>();
            lighting = a.GetComponent<CourierCockpitLighting>() ?? a.gameObject.AddComponent<CourierCockpitLighting>();
            lighting.Bind(a, f);
        }

        internal void Idle()
        {
            foreach (var p in pages.Values) p.Camera.enabled = false;
            if(cold)EndStartup();if (standbyPage != null) standbyPage.Camera.enabled = false;
            if (lighting != null) lighting.Off();
        }

        private CourierCockpitLighting lighting;
        private float shownBrightness = 1f;

        // page brightness (CourierCockpitLighting: 100% by day, 40% at night) on every page's block
        private void ApplyBrightness(Dictionary<string, MeshRenderer> displays)
        {
            float b = lighting != null ? lighting.Brightness : 1f;
            if (Mathf.Abs(b - shownBrightness) < .004f) return;
            shownBrightness = b;
            foreach (var p in pages.Values) { p.Block.SetColor(BaseColor, new Color(b, b, b, 1f)); Apply(displays, p); }
        }

        // The baked cabins have no stock Cockpit/TacScreen. Host the game's
        // BootHandler on a private instrument canvas, never on a global HUD.
        private static readonly string WideRule = "{new_line}";
        private static readonly string ShortRule = new string((char)0x2014, 24);
        private BootSequence localProfile;

        private Texture2D airframeAtlas;
        private RawImage airframeView;
#if AAC29_CARRIER
        private Image deckScan;
#endif
        private UnityEngine.Video.VideoPlayer bootClock;

        private void SetAirframeFrame()
        {
            if (!airframeView || !bootClock || !bootClock.isActiveAndEnabled) return;
            double duration = bootClock.clip ? bootClock.clip.length : 0;
#if AAC29_CARRIER
            if (isCarrier)
            {
                // Use the actual twin-engine planform. Its scan follows the native
                // clock (including pause), never a second ignition timer.
                float phase = duration > 0 ? Mathf.Clamp01((float)(bootClock.time / duration)) : 0f;
                if (deckScan)
                {
                    deckScan.enabled = phase > 0f && phase < .995f;
                    deckScan.rectTransform.anchoredPosition = new Vector2(0f, Mathf.Lerp(78, -78, phase));
                }
                return;
            }
#endif
            int frame = duration > 0 ? Mathf.Clamp((int)(80 * bootClock.time / duration), 0, 79) : 0;
            airframeView.uvRect = new Rect((frame % 8) / 8f, (9 - frame / 8) / 10f, 1f / 8, 1f / 10);
        }

        private float brightSince = -1f;
        private int createdFrame;
        private bool startChecked, cold, painted;
        private BootHandler startup;
        private Page startupPage;
        private TMP_Text bootLines, telemetry;
        private RenderTexture bootMovie;
        private readonly Dictionary<string, CanvasGroup> gates = new Dictionary<string, CanvasGroup>();
        private readonly Dictionary<MeshRenderer, MaterialPropertyBlock> saved = new Dictionary<MeshRenderer, MaterialPropertyBlock>();
        private readonly MaterialPropertyBlock mask = new MaterialPropertyBlock();

        private static object Field(object o, string name) => AccessTools.Field(o.GetType(),name).GetValue(o);

        private void BeginStartup(Dictionary<string, MeshRenderer> displays)
        {
            startChecked = true;
            if (!aircraft.IsLanded() || !CourierMfdPages.HasFamilyDisplays(aircraft)) return;
            var cm = CameraStateManager.i;
            if (!cm || cm.currentState != Field(cm,"cockpitState") as CameraBaseState) return;
            if (FindObjectsByType<BootHandler>(FindObjectsSortMode.None).Any(b => Field(b,"aircraft") as Aircraft == aircraft)) return;
            if (!Encyclopedia.Lookup.TryGetValue("CargoJet1",out var donor)) return;
            var cockpit = donor.unitPrefab.GetComponentInChildren<Cockpit>(true);
            var ui = cockpit ? Field(cockpit,"tacScreenUIPrefab") as GameObject : null;
            var template = ui ? ui.GetComponentInChildren<BootHandler>(true) : null;
            if (!template)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier MFD: missing native boot template.");
                return;
            }
            if (rig == null) Build();
            startupPage = MakePage("STARTUP", aircraft.definition.unitName.ToUpperInvariant(), 11, 496, 384);
            var root = startupPage.Root;
            root.gameObject.SetActive(false);
            if(!TacScreenAudioSource.TryGetLocalAudioSource(out var audio) || !audio){
                var sample=donor.unitPrefab.GetComponentInChildren<TacScreenAudioSource>(true);
                var native=sample ? (AudioSource)Field(sample,"source") : null;
                var speaker=root.gameObject.AddComponent<AudioSource>();
                speaker.playOnAwake=false; speaker.spatialBlend=0;
                if(native){speaker.outputAudioMixerGroup=native.outputAudioMixerGroup;speaker.volume=native.volume;}
                var localAudio=root.gameObject.AddComponent<TacScreenAudioSource>();
                AccessTools.Field(typeof(TacScreenAudioSource),"source").SetValue(localAudio,speaker);
            }
            var vp = (UnityEngine.Video.VideoPlayer)Field(template, "bootVideoPlayer");
            var movie = Node(root,"Self test");
            movie.sizeDelta = new Vector2(174,174); movie.anchoredPosition = new Vector2(136,5);
            var video = movie.gameObject.AddComponent<UnityEngine.Video.VideoPlayer>();
            video.clip = vp.clip; video.playOnAwake = vp.playOnAwake; video.isLooping = vp.isLooping;
            video.renderMode = UnityEngine.Video.VideoRenderMode.RenderTexture;
            video.audioOutputMode = UnityEngine.Video.VideoAudioOutputMode.None;
            bootClock = video;
            bootMovie = new RenderTexture(16,16,0); bootMovie.name="Courier startup video";
            video.targetTexture = bootMovie;
            // Keep the native sequence clock and audio. Only our airframe art reaches the glass.
            var image = movie.gameObject.AddComponent<RawImage>();
            airframeView = image;
            image.raycastTarget = false;
#if AAC29_CARRIER
            if (isCarrier)
            {
                image.texture = Aac29DisplayArt.DeckTexture;
                image.color = green;
                deckScan = Box(movie, "Deck scan", 0, 78, 166, 1.5f, green);
                deckScan.enabled = false;
            }
            else
#endif
            {
                string resource = CourierMfdPages.IsBastion(aircraft) ? "Startup.Bastion" : "Startup.Courier";
                using var stream = typeof(CourierMfdDisplay).Assembly.GetManifestResourceStream(resource);
                if (stream != null)
                {
                    using var reader = new System.IO.BinaryReader(stream);
                    airframeAtlas = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp };
                    image.enabled = ImageConversion.LoadImage(airframeAtlas, reader.ReadBytes((int)stream.Length), true);
                    image.texture = airframeAtlas;
                    image.uvRect = new Rect(0, .9f, .125f, .1f);
                }
                else image.enabled = false;
            }
            var bar=Box(root,"Boot title bar",0,125,448,30,dim);
            var title=Text(root,"",0,125,438,28,15,green);
            title.enableAutoSizing=true; title.fontSizeMin=11; title.fontSizeMax=15;
            bootLines=Text(root,"",-89,-11,268,224,15,green,TextAlignmentOptions.TopLeft);
            
            bootLines.enableWordWrapping=true; bootLines.enableAutoSizing=true; bootLines.fontSizeMin=9;bootLines.fontSizeMax=16;bootLines.richText=true;
            telemetry=Text(root,"",0,-151,444,34,15,soft,TextAlignmentOptions.Left);
            var objects=new List<GameObject>();
            foreach(string key in displays.Keys)
            {
                var node=Node(root,"Power "+key);
                gates.Add(key,node.gameObject.AddComponent<CanvasGroup>());
                objects.Add(node.gameObject);
            }
            startup=root.gameObject.AddComponent<BootHandler>();
            void Set(string name,object value)=>AccessTools.Field(typeof(BootHandler),name).SetValue(startup,value);
            // The donor writes directly to TMP buffers, so shorten the rules on a private
            // copy before the native sequence expands its equipment and profile tokens.
            localProfile = Instantiate((BootSequence)Field(template,"bootSequence"));
            localProfile.bootTitleText = localProfile.bootTitleText?
                .Replace("KRMKA_OS", "JPTSA_OS").Replace(".kprfl", ".jprfl");
            foreach (var entry in localProfile.sequence)
                if (entry != null && entry.text != null) entry.text = entry.text.Replace(WideRule, ShortRule);
            Set("bootSequence", localProfile);
            startup.bootSequenceTime=template.bootSequenceTime; startup.bootVideoTime=template.bootVideoTime;
            Set("bootTitleBar",bar); Set("bootTitle",title); Set("bootText",bootLines);
            Set("bootVideoPlayer",video); Set("bootVideoImage",image); Set("bootObjects",objects);
            createdFrame=Time.frameCount;cold=true;root.gameObject.SetActive(true);
        }

        private void RestoreScreens()
        {
            if (!painted) return;
            foreach(var entry in saved)
            {
                if(!entry.Key)continue;
                entry.Key.SetPropertyBlock(entry.Value);
                foreach(int i in Twins(entry.Key)) entry.Key.SetPropertyBlock(inFlight ? Dark() : entry.Value,i);
            }
            painted=false;
        }
        private void Update(){ if(painted) RestoreScreens(); }
        private void OnDisable(){ if(cold) EndStartup(); }
        private void EndStartup()
        {
            RestoreScreens();cold=false;
            if(startupPage!=null){
                startupPage.Camera.enabled=false;startupPage.Camera.targetTexture=null;
                startupPage.Target.Release();Destroy(startupPage.Target);
                Destroy(startupPage.Camera.gameObject);Destroy(startupPage.Root.gameObject);
                startupPage=null;
            }
            if(bootMovie) Destroy(bootMovie);
            if(airframeAtlas) Destroy(airframeAtlas);
            if(localProfile) Destroy(localProfile);
            airframeAtlas=null; airframeView=null; bootClock=null;
#if AAC29_CARRIER
            deckScan=null;
#endif
            saved.Clear();gates.Clear();nextFast=nextSlow=0;
        }

        private void PaintStartup(Dictionary<string, MeshRenderer> displays)
        {
            if(!cold)return;
            if(!startup || aircraft.disabled || (Time.frameCount > createdFrame && Field(startup,"pilotState") == null)){EndStartup();return;}
            bool showing=bootLines.gameObject.activeSelf;
            if(!showing && gates.Values.All(g=>g.gameObject.activeSelf&&g.alpha>=.999f)){
                if(brightSince < 0f) brightSince = Time.time;
                if(Time.time - brightSince > .2f){EndStartup();return;}
            }else brightSince = -1f;
            if(showing){
                SetAirframeFrame();
                telemetry.text=$"FUEL  {aircraft.GetFuelQuantity()/1000f:F1} T     BUS  {aircraft.GetPowerSupply()?.GetChargeKJ()??0f:F0} KJ     {Gear}";
                startupPage.Camera.enabled=true;
            }else startupPage.Camera.enabled=false;
            foreach(var pair in displays){
                var r=pair.Value;if(!r || !gates.TryGetValue(pair.Key,out var gate))continue;
                if(!saved.TryGetValue(r,out var keep))saved[r]=keep=new MaterialPropertyBlock();
                r.GetPropertyBlock(keep);
                if(showing){
                    mask.Clear();mask.SetTexture(BaseMap,pair.Key=="PFD"?(Texture)startupPage.Target:Texture2D.blackTexture);
                    mask.SetColor(BaseColor,Color.white*shownBrightness);
                }else{
                    r.GetPropertyBlock(mask);var c=mask.GetColor(BaseColor);c*=gate.gameObject.activeSelf?gate.alpha:0f;c.a=1;mask.SetColor(BaseColor,c);
                }
                r.SetPropertyBlock(mask);foreach(int i in Twins(r))r.SetPropertyBlock(inFlight ? Dark() : mask,i);
            }
            painted=true;
        }

        internal void Tick(){TickPages();if(cold)PaintStartup((Dictionary<string, MeshRenderer>)CourierMfdPages.DisplaysField.GetValue(family));} private void TickPages()
        {
            if (family == null) return;
            foreach (var p in pages.Values) p.Camera.enabled = false;
            // the standby page is drawn from the family's TargetTexture, earlier in the same LateUpdate
            if (standbyPage != null && Time.frameCount != standbyFrame) standbyPage.Camera.enabled = false;
            bool powered = (bool)CourierMfdPages.PoweredField.GetValue(family);
            var displays = CourierMfdPages.DisplaysField.GetValue(family) as Dictionary<string, MeshRenderer>;
            if(!startChecked && displays!=null) BeginStartup(displays);if (!powered)
            {
                // the family paints its standby on the whole renderer; the twin surfaces carry our per-material block
                if (lastPowered && displays != null) foreach (var p in pages.Values) DarkTwins(displays, p);
                lastPowered = false; if (lighting != null) lighting.Off(); return;
            }
            if (rig == null) Build();
            if (displays == null) return;
            if (Time.unscaledTime >= nextFlightCheck) { nextFlightCheck = Time.unscaledTime + .25f; CheckFlight(displays); }
            if (!lastPowered)
            {
                // the family repaints every screen with its own (now blank) pages when the power comes on
                foreach (var p in pages.Values) Apply(displays, p);
                lastPowered = true;
            }
            var glass = CourierMfdPages.GlassField.GetValue(family) as MeshRenderer;
            bool cockpitView = glass != null && glass.enabled;
            if (lighting != null) { lighting.Tick(displays, cockpitView); ApplyBrightness(displays); }
            if (!cockpitView) return;

            float now = Time.unscaledTime;
            if (now >= nextFast && pages.TryGetValue("PFD", out var pfd))
            {
                nextFast = Mathf.Max(now + .001f, nextFast + 1f / 30f);
                UpdatePfd(); Show(displays, pfd);
            }
            if (now >= nextSlow)
            {
                nextSlow = Mathf.Max(now + .001f, nextSlow + 1f / (inFlight ? 24f : 25f));
                for (int i = 0; i < Rotation.Length; i++)
                {
                    string name = Rotation[rotation]; rotation = (rotation + 1) % Rotation.Length;
                    if (!pages.TryGetValue(name, out var page) || (inFlight && Array.IndexOf(FlightOff, name) >= 0)) continue;
                    if (name == "NAV") UpdateNav(); else if (name == "SYS") UpdateSys(); else if (name == "ESM") UpdateEsm();
                    else if (name == "CARGO") UpdateCargo(); else UpdateAux();
                    Show(displays, page);
                    break;
                }
            }
        }

        // The camera renders in this frame's pipeline, after the canvases have rebuilt the new values.
        private void Show(Dictionary<string, MeshRenderer> displays, Page page) { page.Camera.enabled = true; Apply(displays, page); }

        // Owner, 29/11/2026, on the screens not yet checked from the seat ("Deixe-as apagadas durante o voo"): in flight the
        // CARGO and AUX screens and the second, smaller surface of PFD / NAV / SYS / ESM (submesh 1, 2 triangles, other
        // proportions than the page: flight-mfd2 "GE87_MFD uv") go dark. A per-material block on the twin survives the
        // family's renderer-wide repaints, as for the flank camera screens (CourierBayAndScreens). In flight = gear up or more
        // than 5 m of radar clearance; back on the ground under 2 m with the gear down.
        private static readonly string[] FlightOff = { "CARGO", "AUX" };
        private static MaterialPropertyBlock dark;
        private bool inFlight;
        private float nextFlightCheck;
        private readonly Dictionary<MeshRenderer, int[]> twins = new Dictionary<MeshRenderer, int[]>();

        private static MaterialPropertyBlock Dark()
        {
            if (dark != null) return dark;
            dark = new MaterialPropertyBlock();
            dark.SetTexture(BaseMap, Texture2D.blackTexture);
            dark.SetColor(BaseColor, new Color(.015f, .016f, .018f, 1f));
            return dark;
        }

        private void CheckFlight(Dictionary<string, MeshRenderer> displays)
        {
            var gear = aircraft.gearState;
            bool gearUp = gear == LandingGear.GearState.Retracting || gear == LandingGear.GearState.LockedRetracted ||
                          (gear == LandingGear.GearState.Uninitialized && !aircraft.gearDeployed);
            float clearance = Clearance;
            bool flying = gearUp || clearance > (inFlight ? 2f : 5f);
            if (flying == inFlight) return;
            inFlight = flying;
            foreach (var p in pages.Values) Apply(displays, p);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier MFD pages: {(flying ? "in flight, CARGO / AUX and twin surfaces dark" : "on the ground, every surface lit")} (gear {gear}, clearance {clearance:F1} m).");
        }

        // every submesh but the one with the most triangles (the page's own screen), when it has a material of its own
        private int[] Twins(MeshRenderer renderer)
        {
            if (twins.TryGetValue(renderer, out var found)) return found;
            var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh; int materials = renderer.sharedMaterials.Length;
            var list = new List<int>();
            if (mesh != null && mesh.subMeshCount > 1)
            {
                int main = 0; uint most = 0;
                for (int s = 0; s < mesh.subMeshCount; s++) { uint n = mesh.GetIndexCount(s); if (n > most) { most = n; main = s; } }
                for (int s = 0; s < mesh.subMeshCount && s < materials; s++) if (s != main) list.Add(s);
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier MFD pages: {renderer.name} {mesh.subMeshCount} submeshes, {materials} materials, main {main}, twin [{string.Join(",", list)}].");
            }
            return twins[renderer] = list.ToArray();
        }

        private void Apply(Dictionary<string, MeshRenderer> displays, Page page)
        {
            if (!displays.TryGetValue(page.Name, out var renderer) || renderer == null) return;
            bool off = inFlight && Array.IndexOf(FlightOff, page.Name) >= 0;
            renderer.SetPropertyBlock(off ? Dark() : page.Block);
            foreach (var i in Twins(renderer)) renderer.SetPropertyBlock(inFlight || off ? Dark() : page.Block, i);
        }

        private void DarkTwins(Dictionary<string, MeshRenderer> displays, Page page)
        {
            if (!displays.TryGetValue(page.Name, out var renderer) || renderer == null) return;
            foreach (var i in Twins(renderer)) renderer.SetPropertyBlock(Dark(), i);
        }

        private void OnDestroy()
        {
            if(cold) EndStartup();foreach (var p in pages.Values.Concat(standbyPage == null ? new Page[0] : new[] { standbyPage }))
                if (p.Target != null) { if (p.Camera != null) p.Camera.targetTexture = null; p.Target.Release(); }
            foreach (var o in owned) if (o != null) Destroy(o);
            if (rig != null) Destroy(rig);
        }

        // ---------------------------------------------------------------- building blocks

        private void ReadTheme()
        {
            try
            {
                var theme = global::NuclearOption.UIStyleSystem.ThemeManager.Active?.ColorTheme;
                if (theme != null)
                {
                    green = Opaque(theme.AllClear, green); amber = Opaque(theme.Warning, amber); red = Opaque(theme.Alert, red);
                    friendly = Opaque(theme.HudUnitFriendly, friendly); hostile = Opaque(theme.HudUnitHostile, hostile);
                }
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier MFD theme: " + e.Message); }
            dim = new Color(green.r * .3f, green.g * .34f, green.b * .3f, 1f);
        }

        private static Color Opaque(Color c, Color fallback) => c.r + c.g + c.b < .05f ? fallback : new Color(c.r, c.g, c.b, 1f);

        private static TMP_FontAsset Font()
        {
            if (font != null) return font;
            var all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            font = all.FirstOrDefault(f => f.name.IndexOf("Brass", StringComparison.OrdinalIgnoreCase) >= 0 && f.name.IndexOf("Comfortable", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault(f => f.name.IndexOf("Brass", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? TMP_Settings.defaultFontAsset;
            if (!fontLogged)
            {
                fontLogged = true;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier MFD pages: font '{(font != null ? font.name : "none")}' (of {all.Length}: {string.Join(", ", all.Select(f => f.name).Distinct().Take(12))}).");
            }
            return font;
        }

        private Sprite Circle(bool outline)
        {
            const int n = 512;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(n / 2, n / 2));
                    px[y * n + x] = new Color(1, 1, 1, outline ? Mathf.Clamp01(1.5f - Mathf.Abs(d - 254)) : Mathf.Clamp01(255 - d));
                }
            t.SetPixels(px); t.Apply();
            var s = Sprite.Create(t, new Rect(0, 0, n, n), new Vector2(.5f, .5f));
            owned.Add(t); owned.Add(s); return s;
        }

        private Sprite Gradient(Color bottom, Color top)
        {
            var t = new Texture2D(2, 256, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[512];
            for (int y = 0; y < 256; y++) px[y * 2] = px[y * 2 + 1] = Color.Lerp(bottom, top, y / 255f);
            t.SetPixels(px); t.Apply();
            var s = Sprite.Create(t, new Rect(0, 0, 2, 256), new Vector2(.5f, .5f));
            owned.Add(t); owned.Add(s); return s;
        }

        private static RectTransform Node(Transform parent, string name)
        {
            var o = new GameObject(name, typeof(RectTransform)); o.layer = Layer;
            var r = (RectTransform)o.transform; r.SetParent(parent, false); r.sizeDelta = Vector2.zero; return r;
        }

        private static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color, Sprite sprite = null)
        {
            var o = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)); o.layer = Layer;
            var r = (RectTransform)o.transform; r.SetParent(parent, false); r.sizeDelta = new Vector2(w, h); r.anchoredPosition = new Vector2(x, y);
            var i = o.GetComponent<Image>(); i.color = color; i.sprite = sprite; i.raycastTarget = false; return i;
        }

        private TMP_Text Text(Transform parent, string text, float x, float y, float w, float h, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var o = new GameObject("text", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI)); o.layer = Layer;
            var r = (RectTransform)o.transform; r.SetParent(parent, false); r.sizeDelta = new Vector2(w, h); r.anchoredPosition = new Vector2(x, y);
            var t = o.GetComponent<TextMeshProUGUI>();
            var f = Font(); if (f != null) t.font = f;
            t.enableWordWrapping = false; t.overflowMode = TextOverflowModes.Truncate; t.raycastTarget = false;
            t.fontSize = size; t.color = color; t.alignment = align; t.text = text; return t;
        }

        private void Frame(Transform p, float x, float y, float w, float h, Color c, float t = 1.5f)
        {
            Box(p, "edge", x, y + h / 2, w + t, t, c); Box(p, "edge", x, y - h / 2, w + t, t, c);
            Box(p, "edge", x - w / 2, y, t, h, c); Box(p, "edge", x + w / 2, y, t, h, c);
        }

        private Image Line(Transform p, Vector2 a, Vector2 b, Color c, float t = 1.5f)
        {
            var d = b - a; var i = Box(p, "line", (a.x + b.x) / 2, (a.y + b.y) / 2, d.magnitude, t, c);
            i.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg); return i;
        }

        // A field with a small caption above a framed value, Monarch style.
        private TMP_Text Field(Transform p, string caption, float x, float y, float w, float h, float size, out Image[] edges)
        {
            int first = p.childCount;
            Frame(p, x, y, w, h, dim);
            edges = Enumerable.Range(first, 4).Select(i => p.GetChild(i).GetComponent<Image>()).ToArray();
            Text(p, caption, x, y + h / 2 - 11, w - 16, 16, 13, soft, TextAlignmentOptions.Left);
            return Text(p, "---", x, y - 7, w - 12, h - 18, size, green);
        }

        private static void Tint(TMP_Text value, Image[] edges, Color c, Color edge)
        {
            value.color = c; if (edges != null) foreach (var e in edges) e.color = edge;
        }

        // Each page has its screen's own proportions (GE87_MFD uv in flight-mfd2-20261129-044823): the curved NAV, SYS and ESM
        // screens are 0.408 x 0.325 m (1.25), the PFD 0.420 x 0.325 m (1.29), CARGO 0.373 x 0.226 m (1.65) and AUX a
        // 0.265 x 0.055 m strip (4.8). The family's 5:3 pages were squeezed onto them.
        private Page MakePage(string name, string title, int index, float W, float H)
        {
            var root = new GameObject("Courier MFD " + name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler)); root.layer = Layer;
            root.transform.SetParent(rig.transform, false);
            var canvas = root.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace;
            root.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 2;
            var r = (RectTransform)root.transform; r.sizeDelta = new Vector2(W, H); r.localPosition = new Vector3(index * 1200f, 0, 0);
            Box(r, "gasket", 0, 0, W, H, back);
            Frame(r, 0, 0, W - 14, H - 14, dim);
            bool small = H < 250;
            float head = small ? 18 : 24;
            Box(r, "page lamp", -W / 2 + 24, H / 2 - head, 8, 8, green);
            Text(r, title, -W / 2 + 36 + 150, H / 2 - head, 300, 26, small ? 16 : 20, green, TextAlignmentOptions.Left);
            string model = CourierMfdPages.IsBastion(aircraft) ? "BG-280" : "JFD-28";
#if AAC29_CARRIER
            if (isCarrier) model = "AAC-29";
#endif
            Text(r, name == "STARTUP" ? "STARTUP" : model, W / 2 - 60, H / 2 - head, 90, 22, small ? 12 : 14, soft, TextAlignmentOptions.Right);
            Box(r, "header rule", 0, H / 2 - head * 1.75f, W - 34, 1.5f, dim);

            // Avoid paying 4x MSAA on top of supersampling for the slow instrument pages.
            bool primary=name=="PFD"||name=="NAV";
            float raster=primary?2f:1.5f;
            var descriptor = new RenderTextureDescriptor(Mathf.RoundToInt(W * raster), Mathf.RoundToInt(H * raster), RenderTextureFormat.ARGB32, 24) { msaaSamples = primary?4:2, useMipMap = true, autoGenerateMips = true };
            descriptor.msaaSamples = Mathf.Max(1, SystemInfo.GetRenderTextureSupportedMSAASampleCount(descriptor));
            var target = new RenderTexture(descriptor)
            { name = "Courier MFD " + name, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
            if (!target.Create()) { target.antiAliasing = 1; target.Create(); }
            var co = new GameObject("Courier MFD camera " + name); co.transform.SetParent(rig.transform, false);
            co.transform.localPosition = r.localPosition + Vector3.back * 5f;
            var cam = co.AddComponent<Camera>();
            cam.orthographic = true; cam.orthographicSize = H / 2f; cam.nearClipPlane = .1f; cam.farClipPlane = 10f; cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.allowHDR = false; cam.allowMSAA = target.antiAliasing > 1;
            cam.depth = -30; cam.targetTexture = target; cam.enabled = false;
            canvas.worldCamera = cam;
            var block = new MaterialPropertyBlock(); block.SetTexture(BaseMap, target); block.SetColor(BaseColor, Color.white);
            return new Page { Name = name, Root = r, Camera = cam, Target = target, Block = block, W = W, H = H };
        }

        // ---------------------------------------------------------------- pages

        private void Build()
        {
            ReadTheme();
            ring = Circle(true); disc = Circle(false);
            skyGradient = Gradient(new Color(.24f, .47f, .65f), new Color(.025f, .07f, .19f));
            groundGradient = Gradient(new Color(.10f, .065f, .04f), new Color(.39f, .25f, .12f));
            rig = new GameObject("Courier MFD pages");
            rig.transform.position = new Vector3(0f, -1000f, 1000f + (Mathf.Abs(GetInstanceID()) % 512) * 20f);
            var displays = CourierMfdPages.DisplaysField.GetValue(family) as Dictionary<string, MeshRenderer>;
            int index = 0;
            void Add(string name, string title, float w, float h, Action<Page> build)
            {
                if (displays == null || !displays.ContainsKey(name)) return;
                var p = MakePage(name, title, index++, w, h); build(p); pages[name] = p;
            }
            Add("PFD", "PRIMARY FLIGHT", 496, 384, BuildPfd);
            Add("NAV", "NAVIGATION", 480, 384, BuildNav);
            Add("SYS", "PROPULSION / ELEC", 480, 384, BuildSys);
            Add("ESM", "DEFENSE", 480, 384, BuildEsm); // bezel legend "ESM / DEFENSE" (US spelling; was DEFENCE)
            string cargoTitle = CourierMfdPages.IsBastion(aircraft) ? "ARMAMENT BAY" : "CARGO";
#if AAC29_CARRIER
            if (isCarrier) cargoTitle = "CARRIER WING";
#endif
            Add("CARGO", cargoTitle, 634, 384, BuildCargo);
            Add("AUX", "FLIGHT REPEATER", 960, 200, BuildAux);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier MFD pages: {pages.Count} pages ({string.Join(", ", pages.Keys)}), theme green {ColorUtility.ToHtmlStringRGB(green)}, amber {ColorUtility.ToHtmlStringRGB(amber)}, red {ColorUtility.ToHtmlStringRGB(red)}.");
        }

        // shared readings
        private bool Metric => PlayerSettings.unitSystem == PlayerSettings.UnitSystem.Metric;
        private float Clearance => (float)CourierMfdPages.ClearanceMethod.Invoke(null, new object[] { aircraft });
        private float GroundSpeed => (float)CourierMfdPages.GroundSpeedMethod.Invoke(null, new object[] { aircraft.rb });
        private string Gear => CourierMfdPages.GearLabelMethod.Invoke(family, null) as string ?? "CHECK";
        private Color GearColor(string g) => g == "TRANSIT" ? amber : g == "CHECK" ? red : green;
        private static string Up(string s) => s == null ? "---" : s.ToUpperInvariant();
        private static string Num(float v, string format = "0") => float.IsNaN(v) || float.IsInfinity(v) ? "---" : v.ToString(format, CultureInfo.InvariantCulture);
        private static string Hdg(float deg) => Num(Mathf.Repeat(Mathf.Round(deg), 360f), "000");

        // ---- PFD
        private RectTransform pfdRoll, pfdPitch, pfdBank, hdgStrip;
        private TMP_Text pfdHdg, pfdSpd, pfdAlt, pfdGs, pfdVs, pfdGear, pfdSpdUnit, pfdAltUnit;
        private Tape spdTape, altTape;
        private readonly List<(RectTransform tick, TMP_Text label)> hdgMarks = new List<(RectTransform, TMP_Text)>();

        private sealed class Tape { internal RectTransform Strip; internal RectTransform[] Ticks; internal TMP_Text[] Labels; internal float Height; }

        private Tape MakeTape(Transform p, float x, float y, float w, float h, bool scaleRight, out TMP_Text value)
        {
            Box(p, "tape", x, y, w, h, panel); Frame(p, x, y, w, h, dim);
            var mask = Box(p, "tape window", x, y, w - 2, h - 2, Color.white); mask.gameObject.AddComponent<RectMask2D>(); mask.color = new Color(0, 0, 0, 0);
            var strip = Node(mask.transform, "tape strip");
            var tape = new Tape { Strip = strip, Ticks = new RectTransform[26], Labels = new TMP_Text[6], Height = h };
            float edge = scaleRight ? w / 2 - 2 : -w / 2 + 2;
            for (int i = 0; i < tape.Ticks.Length; i++) { var t = Box(strip, "graduation", edge, 0, 10, 1.5f, soft).rectTransform; t.pivot = new Vector2(scaleRight ? 1 : 0, .5f); tape.Ticks[i] = t; }
            for (int i = 0; i < tape.Labels.Length; i++) tape.Labels[i] = Text(strip, "", scaleRight ? -10 : 10, 0, w - 26, 20, 15, soft);
            Box(p, "readout", x, y, w + 6, 36, back); Frame(p, x, y, w + 6, 36, green, 2f);
            value = Text(p, "0", x, y, w, 34, 27, green);
            return tape;
        }

        // 1 px per unit, a graduation every 10 and a number every 50
        private static void SetTape(Tape tape, float value)
        {
            float half = tape.Height / 2 - 4; float baseValue = Mathf.Floor(value / 10f) * 10f; int label = 0;
            for (int i = 0; i < tape.Ticks.Length; i++)
            {
                float v = baseValue + (i - 12) * 10f, y = v - value; bool show = v >= 0 && Mathf.Abs(y) < half;
                var t = tape.Ticks[i]; t.gameObject.SetActive(show); if (!show) continue;
                bool major = Mathf.Abs(Mathf.Repeat(v, 50f)) < .5f;
                t.anchoredPosition = new Vector2(t.anchoredPosition.x, y); t.sizeDelta = new Vector2(major ? 14 : 7, 1.5f);
                if (major && label < tape.Labels.Length && Mathf.Abs(y) > 22)
                {
                    var l = tape.Labels[label++]; l.gameObject.SetActive(true); l.text = Num(v);
                    l.rectTransform.anchoredPosition = new Vector2(l.rectTransform.anchoredPosition.x, y);
                }
            }
            for (; label < tape.Labels.Length; label++) tape.Labels[label].gameObject.SetActive(false);
        }

        private void BuildPfd(Page page)
        {
            var p = page.Root; var c = new Vector2(0, -26); const float R = 104f;
            // heading strip
            var hmask = Box(p, "heading window", 0, 124, 268, 34, new Color(0, 0, 0, 0)); hmask.gameObject.AddComponent<RectMask2D>();
            hdgStrip = Node(hmask.transform, "heading strip");
            for (int i = 0; i < 25; i++)
            {
                var tick = Box(hdgStrip, "heading graduation", 0, -10, 1.5f, 8, soft).rectTransform;
                var label = Text(hdgStrip, "", 0, 6, 40, 18, 14, soft);
                hdgMarks.Add((tick, label));
            }
            Box(p, "heading readout", 0, 124, 62, 30, back); Frame(p, 0, 124, 62, 30, green, 2f);
            pfdHdg = Text(p, "000", 0, 124, 60, 28, 22, green);
            // attitude
            var mask = Box(p, "attitude aperture", c.x, c.y, R * 2, R * 2, Color.white, disc); mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
            pfdRoll = Node(mask.transform, "roll"); pfdPitch = Node(pfdRoll, "pitch");
            var sky = Box(pfdPitch, "sky", 0, 300, 900, 600, Color.white, skyGradient);
            var ground = Box(pfdPitch, "ground", 0, -300, 900, 600, Color.white, groundGradient);
            Box(pfdPitch, "horizon", 0, 0, 900, 2, soft);
            for (int a = -40; a <= 40; a += 5)
            {
                if (a == 0) continue; bool ten = a % 10 == 0;
                Box(pfdPitch, "pitch", 0, a * PxPerDeg, ten ? 70 : 34, 1.5f, soft);
                if (ten) { Text(pfdPitch, Math.Abs(a).ToString(CultureInfo.InvariantCulture), 52, a * PxPerDeg, 30, 18, 13, soft); Text(pfdPitch, Math.Abs(a).ToString(CultureInfo.InvariantCulture), -52, a * PxPerDeg, 30, 18, 13, soft); }
            }
            Box(p, "attitude rim", c.x, c.y, R * 2 + 3, R * 2 + 3, soft, ring);
            foreach (float a in new[] { -60f, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60 })
            {
                float rad = a * Mathf.Deg2Rad; bool major = a % 30 == 0;
                var t = Box(p, "bank graduation", c.x + Mathf.Sin(rad) * (R + 7), c.y + Mathf.Cos(rad) * (R + 7), 1.5f, major ? 12 : 7, soft).rectTransform;
                t.localRotation = Quaternion.Euler(0, 0, -a);
            }
            pfdBank = Node(p, "bank pointer"); pfdBank.anchoredPosition = c;
            Text(pfdBank, "V", 0, R + 21, 22, 20, 18, green);
            // fixed aircraft symbol
            Box(p, "wing", c.x - 46, c.y, 38, 4, amber); Box(p, "wing", c.x + 46, c.y, 38, 4, amber);
            Box(p, "wing tip", c.x - 27, c.y - 7, 4, 14, amber); Box(p, "wing tip", c.x + 27, c.y - 7, 4, 14, amber);
            Box(p, "centre", c.x, c.y, 7, 7, amber);
            // tapes
            Text(p, "SPD", -196, 100, 90, 20, 15, soft); Text(p, "RAD ALT", 196, 100, 90, 20, 15, soft);
            spdTape = MakeTape(p, -196, c.y, 76, 220, true, out pfdSpd);
            altTape = MakeTape(p, 196, c.y, 76, 220, false, out pfdAlt);
            pfdSpdUnit = Text(p, "KM/H", -196, -148, 90, 18, 13, soft); pfdAltUnit = Text(p, "M", 196, -148, 90, 18, 13, soft);
            pfdGs = Text(p, "GS ---", -170, -170, 150, 20, 15, green, TextAlignmentOptions.Center);
            pfdVs = Text(p, "V/S ---", 170, -170, 150, 20, 15, green, TextAlignmentOptions.Center);
            pfdGear = Text(p, "GEAR ---", 0, -156, 180, 22, 16, green);
        }

        private void UpdatePfd()
        {
            var a = aircraft.transform.eulerAngles; float pitch = Mathf.DeltaAngle(a.x, 0f), roll = Mathf.DeltaAngle(0f, a.z), heading = a.y;
            pfdRoll.localRotation = Quaternion.Euler(0, 0, -roll); pfdPitch.anchoredPosition = new Vector2(0, -Mathf.Clamp(pitch, -80, 80) * PxPerDeg);
            pfdBank.localRotation = Quaternion.Euler(0, 0, -roll);
            pfdHdg.text = Hdg(heading);
            // 3 px per degree, a graduation every 5 and a number every 10
            float baseH = Mathf.Floor(heading / 5f) * 5f;
            for (int i = 0; i < hdgMarks.Count; i++)
            {
                float h = baseH + (i - 12) * 5f, x = (h - heading) * PxPerDeg; var (tick, label) = hdgMarks[i];
                tick.anchoredPosition = new Vector2(x, -10); bool ten = Mathf.Abs(Mathf.Repeat(h, 10f)) < .5f; tick.sizeDelta = new Vector2(1.5f, ten ? 10 : 5);
                float hh = Mathf.Repeat(h, 360f);
                label.gameObject.SetActive(ten && Mathf.Abs(x) > 34);
                label.text = hh < .5f ? "N" : Mathf.Abs(hh - 90) < .5f ? "E" : Mathf.Abs(hh - 180) < .5f ? "S" : Mathf.Abs(hh - 270) < .5f ? "W" : Num(hh / 10f, "00");
                label.rectTransform.anchoredPosition = new Vector2(x, 6);
            }
            bool metric = Metric; float clearance = Clearance;
            float spd = aircraft.speed * (metric ? 3.6f : 1.943844f), alt = clearance * (metric ? 1f : 3.28084f);
            SetTape(spdTape, Mathf.Max(0, spd)); SetTape(altTape, Mathf.Max(0, alt));
            pfdSpd.text = Num(spd); pfdAlt.text = Num(alt); pfdSpdUnit.text = metric ? "KM/H" : "KT"; pfdAltUnit.text = metric ? "M" : "FT";
            pfdGs.text = "GS " + Up(UnitConverter.SpeedReadingGround(GroundSpeed));
            pfdVs.text = "V/S " + Up(UnitConverter.ClimbRateReading(aircraft.rb.velocity.y));
            string g = Gear; pfdGear.text = "GEAR " + g; pfdGear.color = GearColor(g);
        }

        // ---- NAV and DEFENSE scopes (heading up)
        private sealed class Scope { internal Vector2 Centre; internal float Radius; internal TMP_Text[] Card; internal RectTransform[] Ticks; }

        private Scope MakeScope(Transform p, Vector2 c, float r)
        {
            Box(p, "scope face", c.x, c.y, r * 2, r * 2, panel, disc);
            for (int i = 1; i <= 3; i++) Box(p, "range ring", c.x, c.y, r * 2 * i / 3f, r * 2 * i / 3f, i == 3 ? soft : dim, ring);
            Line(p, c + new Vector2(0, -r), c + new Vector2(0, r), dim); Line(p, c + new Vector2(-r, 0), c + new Vector2(r, 0), dim);
            var s = new Scope { Centre = c, Radius = r, Card = new TMP_Text[12], Ticks = new RectTransform[36] };
            for (int i = 0; i < 36; i++) s.Ticks[i] = Box(p, "compass graduation", 0, 0, 1.5f, i % 3 == 0 ? 10 : 5, soft).rectTransform;
            for (int i = 0; i < 12; i++) s.Card[i] = Text(p, "", 0, 0, 34, 20, i % 3 == 0 ? 17 : 13, i % 3 == 0 ? green : soft);
            Box(p, "lubber", c.x, c.y + r + 7, 3, 12, amber);
            Text(p, "^", c.x, c.y - 4, 24, 26, 24, amber);
            return s;
        }

        private static void SetScope(Scope s, float heading)
        {
            for (int i = 0; i < 36; i++)
            {
                float rel = (i * 10f - heading) * Mathf.Deg2Rad; var t = s.Ticks[i];
                float len = t.sizeDelta.y; t.anchoredPosition = s.Centre + new Vector2(Mathf.Sin(rel), Mathf.Cos(rel)) * (s.Radius - len / 2);
                t.localRotation = Quaternion.Euler(0, 0, -rel * Mathf.Rad2Deg);
            }
            for (int i = 0; i < 12; i++)
            {
                float b = i * 30f, rel = (b - heading) * Mathf.Deg2Rad; var l = s.Card[i];
                l.text = i == 0 ? "N" : i == 3 ? "E" : i == 6 ? "S" : i == 9 ? "W" : (i * 3).ToString("00", CultureInfo.InvariantCulture);
                l.rectTransform.anchoredPosition = s.Centre + new Vector2(Mathf.Sin(rel), Mathf.Cos(rel)) * (s.Radius - 24);
            }
        }

        private Scope navScope, esmScope;
        private Image[] navContacts;
        private TMP_Text navHdg, navSensor, navRange, navCount, navGs, navRing1, navRing2;
        private Image[] navSensorEdges;

        private void BuildNav(Page page)
        {
            var p = page.Root; var c = new Vector2(-84, -22); const float R = 136f;
            navScope = MakeScope(p, c, R);
            navRing1 = Text(p, "", c.x + R / 3f * .71f + 26, c.y + R / 3f * .71f + 4, 60, 16, 12, soft, TextAlignmentOptions.Left);
            navRing2 = Text(p, "", c.x + R * 2 / 3f * .71f + 26, c.y + R * 2 / 3f * .71f + 4, 60, 16, 12, soft, TextAlignmentOptions.Left);
            navContacts = new Image[48];
            for (int i = 0; i < navContacts.Length; i++) { navContacts[i] = Box(p, "native contact", 0, 0, 9, 9, green); navContacts[i].enabled = false; }
            float x = 152, w = 152;
            navHdg = Field(p, "HEADING", x, 112, w, 56, 26, out _);
            navSensor = Field(p, "SENSOR", x, 50, w, 56, 20, out navSensorEdges);
            navRange = Field(p, "SCOPE RANGE", x, -12, w, 56, 20, out _);
            navCount = Field(p, "CONTACTS", x, -74, w, 56, 20, out _);
            navGs = Field(p, "GROUND SPEED", x, -136, w, 56, 18, out _);
        }

        private void UpdateNav()
        {
            float heading = aircraft.transform.eulerAngles.y; SetScope(navScope, heading);
            var sensor = aircraft.radar; bool radar = sensor != null && sensor.activated && sensor.IsOperational();
            var contacts = radar ? sensor.detectedTargets : aircraft.EOTS?.detectedTargets;
            float range = radar ? Mathf.Max(1000f, sensor.GetRadarRange()) : 10000f;
            if (CourierCockpitMenu.NavRange > 0f) range = CourierCockpitMenu.NavRange; // chosen on the "." radial wheel
            int n = 0;
            if (contacts != null)
                foreach (var contact in contacts)
                {
                    if (contact == null || contact == aircraft || n == navContacts.Length) continue;
                    var d = contact.transform.position - aircraft.transform.position; float dist = new Vector2(d.x, d.z).magnitude;
                    if (dist > range) continue;
                    float rel = (Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - heading) * Mathf.Deg2Rad; var dot = navContacts[n++];
                    dot.rectTransform.anchoredPosition = navScope.Centre + new Vector2(Mathf.Sin(rel), Mathf.Cos(rel)) * (dist / range * navScope.Radius);
                    dot.color = contact.NetworkHQ != null && contact.NetworkHQ == aircraft.NetworkHQ ? friendly : hostile; dot.enabled = true;
                }
            for (int i = n; i < navContacts.Length; i++) navContacts[i].enabled = false;
            navHdg.text = Hdg(heading) + "°";
            string mode = radar ? "RADAR" : aircraft.EOTS != null ? "OPTICAL" : sensor != null ? "RADAR STBY" : "NO SENSOR";
            navSensor.text = mode; Tint(navSensor, navSensorEdges, radar ? green : aircraft.EOTS != null ? soft : dim, radar ? green : dim);
            navRange.text = Up(UnitConverter.DistanceReading(range));
            navRing1.text = Up(UnitConverter.DistanceReading(range / 3f)); navRing2.text = Up(UnitConverter.DistanceReading(range * 2f / 3f));
            navCount.text = contacts == null ? "---" : n.ToString(CultureInfo.InvariantCulture);
            navGs.text = Up(UnitConverter.SpeedReadingGround(GroundSpeed));
        }

        // ---- PROPULSION / ELEC
        private Image[] sysBars; private TMP_Text[] sysValues, sysNames;
        private TMP_Text sysFuel, sysCap, sysApu, sysThr, sysFlap, sysGear; private Image sysFuelBar, sysCapBar;
        private Image[] sysFuelEdges, sysApuEdges, sysThrEdges, sysGearEdges;
#if AAC29_CARRIER
        private TMP_Text deckCount, deckSelection;
#endif

        private const float SysBar = 104f, SysCell = 146f;

        private void BuildSys(Page page)
        {
            var p = page.Root;
            Text(p, "ENGINE RPM %", -114, 128, 200, 18, 13, soft, TextAlignmentOptions.Left);
#if AAC29_CARRIER
            int banks = isCarrier ? 2 : 8;
#else
            const int banks = 8;
#endif
            sysBars = new Image[banks]; sysValues = new TMP_Text[banks]; sysNames = new TMP_Text[banks];
            for (int i = 0; i < banks; i++)
            {
                // pairs side by side, as on the FS-20 stores page: E01 next to E05
                float x = i < banks / 2 ? -118 : 118, y = banks == 2 ? 97 : 104 - (i % 4) * 30;
                // The family binds engines ordered by failureMessage (left, right).
                string label = banks == 2 ? (i == 0 ? "L" : "R") : "E" + (i + 1).ToString("00", CultureInfo.InvariantCulture);
                sysNames[i] = Text(p, label, x - 88, y, 40, 22, 17, green, TextAlignmentOptions.Left);
                Box(p, "bar track", x - 14, y, SysBar, 10, dim);
                var bar = Box(p, "bar", x - 14 - SysBar / 2, y, SysBar, 10, green); bar.rectTransform.pivot = new Vector2(0, .5f); sysBars[i] = bar;
                Box(p, "redline", x - 14 - SysBar / 2 + SysBar * .9f, y, 1.5f, 16, amber);
                sysValues[i] = Text(p, "---", x + 78, y, 40, 22, 17, green, TextAlignmentOptions.Right);
            }
#if AAC29_CARRIER
            if (isCarrier)
            {
                deckCount = Field(p, "CARRIER WING", -115, 39, 212, 66, 19, out _);
                deckSelection = Field(p, "SELECTED CRADLE", 115, 39, 212, 66, 17, out _);
            }
#endif
            Box(p, "column divider", 0, banks == 2 ? 108 : 89, 1.5f, banks == 2 ? 54 : 120, dim);
            Box(p, "rule", 0, -6, page.W - 40, 1.5f, dim);
            float cw = SysCell, ch = 66;
            sysFuel = Field(p, "FUEL", -152, -48, cw, ch, 20, out sysFuelEdges); sysFuelBar = SmallBar(p, -152, -74, cw - 24);
            sysCap = Field(p, "CAPACITOR", 0, -48, cw, ch, 20, out _); sysCapBar = SmallBar(p, 0, -74, cw - 24);
            sysApu = Field(p, "APU", 152, -48, cw, ch, 22, out sysApuEdges);
            sysThr = Field(p, "THR / REVERSER", -152, -126, cw, ch, 18, out sysThrEdges);
            sysFlap = Field(p, "BLOWN FLAPS", 0, -126, cw, ch, 20, out _);
            sysGear = Field(p, "GEAR", 152, -126, cw, ch, 20, out sysGearEdges);
            foreach (var t in new[] { sysFuel, sysCap }) t.rectTransform.anchoredPosition += new Vector2(0, 5);
        }

        private Image SmallBar(Transform p, float x, float y, float w)
        {
            Box(p, "bar track", x, y, w, 5, dim); var b = Box(p, "bar", x - w / 2, y, w, 5, green); b.rectTransform.pivot = new Vector2(0, .5f); return b;
        }

        private void UpdateSys()
        {
            var engines = CourierMfdPages.EnginesField.GetValue(family) as IEngine[] ?? Array.Empty<IEngine>();
            for (int i = 0; i < sysBars.Length; i++)
            {
                bool present = i < engines.Length && engines[i] != null &&
                    (!(engines[i] is UnityEngine.Object component) || component);
                float rpm = present ? engines[i].GetRPMRatio() : 0f;
                sysBars[i].rectTransform.sizeDelta = new Vector2(SysBar * Mathf.Clamp01(rpm), 10);
                Color c = !present ? red : rpm > 1.02f ? amber : green;
                sysBars[i].color = c; sysNames[i].color = present ? green : red;
                sysValues[i].text = present ? Num(rpm * 100f) : "---";
                sysValues[i].color = c;
            }
#if AAC29_CARRIER
            if (isCarrier) UpdateDeck(false);
#endif
            float level = aircraft.GetFuelLevel(); bool low = level < .15f;
            sysFuel.text = Up(UnitConverter.WeightReading(aircraft.GetFuelQuantity()));
            Tint(sysFuel, sysFuelEdges, low ? amber : green, low ? amber : dim);
            sysFuelBar.rectTransform.sizeDelta = new Vector2((SysCell - 24) * Mathf.Clamp01(level), 5); sysFuelBar.color = low ? amber : green;
            var power = aircraft.GetPowerSupply();
            sysCap.text = power == null ? "---" : Num(power.GetChargeKJ()) + " KJ";
            sysCapBar.rectTransform.sizeDelta = new Vector2((SysCell - 24) * Mathf.Clamp01(power?.GetCharge() ?? 0f), 5);
            bool running = apu != null && CourierMfdPages.ApuRunning != null && (bool)CourierMfdPages.ApuRunning.GetValue(apu);
            sysApu.text = apu == null ? "N/A" : running ? "ON" : "OFF"; Tint(sysApu, sysApuEdges, running ? green : soft, running ? green : dim);
            string rev = controls != null && CourierMfdPages.ReverseReadout != null ? CourierMfdPages.ReverseReadout.GetValue(controls) as string : null;
            bool reverse = controls != null && CourierMfdPages.ReverseSelected != null && (bool)CourierMfdPages.ReverseSelected.GetValue(controls);
            sysThr.text = Num(aircraft.GetInputs().throttle * 100f) + "%  " + (string.IsNullOrEmpty(rev) ? "" : rev.ToUpperInvariant());
            Tint(sysThr, sysThrEdges, reverse ? amber : green, reverse ? amber : dim);
            float flap = blown != null ? blown.Deflection : 0f;
            sysFlap.text = blown == null ? "N/A" : flap > .5f ? Mathf.RoundToInt(flap) + "° BLOWN" : "CLEAN";
            string g = Gear; sysGear.text = g; Tint(sysGear, sysGearEdges, GearColor(g), g == "TRANSIT" || g == "CHECK" ? GearColor(g) : dim);
        }

        // ---- DEFENSE
        private Image esmStrobe, esmThreat; private TMP_Text esmRwr, esmMissiles, esmBearing, esmCap; private Image[] esmRwrEdges, esmMissileEdges;

        private void BuildEsm(Page page)
        {
            var p = page.Root; var c = new Vector2(-84, -22); const float R = 136f;
            esmScope = MakeScope(p, c, R);
            esmStrobe = Box(p, "threat strobe", c.x, c.y, 2.5f, R * .78f, amber); esmStrobe.rectTransform.pivot = new Vector2(.5f, 0); esmStrobe.enabled = false;
            esmThreat = Box(p, "threat", 0, 0, 16, 16, amber, disc); esmThreat.enabled = false;
            float x = 152, w = 152;
            esmRwr = Field(p, "RADAR WARNING", x, 104, w, 72, 30, out esmRwrEdges);
            esmMissiles = Field(p, "MISSILES INBOUND", x, 22, w, 72, 30, out esmMissileEdges);
            esmBearing = Field(p, "LAST THREAT BRG", x, -54, w, 60, 22, out _);
            esmCap = Field(p, "CAPACITOR", x, -128, w, 60, 20, out _);
        }

        private void UpdateEsm()
        {
            float heading = aircraft.transform.eulerAngles.y; SetScope(esmScope, heading);
            float age = Time.time - (float)CourierMfdPages.LastWarningField.GetValue(family);
            bool recent = age < 8f, locked = (bool)CourierMfdPages.MissileLockField.GetValue(family);
            float bearing = (float)CourierMfdPages.WarningBearingField.GetValue(family);
            Color threat = locked ? red : amber;
            esmStrobe.enabled = esmThreat.enabled = recent;
            if (recent)
            {
                float rel = Mathf.DeltaAngle(heading, bearing), fade = Mathf.Lerp(1f, .35f, age / 8f);
                esmStrobe.rectTransform.localRotation = Quaternion.Euler(0, 0, -rel);
                esmStrobe.color = new Color(threat.r, threat.g, threat.b, fade);
                esmThreat.rectTransform.anchoredPosition = esmScope.Centre + new Vector2(Mathf.Sin(rel * Mathf.Deg2Rad), Mathf.Cos(rel * Mathf.Deg2Rad)) * esmScope.Radius * .78f;
                esmThreat.color = new Color(threat.r, threat.g, threat.b, fade);
            }
            esmRwr.text = recent ? (locked ? "LOCK" : "PING") : "CLEAR";
            Tint(esmRwr, esmRwrEdges, recent ? threat : green, recent ? threat : dim);
            int missiles = aircraft.GetMissileWarningSystem()?.knownMissiles.Count ?? 0;
            esmMissiles.text = missiles.ToString(CultureInfo.InvariantCulture);
            Tint(esmMissiles, esmMissileEdges, missiles > 0 ? red : green, missiles > 0 ? red : dim);
            esmBearing.text = float.IsNegativeInfinity((float)CourierMfdPages.LastWarningField.GetValue(family)) ? "---" : Hdg(bearing) + "°";
            esmCap.text = Num(aircraft.GetPowerSupply()?.GetChargeKJ() ?? float.NaN) + " KJ";
        }

        // ---- CARGO
        private TMP_Text cargoLoads, cargoRamp, cargoAlt, cargoStation; private Image[] cargoRampEdges, cargoStationEdges;
        private static readonly AccessTools.FieldRef<BayDoor, float> BayOpening = AccessTools.FieldRefAccess<BayDoor, float>("openAmount");
        private BayDoor[] bayGates; private float bayGatesAt;

#if AAC29_CARRIER
        // The lower monitor is dark in flight, so selected station and count
        // are also displayed on SYS. No references to the configured loadout:
        // a blocked station, detached support or released aircraft isn't aboard.
        private TMP_Text[] deckRows;
        private CourierDorsalFighter[] stations;
        private void BuildDeck(Transform p)
        {
            int n = Aac29Slots.Positions.Length;
            deckRows = new TMP_Text[n + 1];
            for (int i = 0; i <= n; ++i)
            {
                int col = i / 5;
                int row = i % 5;
                float x = col == 0 ? -151 : 151, y = 108 - row * 57;
                string label = i == n ? "CENTRE  /  HEAVY" : Aac29Slots.Positions[i].Label.ToUpperInvariant();
                Text(p, label, x, y + 13, 270, 16, 13, soft, TextAlignmentOptions.Left);
                deckRows[i] = Text(p, "---", x, y - 9, 270, 23, 18, green, TextAlignmentOptions.Left);
                Box(p, "row rule", x, y - 26, 270, 1, dim);
            }
            Text(p, "FUEL %   /   LOADED MASS", 151, -120, 268, 24, 13, soft);
        }

        private void UpdateDeck(bool detail)
        {
            int n = Aac29Slots.Positions.Length;
            if (stations == null) stations = new CourierDorsalFighter[n + 1];
            Array.Clear(stations, 0, stations.Length);
            int selected = -1;
            if (aircraft.weaponStations != null)
                foreach (var station in aircraft.weaponStations)
                {
                    if (station?.Weapons == null) continue;
                    foreach (var w in station.Weapons)
                    {
                        if (!(w is CourierDorsalFighter plane) || !plane || plane.DeckSlot == null) continue;
                        int slot = plane.DeckSlot == Aac29Slots.Bomber ? n : Array.IndexOf(Aac29Slots.Positions, plane.DeckSlot);
                        if (slot < 0) continue;
                        stations[slot] = plane;
                        if (station == aircraft.weaponManager?.currentWeaponStation) selected = slot;
                    }
                }
            int count = 0;
            float mass = 0;
            for (int i = 0; i <= n; ++i)
            {
                var plane = stations[i];
                bool aboard = plane && plane.DeckIntact && plane.Loaded;
                if (aboard) { ++count; mass += plane.MassApplied; }
                if (!detail) continue;
                var row = deckRows[i];
                row.text = !plane ? "—" : !plane.DeckIntact ? "OFFLINE" : plane.DeckMoving ? "IN MOTION" : !aboard ? "EMPTY" :
                    $"{plane.DeckCode}   {plane.CarriedFuel * 100f:F0}%   {Up(UnitConverter.WeightReading(plane.MassApplied))}";
                row.color = plane && !plane.DeckIntact ? red : selected == i ? amber : aboard ? green : soft;
            }
            if (detail) return;
            deckCount.text = $"{count}   /   {Up(UnitConverter.WeightReading(mass))}";
            var current = selected >= 0 ? stations[selected] : null;
            deckSelection.text = !current ? "---" : !current.DeckIntact ? "OFFLINE" : current.DeckMoving ? "IN MOTION" :
                !current.Loaded ? "EMPTY" : (selected == n ? "CTR" : (selected + 1).ToString("00")) + "   " + current.DeckCode;
            deckSelection.color = current && !current.DeckIntact ? red : current && current.DeckMoving ? amber : green;
        }
#endif

        private void BuildCargo(Page page)
        {
            var p = page.Root;
#if AAC29_CARRIER
            if (isCarrier) { BuildDeck(p); return; }
#endif
            Text(p, "LOADS ON BOARD", -170, 118, 240, 20, 15, soft);
            Frame(p, -170, 20, 250, 170, dim);
            cargoLoads = Text(p, "0", -170, 20, 240, 150, 110, green);
            float x = 150, w = 270;
            // the Bastion has no cargo ramp: the same field shows its bomb-bay gates (native BayDoor SHGT_BombBayGate*)
            bool bastion = CourierMfdPages.IsBastion(aircraft);
            cargoRamp = Field(p, bastion ? "BOMB BAY" : "CARGO RAMP", x, 92, w, 66, 26, out cargoRampEdges);
            cargoAlt = Field(p, "RADAR ALTITUDE", x, 12, w, 66, 26, out _);
            cargoStation = Field(p, "STATION", x, -68, w, 66, 20, out cargoStationEdges);
            Text(p, bastion ? "BAY AND RELEASE USE THE NATIVE CONTROLS" : "RAMP AND RELEASE USE THE NATIVE CARGO CONTROLS", 0, -150, page.W - 60, 18, 13, soft);
        }

        private void UpdateCargo()
        {
#if AAC29_CARRIER
            if (isCarrier) { UpdateDeck(true); return; }
#endif
            int loads = aircraft.weaponStations.Where(s => s != null && s.Cargo).Sum(s => s.Ammo);
            cargoLoads.text = loads.ToString(CultureInfo.InvariantCulture);
            if (CourierMfdPages.IsBastion(aircraft))
            {
                if (bayGates == null || Time.unscaledTime > bayGatesAt)
                {
                    bayGatesAt = Time.unscaledTime + 5f;
                    bayGates = aircraft.GetComponentsInChildren<BayDoor>(true).Concat(aircraft.partLookup.Where(q => q != null).SelectMany(q => q.GetComponentsInChildren<BayDoor>(true)))
                        .Distinct().Where(d => d != null && !(d is CargoRamp) && d.name.StartsWith("SHGT_BombBayGate", StringComparison.Ordinal)).ToArray();
                }
                float amount = bayGates.Length == 0 ? 0f : bayGates.Where(d => d != null).Select(d => BayOpening(d)).DefaultIfEmpty(0f).Max();
                bool bayOpen = amount > .02f;
                cargoRamp.text = bayGates.Length == 0 ? "N/A" : amount > .98f ? "OPEN" : bayOpen ? "MOVING" : "CLOSED";
                Tint(cargoRamp, cargoRampEdges, bayOpen ? amber : green, bayOpen ? amber : dim);
            }
            else
            {
                var ramp = CourierMfdPages.RampField.GetValue(family) as CargoRamp; bool open = ramp != null && ramp.IsOpen();
                cargoRamp.text = ramp == null ? "N/A" : open ? "OPEN" : "CLOSED"; Tint(cargoRamp, cargoRampEdges, open ? amber : green, open ? amber : dim);
            }
            cargoAlt.text = Up(UnitConverter.AltitudeReading(Clearance));
            bool selected = aircraft.weaponManager?.currentWeaponStation?.Cargo == true;
            cargoStation.text = selected ? "CARGO SELECTED" : "SELECT CARGO"; Tint(cargoStation, cargoStationEdges, selected ? green : soft, selected ? green : dim);
        }

        // ---- AUX (small screen: four large values)
        private TMP_Text auxHdg, auxGs, auxAlt, auxGear; private Image[] auxGearEdges;

        private void BuildAux(Page page)
        {
            // a 4.8:1 strip: the four values side by side
            var p = page.Root; float w = 222, h = 136, y = -22;
            auxHdg = Field(p, "HEADING", -357, y, w, h, 60, out _);
            auxGs = Field(p, "GROUND SPEED", -119, y, w, h, 38, out _);
            auxAlt = Field(p, "RADAR ALTITUDE", 119, y, w, h, 38, out _);
            auxGear = Field(p, "GEAR", 357, y, w, h, 36, out auxGearEdges);
        }

        private void UpdateAux()
        {
            auxHdg.text = Hdg(aircraft.transform.eulerAngles.y);
            auxGs.text = Up(UnitConverter.SpeedReadingGround(GroundSpeed));
            auxAlt.text = Up(UnitConverter.AltitudeReading(Clearance));
            string g = Gear; auxGear.text = g; Tint(auxGear, auxGearEdges, GearColor(g), g == "TRANSIT" || g == "CHECK" ? GearColor(g) : dim);
        }

        // ---- ADAPT target standby (no target, or the native target camera not ready)
        private TMP_Text standbyCount, standbyMessage; private int lastCount = -1, standbyFrame = -1; private string lastMessage;

        internal Texture Standby(int count, string message)
        {
            if (rig == null) { if (!(bool)CourierMfdPages.PoweredField.GetValue(family)) return null; Build(); }
            if (standbyPage == null)
            {
                standbyPage = MakePage("ADAPT", "TARGET VIEW", 7, 480, 384);
                var p = standbyPage.Root;
                Frame(p, 0, -10, 300, 200, dim);
                Line(p, new Vector2(-40, -10), new Vector2(-12, -10), soft); Line(p, new Vector2(12, -10), new Vector2(40, -10), soft);
                Line(p, new Vector2(0, -50), new Vector2(0, -22), soft); Line(p, new Vector2(0, 2), new Vector2(0, 30), soft);
                foreach (var (x, y) in new[] { (-150f, 90f), (150f, 90f), (-150f, -110f), (150f, -110f) })
                {
                    float sx = Mathf.Sign(x), sy = Mathf.Sign(y);
                    Box(p, "corner", x - sx * 12, y, 24, 2, green); Box(p, "corner", x, y - sy * 12, 2, 24, green);
                }
                standbyCount = Text(p, "", -70, 110, 160, 24, 18, green, TextAlignmentOptions.Left);
                standbyMessage = Text(p, "", 0, -150, 420, 26, 20, soft);
            }
            if (count != lastCount || message != lastMessage)
            {
                lastCount = count; lastMessage = message;
                standbyCount.text = count.ToString(CultureInfo.InvariantCulture) + " SELECTED";
                standbyMessage.text = message ?? "";
                standbyMessage.color = count == 0 ? soft : amber;
                standbyPage.Camera.enabled = true; standbyFrame = Time.frameCount;
            }
            return standbyPage.Target;
        }
    }
}
