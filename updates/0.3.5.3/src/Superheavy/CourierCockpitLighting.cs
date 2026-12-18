using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 29/11/2026, "Brilho e avisos" (after "Algo mais q tu melhoraria nesse cockpit/cabine?"). Adapted from the CH-52
    // Monarch (src/AFV6Carrier/CarrierCockpitLighting.cs, CarrierAnnunciators.cs) for the Courier cabin:
    //  - display brightness follows the level's own daylight (LevelInfo.GetDaylightFactor at the cockpit): 100% by day,
    //    40% at night, for the runtime pages and for the family camera feeds (ADAPT / cargo / port / starboard);
    //  - the glareshield MASTER WARN / MASTER CAUTION lenses (lamps-1/2 picks, 29/11/2026: cabin mesh "GE87 Interior | Cabin |
    //    NATIVE_LocalFrame_Nose_Belly", slots GE87_Bay_73 red filter and GE87_Bay_67 amber lens) light from native state;
    //  - one dim flood over the panel and the consoles at night only, aimed down so the windscreen stays out of its cone.
    // Driven by CourierMfdDisplay, so it runs only for the local aircraft while the screens have power.
    internal sealed class CourierCockpitLighting : MonoBehaviour
    {
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly string[] Feeds = { "ADAPT", "CargoCamera", "PortCamera", "StarboardCamera" };
        // aircraft-local centres of the two lenses (lamps2 picks) and the largest distance a lens triangle may sit from them
        private static readonly Vector3 WarnCentre = new Vector3(-.245f, 8.676f, 28.291f), CautionCentre = new Vector3(.245f, 8.674f, 28.291f);
        // FloodPeak was 0.5: ck3 night showed the stick grip, 0.6 m under the lamp, washed out
        private const float LensReach = .16f, NightDisplay = .4f, FloodPeak = .28f, LampTest = 1.6f;
        private static FieldInfo hostedParticles, fireDamage, engineCondition, engineFuel, tankFire, tankLeak;

        internal float Brightness { get; private set; } = 1f;
        internal bool Warn { get; private set; }
        internal bool Caution { get; private set; }
        internal string Reasons { get; private set; } = "";
        internal float Daylight { get; private set; } = 1f;
        internal string LensInfo { get; private set; } = "unbound";

        private Aircraft aircraft;
        private Component family;
        private MeshRenderer cabin, warnLens, cautionLens;
        private MeshFilter cabinFilter;
        private Mesh cabinMesh;
        private Material warnLit, cautionLit, legendLit;
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private Light flood;
        private float nextPoll, poweredAt = -1f, brightnessTarget = 1f;
        private bool lensFailed;
        private readonly MaterialPropertyBlock feedBlock = new MaterialPropertyBlock();
        private readonly Color[] feedBase = new Color[4], feedWritten = new Color[4];
        private UnitPart[] parts = new UnitPart[0];
        private Turbofan[] engines = new Turbofan[0];
        private int partCount = -1;

        internal Renderer terrainSignal;
         internal void Bind(Aircraft a, Component f) {
             aircraft = a; family = f;
             var panel=a.GetComponentInChildren<CockpitWarningLights>(true);
             if(!panel)return;
             terrainSignal=NativePartitionIntegration.Get(panel,"terrainWarningRenderer") as Renderer;
             if(!terrainSignal){
                 var signal=new GameObject("Courier terrain warning relay");signal.transform.SetParent(panel.transform,false);
                 terrainSignal=signal.AddComponent<MeshRenderer>();terrainSignal.enabled=false;
                 NativePartitionIntegration.Set(panel,"terrainWarningRenderer",terrainSignal);
             }
         }

        // ---------------------------------------------------------------- per frame, local aircraft with power
        internal void Tick(Dictionary<string, MeshRenderer> displays, bool cockpitView)
        {
            if (aircraft == null) return;
            Engrave();
            if (poweredAt < 0f) poweredAt = Time.time;
            if (Time.unscaledTime >= nextPoll)
            {
                nextPoll = Time.unscaledTime + .2f;
                ReadDaylight();
                Poll();
                ShowLenses();
            }
            Brightness = Mathf.MoveTowards(Brightness, brightnessTarget, Time.unscaledDeltaTime * .5f);
            // the family paints its camera feeds (texture + colour); scale its colour after it. A colour other than the one we
            // wrote last is the family's new one and becomes the base (its standby tint included).
            if (displays != null)
                for (int i = 0; i < Feeds.Length; i++)
                {
                    if (!displays.TryGetValue(Feeds[i], out var r) || r == null) continue;
                    r.GetPropertyBlock(feedBlock);
                    if (feedBlock.isEmpty) continue;
                    var c = feedBlock.GetColor(BaseColor);
                    if (c != feedWritten[i]) feedBase[i] = c;
                    var want = new Color(feedBase[i].r * Brightness, feedBase[i].g * Brightness, feedBase[i].b * Brightness, feedBase[i].a);
                    if (want == c) { feedWritten[i] = c; continue; }
                    feedBlock.SetColor(BaseColor, want); r.SetPropertyBlock(feedBlock); feedWritten[i] = want;
                }
            Flood(cockpitView);
        }

        // no power, or not the local aircraft any more: everything dark (the lenses back to their own unlit material)
        internal void Off()
        {
            poweredAt = -1f; Warn = false; Caution = false;
            if (aircraft != null) Engrave();
            if (warnLens != null) warnLens.enabled = false;
            if (cautionLens != null) cautionLens.enabled = false;
            if (flood != null) flood.enabled = false;
        }

        private void OnDestroy()
        {
            DropTitle();
            DropLenses();
            if (flood != null) Destroy(flood.gameObject);
        }

        // ---------------------------------------------------------------- daylight
        private void ReadDaylight()
        {
            var level = NetworkSceneSingleton<LevelInfo>.i;
            float day = 1f;
            try
            {
                if (level != null)
                {
                    var eye = aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null ? aircraft.pilots[0].transform.position : aircraft.transform.position;
                    day = Mathf.Clamp01(level.GetDaylightFactor(eye));
                }
            }
            catch
            {
                var sun = level != null ? level.sun : null;
                day = sun != null && sun.enabled ? Mathf.Clamp01(-sun.transform.forward.y * 2f) : 1f;
            }
            Daylight = day;
            brightnessTarget = Mathf.Lerp(NightDisplay, 1f, day);
        }

        // ---------------------------------------------------------------- warning logic (native state only)
        private void Poll()
        {
            if (aircraft.partLookup != null && aircraft.partLookup.Count != partCount)
            {
                partCount = aircraft.partLookup.Count;
                parts = aircraft.partLookup.Where(p => p != null).ToArray();
                engines = aircraft.GetComponentsInChildren<Turbofan>(true).Concat(parts.SelectMany(p => p.GetComponentsInChildren<Turbofan>(true))).Distinct().ToArray();
            }
            if (hostedParticles == null)
            {
                hostedParticles = AccessTools.Field(typeof(UnitPart), "hostedParticles"); fireDamage = AccessTools.Field(typeof(DamageParticles), "fireDamage");
                engineCondition = AccessTools.Field(typeof(Turbofan), "condition"); engineFuel = AccessTools.Field(typeof(Turbofan), "hasFuel");
                tankFire = AccessTools.Field(typeof(FuelTank), "onFire"); tankLeak = AccessTools.Field(typeof(FuelTank), "isLeaking");
            }
            var why = new List<string>(4);
            bool fire = false, leaking = false;
            var tanks = aircraft.GetFuelTanks();
            if (tanks != null)
                foreach (var k in tanks)
                {
                    if (k == null) continue;
                    if (tankFire != null && (bool)tankFire.GetValue(k)) fire = true;
                    if (tankLeak != null && (bool)tankLeak.GetValue(k)) leaking = true;
                }
            if (hostedParticles != null && fireDamage != null)
                foreach (var p in parts)
                {
                    if (p == null || !(hostedParticles.GetValue(p) is IList list)) continue;
                    foreach (var item in list)
                        if (item is DamageParticles d && d != null && d.enabled && d.gameObject.activeInHierarchy && (float)fireDamage.GetValue(d) > 0f) { fire = true; break; }
                    if (fire) break;
                }
            var mws = aircraft.GetMissileWarningSystem();
            bool missile = mws != null && mws.IsWarning();
            bool locked = false, pinged = false;
            if (family != null && CourierMfdPages.LastWarningField != null)
            {
                float age = Time.time - (float)CourierMfdPages.LastWarningField.GetValue(family);
                bool recent = age >= 0f && age < 4f;
                locked = recent && (bool)CourierMfdPages.MissileLockField.GetValue(family);
                pinged = recent && !locked;
            }
            if (fire) why.Add("FIRE"); if (missile) why.Add("MISSILE"); if (locked) why.Add("LOCK");
            bool terrain=terrainSignal&&terrainSignal.enabled;
             if(terrain)why.Add("TERRAIN");
             Warn = fire || missile || locked || terrain;

            var caution = new List<string>(4);
            if (aircraft.GetFuelLevel() < .15f) caution.Add("FUEL LOW");
            // Turbofan.condition is 1 when healthy (ck3: all eight at 1; damageThreshold is hit points, 44, not a ratio)
            int damaged = 0;
            foreach (var e in engines)
            {
                if (e == null) { damaged++; continue; }
                float cond = engineCondition != null ? (float)engineCondition.GetValue(e) : 1f;
                bool fed = engineFuel == null || (bool)engineFuel.GetValue(e);
                if (cond < .75f || !fed) damaged++;
            }
            if (damaged > 0) caution.Add("ENG " + damaged);
            if (leaking) caution.Add("FUEL LEAK");
            if (parts.Any(p => p != null && p.IsDetached())) caution.Add("STRUCT");
            if (pinged) caution.Add("RADAR");
            Caution = caution.Count > 0;
            Reasons = string.Join(" ", why.Concat(caution));
        }

        // ---------------------------------------------------------------- the two glareshield lenses
        // The amber lens material (GE87_Bay_67) also covers other lenses of the cabin (lamps ck1: 1.47 m reach), and the cabin
        // mesh and materials are shared by every Courier. So nothing of the cabin is changed: each lens's own triangles (all
        // three vertices within 16 cm of its picked centre) are copied once into a small lit overlay, drawn after the cabin a
        // hair (0.03 mm) towards the eye. The raised legend (0.1 mm proud of the filter) still covers it.
        private void ShowLenses()
        {
            if (!BindLenses()) return;
            bool visible = cabin.enabled && cabin.gameObject.activeInHierarchy;
            bool test = Time.time - poweredAt < LampTest;
            float dim = Mathf.Lerp(.55f, 1f, Daylight);
            warnLit.SetColor(EmissionColor, new Color(1f, .05f, .025f) * (1.8f * dim));
            cautionLit.SetColor(EmissionColor, new Color(1f, .45f, .05f) * (1.5f * dim));
            warnLens.enabled = visible && (test || Warn);
            cautionLens.enabled = visible && (test || Caution);
        }

        private bool BindLenses()
        {
            if (cabin != null && cabinFilter != null && cabinFilter.sharedMesh == cabinMesh && warnLens != null && cautionLens != null) return true;
            if (lensFailed) return false;
            DropLenses();
            var root = aircraft.transform;
            // Courier: cabin "GE87 Interior | Cabin" (slots GE87_Bay_73 / _67, centres picked in lamps2). Bastion (owner 02/12/2026,
            // the Courier cabin on the BG-280): its cabin SHGT_Cabin comes from the same generator (tools/
            // detail_superheavy_central_cockpit.py, CC3 MASTER WARN / MASTER CAUTION at arc(+-11, 8.673, -.068)), with the
            // materials named "R3 | Red warning filter" (used only by MASTER WARN) and "R3 | Amber annunciator lens" (c23-lamps).
            // Its warn centre is the red filter's own centroid; the caution lens is its mirror across the centreline.
            bool bastion = CourierMfdPages.IsBastion(aircraft);
            string cabinName = bastion ? "SHGT_Cabin" : "GE87 Interior | Cabin";
            string warnMat = bastion ? "SHGT_CC _ R3 _ Red warning filter" : "GE87_Bay_73", cautionMat = bastion ? "SHGT_CC _ R3 _ Amber annunciator lens" : "GE87_Bay_67";
            foreach (var r in aircraft.GetComponentsInChildren<MeshRenderer>(true).Concat(parts.SelectMany(p => p.GetComponentsInChildren<MeshRenderer>(true))).Distinct())
            {
                if (r == null || !(bastion ? r.name == cabinName : r.name.StartsWith(cabinName, StringComparison.Ordinal))) continue;
                var mats = r.sharedMaterials; int w = -1, c = -1;
                for (int i = 0; i < mats.Length; i++)
                {
                    var n = mats[i] != null ? mats[i].name : "";
                    if (n.StartsWith(warnMat, StringComparison.Ordinal)) w = i; else if (n.StartsWith(cautionMat, StringComparison.Ordinal)) c = i;
                }
                if (w < 0 || c < 0) continue;
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null || !mesh.isReadable || w >= mesh.subMeshCount || c >= mesh.subMeshCount) continue;
                var eye = aircraft.pilots != null && aircraft.pilots.Length > 0 && aircraft.pilots[0] != null ? aircraft.pilots[0].transform.position + root.up * .75f : root.position;
                Vector3 warnCentre = WarnCentre, cautionCentre = CautionCentre;
                if (bastion)
                {
                    var vv = mesh.vertices; var wt = mesh.GetTriangles(w);
                    if (wt.Length == 0) continue;
                    var sum = Vector3.zero; foreach (int i in wt) sum += root.InverseTransformPoint(r.transform.TransformPoint(vv[i]));
                    warnCentre = sum / wt.Length; cautionCentre = new Vector3(-warnCentre.x, warnCentre.y, warnCentre.z);
                }
                var warnMesh = LensMesh(r, mesh, w, root.TransformPoint(warnCentre), eye, "MASTER WARN", out int tw, out int lw, out int warnLegendSlot);
                var cautionMesh = LensMesh(r, mesh, c, root.TransformPoint(cautionCentre), eye, "MASTER CAUTION", out int tc, out int lc, out int cautionLegendSlot);
                LensInfo = $"{r.name} warn slot {w}: {tw} lens + {lw} legend tris, caution slot {c}: {tc} lens + {lc} legend tris, centres {warnCentre.ToString("F3")} / {cautionCentre.ToString("F3")}, scale {r.transform.lossyScale.ToString("F3")}";
                if (tw < 2 || tc < 2) { lensFailed = true; CurrentAirframeDamagePlugin.Log.LogWarning("Courier annunciators: lens triangles not found (" + LensInfo + "); left unlit."); return false; }
                cabin = r; cabinFilter = mf; cabinMesh = mesh;
                warnLit = Lit(mats[w], new Color(.55f, .03f, .02f)); cautionLit = Lit(mats[c], new Color(.80f, .42f, .06f));
                int legendSlot = warnLegendSlot >= 0 ? warnLegendSlot : cautionLegendSlot;
                legendLit = legendSlot >= 0 && mats[legendSlot] != null ? Ink(mats[legendSlot]) : null;
                warnLens = Overlay(r, warnMesh, warnLit, legendLit); cautionLens = Overlay(r, cautionMesh, cautionLit, legendLit);
                CurrentAirframeDamagePlugin.Log.LogInfo("Courier annunciators: MASTER WARN / MASTER CAUTION bound (" + LensInfo + ").");
                return true;
            }
            lensFailed = true;
            CurrentAirframeDamagePlugin.Log.LogWarning("Courier annunciators: glareshield lenses not found; left unlit.");
            return false;
        }

        // Submesh 0: the lens's own triangles (all three vertices within 16 cm of its picked centre), 0.25 mm towards the eye.
        // Submesh 1: the raised legend over it (every triangle of another slot lying wholly inside the lens's box + 2 mm),
        // 0.5 mm towards the eye, drawn dark on the lit lens. ck3 showed a 0.03 mm lift losing the depth test at night.
        private static Mesh LensMesh(Renderer r, Mesh mesh, int slot, Vector3 centreW, Vector3 eyeW, string name, out int lensCount, out int legendCount, out int legendSlot)
        {
            var v = mesh.vertices; var nrm = mesh.normals; var uv = mesh.uv;
            var map = new Dictionary<int, int>(); var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>();
            var lens = new List<int>(); var legend = new List<int>();
            var t = r.transform;
            var toEye = t.InverseTransformVector((eyeW - centreW).normalized);
            // tolerances below are metres; in mesh units they scale with the renderer (c24: the Bastion's SHGT_Cabin copied
            // 477 "legend" triangles, black shards beside the lenses, where the Courier's cabin copies 100)
            float unit = 1f / Mathf.Max(1e-6f, (t.lossyScale.x + t.lossyScale.y + t.lossyScale.z) / 3f);
            void Copy(int src, List<int> into, float lift)
            {
                int key = lift > .0004f ? ~src : src;
                if (!map.TryGetValue(key, out int dst))
                {
                    dst = pv.Count; map[key] = dst; pv.Add(v[src] + toEye * lift);
                    pn.Add(nrm != null && nrm.Length == v.Length ? nrm[src] : Vector3.up); pu.Add(uv != null && uv.Length == v.Length ? uv[src] : Vector2.zero);
                }
                into.Add(dst);
            }
            bool Near(int i) => (t.TransformPoint(v[i]) - centreW).sqrMagnitude < LensReach * LensReach;
            var tris = mesh.GetTriangles(slot);
            var box = new Bounds(); bool any = false;
            for (int i = 0; i < tris.Length; i += 3)
            {
                if (!Near(tris[i]) || !Near(tris[i + 1]) || !Near(tris[i + 2])) continue;
                for (int k = 0; k < 3; k++) { Copy(tris[i + k], lens, .00025f); if (any) box.Encapsulate(v[tris[i + k]]); else { box = new Bounds(v[tris[i + k]], Vector3.zero); any = true; } }
            }
            lensCount = lens.Count / 3; legendSlot = -1;
            if (any)
            {
                box.Expand(.004f * unit);
                // only what stands at or in front of the lens face (the legend, 0.1 mm proud), never the housing behind it.
                // The face is the largest eye-facing lens triangle; its normal, not the eye direction (ck4: 0 legend tris).
                Vector3 n = toEye.normalized; float front = float.MinValue, best = 0f;
                for (int i = 0; i < lens.Count; i += 3)
                {
                    Vector3 a = pv[lens[i]], b = pv[lens[i + 1]], c = pv[lens[i + 2]];
                    var cross = Vector3.Cross(b - a, c - a); float area = cross.magnitude;
                    if (area > best && Vector3.Dot(cross, toEye) > 0f) { best = area; n = cross / area; front = Vector3.Dot(a - toEye * .00025f, n); }
                }
                bool Ahead(int i) => Vector3.Dot(v[i], n) >= front - .00003f * unit;
                // legend strokes are millimetres wide; no edge of a letter triangle is longer than the lens (11 cm)
                float maxEdge = .11f * unit;
                bool Small(int a, int b, int c) => (v[a] - v[b]).sqrMagnitude < maxEdge * maxEdge && (v[b] - v[c]).sqrMagnitude < maxEdge * maxEdge && (v[c] - v[a]).sqrMagnitude < maxEdge * maxEdge;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (s == slot || mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var other = mesh.GetTriangles(s); int before = legend.Count;
                    for (int i = 0; i < other.Length; i += 3)
                        if (box.Contains(v[other[i]]) && box.Contains(v[other[i + 1]]) && box.Contains(v[other[i + 2]]) && Ahead(other[i]) && Ahead(other[i + 1]) && Ahead(other[i + 2])
                            && Small(other[i], other[i + 1], other[i + 2]))
                            for (int k = 0; k < 3; k++) Copy(other[i + k], legend, .0005f);
                    if (legend.Count > before && legendSlot < 0) legendSlot = s;
                }
            }
            legendCount = legend.Count / 3;
            var m = new Mesh { name = "Courier " + name + " lens" };
            m.SetVertices(pv); m.SetNormals(pn); m.SetUVs(0, pu); m.subMeshCount = 2; m.SetTriangles(lens, 0); m.SetTriangles(legend, 1); m.RecalculateBounds();
            return m;
        }

        private static Material Ink(Material source)
        {
            var m = new Material(source) { name = source.name + " (lit lens legend)" };
            var ink = new Color(.035f, .03f, .025f, 1f);
            if (m.HasProperty(BaseColor)) m.SetColor(BaseColor, ink);
            if (m.HasProperty("_Color")) m.SetColor("_Color", ink);
            m.DisableKeyword("_EMISSION");
            m.renderQueue = 2002;
            return m;
        }

        private MeshRenderer Overlay(MeshRenderer cabinRenderer, Mesh mesh, Material material, Material legend)
        {
            var go = new GameObject(mesh.name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = cabinRenderer.gameObject.layer;
            go.transform.SetParent(cabinRenderer.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterials = legend != null ? new[] { material, legend } : new[] { material };
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off; mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            mr.enabled = false;
            owned.Add(go); owned.Add(mesh);
            return mr;
        }

        private static Material Lit(Material source, Color baseColour)
        {
            var m = new Material(source) { name = source.name + " (lit lens)" };
            if (m.HasProperty(BaseColor)) m.SetColor(BaseColor, baseColour);
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            m.renderQueue = 2001; // after the cabin's opaque pass, so it wins the tie with the lens it covers
            return m;
        }

        private void DropLenses()
        {
            foreach (var o in owned) if (o != null) Destroy(o);
            owned.Clear();
            if (warnLit != null) Destroy(warnLit);
            if (cautionLit != null) Destroy(cautionLit);
            if (legendLit != null) Destroy(legendLit);
            cabin = null; cabinFilter = null; cabinMesh = null; warnLens = null; cautionLens = null; warnLit = null; cautionLit = null; legendLit = null;
        }

        // ---------------------------------------------------------------- ADAPT bezel title
        // Cabin review item 3 (29/11/2026): the ADAPT bezel is engraved "TAXI CAM / RADAR + RWR" (tools/
        // detail_superheavy_central_cockpit.py), but its screen shows the taxi, cargo and target cameras (radial menu). The
        // five titles are Blender text inlays (slot GE87_Bay_59) projected onto identical upper rails (GE87_Bay_64) set
        // around one vertical cylinder: arc() in tools/refine_superheavy_central_panel.py, axis x 0, z 27.032 aircraft-local
        // (EYE_Y 27.532 less the 0.5 m export offset; bezeltitle3: ADAPT title radii 1.3036-1.3037). The shared cabin mesh is
        // left as it is. A small overlay on the cabin renderer covers the old letters with a copy of the rail under them,
        // 0.8 mm towards the axis, and lays the new title out of the engraved letters of the five titles, each turned about
        // that axis onto the ADAPT rail and lifted 1 mm, so font, material and light stay those of the other titles.
        private const float AxisZ = 27.0316f, TitleRadius = 1.3036f, CoverLift = .0008f, GlyphLift = .0010f;
        private const string NewTitle = "TAXI / CARGO / TARGET";
        private static readonly (string text, float angle)[] Titles =
            { ("NAVIGATION", 42f), ("TAXI CAM / RADAR + RWR", 21f), ("PRIMARY FLIGHT", 0f), ("PROPULSION", -21f), ("ESM / DEFENSE", -42f) };
        private MeshRenderer title, titleSource;
        private MeshFilter titleFilter;
        private Mesh titleSourceMesh, titleMesh;
        private bool titleFailed;
        private float nextTitleTry;
        internal string TitleInfo { get; private set; } = "unbound";

        private void Engrave()
        {
            if (titleFailed) return;
            // the bezel titles are engraved in the Courier's own cabin mesh; the Bastion's R11 cabin has none to retitle
            if (!CourierMfdPages.IsCourier(aircraft)) { titleFailed = true; TitleInfo = "not a Courier cabin"; return; }
            if (title != null && titleSource != null && titleFilter != null && titleFilter.sharedMesh == titleSourceMesh)
            {
                if (title.enabled != titleSource.enabled) title.enabled = titleSource.enabled;
                return;
            }
            if (Time.unscaledTime < nextTitleTry) return;
            nextTitleTry = Time.unscaledTime + 2f;
            DropTitle();
            var root = aircraft.transform;
            var renderers = aircraft.GetComponentsInChildren<MeshRenderer>(true);
            if (aircraft.partLookup != null)
                renderers = renderers.Concat(aircraft.partLookup.Where(p => p != null).SelectMany(p => p.GetComponentsInChildren<MeshRenderer>(true))).Distinct().ToArray();
            foreach (var r in renderers)
            {
                if (r == null || !r.name.StartsWith("GE87 Interior | Cabin", StringComparison.Ordinal)) continue;
                var mats = r.sharedMaterials; int legend = -1, rail = -1;
                for (int i = 0; i < mats.Length; i++)
                {
                    var n = mats[i] != null ? mats[i].name : "";
                    if (n == "GE87_Bay_59") legend = i; else if (n == "GE87_Bay_64") rail = i;
                }
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
                if (legend < 0 || rail < 0 || mesh == null || !mesh.isReadable || legend >= mesh.subMeshCount || rail >= mesh.subMeshCount) continue;
                try
                {
                    var m = TitleMesh(mesh, root.worldToLocalMatrix * r.transform.localToWorldMatrix, legend, rail, out string info);
                    TitleInfo = info;
                    if (m == null) { titleFailed = true; CurrentAirframeDamagePlugin.Log.LogWarning("Courier ADAPT title: left as engraved (" + info + ")."); return; }
                    var go = new GameObject("Courier ADAPT bezel title", typeof(MeshFilter), typeof(MeshRenderer));
                    go.layer = r.gameObject.layer;
                    go.transform.SetParent(r.transform, false);
                    go.GetComponent<MeshFilter>().sharedMesh = m;
                    var mr = go.GetComponent<MeshRenderer>();
                    mr.sharedMaterials = new[] { mats[rail], mats[legend] };
                    // lit and shadowed exactly like the rail it covers; the cabin itself casts the shadows
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = r.receiveShadows;
                    mr.lightProbeUsage = r.lightProbeUsage; mr.reflectionProbeUsage = r.reflectionProbeUsage; mr.probeAnchor = r.probeAnchor;
                    mr.enabled = r.enabled;
                    title = mr; titleSource = r; titleFilter = mf; titleSourceMesh = mesh; titleMesh = m;
                    CurrentAirframeDamagePlugin.Log.LogInfo("Courier ADAPT title: \"" + NewTitle + "\" engraved (" + info + ").");
                }
                catch (Exception e)
                {
                    titleFailed = true; TitleInfo = "failed: " + e.Message;
                    CurrentAirframeDamagePlugin.Log.LogWarning("Courier ADAPT title: left as engraved (" + e + ").");
                }
                return;
            }
        }

        private void DropTitle()
        {
            if (title != null) Destroy(title.gameObject);
            if (titleMesh != null) Destroy(titleMesh);
            title = null; titleSource = null; titleFilter = null; titleSourceMesh = null; titleMesh = null;
        }

        private sealed class Glyph
        {
            internal List<int> Tris = new List<int>();
            internal float Min = float.MaxValue, Max = float.MinValue;
            internal float Centre => (Min + Max) * .5f;
        }

        // angle about the panel axis, positive to the pilot's left (ADAPT +21, ESM -42), and the radius from it
        private static float Angle(Vector3 p) => Mathf.Atan2(-p.x, p.z - AxisZ) * Mathf.Rad2Deg;
        private static float Radius(Vector3 p) => new Vector2(p.x, p.z - AxisZ).magnitude;
        // rotation by +degrees of Angle() about the vertical axis through (0, AxisZ); a vector (normal, tangent) turns about the origin
        private static Vector3 Turn(Vector3 p, float degrees, bool isVector)
        {
            float a = degrees * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            float z = isVector ? p.z : p.z - AxisZ;
            float nx = p.x * c - z * s, nz = p.x * s + z * c;
            return new Vector3(nx, p.y, isVector ? nz : nz + AxisZ);
        }
        private static Vector3 Inward(Vector3 p) => new Vector3(-p.x, 0f, AxisZ - p.z).normalized;

        private static Mesh TitleMesh(Mesh mesh, Matrix4x4 toRoot, int legendSlot, int railSlot, out string info)
        {
            var v = mesh.vertices; var nrm = mesh.normals; var uv = mesh.uv; var tan = mesh.tangents;
            bool hasN = nrm != null && nrm.Length == v.Length, hasUv = uv != null && uv.Length == v.Length, hasT = tan != null && tan.Length == v.Length;
            var local = new Vector3[v.Length];
            var done = new bool[v.Length];
            Vector3 L(int i) { if (!done[i]) { local[i] = toRoot.MultiplyPoint3x4(v[i]); done[i] = true; } return local[i]; }

            // 1. engraved title letters: legend triangles on the rail band, at the title radius, near each title's angle
            var legendTris = mesh.GetTriangles(legendSlot);
            var sources = new Dictionary<float, List<Glyph>>();
            var log = new List<string>();
            foreach (var (text, angle) in Titles)
            {
                var tris = new List<int>();
                for (int i = 0; i < legendTris.Length; i += 3)
                {
                    bool ok = true;
                    for (int k = 0; k < 3 && ok; k++)
                    {
                        var p = L(legendTris[i + k]);
                        ok = p.y > 8.612f && p.y < 8.645f && Mathf.Abs(Radius(p) - TitleRadius) < .003f && Mathf.Abs(Mathf.DeltaAngle(Angle(p), angle)) < 6.5f;
                    }
                    if (ok) { tris.Add(legendTris[i]); tris.Add(legendTris[i + 1]); tris.Add(legendTris[i + 2]); }
                }
                // islands by shared vertex; by shared edge when two letters touch (R and A of RADAR)
                int want = text.Count(ch => ch != ' ');
                var glyphs = Islands(tris, L, false);
                if (glyphs.Count != want) glyphs = Islands(tris, L, true);
                float meanR = tris.Count > 0 ? tris.Average(i => Radius(L(i))) : 0f;
                log.Add($"{text} {glyphs.Count}/{want} r={meanR:F4}" + (glyphs.Count == want ? "" : " [" + string.Join(" ", glyphs.Select(x => $"{x.Max:F2}..{x.Min:F2}:{x.Tris.Count / 3}")) + "]"));
                if (glyphs.Count == want) sources[angle] = glyphs;
                else if (angle == 21f) { info = string.Join(", ", log) + ": ADAPT letters not resolved"; return null; }
            }
            var old = sources[21f];

            // 2. letter library (nearest title first) and the spacing of the old title: ink gap within words and across spaces
            var library = new Dictionary<char, (Glyph glyph, float angle)>();
            foreach (var (text, angle) in Titles.OrderBy(t => Mathf.Abs(t.angle - 21f)))
            {
                if (!sources.TryGetValue(angle, out var glyphs)) continue;
                int g = 0;
                foreach (var ch in text) { if (ch == ' ') continue; if (!library.ContainsKey(ch)) library[ch] = (glyphs[g], angle); g++; }
            }
            var inWord = new List<float>(); var spaced = new List<float>();
            {
                int g = 0; bool space = false; const string oldText = "TAXI CAM / RADAR + RWR";
                foreach (var ch in oldText)
                {
                    if (ch == ' ') { space = true; continue; }
                    if (g > 0) (space ? spaced : inWord).Add(old[g - 1].Min - old[g].Max);
                    g++; space = false;
                }
            }
            float Median(List<float> xs) { xs.Sort(); return xs[xs.Count / 2]; }
            float gap = Median(inWord), wordGap = Median(spaced);
            var missing = NewTitle.Where(ch => ch != ' ' && !library.ContainsKey(ch)).Distinct().ToArray();
            if (missing.Length > 0) { info = string.Join(", ", log) + ": no engraved " + new string(missing); return null; }

            // 3. layout, centred on the old title, read left to right (decreasing angle)
            float width = 0f; bool first = true, pendingSpace = false;
            foreach (var ch in NewTitle)
            {
                if (ch == ' ') { pendingSpace = true; continue; }
                var gl = library[ch].glyph;
                width += (first ? 0f : pendingSpace ? wordGap : gap) + (gl.Max - gl.Min);
                first = false; pendingSpace = false;
            }
            float oldMin = old.Min(x => x.Min), oldMax = old.Max(x => x.Max);
            float cursor = (oldMin + oldMax) * .5f + width * .5f;

            var pv = new List<Vector3>(); var pn = new List<Vector3>(); var pu = new List<Vector2>(); var pt = new List<Vector4>();
            var cover = new List<int>(); var letters = new List<int>();
            void Add(int src, Vector3 p, Vector3 n, Vector4 t, List<int> into)
            {
                into.Add(pv.Count); pv.Add(p); pn.Add(n); pu.Add(hasUv ? uv[src] : Vector2.zero); pt.Add(t);
            }
            var fromRoot = toRoot.inverse;
            first = true; pendingSpace = false;
            foreach (var ch in NewTitle)
            {
                if (ch == ' ') { pendingSpace = true; continue; }
                var gl = library[ch].glyph;
                if (!first) cursor -= pendingSpace ? wordGap : gap;
                float turn = cursor - gl.Max;
                foreach (int src in gl.Tris)
                {
                    var p = Turn(L(src), turn, false);
                    p += Inward(p) * GlyphLift;
                    var n = hasN ? Turn(toRoot.MultiplyVector(nrm[src]), turn, true) : Inward(p);
                    Vector4 t = Vector4.zero;
                    if (hasT) { var t3 = Turn(toRoot.MultiplyVector(tan[src]), turn, true); t = new Vector4(t3.x, t3.y, t3.z, tan[src].w); }
                    var tl = fromRoot.MultiplyVector(new Vector3(t.x, t.y, t.z));
                    Add(src, fromRoot.MultiplyPoint3x4(p), fromRoot.MultiplyVector(n).normalized, new Vector4(tl.x, tl.y, tl.z, t.w), letters);
                }
                cursor -= gl.Max - gl.Min;
                first = false; pendingSpace = false;
            }

            // 4. cover: rail-face triangles overlapping the old letters (angle and height), lifted towards the axis
            float yLo = float.MaxValue, yHi = float.MinValue;
            foreach (var gl in old) foreach (int i in gl.Tris) { var p = L(i); yLo = Mathf.Min(yLo, p.y); yHi = Mathf.Max(yHi, p.y); }
            float aLo = oldMin - .4f, aHi = oldMax + .4f; yLo -= .002f; yHi += .002f;
            var railTris = mesh.GetTriangles(railSlot);
            for (int i = 0; i < railTris.Length; i += 3)
            {
                Vector3 a = L(railTris[i]), b = L(railTris[i + 1]), c = L(railTris[i + 2]);
                float tMin = Mathf.Min(Angle(a), Mathf.Min(Angle(b), Angle(c))), tMax = Mathf.Max(Angle(a), Mathf.Max(Angle(b), Angle(c)));
                float hMin = Mathf.Min(a.y, Mathf.Min(b.y, c.y)), hMax = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                if (tMax < aLo || tMin > aHi || hMax < yLo || hMin > yHi) continue;
                if (Mathf.Abs(Radius(a) - TitleRadius) > .006f || Mathf.Abs(Radius(b) - TitleRadius) > .006f || Mathf.Abs(Radius(c) - TitleRadius) > .006f) continue;
                var face = Vector3.Cross(b - a, c - a);
                if (face.sqrMagnitude < 1e-14f || Mathf.Abs(Vector3.Dot(face.normalized, Inward((a + b + c) / 3f))) < .8f) continue;
                for (int k = 0; k < 3; k++)
                {
                    int src = railTris[i + k];
                    var p = L(src); p += Inward(p) * CoverLift;
                    Add(src, fromRoot.MultiplyPoint3x4(p), hasN ? nrm[src] : fromRoot.MultiplyVector(Inward(p)), hasT ? tan[src] : Vector4.zero, cover);
                }
            }
            int glyphCount = NewTitle.Count(ch => ch != ' ');
            info = $"{string.Join(", ", log)}; gaps {gap:F3}/{wordGap:F3} deg; old {oldMin:F2}..{oldMax:F2} deg, new {width:F2} deg wide; cover {cover.Count / 3} tris, {glyphCount} letters {letters.Count / 3} tris";
            if (cover.Count < 3) { info += ": no rail under the old title"; return null; }

            var m = new Mesh { name = "Courier ADAPT bezel title" };
            if (pv.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(pv); m.SetNormals(pn); m.SetUVs(0, pu); if (hasT) m.SetTangents(pt);
            m.subMeshCount = 2; m.SetTriangles(cover, 0); m.SetTriangles(letters, 1); m.RecalculateBounds();
            return m;
        }

        // letters as islands of triangles (vertices welded by position at 0.02 mm), sorted left to right (decreasing angle).
        // Joined through a shared vertex, or only through a shared edge: two letters whose outlines touch at one point (R and
        // A of RADAR, bezeltitle5/6: one common vertex even by index) share no edge, while a filled letter is edge-connected.
        private static List<Glyph> Islands(List<int> tris, Func<int, Vector3> at, bool byEdge)
        {
            var key = new Dictionary<(int, int, int), int>();
            int Id(int i)
            {
                var p = at(i); var k = (Mathf.RoundToInt(p.x * 50000f), Mathf.RoundToInt(p.y * 50000f), Mathf.RoundToInt(p.z * 50000f));
                if (!key.TryGetValue(k, out int id)) { id = key.Count; key[k] = id; }
                return id;
            }
            int count = tris.Count / 3;
            var parent = Enumerable.Range(0, count).ToArray();
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Join(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[b] = a; }
            var seen = new Dictionary<long, int>();
            for (int t = 0; t < count; t++)
            {
                int a = Id(tris[3 * t]), b = Id(tris[3 * t + 1]), c = Id(tris[3 * t + 2]);
                if (byEdge)
                    foreach (var (u, w) in new[] { (a, b), (b, c), (c, a) })
                    {
                        long e = ((long)Math.Min(u, w) << 32) | (uint)Math.Max(u, w);
                        if (seen.TryGetValue(e, out int other)) Join(other, t); else seen[e] = t;
                    }
                else
                    foreach (int u in new[] { a, b, c })
                        if (seen.TryGetValue(u, out int other)) Join(other, t); else seen[u] = t;
            }
            var groups = new Dictionary<int, Glyph>();
            for (int i = 0; i < tris.Count; i += 3)
            {
                int g = Find(i / 3);
                if (!groups.TryGetValue(g, out var gl)) groups[g] = gl = new Glyph();
                for (int k = 0; k < 3; k++) { gl.Tris.Add(tris[i + k]); float an = Angle(at(tris[i + k])); gl.Min = Mathf.Min(gl.Min, an); gl.Max = Mathf.Max(gl.Max, an); }
            }
            return groups.Values.OrderByDescending(g => g.Centre).ToList();
        }

        // ---------------------------------------------------------------- night flood
        private void Flood(bool cockpitView)
        {
            float night = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.05f, .35f, Daylight));
            if (!cockpitView || night <= .001f) { if (flood != null) flood.enabled = false; return; }
            if (flood == null)
            {
                var pilot = aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
                if (pilot == null) return;
                var root = aircraft.transform;
                var go = new GameObject("Courier panel flood");
                go.transform.SetParent(root, false);
                // above and just behind the eye (pilot + 0.75 m), pointing 59 deg down at the panel and the consoles;
                // the cone's upper edge (9 deg under the axis' half angle) stays below the glareshield lip, off the glass
                go.transform.localPosition = root.InverseTransformPoint(pilot.transform.position) + new Vector3(0f, 1.05f, -.12f);
                go.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, -1f, .6f), Vector3.forward);
                flood = go.AddComponent<Light>();
                flood.type = LightType.Spot; flood.spotAngle = 100f; flood.innerSpotAngle = 45f; flood.range = 1.9f;
                flood.color = new Color(1f, .86f, .70f); flood.shadows = LightShadows.None; flood.renderMode = LightRenderMode.ForcePixel;
                flood.cullingMask = 1 << 14;
            }
            flood.intensity = FloodPeak * night;
            flood.enabled = true;
        }
    }
}
