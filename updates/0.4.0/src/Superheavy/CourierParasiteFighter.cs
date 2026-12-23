using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using BepInEx.Configuration;
using Player = NuclearOption.Networking.Player;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 29/11/2026: "Agora eu quero que ele consiga servir como um porta aviões voador" — one AI fighter of the FS-20
    // family on the back between the wings, flown only by the AI, launched from the weapon selector ("eu queria q fosse
    // pelo seletor de armamentos msm").
    // Rework, same day ("Como selecionar os armamentos nele, um sistema de lançamento melhor e mais convincente e um seletor
    // melhor pra ele, tbm acho q ele n deveria evitar q desse pra posicionar torretas nele"); owner's choices: a hangar
    // panel, weapons chosen per hardpoint, the simpler of hydraulic lift / catapult, the fighter in its own slot.
    //
    // Own slot. The 19 hardpoint sets are all taken (turrets 3-6 and 16, bay 17, underwing pair 18; the family's
    // organizer rewrites every cargo set 0-2 and 7-15 in single player) and the frozen family checks the set count, so the
    // fighter is not a set option any more: when the local player's Courier spawns with a fighter chosen in the panel, a
    // CourierDorsalFighter weapon is registered on its own WeaponStation (WeaponManager.RegisterWeapon, the path the naval
    // turret adapter already uses after spawn). Every turret stays selectable. The choice (variant, each hardpoint, fuel)
    // lives in the plugin .cfg [Dorsal fighter], edited by the "Dorsal Fighter" panel beside "Manage Cargo".
    // Placement (flight-dorsal1-20261129-204928): back nearly flat at y ~11.85 m from z -4 to +10, centre of mass z ~2.1;
    // the fighter rides centred at z 2, .3 m above the highest skin under its footprint, on two saddles; static copy of its
    // own model while carried; its mass on the heaviest airframe part near the mount (UnitPart.ModifyMass).
    // Launch, hydraulic lift: the saddles extend and raise the fighter 2.2 m over 1.6 s, then the real aircraft is spawned
    // at the raised pose, nose 4 degrees up, with the Courier's velocity plus 3 m/s up, engines on, gear up; separation
    // rail and collision ignore as tested in flight-pfr-*-20261129 (no variant sank onto the Courier).
    internal static class CourierParasiteFighter
    {
        internal const string KeyPrefix = "jp_courier_dorsal_", NativeKey = "SmallFighter1";
        internal static readonly string[] FamilyKeys = { NativeKey, "JP_FS20_A", "JP_FS20_AHS", "JP_FS20_CTOL", "JP_FS20_CHS", "JP_FS20_T", "JP_FS20_NA" };
        private static readonly Dictionary<string, WeaponMount> Mounts = new Dictionary<string, WeaponMount>();
        private static GameObject templates;
        private static readonly AccessTools.FieldRef<WeaponStation,int> StationWeaponIndex =
            AccessTools.FieldRefAccess<WeaponStation,int>("weaponIndex");
        private static DorsalSettings courier, bastion;

        // Retain the legacy section for Courier. Seed the other profile once, and
        // only from a legacy selection that was supported on both carriers.
        internal sealed class DorsalSettings
        {
            private readonly ConfigEntry<string> aircraft, stores, livery;
            private readonly ConfigEntry<float> fuel;

            internal DorsalSettings(ConfigFile config, string section, DorsalSettings legacy = null)
            {
                bool migrate = legacy != null && FamilyKeys.Contains(legacy.Key);
                aircraft = config.Bind(section, "Aircraft", migrate ? legacy.Key : "", "Dorsal aircraft key. Leave empty for none.");
                stores = config.Bind(section, "Weapons", migrate ? legacy.Stores : "", "Ordered station IDs separated by '|'. '-' means empty.");
                fuel = config.Bind(section, "Fuel", migrate ? legacy.Fuel : .6f,
                    new ConfigDescription("Fuel fraction at launch.", new AcceptableValueRange<float>(.1f, 1f)));
                livery = config.Bind(section, "Livery", migrate ? legacy.Livery : "", "Saved livery key. Leave empty for the faction default.");
            }

            internal string Key => aircraft.Value ?? "";
            internal string Stores => stores.Value ?? "";
            internal float Fuel => Mathf.Clamp(fuel.Value, .1f, 1f);
            internal string Livery => livery.Value ?? "";
            internal void SaveLivery(string value) => livery.Value = value ?? "";
            internal void SaveFuel(float fraction) => fuel.Value = Mathf.Clamp(fraction, .1f, 1f);
            internal void Save(string key, IList<WeaponMount> choices, float fraction)
            {
                aircraft.Value = key ?? "";
                stores.Value = choices == null ? "" : string.Join("|", choices.Select(m => m ? m.jsonKey : "-"));
                fuel.Value = Mathf.Clamp(fraction, .1f, 1f);
            }
        }

        internal static DorsalSettings Profile(bool isBastion)
        {
            if (!BindConfig()) return null;
            return isBastion ? bastion : courier;
        }

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(WeaponStation), nameof(WeaponStation.LaunchMount)),
                prefix: new HarmonyMethod(typeof(CourierParasiteFighter), nameof(BeforeLaunch)));
            // dfna-20261129-230808: SpawnWeapons alone never reached the host on the probe's spawn; OnStartClient (as the
            // ground cargo uses) is the main hook, SpawnWeapons stays as a second chance (the host is added once).
            h.Patch(AccessTools.Method(typeof(Aircraft), "OnStartClient"),
                postfix: new HarmonyMethod(typeof(CourierParasiteFighter), nameof(AfterStartClient)));
            var spawnWeapons = AccessTools.Method(typeof(WeaponManager), "SpawnWeapons");
            if (spawnWeapons != null) h.Patch(spawnWeapons, postfix: new HarmonyMethod(typeof(CourierParasiteFighter), nameof(AfterSpawnWeapons)));
            h.Patch(AccessTools.Method(typeof(LoadoutSelector), nameof(LoadoutSelector.AssignAircraft)),
                postfix: new HarmonyMethod(typeof(CourierParasiteFighter), nameof(AfterAssign)) { priority = Priority.Low });
            CourierUnderwingOptions.Install(h);
            var show = AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints");
            if (show != null) h.Patch(show, prefix: new HarmonyMethod(typeof(CourierParasiteFighter), nameof(BeforeShowHardpoints)));
        }

        // ---- configuration (the panel's choice) ----
        private static bool BeforeLaunch(WeaponStation __instance)
        {
            int i = StationWeaponIndex(__instance);
            // Native LaunchMount advances its weapon cursor even if Weapon.Fire
            // refuses. Reject this one custom weapon before that transaction so
            // a low/slow attempt cannot strand the still-loaded fighter.
            return i < 0 || i >= __instance.Weapons.Count ||
                !(__instance.Weapons[i] is CourierDorsalFighter fighter) || fighter.CanLaunch();
        }

        internal static void RestoreLaunchCursor(WeaponStation station, CourierDorsalFighter fighter)
        {
            if (station == null) return;
            int index = station.Weapons.IndexOf(fighter);
            if (index < 0 || StationWeaponIndex(station) != index + 1) return;
            StationWeaponIndex(station) = index;
            station.AccountAmmo();
            station.Updated();
        }

        internal static bool BindConfig()
        {
            if (courier != null && bastion != null) return true;
            if (!BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("br.japensou.nuclearoption.currentdamage", out var info) || info.Instance == null) return false;
            var c = info.Instance.Config;
            courier = new DorsalSettings(c, "Dorsal fighter");
            bastion = new DorsalSettings(c, "Bastion dorsal fighter", courier);
            return true;
        }

        // ---- livery (owner, 29/11/2026: "ainda está sem seletor de camuflagem") ----
        // Same list as the native hangar selector: LoadoutSelector.GetLiveryOptions for the fighter's definition, filtered by
        // the faction (built-in liveries, app-data and workshop skins). Saved as the key's own Save() triple.

        internal static List<(LiveryKey key, string name)> Liveries(AircraftDefinition d, string faction)
        {
            var list = new List<(LiveryKey, string)>();
            if (d == null) return list;
            try { LoadoutSelector.GetLiveryOptions(list, d, faction, true); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: liveries: " + e.Message); }
            return list;
        }

        internal static string Encode(LiveryKey k) { k.Save(out var t, out int i, out string n); return (int)t + "|" + i + "|" + (n ?? ""); }

        internal static LiveryKey ResolveLivery(AircraftDefinition d, string faction, string saved, out string name)
        {
            var list = Liveries(d, faction); name = "default";
            foreach (var o in list) if (saved.Length > 0 && Encode(o.key) == saved) { name = o.name; return o.key; }
            if (list.Count > 0) { name = list[0].name; return list[0].key; }
            return default(LiveryKey);
        }

        internal static string LocalFaction()
        {
            try { return GameManager.GetLocalPlayer(out global::NuclearOption.Networking.Player p) && p != null && p.HQ != null && p.HQ.faction != null ? p.HQ.faction.factionName : null; }
            catch (Exception) { return null; }
        }

        // Kept for existing Courier configuration tools.
        internal static string ChosenKey => Profile(false)?.Key ?? "";
        internal static void Save(string key, IList<WeaponMount> weapons, float fuel) => Profile(false)?.Save(key, weapons, fuel);

        internal static IEnumerable<AircraftDefinition> Available(Aircraft carrier)
        {
            var family = FamilyKeys.Select(Definition);
            var catalog = Encyclopedia.i != null && Encyclopedia.i.aircraft != null && CourierMfdPages.IsCourier(carrier)
                ? Encyclopedia.i.aircraft.Concat(family) : family;
            return catalog.Where(d => CanCarry(carrier, d)).Distinct().OrderBy(d => d.unitName, StringComparer.OrdinalIgnoreCase);
        }

        internal static bool CanCarry(Aircraft carrier, AircraftDefinition d) =>
            carrier && Eligible(CourierMfdPages.IsCourier(carrier), d);

        private static bool Eligible(bool courierCarrier, AircraftDefinition d) =>
            d != null && !string.IsNullOrEmpty(d.jsonKey) && d.jsonKey != "QuadVTOL1" && d.unitPrefab != null &&
            d.unitPrefab.GetComponent<Aircraft>() != null && d.unitPrefab.GetComponentInChildren<RotorShaft>(true) == null &&
            d.jsonKey != "jp_superheavy_ground_test" && d.jsonKey != "jp_bg280_bomber" && d.jsonKey != "JP_AAC29" &&
            (courierCarrier || FamilyKeys.Contains(d.jsonKey));

        internal static float MinimumLaunchSpeed(AircraftDefinition d, bool expanded)
        {
            if (!expanded || FamilyKeys.Contains(d.jsonKey)) return 90f;
            return Mathf.Max(90f, (d.aircraftParameters?.takeoffSpeed ?? 0f) + 10f);
        }

        internal static float CarriedMass(AircraftDefinition d, Loadout load, float fuel)
        {
            var prefab = d.unitPrefab.GetComponent<Aircraft>();
            var dryMass = d.mass > 0f ? d.mass : prefab.GetPrefabMass();
            var tanks = d.unitPrefab.GetComponentsInChildren<FuelTank>(true);
            float mass = dryMass + tanks.Sum(t => t.GetCapacity()) * Mathf.Clamp01(fuel);
            var sets = Sets(d);
            for (int i = 0; load != null && i < sets.Length && i < load.CourierWeapons().Count; i++)
            {
                var mount = load.CourierWeapons()[i];
                if (mount != null) mass += mount.mass * (sets[i]?.hardpoints?.Count ?? 0);
            }
            return mass;
        }

        internal static AircraftDefinition Definition(string key) =>
            Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key ?? "", out var u) ? u as AircraftDefinition : null;

        internal static HardpointSet[] Sets(AircraftDefinition d) =>
            d?.unitPrefab != null && d.unitPrefab.GetComponent<Aircraft>() is Aircraft a && a.weaponManager != null ? a.weaponManager.hardpointSets ?? Array.Empty<HardpointSet>() : Array.Empty<HardpointSet>();

        internal static float SelectedMass(bool isBastion, Player player, Airbase airbase, FactionHQ hq)
        {
            var settings = Profile(isBastion);
            if (settings == null || settings.Key.Length == 0) return 0f;
            var d = Definition(settings.Key);
            if (!Eligible(!isBastion, d)) return 0f;
            var loadout = CourierFighterLoadouts.ResolveSelection(d, settings.Stores, player, airbase, hq);
            return CarriedMass(d, loadout, settings.Fuel);
        }

        // The FS-20s ship no StandardLoadouts (dfmenu3: count 0 for SmallFighter1 and JP_FS20_NA), so the default is built
        // from each set's own options: a set with a single option (cannon, tail hook) takes it, else the gun, else the first
        // air-to-air missile; sets without either stay empty.
        internal static Loadout DefaultLoadout(AircraftDefinition d)
        {
            var load = new Loadout();
            var sets = Sets(d);
            var preset = d?.aircraftParameters?.StandardLoadouts?
                .FirstOrDefault(p => p != null && !p.disabled && p.loadout?.CourierWeapons()?.Count == sets.Length);
            if (preset != null)
            {
                for (int i = 0; i < sets.Length; i++)
                {
                    var desired = preset.loadout.CourierWeapons()[i];
                    load.CourierWeapons().Add(desired == null ? null : sets[i]?.weaponOptions?.FirstOrDefault(m => m != null && m.jsonKey == desired.jsonKey));
                }
                return load;
            }
            foreach (var s in sets)
            {
                var opts = s?.weaponOptions?.Where(m => m != null).ToList() ?? new List<WeaponMount>();
                load.CourierWeapons().Add(opts.Count == 1 ? opts[0]
                    : opts.FirstOrDefault(m => m.jsonKey.StartsWith("gun_", StringComparison.OrdinalIgnoreCase))
                      ?? opts.FirstOrDefault(m => m.jsonKey.StartsWith("AAM", StringComparison.OrdinalIgnoreCase)));
            }
            return load;
        }

        // ---- spawn: own weapon station on the local player's Courier ----
        private static void AfterSpawnWeapons(WeaponManager __instance)
        {
            try { AddHost(__instance != null ? __instance.GetComponent<Aircraft>() ?? __instance.GetComponentInParent<Aircraft>() : null); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: " + e.Message); }
        }

        private static void AfterStartClient(Aircraft __instance)
        {
            try { AddHost(__instance); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: " + e.Message); }
        }

        private static void AddHost(Aircraft a)
        {
            if (a == null || !CourierMfdPages.HasCourierCabin(a) || a.GetComponent<CourierDorsalFighterHost>() != null) return;
            a.gameObject.AddComponent<CourierDorsalFighterHost>();
        }

        internal static WeaponMount Mount(string key)
        {
            if (Mounts.TryGetValue(key, out var cached)) return cached;
            string mountKey = KeyPrefix + key.ToLowerInvariant();
            if (Encyclopedia.WeaponLookup.TryGetValue(mountKey, out var existing) && existing != null) return Mounts[key] = existing;
            var def = Definition(key);
            if (def == null || def.unitPrefab == null) return null;
            if (templates == null) { templates = new GameObject("Courier dorsal fighter templates"); templates.SetActive(false); Object.DontDestroyOnLoad(templates); templates.hideFlags = HideFlags.HideAndDontSave; }
            var prefab = new GameObject("Courier dorsal " + key);
            prefab.transform.SetParent(templates.transform, false);
            prefab.AddComponent<CourierDorsalFighter>().fighterKey = key;

            // Owner, 30/11/2026, on the CIWS gun drawing the station used to borrow: "vê outra coisa pra botar no lugar disso".
            // The fighter's map symbol until CourierDorsalFighter.Setup draws the carried model's side profile over it.
            Sprite icon = null;
            var info = ScriptableObject.CreateInstance<WeaponInfo>();
            info.name = mountKey; info.hideFlags = HideFlags.DontUnloadUnusedAsset;
            info.weaponName = def.unitName + " (dorsal)";
            info.shortName = ShortName(def);
            info.description = "AI " + def.unitName + " carried on the back. Fire to raise it on the cradle and launch it (above 150 m, within the aircraft's launch envelope); it flies on its own. Re-armed at a friendly base.";
            info.weaponIcon = icon != null ? icon : def.mapIcon;
            info.weaponPrefab = prefab;
            info.fireInterval = 2f;
            info.costPerRound = def.value;
            info.massPerRound = 0f; // carried mass handled by CourierDorsalFighter on a heavy part
            info.visibilityWhenFired = 1f;

            var mount = ScriptableObject.CreateInstance<WeaponMount>();
            mount.name = mountKey; mount.hideFlags = HideFlags.DontUnloadUnusedAsset;
            mount.prefab = prefab; mount.jsonKey = mountKey; mount.info = info;
            mount.mountName = def.unitName + " (dorsal)";
            mount.ammo = 1; mount.mass = 0f; mount.emptyMass = 0f; mount.emptyCost = 0f; mount.drag = 0f; mount.emptyDrag = 0f; mount.RCS = 0f; mount.emptyRCS = 0f;
            mount.GroundSafety = true; mount.GearSafety = false; mount.dontAutomaticallyAddToEncyclopedia = true;
            try { mount.Initialize(); } catch (Exception) { }
            var index = Encyclopedia.i.IndexLookup;
            ((INetworkDefinition)mount).LookupIndex = index.Count;
            index.Add(mount);
            Encyclopedia.i.weaponMounts.Add(mount);
            Encyclopedia.WeaponLookup[mountKey] = mount;
            return Mounts[key] = mount;
        }

        private static string ShortName(AircraftDefinition d)
        {
            string n = d.unitName ?? d.jsonKey;
            int i = n.IndexOf(' ');
            n = i > 0 ? n.Substring(0, i) : n;
            return d.jsonKey == NativeKey ? "FS-20B" : n;
        }

        internal static void Report(Aircraft a, string message)
        {
            try { if (GameManager.IsLocalAircraft(a)) SceneSingleton<AircraftActionsReport>.i?.ReportText(message, 3f); }
            catch (Exception) { }
        }

        // ---- hangar panel ----
        private static void AfterAssign(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform, TMP_Dropdown ___liveryDropdown, List<WeaponSelector> ___weaponSelectors)
        {
            try { CourierDorsalFighterPanel.Build(__instance, ___aircraft, ___backgroundTransform, ___liveryDropdown); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter panel: " + e.Message); }
            try { CourierDorsalFighterPanel.Narrow(___backgroundTransform, ___aircraft); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier loadout strip: " + e.Message); }
            try { RelabelPairs(___aircraft, ___weaponSelectors); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier loadout strip: " + e.Message); }
        }

        // Owner, 30/11/2026: "Substitui o L/R por F/R (Front/Rear)". The native split button is made for wing pairs; on the
        // Courier's turret pairs its letters become F (front) and R (rear).
        private static readonly AccessTools.FieldRef<WeaponSelector, Button> SymmetryButton = AccessTools.FieldRefAccess<WeaponSelector, Button>("symmetryButton");
        private static readonly AccessTools.FieldRef<WeaponSelector, HardpointSet> SelectorSet = AccessTools.FieldRefAccess<WeaponSelector, HardpointSet>("hardpointSet");

        private static void RelabelPairs(Aircraft aircraft, List<WeaponSelector> selectors)
        {
            if (aircraft == null || selectors == null || !CourierMfdPages.IsCourier(aircraft)) return;
            foreach (var s in selectors)
            {
                var set = s != null ? SelectorSet(s) : null;
                if (set == null || !TurretPairs.Any(p => p.fwd == set.name || p.aft == set.name)) continue;
                var button = SymmetryButton(s);
                if (button == null) continue;
                foreach (var t in button.GetComponentsInChildren<TMP_Text>(true))
                {
                    string before = t.text;
                    t.text = before.Replace("L", "F").Replace("l", "f");
                    if (before != t.text) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier loadout strip: {set.name} split button '{before}' -> '{t.text}'.");
                }
            }
        }

        // Owner, 30/11/2026 (strip screenshot, 7 turret cards crushed by the two wide buttons): "colocar pra q dorsal AFT e
        // FWD ficassem no mesmo seletor e Ventral AFT e FWD tbm". The game's own symmetry pairing does exactly that:
        // ShowHardpoints links a set marked SymmetryWithPrev to the card before it; while both hold the same weapon the
        // second card hides and the first shows SymmetryName, with the native button to split them again. Only the two
        // flags on the forward/aft defence sets change (same set count, same options, the loadout still has both sets).
        private static readonly (string fwd, string aft, string name)[] TurretPairs =
        {
            ("Dorsal Forward Defense", "Dorsal Aft Defense", "Dorsal Defense"),
            ("Ventral Forward Defense", "Ventral Aft Defense", "Ventral Defense"),
        };

        private static void BeforeShowHardpoints(Aircraft ___aircraft)
        {
            try
            {
                if (___aircraft == null || ___aircraft.weaponManager == null || !CourierMfdPages.IsCourier(___aircraft)) return;
                var sets = ___aircraft.weaponManager.hardpointSets;
                foreach (var p in TurretPairs)
                    for (int i = 1; i < sets.Length; i++)
                        if (sets[i] != null && sets[i - 1] != null && sets[i].name == p.aft && sets[i - 1].name == p.fwd)
                        { sets[i].SymmetryWithPrev = true; sets[i - 1].SymmetryName = p.name; }
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier loadout strip: " + e.Message); }
        }
    }

    // Weapon-selector icon of the dorsal station: the fighter's LOD0 side profile, nose left, drawn as light lines on black
    // like the cargo profiles of the family runtime (SuperheavyCargoIcons, which lives in the frozen DLL, so it is mirrored
    // here). One render per fighter key, when its mount is first made.
    internal static class CourierDorsalIcon
    {
        private const int Width = 512, Height = 256, Layer = 31;

        // perfnew2/perfshaders-20261130: Shader.Find misses "Universal Render Pipeline/Unlit" although the build has it loaded,
        // so it is looked up among the loaded shaders. Hidden/Internal-Colored is no substitute: it multiplies by the vertex
        // colour, and the FS-20 hull and wings carry dark vertex colours (they drew black, perfnew3/4).
        internal static Shader Unlit()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null) return shader;
            foreach (var s in Resources.FindObjectsOfTypeAll<Shader>()) if (s != null && s.name == "Universal Render Pipeline/Unlit") return s;
            return null;
        }

        internal static Sprite Render(GameObject source, string name, Shader shader)
        {
            if (source == null || shader == null) return null;
            var host = new GameObject("Courier dorsal icon capture"); host.transform.position = new Vector3(90000, 90000, 90000);
            var materials = new List<Material>();
            var cameraObject = new GameObject("Courier dorsal icon camera"); var camera = cameraObject.AddComponent<Camera>(); camera.enabled = false;
            var target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            bool success = false;
            try
            {
                var low = new HashSet<Renderer>(); var primary = new HashSet<Renderer>();
                foreach (var group in source.GetComponentsInChildren<LODGroup>(true))
                {
                    var lods = group.GetLODs(); if (lods.Length == 0) continue;
                    primary.UnionWith(lods[0].renderers); foreach (var lod in lods.Skip(1)) low.UnionWith(lod.renderers);
                }
                low.ExceptWith(primary);
                Bounds bounds = default; bool any = false; int number = 0;
                foreach (var original in source.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (low.Contains(original) || !original.enabled || !Visible(original.transform, source.transform) ||
                        !original.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                    var node = new GameObject(original.name); node.layer = Layer; node.transform.SetParent(host.transform, false);
                    node.transform.localPosition = source.transform.InverseTransformPoint(original.transform.position);
                    node.transform.localRotation = Quaternion.Inverse(source.transform.rotation) * original.transform.rotation;
                    var scale = original.transform.lossyScale; var rootScale = source.transform.lossyScale;
                    node.transform.localScale = new Vector3(scale.x / rootScale.x, scale.y / rootScale.y, scale.z / rootScale.z);
                    node.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var material = new Material(shader); float shade = .35f + (number++ % 8) * .075f;
                    material.SetColor("_BaseColor", new Color(shade, shade, shade, 1)); material.color = new Color(shade, shade, shade, 1); materials.Add(material);
                    var renderer = node.AddComponent<MeshRenderer>(); renderer.sharedMaterials = Enumerable.Repeat(material, filter.sharedMesh.subMeshCount).ToArray();
                    renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
                    if (!any) { bounds = renderer.bounds; any = true; } else bounds.Encapsulate(renderer.bounds);
                }
                if (!any) { CurrentAirframeDamagePlugin.Log.LogWarning($"Courier dorsal fighter icon: {name} has no visible LOD0 mesh."); return null; }
                camera.cullingMask = 1 << Layer; camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
                camera.orthographic = true; camera.orthographicSize = Mathf.Max(bounds.size.y * .7f, bounds.size.z * .27f);
                camera.aspect = 2f; camera.nearClipPlane = .1f; camera.farClipPlane = 200f; camera.allowHDR = false; camera.allowMSAA = false;
                camera.transform.position = bounds.center + Vector3.left * 50f;
                camera.transform.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up); camera.targetTexture = target;
                target.Create();
                if (GraphicsSettings.currentRenderPipeline == null) camera.Render();
                else RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = target });
                RenderTexture.active = target; texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0); texture.Apply();
                var pixels = texture.GetPixels32(); var ink = new Color32[pixels.Length]; int marked = 0;
                for (int y = 1; y < Height - 1; y++) for (int x = 1; x < Width - 1; x++)
                    {
                        int i = y * Width + x; int value = pixels[i].r; byte line = 0;
                        if (value > 20)
                            foreach (int n in new[] { i - 1, i + 1, i - Width, i + Width })
                                line = (byte)Math.Max(line, pixels[n].r <= 20 ? 255 : Math.Abs(value - pixels[n].r) > 9 ? 190 : 0);
                        ink[i] = new Color32(line, line, line, 255); if (line > 0) marked++;
                    }
                if (marked < 40) { CurrentAirframeDamagePlugin.Log.LogWarning($"Courier dorsal fighter icon: {name} rendered empty ({marked} line pixels)."); return null; }
                var softened = (Color32[])ink.Clone();
                for (int y = 1; y < Height - 1; y++) for (int x = 1; x < Width - 1; x++)
                    {
                        int i = y * Width + x;
                        byte value = (byte)Math.Max(ink[i].r, Math.Max(Math.Max(ink[i - 1].r, ink[i + 1].r), Math.Max(ink[i - Width].r, ink[i + Width].r)) * 3 / 5);
                        softened[i] = new Color32(value, value, value, 255);
                    }
                texture.SetPixels32(softened); texture.Apply(); texture.name = name;
                texture.filterMode = FilterMode.Bilinear; texture.wrapMode = TextureWrapMode.Clamp;
                var sprite = Sprite.Create(texture, new Rect(0, 0, Width, Height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
                sprite.name = name; success = true;
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter icon: {name} profile drawn with {shader.name} ({marked} line pixels).");
                return sprite;
            }
            finally
            {
                RenderTexture.active = previous; camera.targetTexture = null; host.SetActive(false); target.Release();
                Object.Destroy(target); Object.Destroy(host); Object.Destroy(cameraObject); foreach (var m in materials) Object.Destroy(m);
                if (!success) Object.Destroy(texture);
            }
        }

        private static bool Visible(Transform part, Transform root)
        {
            for (; part != null && part != root; part = part.parent) if (!part.gameObject.activeSelf) return false;
            return true;
        }
    }

    // Waits for the Courier to belong to the local player, then registers the dorsal fighter station if one is chosen.
    internal sealed class CourierDorsalFighterHost : MonoBehaviour
    {
        private IEnumerator Start()
        {
            var a = GetComponent<Aircraft>();
            for (int i = 0; i < 120 && a != null; i++)
            {
                if (i >= 20 && GameManager.IsLocalAircraft(a)) break;
                yield return null;
            }
            if (a == null || !GameManager.IsLocalAircraft(a)) { if (a != null) CurrentAirframeDamagePlugin.Log.LogInfo("Courier dorsal fighter: Courier not flown by the local player; no fighter."); yield break; }
            string key = CourierParasiteFighter.Profile(CourierMfdPages.IsBastion(a))?.Key;
            if (string.IsNullOrEmpty(key)) { CurrentAirframeDamagePlugin.Log.LogInfo("Courier dorsal fighter: none chosen in the hangar panel."); yield break; }
            var def = CourierParasiteFighter.Definition(key);
            if (!CourierParasiteFighter.CanCarry(a, def)) yield break;
            var mount = CourierParasiteFighter.Mount(key);
            if (mount == null) { CurrentAirframeDamagePlugin.Log.LogWarning($"Courier dorsal fighter: {key} is not installed; no fighter carried."); yield break; }
            var go = Object.Instantiate(mount.prefab);
            go.name = "Courier dorsal " + key;
            var w = go.GetComponent<CourierDorsalFighter>();
            try
            {
                if (!w.Setup(a, mount)) { Destroy(go); yield break; }
                a.weaponManager.RegisterWeapon(w, mount, w.Point);
                // RegisterWeapon leaves the new station's Ammo at 0 (dfna2: ammo=0/0, not Ready); the native spawn path
                // follows it with OrganizeWeaponStations (numbers, sort, AccountAmmo, HUD), so do the same.
                AccessTools.Method(typeof(WeaponManager), "OrganizeWeaponStations")?.Invoke(a.weaponManager, null);
                var evt = AccessTools.Field(typeof(WeaponManager), "OnWeaponsLoaded")?.GetValue(a.weaponManager) as Action;
                evt?.Invoke();
                var st = a.weaponStations.FirstOrDefault(s => s.Weapons.Contains(w));
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: {w.Name} on its own station #{(st != null ? st.Number.ToString() : "?")}, loadout [{string.Join(", ", w.LoadoutNames)}], fuel {w.CarriedFuel:P0}, mass {w.MassApplied:F1} kg.");
            }
            catch (Exception e)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: station failed: " + e);
                if (go != null) Destroy(go);
            }
        }
    }

    // The weapon on the fighter's own station: holds the carried model and launches the real aircraft when fired.
    internal sealed class CourierDorsalFighter : Weapon
    {
        public string fighterKey;
        private const float MountZ = 2f, Clearance = .3f, Lift = 2.2f, LiftTime = 1.6f;
        private const float CourierSeparationAcceleration = 12f; // m/s² in addition to native flight forces
        // Owner, 02/12/2026, dorsal fighter on the BG-280 Bastion: "adiciona". Its own station between the dorsal turrets
        // and over the centre of mass (DORSAL probe on candidate 23); the Courier keeps 2 m.
        private const float BastionMountZ = .5f; // dorsal turrets at z +10 and -12 (prefab); the FS-20 model spans -11..+8 m about its root
        private float Z => CourierMfdPages.IsBastion(carrier) ? BastionMountZ : MountZ;
        private AircraftDefinition definition;
        private Aircraft carrier;
        private bool expanded;
        private float minimumSpeed;
#if AAC29_CARRIER
        private bool HeavyDeckMount => aacSlot == Aac29Slots.Bomber;
#else
        private bool HeavyDeckMount => false;
#endif
        private bool AdaptiveMount => expanded && !CourierParasiteFighter.FamilyKeys.Contains(fighterKey);
        private float MountPosition => AdaptiveMount ? Z - bounds.center.z : Z;
        private GameObject model;
        private CourierDorsalLift lifts;
#if AAC29_CARRIER
        private Aac29Slots.Slot aacSlot;
        private Aac29Cradle aacCradle;
#endif
        private Vector3 modelRest;
        private UnitPart under, massPart;
        private Bounds bounds; // model (prefab root) space
        private bool standalone, loaded, placed, launching;
        private float addedMass;
        private int launched;
        private Loadout fighterLoad;
        private float fighterFuel;
        private LiveryKey carriedLivery;
        private string liveryName = "default";

        internal Hardpoint Point { get; private set; }
        internal bool Loaded => loaded && placed;
#if AAC29_CARRIER
        // The cockpit reads the installed cradle rather than a menu preference.
        // CanLaunch has HUD side effects and must only run on actual input.
        internal Aac29Slots.Slot DeckSlot => aacSlot;
        internal bool DeckIntact => placed && model && under && !under.IsDetached();
        internal string DeckCode => definition && !string.IsNullOrEmpty(definition.code) ? definition.code : Name;
        internal bool DeckMoving => launching;
#endif
        internal float MassApplied => addedMass;
        internal float CarriedFuel => fighterFuel;
        internal string Name => definition != null ? definition.unitName : fighterKey;
        internal IEnumerable<string> LoadoutNames => fighterLoad == null ? new string[0] : fighterLoad.CourierWeapons().Where(m => m != null).Select(m => m.mountName);

        // Builds the carried model and its own hardpoint on the part under it (runtime station; see header).
#if AAC29_CARRIER
        internal bool Setup(Aircraft aircraft, WeaponMount mount, Aac29Slots.Slot slot = null, Loadout cradleLoadout = null)
        {
            standalone = true; carrier = aircraft; info = mount.info; aacSlot = slot;
#else
        internal bool Setup(Aircraft aircraft, WeaponMount mount)
        {
            standalone = true; carrier = aircraft; info = mount.info;
#endif
            definition = CourierParasiteFighter.Definition(fighterKey);
            if (definition == null) return false;
#if AAC29_CARRIER
            expanded = HeavyDeckMount || (aacSlot == null && CourierMfdPages.IsCourier(carrier));
#else
            expanded = CourierMfdPages.IsCourier(carrier);
#endif
            minimumSpeed = CourierParasiteFighter.MinimumLaunchSpeed(definition, expanded);
            string selectedLivery;
#if AAC29_CARRIER
            if (aacSlot == null)
#endif
            {
                var profile = CourierParasiteFighter.Profile(CourierMfdPages.IsBastion(carrier));
                if (profile == null) return false;
                GameManager.GetLocalPlayer(out Player player);
                fighterLoad = CourierFighterLoadouts.ResolveSelection(definition, profile.Stores, player,
                    carrier.NetworkspawningHangar?.parentAirbase, carrier.NetworkHQ ?? player?.HQ);
                fighterFuel = profile.Fuel;
                selectedLivery = profile.Livery;
            }
#if AAC29_CARRIER
            else
            {
                if (cradleLoadout == null) return false;
                fighterLoad = cradleLoadout;
                fighterFuel = Aac29FighterLoadouts.FuelFraction(aacSlot, definition);
                selectedLivery = Aac29FighterLoadouts.LiveryText(aacSlot, definition);
            }
#endif
            carriedLivery = CourierParasiteFighter.ResolveLivery(definition, carrier.NetworkHQ?.faction?.factionName,
                selectedLivery, out liveryName);
            if (!Build()) return false;
#if AAC29_CARRIER
            if (aacSlot == null || HeavyDeckMount) StartCoroutine(DrawIcon());
#else
            StartCoroutine(DrawIcon());
#endif
            var anchor = new GameObject("Courier dorsal fighter mount").transform;
            anchor.SetParent(under.transform, false);
            anchor.SetPositionAndRotation(model.transform.position, model.transform.rotation);
            Point = new Hardpoint { transform = anchor, part = under, HardpointIndex = -1, bayDoors = new BayDoor[0] };
            AttachToHardpoint(aircraft, Point, mount);
            ammo = 1; loaded = true; placed = true; Rearmable = true;
            AddMass();
            if (!massPart || addedMass <= 0f)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning($"Dorsal carrier skipped {fighterKey}: no intact mass support.");
                return false;
            }
            model.SetActive(true);
            StartCoroutine(ApplyLivery());
            return true;
        }

        // Weapon-selector icon: side profile of the carried model as built (hull without gear, the chosen stores, the pilot),
        // in the line style of the cargo profiles. Redrawn at each Courier spawn, since the stores follow the panel.
        private static readonly Dictionary<string, Sprite> Icons = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string,string> IconLoadouts=new Dictionary<string,string>();
        private IEnumerator DrawIcon()
        {
            string signature=fighterLoad==null?"":string.Join("|",fighterLoad.CourierWeapons().Select(m=>m?m.jsonKey:"-"));
            if(Icons.TryGetValue(fighterKey,out var cached)&&cached&&IconLoadouts.TryGetValue(fighterKey,out var last)&&signature==last){
                if(info)info.weaponIcon=cached;
                yield break;
            }
            Shader shader = null;
            for (int i = 0; i < 20 && (shader = CourierDorsalIcon.Unlit()) == null; i++) yield return new WaitForSeconds(1f);
            if (info == null || model == null) yield break;
            if (shader == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter icon: no unlit shader loaded; keeping the map symbol."); yield break; }
            Sprite icon = null;
            try { icon = CourierDorsalIcon.Render(model, "CourierDorsal_" + fighterKey, shader); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter icon: " + e.Message); }
            if (icon == null) yield break;
            if (Icons.TryGetValue(fighterKey, out var old) && old != null && old != icon) { if (info.weaponIcon == old) info.weaponIcon = null; Destroy(old.texture); Destroy(old); }
            IconLoadouts[fighterKey]=signature; Icons[fighterKey] = icon; info.weaponIcon = icon;
        }

        // The carried copy wears the chosen livery too (the launched aircraft gets it from SpawnAircraft). Same steps as the
        // native LiveryBehaviour: LiveryKey.Load(aircraft) (a UniTask, driven here by reflection so the build needs no UniTask
        // reference), then UnitPart.SetLivery's two properties, _Livery and _Glossiness, on instanced materials.
        private sealed class Finish { public Material Material; public int Users; }
        // Keep one immutable paint per authored material / texture / gloss, including repeated aircraft.
        private static readonly Dictionary<(Material,Texture,float),Finish> paints = new Dictionary<(Material,Texture,float),Finish>();
        private readonly HashSet<(Material,Texture,float)> liveryMats = new HashSet<(Material,Texture,float)>();
        private object liveryHandle;

        private LiveryKey EffectiveLivery() => carriedLivery;

        private IEnumerator ApplyLivery()
        {
            var key = EffectiveLivery();
            object awaiter = null; System.Reflection.MethodInfo isDone = null;
            try
            {
                var task = AccessTools.Method(typeof(LiveryKey), "Load").Invoke(key, new object[] { definition.unitPrefab.GetComponent<Aircraft>() });
                awaiter = AccessTools.Method(task.GetType(), "GetAwaiter").Invoke(task, null);
                isDone = AccessTools.PropertyGetter(awaiter.GetType(), "IsCompleted");
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: livery load: " + (e.InnerException ?? e).Message); yield break; }
            for (float t = 0f; t < 20f && !(bool)isDone.Invoke(awaiter, null); t += Time.unscaledDeltaTime) yield return null;
            LiveryData data = null;
            try
            {
                if (!(bool)isDone.Invoke(awaiter, null)) throw new TimeoutException("not loaded in 20 s");
                var result = AccessTools.Method(awaiter.GetType(), "GetResult").Invoke(awaiter, null);
                bool ok = (bool)result.GetType().GetField("Item1").GetValue(result);
                liveryHandle = result.GetType().GetField("Item2").GetValue(result);
                if (ok) data = AccessTools.Property(liveryHandle.GetType(), "Result").GetValue(liveryHandle) as LiveryData;
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: livery load: " + (e.InnerException ?? e).Message); }
            if (data == null || model == null) { CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: carried model keeps its default paint (livery '{liveryName}' not loaded)."); yield break; }
            int painted = 0;
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for(int i=0;i<mats.Length;i++)
                {
                    var m = mats[i];
                    if (!m || !m.HasProperty("_Livery")) continue;
                    var id = (m,(Texture)data.Texture,(float)data.Glossiness);
                    if (!paints.TryGetValue(id,out var finish))
                    {
                        var copy = new Material(m);
                        copy.SetTexture("_Livery",data.Texture);
                        if(copy.HasProperty("_Glossiness"))copy.SetFloat("_Glossiness",data.Glossiness);
                        paints[id] = finish = new Finish { Material = copy };
                    }
                    if(liveryMats.Add(id))finish.Users++;
                    mats[i]=finish.Material;changed=true;painted++;
                }
                if(changed)r.sharedMaterials=mats;
            }
            lifts?.Paint(data.Texture, data.Glossiness);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: carried model painted with '{liveryName}' ({painted} materials{(lifts?.UsesFighterPaint == true ? ", lifts too" : "")}).");
        }

        private void ReleaseLivery()
        {
            foreach (var id in liveryMats)
            {
                if(!paints.TryGetValue(id,out var finish) || --finish.Users>0)continue;
                paints.Remove(id);
                if(finish.Material)Destroy(finish.Material);
            }
            liveryMats.Clear();
            if (liveryHandle == null) return;
            try
            {
                var addressables = AccessTools.TypeByName("UnityEngine.AddressableAssets.Addressables");
                var release = addressables?.GetMethods().FirstOrDefault(x => x.Name == "Release" && x.IsGenericMethodDefinition && x.GetParameters().Length == 1
                                                                            && x.GetParameters()[0].ParameterType.IsGenericType);
                release?.MakeGenericMethod(typeof(LiveryData)).Invoke(null, new[] { liveryHandle });
            }
            catch (Exception) { }
            liveryHandle = null;
        }

        public override void AttachToHardpoint(Aircraft aircraft, Hardpoint hardpoint, WeaponMount weaponMount)
        {
            base.AttachToHardpoint(aircraft, hardpoint, weaponMount);
            if (weaponMount != null) info = weaponMount.info;
            // A loadout saved while the fighter was an option of "Dorsal Forward Defense" (first version) spawns it on that
            // set: keep it inert there; the panel's own station is the only one that carries a fighter.
            if (!standalone) { ammo = 0; loaded = false; }
        }

        private bool Build()
        {
            if (!BuildModel()) return false;
#if AAC29_CARRIER
            if (aacSlot != null) return BuildAac29();
#endif
            var root = carrier.transform;
            var mine = new HashSet<Collider>();
            foreach (var p in carrier.partLookup) if (p != null) foreach (var c in p.GetComponentsInChildren<Collider>(true)) mine.Add(c);
            float top = float.MinValue;
            // Pick the load-bearing spine directly. A grid starting at a model's arbitrary
            // bounds can miss the centre entirely on a short or narrow aircraft.
            var spine = root.TransformPoint(new Vector3(0f, 40f, Z));
            foreach (var hit in Physics.RaycastAll(spine, -root.up, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance))
            {
                if (!mine.Contains(hit.collider)) continue;
                var part = hit.collider.GetComponentInParent<UnitPart>();
                if (part == null || part.rb == null || part.IsDetached()) continue;
                under = part;
                top = root.InverseTransformPoint(hit.point).y;
                break;
            }
            var hits = new RaycastHit[32];
            for (float x = bounds.min.x; x <= bounds.max.x + .01f; x += 1f)
                for (float z = bounds.min.z; z <= bounds.max.z + .01f; z += 1f)
                {
                    var o = root.TransformPoint(new Vector3(x, 40f, MountPosition + z));
                    int count = Physics.RaycastNonAlloc(o, -root.up, hits, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                    var samples = count == hits.Length
                        ? Physics.RaycastAll(o, -root.up, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) : hits;
                    if (samples != hits) count = samples.Length;
                    for (int i = 0; i < count; i++)
                        if (mine.Contains(samples[i].collider)) top = Mathf.Max(top, root.InverseTransformPoint(samples[i].point).y);
                }
            if (top == float.MinValue || under == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: back not found; no fighter."); Destroy(model); return false; }
            var local = new Vector3(0f, top + Clearance - bounds.min.y, MountPosition);
            model.transform.SetParent(under.transform, true);
            model.transform.SetPositionAndRotation(root.TransformPoint(local), root.rotation);
            modelRest = model.transform.localPosition;
            BuildCradle(top, local);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: {definition.unitName} on the back at {local.ToString("F2")} (skin top {top:F2}, part {under.name}), {storesShown} external store(s) shown, {bakedMeshes.Count} skinned mesh(es) baked.");
            return true;
        }

        // Owner, 30/11/2026 (screenshot of a bare FS-20 on the back): "tem q fazer com que os armamentos pré selecionados já
        // estejam amostra". The carried copy now also shows the panel's stores: each chosen mount's prefab renderers are
        // copied onto every external hardpoint of its set, at the hardpoint's pose in the prefab (as Hardpoint.SpawnMount
        // parents the mount). Hardpoints behind bay doors stay empty: their doors are closed while carried. The stores are
        // part of the model box, so the fighter sits high enough for stores hanging below the belly.
#if AAC29_CARRIER
        private bool BuildAac29()
        {
            var root = carrier.transform;
            var at = aacSlot.Position;
            if (HeavyDeckMount) at.z -= bounds.center.z;
            if (!Aac29Slots.TryGetSupport(carrier, aacSlot, out under, out float hullTop)) return false;
            float rest = Aac29Slots.RestHeight(carrier, at, model, hullTop, bounds.min.y);
            at.y = rest;
            model.transform.SetParent(under.transform, false);
            model.transform.SetPositionAndRotation(root.TransformPoint(at), root.rotation);
            var scale = under.transform.lossyScale;
            model.transform.localScale = new Vector3(1f/scale.x, 1f/scale.y, 1f/scale.z);
            modelRest = model.transform.localPosition;
            if (HeavyDeckMount)
            {
                BuildCradle(hullTop, at);
            }
            else
            {
                aacCradle = new Aac29Cradle(aacSlot, root, under.transform);
                aacCradle.SetRest(rest - (aacSlot.Position.y - Aac29Cradle.RestDrop));
            }
            CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_CRADLE_REST {aacSlot.Key} {definition.jsonKey} height={rest:F3} nominal={aacSlot.Position.y:F3}");
            var group = model.AddComponent<LODGroup>();
            // Filter only sub-pixel fittings. Shared renderers keep the selected paint, hardpoints
            // and cradle motion. Full geometry is still used for all stow/release clearance checks.
            var close = model.GetComponentsInChildren<Renderer>(true);
            float span = Mathf.Max(bounds.size.x,bounds.size.z);
            Renderer[] At(float fraction) => close.Where(r=>r.localBounds.size.magnitude *
                Mathf.Max(Mathf.Abs(r.transform.lossyScale.x),Mathf.Abs(r.transform.lossyScale.y),Mathf.Abs(r.transform.lossyScale.z)) >= span*fraction).ToArray();
            var middle = At(.012f);
            var distant = At(.038f);
            group.SetLODs(middle.Length>0&&distant.Length>0 ?
                new[] { new LOD(.09f,close),new LOD(.033f,middle),new LOD(.008f,distant) } :
                new[] { new LOD(.008f,close) });
            group.RecalculateBounds();
            return true;
        }
#endif

        private int storesShown;
        private readonly List<Mesh> bakedMeshes = new List<Mesh>();

        private bool BuildModel()
        {
            var prefab = definition.unitPrefab.transform;
            model = new GameObject("Courier dorsal " + definition.jsonKey);
            model.SetActive(false);
            var inv = prefab.worldToLocalMatrix; bool any = false;
            CopyRenderers(definition.unitPrefab, prefab, inv, ref any);
            storesShown = 0;
            var load = fighterLoad ?? CourierParasiteFighter.DefaultLoadout(definition);
            foreach (var store in ExternalStores(definition, load))
            {
                var mroot = store.prefab.transform;
                if (CopyRenderers(store.prefab, mroot, store.toModel, ref any) > 0) storesShown++;
            }
            if (!any) { Destroy(model); model = null; CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: no visible model in " + definition.jsonKey + "."); return false; }
            return true;
        }

        private static IEnumerable<(GameObject prefab, Matrix4x4 toModel)> ExternalStores(AircraftDefinition aircraft, Loadout load)
        {
            var inverse = aircraft.unitPrefab.transform.worldToLocalMatrix;
            var sets = CourierParasiteFighter.Sets(aircraft);
            for (int i = 0; load != null && sets != null && i < sets.Length && i < load.CourierWeapons().Count; i++)
            {
                var mount = load.CourierWeapons()[i];
                if (!mount || !mount.prefab || sets[i]?.hardpoints == null) continue;
                var storeInverse = mount.prefab.transform.worldToLocalMatrix;
                foreach (var point in sets[i].hardpoints)
                {
                    if (point == null || !point.transform || point.bayDoors?.Length > 0) continue;
                    yield return (mount.prefab, inverse * point.transform.localToWorldMatrix * storeInverse);
                }
            }
        }

        private static readonly Dictionary<GameObject, (Bounds bounds, Matrix4x4 pose)[]> footprintMeshes =
            new Dictionary<GameObject, (Bounds bounds, Matrix4x4 pose)[]>();

        internal static List<(Bounds Seated, Bounds Release)> CarriedGeometry(AircraftDefinition aircraft, Loadout load, bool heavy)
        {
            var result = new List<(Bounds, Bounds)>();
            var release = Matrix4x4.Rotate(Quaternion.AngleAxis(heavy ? 0f : -4f, Vector3.right));
            void Append(GameObject prefab, Matrix4x4 mountPose)
            {
                if (!footprintMeshes.TryGetValue(prefab, out var pieces))
                {
                    var meshes = new List<(Bounds, Matrix4x4)>();
                    var inverse = prefab.transform.worldToLocalMatrix;
                    foreach (var renderer in CarriedRenderers(prefab, prefab.transform))
                    {
                        if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh)
                            meshes.Add((skinned.localBounds, inverse * skinned.transform.localToWorldMatrix));
                        else if (renderer is MeshRenderer && renderer.TryGetComponent<MeshFilter>(out var filter) && filter.sharedMesh)
                            meshes.Add((filter.sharedMesh.bounds, inverse * renderer.transform.localToWorldMatrix));
                    }
                    footprintMeshes.Add(prefab, pieces = meshes.ToArray());
                }
                foreach (var piece in pieces)
                {
                    var pose = mountPose * piece.pose;
                    if (heavy && pose.MultiplyPoint3x4(piece.bounds.center).sqrMagnitude > 500f * 500f) continue;
                    result.Add((TransformBounds(piece.bounds, pose), TransformBounds(piece.bounds, release * pose)));
                }
            }
            Append(aircraft.unitPrefab, Matrix4x4.identity);
            foreach (var store in ExternalStores(aircraft, load)) Append(store.prefab, store.toModel * store.prefab.transform.localToWorldMatrix);
            return result;
        }

        private static Bounds TransformBounds(Bounds bounds, Matrix4x4 pose)
        {
            var projected = new Bounds(pose.MultiplyPoint3x4(bounds.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                projected.Encapsulate(pose.MultiplyPoint3x4(bounds.center + Vector3.Scale(bounds.extents, corner)));
            }
            return projected;
        }

        private static IEnumerable<Renderer> CarriedRenderers(GameObject src, Transform root)
        {
            var lodOnly = new HashSet<Renderer>();
            foreach (var lg in src.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs(); var first = new HashSet<Renderer>();
                if (lods.Length > 0) foreach (var r in lods[0].renderers) if (r != null) first.Add(r);
                for (int i = 1; i < lods.Length; i++) foreach (var r in lods[i].renderers) if (r != null && !first.Contains(r)) lodOnly.Add(r);
            }
            foreach (var r in src.GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && r.enabled && !lodOnly.Contains(r) &&
                    Active(r.transform, root) && !Skip(r, root)) yield return r;
        }

        // Copies the LOD0 renderers into the carried model and tracks its bounds.
        private int CopyRenderers(GameObject src, Transform root, Matrix4x4 toModel, ref bool any)
        {
            int n = 0;
            foreach (var r in CarriedRenderers(src, root))
            {
                Mesh mesh; Matrix4x4 m;
                if (r is SkinnedMeshRenderer smr)
                {
                    // the pilot (owner 30/11/2026: "tem como tbm deixar o piloto visível?") is skinned: a static snapshot of
                    // its rest pose, baked without the renderer's scale
                    if (smr.sharedMesh == null) continue;
                    mesh = new Mesh { name = smr.sharedMesh.name + " (carried)" };
                    try { smr.BakeMesh(mesh); } catch (Exception) { Destroy(mesh); continue; }
                    if (mesh.vertexCount == 0) { Destroy(mesh); continue; }
                    bakedMeshes.Add(mesh);
                    m = toModel * Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                }
                else
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    mesh = mf.sharedMesh; m = toModel * r.transform.localToWorldMatrix;
                }
                var b = mesh.bounds;
                // Skip dormant proxy geometry parked far outside the aircraft's visual footprint.
                if (expanded && m.MultiplyPoint3x4(b.center).sqrMagnitude > 500f * 500f)
                {
                    if (r is SkinnedMeshRenderer) { bakedMeshes.Remove(mesh); Destroy(mesh); }
                    continue;
                }
                var go = new GameObject(r.name);
                go.transform.SetParent(model.transform, false);
                go.transform.localPosition = m.GetColumn(3); go.transform.localRotation = m.rotation; go.transform.localScale = m.lossyScale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = r.sharedMaterials; mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = true;
                for (int i = 0; i < 8; i++)
                {
                    var c = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { bounds = new Bounds(c, Vector3.zero); any = true; } else bounds.Encapsulate(c);
                }
                n++;
            }
            return n;
        }

        private static bool Active(Transform t, Transform root)
        {
            for (; t != null; t = t.parent) { if (!t.gameObject.activeSelf) return false; if (t == root) return true; }
            return true;
        }

        // Gear, runway lights, afterburner and nozzle glow, debug arrows and the collision-LOD meshes (the pilot stays: owner 30/11/2026).
        private static bool Skip(Renderer r, Transform root)
        {
            for (var t = r.transform; t != null && t != root; t = t.parent)
            {
                string n = t.name.ToLowerInvariant();
                if (n.StartsWith("gear_") || n.StartsWith("gearhinge") || n.Contains("wheel") || n.Contains("chock") || n.Contains("gearlight")
                    || n.Contains("sprung") || n.Contains("bumpstop") || n.Contains("debug")) return true;
            }
            foreach (var mat in r.sharedMaterials)
            {
                if (mat == null) continue;
                string n = mat.name.ToLowerInvariant();
                if (n == "lod" || n.Contains("afterburner") || n.Contains("glow") || n.Contains("debug")) return true;
            }
            return false;
        }

        // Two hydraulic lifts between the spine and the fighter's belly (CourierDorsalLift: fairing, telescopic ram, guides,
        // beam and pads, painted in the fighter's livery; owner 30/11/2026).
        private void BuildCradle(float top, Vector3 local)
        {
            float centre = AdaptiveMount ? local.z + bounds.center.z : local.z + .5f;
            float spacing = AdaptiveMount ? Mathf.Clamp(bounds.size.z * .17f, 1.1f, 6f) : 3f;
            lifts = CourierDorsalLift.Build(carrier, under, model, new[] { centre - spacing, centre + spacing },
                top, local.y + bounds.min.y, local + bounds.center, definition.unitName, HeavyDeckMount);
        }

        // Raise (t 0..1) the model and the lifts with it; lift is along the Courier's up axis.
        private void SetLift(float t)
        {
            if (under == null || carrier == null) return;
#if AAC29_CARRIER
            float travel = HeavyDeckMount ? 2.8f : Lift * (aacCradle == null ? 1f : Aac29Cradle.StrokeScale);
#else
            float travel = Lift;
#endif
            float d = travel * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t));
            var upLocal = under.transform.InverseTransformDirection(carrier.transform.up);
            float s = under.transform.lossyScale.y > 0f ? 1f / under.transform.lossyScale.y : 1f;
            if (model != null) model.transform.localPosition = modelRest + upLocal * d * s;
            lifts?.SetLift(d);
#if AAC29_CARRIER
            aacCradle?.Lift(d);
#endif
        }

        private float FighterMass() => CourierParasiteFighter.CarriedMass(definition, fighterLoad, fighterFuel);

        private void AddMass()
        {
            if (carrier == null || addedMass > 0f || model == null) return;
            massPart = null; float best = 0f; var at = model.transform.position;
            foreach (var p in carrier.partLookup)
            {
                if (p == null || p.IsDetached() || p.rb == null || (p.rb.worldCenterOfMass - at).sqrMagnitude > 144f) continue;
                if (p.rb.mass > best) { best = p.rb.mass; massPart = p; }
            }
            if (massPart == null && under && under.rb && !under.IsDetached()) massPart = under;
            addedMass = FighterMass();
            if (massPart != null) massPart.ModifyMass(addedMass); else addedMass = 0f;
        }

        private void RemoveMass()
        {
            if (massPart != null && addedMass > 0f && !massPart.IsDetached()) massPart.ModifyMass(-addedMass);
            addedMass = 0f; massPart = null;
        }

        public override int GetAmmoLoaded() => loaded ? 1 : 0;
        public override int GetAmmoTotal() => loaded ? 1 : 0;
        public override int GetFullAmmo() => standalone ? 1 : 0;
        public override float GetMass() => 0f;

        // Route indications through the game's own HUD/HMD messages. Never poll CanLaunch
        // (it emits input errors) or write the station cursor from a presentation path.
        float nextCue;
        int lastCue=-1;
        private void LateUpdate()
        {
            if(!standalone||!carrier||!GameManager.IsLocalAircraft(carrier)||Time.unscaledTime<nextCue)return;
            nextCue=Time.unscaledTime+.2f;
            var station=carrier.weaponManager?.currentWeaponStation;
            if(station==null||station.Weapons==null||!station.Weapons.Contains(this)||!loaded||launching){
                lastCue=-1;return;
            }
            int cue=!placed||!model||!under||under.IsDetached()?0:!carrier.IsServer?1:
                station.SafetyIsOn(carrier)?2:carrier.radarAlt<150f?3:!carrier.rb||carrier.rb.velocity.magnitude<minimumSpeed?4:5;
            if(cue==lastCue)return;
            lastCue=cue;
            var state=cue==0?"MOUNT LOST":cue==1?"HOST ONLY":cue==2?"SAFETY":cue==3?"CLIMB":cue==4?"ACCELERATE":"READY / FIRE";
            CourierParasiteFighter.Report(carrier,$"{definition.code}  {state}  |  MIN 150 m AGL   {Mathf.CeilToInt(minimumSpeed*3.6f)} km/h");
        }

        internal bool CanLaunch()
        {
            if (!loaded || launching || carrier == null || !standalone) return false;
            if (!placed || model == null) { CourierParasiteFighter.Report(carrier, "Dorsal fighter not ready."); return false; }
            if (under != null && under.IsDetached()) { CourierParasiteFighter.Report(carrier, "Dorsal fighter lost with its mount."); return false; }
            if (!carrier.IsServer) { CourierParasiteFighter.Report(carrier, "Fighter launch needs the host."); return false; }
            return InLaunchEnvelope();
        }

        private bool InLaunchEnvelope()
        {
            float speed = carrier.rb != null ? carrier.rb.velocity.magnitude : 0f;
            if (carrier.radarAlt < 150f) { CourierParasiteFighter.Report(carrier, "Aircraft launch: climb above 150 m."); return false; }
            if (speed < minimumSpeed) { CourierParasiteFighter.Report(carrier, $"Aircraft launch: fly faster than {Mathf.RoundToInt(minimumSpeed * 3.6f)} km/h."); return false; }
            return true;
        }

        public override void Fire(Unit owner, Unit target, Vector3 inheritedVelocity, WeaponStation weaponStation, GlobalPosition aimpoint)
        {
            if (!CanLaunch()) return;
            this.weaponStation = weaponStation; lastFired = Time.timeSinceLevelLoad;
            StartCoroutine(LiftAndLaunch());
        }

        private IEnumerator LiftAndLaunch()
        {
            launching = true;
            CourierParasiteFighter.Report(carrier, definition.unitName + ": cradle raising.");
            float duration = HeavyDeckMount ? 2.4f : LiftTime;
            for (float t = 0f; t < duration && carrier != null && model != null; t += Time.deltaTime)
            {
                SetLift(t / duration);
                yield return null;
            }
            SetLift(1f);
            if (carrier == null || model == null || (under != null && under.IsDetached())) { launching = false; yield break; }
            if (!InLaunchEnvelope()) { CancelLaunch(); yield break; }
            Aircraft fighter;
            var watch = System.Diagnostics.Stopwatch.StartNew(); long spawnMs = 0;
            try
            {
                var spawner = Object.FindObjectOfType<Spawner>();
                if (spawner == null) throw new InvalidOperationException("no spawner");
                var at = model.transform.position;
                var rot = AdaptiveMount
                    ? model.transform.rotation : Quaternion.AngleAxis(-4f, carrier.transform.right) * model.transform.rotation;
                var velocity = (carrier.rb != null ? carrier.rb.GetPointVelocity(at) : Vector3.zero) + carrier.transform.up * (expanded ? 5f : 3f);
#if AAC29_CARRIER
                // The wide cradle ejects along the spine as well as upwards.
                // Clear the carrier's span before the bomber AI rolls into its own turn.
                // Apply this once in the spawn velocity, only on the AAC-29 heavy cradle.
                if (HeavyDeckMount) velocity += carrier.transform.forward * 18f;
#endif
                // (player, prefab, loadout, fuelLevel, livery, position, rotation, velocity, hangar, HQ, name, skill, bravery);
                // dfna3 showed fuel 1.00: the fuel had been passed as bravery.
                var fighterLoadout = FighterLoadout(out float fuel);
                var livery = EffectiveLivery();
                fighter = spawner.SpawnAircraft(null, definition.unitPrefab, fighterLoadout, fuel, livery, at.ToGlobalPosition(), rot, velocity, null,
                    carrier.NetworkHQ, "Courier dorsal " + definition.unitName + " " + (++launched), 1f, .8f);
                if (fighter == null) throw new InvalidOperationException("spawn returned null");
                spawnMs = watch.ElapsedMilliseconds;
            }
            catch (Exception e)
            {
                CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal fighter: launch failed: " + e.Message);
                CourierParasiteFighter.Report(carrier, "Fighter launch failed.");
                CancelLaunch(); yield break;
            }
            loaded = false; ammo = 0;
            try { weaponStation?.UpdateLastFired(1); } catch (Exception) { }
            model.SetActive(false); RemoveMass();
            try { fighter.SetGear(LandingGear.GearState.LockedRetracted); } catch (Exception) { }
            long handMs = watch.ElapsedMilliseconds - spawnMs;
            float speed = carrier.rb != null ? carrier.rb.velocity.magnitude : 0f;
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: launched {definition.unitName} at {carrier.radarAlt:F0} m, {speed * 3.6f:F0} km/h, loadout [{string.Join(", ", LoadoutNames)}], livery '{liveryName}'; spawn {spawnMs} ms, hand-over {handMs} ms.");
            CourierParasiteFighter.Report(carrier, definition.unitName + " launched.");
            StartCoroutine(Lower());
            yield return Separate(fighter);
            launching = false;
        }

        private void CancelLaunch()
        {
            SetLift(0f);
            launching = false;
            CourierParasiteFighter.RestoreLaunchCursor(weaponStation, this);
        }

        private IEnumerator Lower()
        {
            yield return new WaitForSeconds(1f);
            for (float t = 0f; t < 2f; t += Time.deltaTime) { SetLift(1f - t / 2f); yield return null; }
            SetLift(0f);
        }

        // The inboard wing can be descending even with the bomber centre above the deck.
        // Project the full carried model onto the deck normal. Use the relative velocity
        // of that same point to start braking before the low wing crosses the rail.
        private Vector3 LowerSupport(Transform aircraft, Vector3 up)
        {
            var n = aircraft.InverseTransformDirection(up);
            var p = bounds.center;
            var e = bounds.extents;
            p.x -= Mathf.Sign(n.x) * e.x;
            p.y -= Mathf.Sign(n.y) * e.y;
            p.z -= Mathf.Sign(n.z) * e.z;
            return aircraft.TransformPoint(p);
        }

        // Keep the normal fighter rail unchanged. The wide cradle uses the same
        // acceleration limit, range and collision filter as before.
        private IEnumerator Separate(Aircraft fighter)
        {
            // Players reported hitches and even crashes at the launch (30/11/2026). The lists used to be gathered per part
            // with GetComponentsInChildren, so nested parts repeated every collider below them, and every Courier collider
            // was paired with every fighter collider: Physics.IgnoreCollision ran for millions of pairs, twice. Now each
            // collider counts once, and only the Courier colliders near the separation corridor are paired.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var theirs = Colliders(fighter, fighter.partLookup, null);
            var ours = Colliders(carrier, carrier.partLookup, fighter);
            Ignore(ours, theirs, true);
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: separation ignores {ours.Count} x {theirs.Count} collider pairs ({sw.ElapsedMilliseconds} ms).");
            try
            {
                yield return null;
                if (!fighter || !carrier) yield break;
                try { if (!fighter.Ignition) fighter.CmdToggleIgnition(); } catch (Exception) { }
                var bodies = new HashSet<Rigidbody>();
                var ct = carrier.transform;
                var wide = HeavyDeckMount;
                var origin = wide ? LowerSupport(fighter.transform, ct.up) : fighter.transform.position;
                float floor = ct.InverseTransformPoint(origin).y + 4f, t0 = Time.time;
                int railed = 0;
                var wait = new WaitForFixedUpdate();
                while (fighter && carrier && Time.time - t0 < 20f &&
                       (Time.time - t0 < 3f || Vector3.Distance(fighter.transform.position, ct.position) < 60f))
                {
                    yield return wait;
                    if (!fighter || !carrier || !fighter.rb || !carrier.rb) break;
                    var pos = fighter.transform.position;
                    var rel = ct.InverseTransformPoint(pos);
                    if (rel.x * rel.x + rel.z * rel.z > 3600f) continue;
                    var point = wide ? LowerSupport(fighter.transform, ct.up) : pos;
                    var vel = wide ? fighter.rb.GetPointVelocity(point) : fighter.rb.velocity;
                    float vy = Vector3.Dot(vel - carrier.rb.GetPointVelocity(point), ct.up);
                    if (vy >= 2f) continue;
                    float braking = wide && vy < 0f ? vy * vy / (2f * CourierSeparationAcceleration) : 0f;
                    if (ct.InverseTransformPoint(point).y >= floor + braking) continue;
                    float correction = 2f - vy;
                    if (expanded) correction = Mathf.Min(correction, CourierSeparationAcceleration * Time.fixedDeltaTime);
                    var dv = ct.up * correction;
                    // A launch can start in simplified physics. The game creates new bodies
                    // as soon as it switches to full physics. Never accelerate a detached part.
                    bodies.Clear();
                    bodies.Add(fighter.rb);
                    foreach (var p in fighter.partLookup)
                        if (p && p.rb && !p.IsDetached()) bodies.Add(p.rb);
                    foreach (var b in bodies) if (b && !b.isKinematic) b.AddForce(dv, ForceMode.VelocityChange);
                    railed++;
                }
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal fighter: separation done in {Time.time - t0:F1} s, rail steps {railed}.");
            }
            finally
            {
                Ignore(ours, theirs, false);
            }
        }

        // Every non-trigger collider of the aircraft once. With a corridor aircraft, only the ones whose bounds come within
        // reach of its path: from 40 m behind to 70 m ahead of where it left, as wide as the aircraft plus 8 m.
        private static List<Collider> Colliders(Aircraft a, IEnumerable<UnitPart> parts, Aircraft corridor)
        {
            var set = new HashSet<Collider>(a.GetComponentsInChildren<Collider>(true));
            foreach (var p in parts)
                if (p != null && !p.transform.IsChildOf(a.transform)) set.UnionWith(p.GetComponentsInChildren<Collider>(true));
            set.RemoveWhere(c => c == null || c.isTrigger);
            if (corridor == null) return set.ToList();
            var start = corridor.transform.position; var along = a.transform.forward;
            float reach = 8f;
            foreach (var c in corridor.GetComponentsInChildren<Collider>(true)) if (c != null && !c.isTrigger) reach = Mathf.Max(reach, (c.bounds.center - start).magnitude + c.bounds.extents.magnitude + 8f);
            reach = Mathf.Min(reach, 30f);
            return set.Where(c =>
            {
                var b = c.bounds;
                float t = Mathf.Clamp(Vector3.Dot(b.center - start, along), -40f, 70f);
                return b.SqrDistance(start + along * t) <= reach * reach;
            }).ToList();
        }

        private static void Ignore(List<Collider> a, List<Collider> b, bool ignore)
        {
            foreach (var x in a) if (x != null) foreach (var y in b) if (y != null) Physics.IgnoreCollision(x, y, ignore);
        }

        // The panel's loadout as chosen (an all-empty choice flies unarmed, as picked).
        private Loadout FighterLoadout(out float fuel)
        {
            fuel = fighterFuel;
            return fighterLoad ?? CourierParasiteFighter.DefaultLoadout(definition);
        }

#if AAC29_CARRIER
        // The base supplies the airframe, the truck supplies its stores. Use
        // the immutable flight manifest, even if settings changed after spawn.
        // VetWeapon validates against current HQ, base and cumulative warheads.
        private bool servicingDeck;
        private string serviceHold;
        internal bool TryDeckService(WeaponStation station, Player player, FactionHQ hq, Airbase airbase, Rearmer truck)
        {
            if (servicingDeck || !definition || !carrier || !standalone || !DeckIntact || !under.rb ||
                loaded || launching || addedMass != 0f || fighterLoad == null || aacSlot == null) return false;
            bool Hold(string reason)
            {
                if (serviceHold != reason)
                {
                    serviceHold = reason;
                    CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_DECK_HOLD {aacSlot.Key} {definition.jsonKey}: {reason}");
                }
                return false;
            }
            if (hq.restrictedAircraft?.Contains(definition.jsonKey) == true || !airbase.CanSpawnAircraft(definition))
                return Hold("No compatible hangar");
            int stock = hq.GetUnitSupply(definition);
            if (stock <= 0) return Hold("No airframe in stock");
            var sets = CourierParasiteFighter.Sets(definition);
            var stores = fighterLoad.CourierWeapons();
            if (sets == null || stores.Count != sets.Length) return Hold("Manifest mismatch");
            // The 0.35.1 hangar bills the airframe and its stores in millions.
            // Fuel is part of the attached mass, never a monetary amount in kg.
            float cost = definition.value;
            if (!(cost >= 0 && cost <= player.Allocation) || float.IsInfinity(cost))
                return Hold("Insufficient allocation");
            int warheads = airbase.GetWarheads();
            var resources = new WeaponChecker.LoadoutResources(player.Allocation - cost, warheads, null);
            float storeKg = 0f;
            for (int i = 0; i < sets.Length; ++i)
            {
                var store = stores[i];
                if (!store) continue;
                var set = sets[i];
                if (set == null || store.Cargo || store.NotAllowed(MissionManager.AllowEventContent))
                    return Hold("Store unavailable");
                if (!WeaponChecker.VetWeapon(ref resources, store, set, fighterLoad, player, hq, airbase, out var reason, out _))
                    return Hold(reason);
                float price = WeaponChecker.GetMountCost(store, set);
                if (!(store.mass >= 0 && price >= 0)) return Hold("Invalid store data");
                storeKg += store.mass * set.hardpoints.Count;
                cost += price;
            }
            float capacity = truck.Capacity, balance = player.Allocation;
            if (!(capacity >= storeKg) || float.IsInfinity(storeKg)) return Hold("Insufficient supply capacity");
            if (!(balance >= cost) || float.IsInfinity(cost)) return Hold("Insufficient allocation");
            bool complete = false;
            servicingDeck = true;
            try
            {
                // Reserve before firing station callbacks. A second slot in this
                // service must see resources net of the first one.
                hq.AddSupplyUnit(definition, -1);
                if (warheads > resources.Warheads) airbase.RemoveWarheads(warheads - resources.Warheads);
                if (storeKg > 0) truck.attachedUnit.RpcUpdateRearmerCapacity(capacity - storeKg);
                player.AddAllocation(-cost);
                station.Rearm(1);
                if (!Loaded || addedMass <= 0f) return Hold("No intact mass support");
                CourierParasiteFighter.RestoreLaunchCursor(station, this);
                complete = true;
                serviceHold = null;
                CurrentAirframeDamagePlugin.Log.LogInfo($"AAC29_DECK_REARM {aacSlot.Key} {definition.jsonKey} stock={stock}->{hq.GetUnitSupply(definition)} cost={cost:F0} stores={storeKg:F1} mass={addedMass:F1} ammo={station.Ammo}");
                return true;
            }
            finally
            {
                servicingDeck = false;
                if (!complete)
                {
                    // No yield or networking peers in this solo transaction. Restore
                    // only debits that landed, without fulfilling HQ reservations.
                    if (hq.GetUnitSupply(definition) == stock - 1) hq.ModifyUnitSupply(definition, 1);
                    if (warheads > resources.Warheads && airbase.GetWarheads() == resources.Warheads)
                        airbase.AddWarheads(warheads - resources.Warheads);
                    if (storeKg > 0 && truck.Capacity == capacity - storeKg)
                        truck.attachedUnit.RpcUpdateRearmerCapacity(capacity);
                    if (player.Allocation == balance - cost && balance != player.Allocation)
                        player.AddAllocation(balance - player.Allocation);
                    loaded = false; ammo = 0;
                    if (model) model.SetActive(false);
                    RemoveMass();
                    station.AccountAmmo();
                }
            }
        }
#endif

        public override void Rearm(int amount, WeaponStation weaponStation)
        {
#if AAC29_CARRIER
            if (loaded || !standalone || (aacSlot != null && (!servicingDeck || amount <= 0))) return;
#else
            if (loaded || !standalone) return;
#endif
            this.weaponStation = weaponStation;
            if (!placed || !model || !under || under.IsDetached()) return;
            SetLift(0f);
            AddMass();
            if (!massPart || addedMass <= 0f) return;
            loaded = true; ammo = 1;
            model.SetActive(true);
            ReportReloading(false);
            if (carrier != null) CourierParasiteFighter.Report(carrier, Name + " re-armed on the back.");
        }

        private void OnDestroy()
        {
            RemoveMass();
            ReleaseLivery();
            if (model != null) Destroy(model);
            foreach (var bm in bakedMeshes) if (bm != null) Destroy(bm);
            bakedMeshes.Clear();
            lifts?.Destroy();
#if AAC29_CARRIER
            aacCradle?.Destroy();
#endif
            if (Point?.transform != null) Destroy(Point.transform.gameObject);
        }
    }

    // "Dorsal Fighter" button beside "Manage Cargo" in the Courier's loadout strip: variant, one dropdown per hardpoint set
    // of that FS-20 (its native options) and fuel. Saved in the .cfg; applies to the local player's next Courier spawn.
    internal static class CourierDorsalFighterPanel
    {
        private const string RowName = "CourierDorsalFighter";
        private static readonly Color PanelColor = new Color(.025f, .045f, .038f, .97f), Control = new Color(.11f, .20f, .15f, 1f), Text = new Color(.67f, .94f, .72f, 1f);
        private static readonly float[] FuelSteps = { .25f, .5f, .6f, .75f, 1f };

        internal static void Build(LoadoutSelector selector, Aircraft preview, Transform strip, TMP_Dropdown style)
        {
            if (strip == null) return;
            var previous = strip.Find(RowName);
            if (previous != null) { previous.gameObject.SetActive(false); previous.name = RowName + " (closing)"; Object.Destroy(previous.gameObject); }
            if (GameManager.gameState != GameState.SinglePlayer || preview == null || !CourierMfdPages.HasCourierCabin(preview) || style == null) return;
            if (!CourierParasiteFighter.BindConfig() || !CourierParasiteFighter.Available(preview).Any()) return;
            var row = At(RowName, strip, 0f, 0f, 180f, 80f);
            var organizer = strip.Find("CourierCargoOrganizer");
            row.SetSiblingIndex(organizer != null ? organizer.GetSiblingIndex() + 1 : 0);
            var sizing = row.gameObject.AddComponent<LayoutElement>(); sizing.minWidth = ButtonWidth; sizing.preferredWidth = ButtonWidth; sizing.flexibleWidth = 0f;
            var open = MakeButton(Rect("DorsalFighterButton", row, Vector2.zero, Vector2.one, new Vector2(4f, 14f), new Vector2(-4f, -14f)), style.captionText, CourierMfdPages.IsCourier(preview) ? "Dorsal aircraft" : "Dorsal Fighter");
            var panel = Rect("DorsalFighterPanel", row, Vector2.up, Vector2.up, new Vector2(0f, 8f), new Vector2(560f, 610f));
            var ui = new Panel(panel, style, preview, AccessTools.Field(typeof(LoadoutSelector), "airbase")?.GetValue(selector) as Airbase,
                AccessTools.Field(typeof(LoadoutSelector), "hq")?.GetValue(selector) as FactionHQ);
            open.onClick.AddListener(() => { bool show = !panel.gameObject.activeSelf; panel.gameObject.SetActive(show); if (show) ui.Load(); });
            ApplyStyle(panel, style);
            panel.gameObject.SetActive(false);
        }

        // The two strip buttons (the family's "Manage Cargo" row and ours) take a fixed, narrower width instead of a flexible
        // share (they had min 140 and flex 3 like the cards, so each took ~232 px and the cards ~102); the turret cards get
        // the rest. Runtime layout values only; the family DLL is not changed.
        internal static void Narrow(Transform strip, Aircraft preview)
        {
            if (strip == null) return;
            // dfstrip: the strip's HorizontalLayoutGroup force-expands every child, so flex 0 still left the buttons at
            // ~199 px. Off while the Courier is shown, the original value back for any other aircraft (same selector object).
            var group = strip.GetComponent<HorizontalLayoutGroup>();
            bool courier = preview != null && CourierMfdPages.HasCourierCabin(preview);
            if (group != null)
            {
                if (!forceExpandSaved) { forceExpandOriginal = group.childForceExpandWidth; forceExpandSaved = true; }
                group.childForceExpandWidth = courier ? false : forceExpandOriginal;
            }
            if (!courier) return;
            foreach (var name in new[] { "CourierCargoOrganizer", RowName })
            {
                var row = strip.Find(name);
                if (row == null) continue;
                var le = row.GetComponent<LayoutElement>() ?? row.gameObject.AddComponent<LayoutElement>();
                le.minWidth = ButtonWidth; le.preferredWidth = ButtonWidth; le.flexibleWidth = 0f;
                foreach (var b in row.GetComponentsInChildren<Button>(true))
                {
                    if (b.transform.parent != row) continue; // the row's own button, not the ones inside its panel
                    foreach (var t in b.GetComponentsInChildren<TMP_Text>(true)) t.fontSize = 17f;
                }
            }
        }

        private const float ButtonWidth = 150f;
        private static bool forceExpandSaved, forceExpandOriginal;

        private sealed class Panel
        {
            private readonly RectTransform panel, list;
            private const float ListH = 298f;
            private readonly TMP_Dropdown style, variant, fuel, livery;
            private readonly TMP_Text summary;
            private readonly List<LiveryKey> liveryKeys = new List<LiveryKey>();
            private readonly List<AircraftDefinition> defs;
            private readonly List<TMP_Dropdown> stations = new List<TMP_Dropdown>();
            private readonly List<List<WeaponMount>> stationOptions = new List<List<WeaponMount>>();
            private bool loading;

            private readonly Airbase airbase;
            private readonly FactionHQ hq;
            private readonly bool expanded;
            private readonly CourierParasiteFighter.DorsalSettings profile;
            private readonly AircraftSelectionMenu menu;

            internal Panel(RectTransform panel, TMP_Dropdown style, Aircraft preview, Airbase airbase, FactionHQ hq)
            {
                this.panel = panel; this.style = style; this.airbase = airbase; this.hq = hq;
                expanded = CourierMfdPages.IsCourier(preview);
                profile = CourierParasiteFighter.Profile(CourierMfdPages.IsBastion(preview));
                menu = panel.GetComponentInParent<AircraftSelectionMenu>();
                defs = CourierParasiteFighter.Available(preview).ToList();
                Fill(panel, PanelColor).raycastTarget = true;
                Label(At("Title", panel, 16f, 562f, 470f, 32f), expanded ? "Dorsal aircraft" : "Dorsal Fighter", 27f, TextAlignmentOptions.MidlineLeft);
                var close = MakeButton(At("Close", panel, 506f, 563f, 38f, 30f), style.captionText, "×");
                close.onClick.AddListener(() => panel.gameObject.SetActive(false));
                Label(At("VariantLabel", panel, 16f, 518f, 130f, 34f), "Aircraft", 19f, TextAlignmentOptions.MidlineLeft);
                variant = Dropdown("Variant", panel, 150f, 518f, 394f, 34f);
                variant.options = new List<TMP_Dropdown.OptionData> { new TMP_Dropdown.OptionData("None") };
                variant.options.AddRange(defs.Select(d => new TMP_Dropdown.OptionData(d.unitName)));
                // a new variant also takes its first livery (built-in livery keys are indexes, not portable between variants)
                variant.onValueChanged.AddListener(_ =>
                {
                    if (loading) return;
                    profile.SaveLivery("");
                    BuildStations("");
                    Store();
                    StoreLivery();
                });
                Label(At("FuelLabel", panel, 16f, 476f, 130f, 34f), "Fuel", 19f, TextAlignmentOptions.MidlineLeft);
                fuel = Dropdown("Fuel", panel, 150f, 476f, 394f, 34f);
                fuel.options = FuelSteps.Select(f => new TMP_Dropdown.OptionData(f.ToString("P0"))).ToList();
                fuel.onValueChanged.AddListener(_ =>
                {
                    if (loading || !Current) return;
                    profile.SaveFuel(FuelSteps[fuel.value]);
                    Summarize();
                    CourierFighterLoadouts.RefreshSelection(menu);
                });
                Label(At("LiveryLabel", panel, 16f, 434f, 130f, 34f), "Livery", 19f, TextAlignmentOptions.MidlineLeft);
                livery = Dropdown("Livery", panel, 150f, 434f, 394f, 34f);
                livery.onValueChanged.AddListener(_ => { if (!loading) StoreLivery(); });
                Label(At("WeaponsLabel", panel, 16f, 398f, 528f, 28f), "Weapons (each hardpoint)", 19f, TextAlignmentOptions.MidlineLeft);
                list = At("Stations", panel, 16f, 96f, 528f, ListH);
                summary = Label(At("Summary", panel, 16f, 12f, 528f, 80f), "", 16f, TextAlignmentOptions.TopLeft);
            }

            internal void Load()
            {
                loading = true;
                try
                {
                    string key = profile.Key;
                    int v = defs.FindIndex(d => d.jsonKey == key);
                    variant.SetValueWithoutNotify(v + 1); variant.RefreshShownValue();
                    float f = profile.Fuel; int fi = 0;
                    for (int i = 0; i < FuelSteps.Length; i++) if (Mathf.Abs(FuelSteps[i] - f) < Mathf.Abs(FuelSteps[fi] - f)) fi = i;
                    fuel.SetValueWithoutNotify(fi); fuel.RefreshShownValue();
                    BuildStations(profile.Stores);
                }
                finally { loading = false; }
                Summarize();
            }

            private AircraftDefinition Current => variant.value > 0 && variant.value <= defs.Count ? defs[variant.value - 1] : null;

            // The liveries the native selector would offer this fighter for the player's faction; the saved one is selected
            // when still offered, else the first (the faction default, as at launch).
            private void BuildLiveries()
            {
                liveryKeys.Clear();
                var d = Current;
                var opts = CourierParasiteFighter.Liveries(d, CourierParasiteFighter.LocalFaction());
                livery.options = opts.Select(o => new TMP_Dropdown.OptionData(o.name)).ToList();
                liveryKeys.AddRange(opts.Select(o => o.key));
                if (livery.options.Count == 0) livery.options.Add(new TMP_Dropdown.OptionData(d == null ? "-" : "Default"));
                string saved = profile.Livery;
                int sel = Math.Max(0, liveryKeys.FindIndex(k => CourierParasiteFighter.Encode(k) == saved));
                livery.SetValueWithoutNotify(sel); livery.RefreshShownValue();
                livery.interactable = liveryKeys.Count > 1;
            }

            private void StoreLivery()
            {
                if (livery.value >= 0 && livery.value < liveryKeys.Count) profile.SaveLivery(CourierParasiteFighter.Encode(liveryKeys[livery.value]));
                Summarize();
            }

            private void BuildStations(string selection)
            {
                foreach (Transform c in list) Object.Destroy(c.gameObject);
                stations.Clear(); stationOptions.Clear();
                bool wasLoading = loading; loading = true;
                try { BuildLiveries(); } finally { loading = wasLoading; }
                var d = Current; if (d == null) { Summarize(); return; }
                var sets = CourierParasiteFighter.Sets(d);
                GameManager.GetLocalPlayer(out Player player);
                var resolved = CourierFighterLoadouts.ResolveSelection(d, selection, player, airbase, hq ?? player?.HQ);
                float rowH = Mathf.Min(34f, ListH / Mathf.Max(1, sets.Length));
                for (int i = 0; i < sets.Length; i++)
                {
                    var set = sets[i];
                    var options = CourierFighterLoadouts.Options(set, player, airbase, hq ?? player?.HQ).ToList();
                    float y = ListH - (i + 1) * rowH;
                    Label(At("Set" + i, list, 0f, y, 200f, rowH - 2f), set?.name ?? ("Hardpoint " + (i + 1)), rowH < 30f ? 14f : 16f, TextAlignmentOptions.MidlineLeft);
                    var dd = Dropdown("Station" + i, list, 204f, y, 324f, rowH - 2f);
                    dd.options = options.Select(m => new TMP_Dropdown.OptionData(m == null ? "Empty" : m.mountName)).ToList();
                    int sel = Math.Max(0, options.IndexOf(resolved.CourierWeapons()[i]));
                    dd.SetValueWithoutNotify(sel); dd.RefreshShownValue();
                    dd.onValueChanged.AddListener(_ => { if (!loading) Store(); });
                    dd.interactable = options.Count > 1 && !CourierFighterLoadouts.IsBlocked(sets, resolved, i);
                    stations.Add(dd); stationOptions.Add(options);
                }
                ApplyStyle(list, style);
            }

            private List<WeaponMount> Chosen() => stations.Select((dd, i) => dd.value < stationOptions[i].Count ? stationOptions[i][dd.value] : null).ToList();

            private void Store()
            {
                var d = Current;
                var chosen = d == null ? null : Chosen();
                profile.Save(d?.jsonKey ?? "", chosen, FuelSteps[Mathf.Clamp(fuel.value, 0, FuelSteps.Length - 1)]);
                if (d)
                {
                    var sets = CourierParasiteFighter.Sets(d);
                    var loadout = new Loadout();
                    loadout.CourierWeapons().AddRange(chosen);
                    for (int i = 0; i < stations.Count; i++)
                        stations[i].interactable = stationOptions[i].Count > 1 && !CourierFighterLoadouts.IsBlocked(sets, loadout, i);
                }
                Summarize();
                CourierFighterLoadouts.RefreshSelection(menu);
            }

            private void Summarize()
            {
                var d = Current;
                if (d == null) { summary.text = "No fighter carried. Every turret stays available either way."; return; }
                var load = new Loadout();
                load.CourierWeapons().AddRange(Chosen());
                float selectedFuel = profile.Fuel;
                float mass = CourierParasiteFighter.CarriedMass(d, load, selectedFuel);
                float speed = CourierParasiteFighter.MinimumLaunchSpeed(d, expanded);
                string camo = livery.value >= 0 && livery.value < livery.options.Count ? livery.options[livery.value].text : "default";
                var warning = HangarWarning(d.jsonKey);
                summary.text = $"{d.unitName} ({camo})   ·   {mass / 1000f:F1} t\n" +
                    $"Launch above 150 m and {Mathf.CeilToInt(speed * 3.6f)} km/h." + warning;
            }

            // Static measurements of default configurations at the 17 m Heavy
            // Hangar. This is an advisory, not a live collision or spawn veto.
            private string HangarWarning(string key)
            {
                if (!expanded || !airbase || airbase.hangars == null ||
                    !airbase.hangars.Any(h => h && h.attachedUnit && h.attachedUnit.definition?.jsonKey == "hangar_heavy"))
                    return "";
                float excess;
                switch (key)
                {
                    case "CAS1": excess = 1.332f; break;
                    case "EW1": excess = 1.372f; break;
                    case "Darkreach": excess = .836f; break;
                    case "FastBomber1": excess = .332f; break;
                    default: return "";
                }
                return $"\n<color=#F0C575>Heavy Hangar · default load exceeds 17 m by {excess:F2} m.</color>";
            }

            private TMP_Dropdown Dropdown(string name, Transform parent, float x, float y, float w, float h)
            {
                var dd = Object.Instantiate(style, parent, false);
                dd.name = name;
                foreach (Transform child in dd.transform) if (child.name == "Dropdown List") { child.gameObject.SetActive(false); Object.Destroy(child.gameObject); }
                dd.onValueChanged = new TMP_Dropdown.DropdownEvent();
                dd.navigation = Navigation.defaultNavigation;
                dd.interactable = true;
                Place((RectTransform)dd.transform, Vector2.zero, Vector2.zero, new Vector2(x, y), new Vector2(x + w, y + h));
                dd.gameObject.SetActive(true);
                return dd;
            }

            private TMP_Text Label(RectTransform rect, string text, float size, TextAlignmentOptions align) => CourierDorsalFighterPanel.Label(rect, style.captionText, text, size, align);
        }

        private static void ApplyStyle(Transform root, TMP_Dropdown native)
        {
            var caption = native.captionText; var art = native.targetGraphic as Image;
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true)) if (caption != null) { text.font = caption.font; text.fontSharedMaterial = caption.fontSharedMaterial; }
            foreach (var selectable in root.GetComponentsInChildren<Selectable>(true))
            {
                if (selectable is TMP_Dropdown) continue;
                selectable.colors = native.colors; selectable.transition = native.transition;
                if (selectable.targetGraphic is Image image && art != null && art.sprite != null) { image.sprite = art.sprite; image.type = Image.Type.Sliced; }
            }
            var panel = root.GetComponent<Image>();
            if (panel != null && root.GetComponent<RectTransform>()?.name == "DorsalFighterPanel")
            {
                panel.color = PanelColor;
                var border = root.GetComponent<Outline>() ?? root.gameObject.AddComponent<Outline>();
                border.effectColor = new Color(.45f, .69f, .49f, .65f); border.effectDistance = new Vector2(1f, -1f); border.useGraphicAlpha = true;
            }
        }

        private static Button MakeButton(RectTransform rect, TMP_Text style, string caption)
        {
            var button = rect.gameObject.AddComponent<Button>();
            var graphic = Fill(rect, Control); graphic.raycastTarget = true; button.targetGraphic = graphic;
            Label(Rect("Label", rect, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), style, caption, 19f, TextAlignmentOptions.Midline);
            return button;
        }

        private static TMP_Text Label(RectTransform rect, TMP_Text style, string text, float size, TextAlignmentOptions alignment)
        {
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (style != null) { label.font = style.font; label.fontSharedMaterial = style.fontSharedMaterial; }
            label.text = text; label.fontSize = size; label.alignment = alignment; label.color = Text; label.raycastTarget = false;
            label.enableWordWrapping = true; label.overflowMode = TextOverflowModes.Ellipsis;
            return label;
        }

        private static RectTransform At(string name, Transform parent, float x, float y, float w, float h) =>
            Rect(name, parent, Vector2.zero, Vector2.zero, new Vector2(x, y), new Vector2(x + w, y + h));

        private static RectTransform Rect(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            Place(rect, aMin, aMax, oMin, oMax);
            return rect;
        }

        private static void Place(RectTransform rect, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        { rect.anchorMin = aMin; rect.anchorMax = aMax; rect.offsetMin = oMin; rect.offsetMax = oMax; }

        private static Image Fill(RectTransform rect, Color color)
        {
            var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image;
        }
    }
}
