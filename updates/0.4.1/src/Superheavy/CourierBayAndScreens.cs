using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 26/11/2026:
    //  1. "uns 4 segundos pra abrir" the bomb bay. The bundle's SHGT_BombBayGate has openSpeed 0.12 (native BayDoor
    //     opens at openSpeed per second: 8.3 s, measured in flight-cockpit-20261126-024318). Raised to 0.25 (4.0 s) on
    //     Awake, before any mount spawns, so the family rail delay (1/openSpeed + 0.1 s, read at SpawnMount) and the
    //     bomber feed, which waits for the native door phase, follow the new speed. Closing (1 s) is unchanged.
    //  2. Flank camera screens (0.2.2, after 0.2.1 shipped): "Eu quero que essas duas telas [acima do para-brisa] fiquem
    //     permanentemente desligadas, as que eu estava falando dos flancos são aquelas que ficam perto da mesa central,
    //     apoiadas por duas molduras". SHGT_MFD_PortCamera and SHGT_MFD_StarboardCamera are each one renderer with two
    //     submeshes: a screen on the ceiling above the windscreen and a framed screen beside the instrument hood
    //     (flight-console-20261126-040408). The ceiling submesh is dark for good (per-material block); the framed one
    //     shows the flank feed with the gear down and goes dark with the gear up, when the flank feeds also leave the
    //     frozen family's camera rotation (the cargo camera keeps it).
    //  3. "arruma isso daqui tbm" (jagged strip at the top of the windscreen): the inward cockpit coating of the nose
    //     (Seam_12..14) has holes and sliver triangles there, so the outer skin, painted on both faces, shows through as
    //     white teeth. Moving the coating or drawing it double-sided changed nothing (flight-console-20261126-041113,
    //     -041207). A dark backing built from the nose skin triangles within 4 m of the pilot's eye, 4 cm inside the skin,
    //     with the coating material, closes it (flight-console-20261126-041409); the exterior is unchanged.
    internal static class CourierBayAndScreens
    {
        internal const float BayOpenSeconds = 4f;
        private static readonly string[] FlankScreens = { "PortCamera", "StarboardCamera" };
        private static readonly AccessTools.FieldRef<BayDoor, float> OpenSpeed = AccessTools.FieldRefAccess<BayDoor, float>("openSpeed");
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly Vector3 PilotEye = new Vector3(0f, 8.92f, 27.2f); // aircraft-local, measured in flight-console-20261126-040408

        internal static void Install(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(BayDoor), "Awake"), postfix: new HarmonyMethod(typeof(CourierBayAndScreens), nameof(AfterDoorAwake)));
            var mfds = AccessTools.TypeByName("Japensou.NuclearOption.Superheavy.SuperheavyGroundMfds");
            var attach = mfds == null ? null : AccessTools.Method(mfds, "Attach");
            if (attach == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier screens: family MFD binding not found."); return; }
            h.Patch(attach, postfix: new HarmonyMethod(typeof(CourierBayAndScreens), nameof(AfterMfdAttach)));
            h.Patch(AccessTools.Method(mfds, "LateUpdate"), postfix: new HarmonyMethod(typeof(CourierBayAndScreens), nameof(AfterMfdLateUpdate)));
        }

        private static bool IsCourier(Aircraft a) => a != null && a.definition != null && a.definition.jsonKey == "jp_superheavy_ground_test";

        private static bool Courier(Component c) => c != null && IsCourier(c.GetComponentInParent<Aircraft>(true));

        private static void AfterDoorAwake(BayDoor __instance)
        {
            try
            {
                if (__instance == null || !__instance.name.StartsWith("SHGT_BombBayGate", StringComparison.Ordinal) || !Courier(__instance))
                    return;
                OpenSpeed(__instance) = Mathf.Max(OpenSpeed(__instance), 1f / BayOpenSeconds);
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier bay door speed: " + e.Message); }
        }

        private static void AfterMfdAttach(Aircraft __0)
        {
            if (CourierMfdPages.IsBastion(__0))
            {
                try { BastionOverhead.Apply(__0); }
                catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Bastion overhead console: " + e.Message); }
                return;
            }
            if (!IsCourier(__0)) return;
            CurrentAirframeDamagePlugin.Log.LogInfo("Courier screens: ceiling camera screens off; framed flank screens follow the landing gear.");
            // windscreen first: the backing is then built from the skin already opened in front of the glazing
            try { CourierWindscreen.Apply(__0, PilotEye); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier windscreen: " + e.Message); }
            try { CockpitBacking.Build(__0); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier cockpit backing: " + e.Message); }
        }

        // Per MFD component: the flank feeds taken out of the family rotation while the gear is up, and which submesh of
        // each flank screen is the ceiling one.
        private sealed class FlankState
        {
            internal readonly List<object> Parked = new List<object>();
            internal readonly Dictionary<string, int> CeilingIndex = new Dictionary<string, int>();
            internal bool Up, Powered, Logged, Started;
        }
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Component, FlankState> States =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Component, FlankState>();
        private static Type mfdType;
        private static System.Reflection.FieldInfo displaysField, feedsField, poweredField, aircraftField, indexField, feedName, feedCamera, feedTexture;
        private static MaterialPropertyBlock dark;

        private static void Bind(Type t)
        {
            mfdType = t;
            displaysField = AccessTools.Field(t, "displays"); feedsField = AccessTools.Field(t, "feeds");
            poweredField = AccessTools.Field(t, "powered"); aircraftField = AccessTools.Field(t, "aircraft"); indexField = AccessTools.Field(t, "cameraIndex");
            var feed = AccessTools.Inner(t, "Feed");
            feedName = AccessTools.Field(feed, "Name"); feedCamera = AccessTools.Field(feed, "Camera"); feedTexture = AccessTools.Field(feed, "Texture");
        }

        private static MaterialPropertyBlock Dark()
        {
            if (dark != null) return dark;
            dark = new MaterialPropertyBlock();
            dark.SetTexture(BaseMap, Texture2D.blackTexture);
            dark.SetColor(BaseColor, new Color(.015f, .016f, .018f, 1f));
            dark.SetColor(EmissionColor, Color.black);
            return dark;
        }

        private static void Black(MeshRenderer screen) { if (screen != null) screen.SetPropertyBlock(Dark()); }

        private static void Live(MeshRenderer screen, Texture texture)
        {
            if (screen == null) return;
            var block = new MaterialPropertyBlock();
            if (texture != null) { block.SetTexture(BaseMap, texture); block.SetColor(BaseColor, Color.white); }
            screen.SetPropertyBlock(block);
        }

        // The submesh whose vertices sit highest in the aircraft is the ceiling screen; -1 when the mesh has one submesh.
        private static int FindCeiling(MeshRenderer screen, Transform root)
        {
            var mesh = screen.GetComponent<MeshFilter>()?.sharedMesh;
            if (mesh == null || mesh.subMeshCount < 2 || !mesh.isReadable) return -1;
            var vertices = mesh.vertices; int best = -1; float bestY = float.MinValue;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetIndices(s); if (indices.Length == 0) continue;
                float y = 0f; foreach (var i in indices) y += root.InverseTransformPoint(screen.transform.TransformPoint(vertices[i])).y;
                y /= indices.Length;
                if (y > bestY) { bestY = y; best = s; }
            }
            return best;
        }

        // Owner, 28/11/2026 ("outra coisa q tu pode remover são essas duas telas da parte de cima"): the ceiling submesh of each
        // flank screen is dropped from a copy of its mesh, so the dark screen is gone; the framed screen keeps its submesh.
        private static readonly Dictionary<Mesh, Mesh> NoCeiling = new Dictionary<Mesh, Mesh>();
        private static readonly HashSet<Mesh> CeilingRemoved = new HashSet<Mesh>();

        private static void RemoveCeiling(MeshRenderer screen, int ceiling)
        {
            var filter = screen.GetComponent<MeshFilter>(); var mesh = filter?.sharedMesh;
            if (mesh == null || CeilingRemoved.Contains(mesh) || !mesh.isReadable || ceiling >= mesh.subMeshCount) return;
            if (!NoCeiling.TryGetValue(mesh, out var copy))
            {
                copy = UnityEngine.Object.Instantiate(mesh); copy.name = mesh.name + " (no ceiling screen)";
                copy.SetTriangles(new int[0], ceiling, false);
                NoCeiling[mesh] = copy; CeilingRemoved.Add(copy);
            }
            filter.sharedMesh = copy;
        }

        private static void AfterMfdLateUpdate(Component __instance)
        {
            try
            {
                if (__instance == null) return;
                if (mfdType != __instance.GetType()) Bind(__instance.GetType());
                var aircraft = aircraftField.GetValue(__instance) as Aircraft;
                // Owner, 03/12/2026, on the BG-280 Bastion cabin: "pode tirar essas telas q ficam em cima do parabrisas [...] as
                // mesmas q foram removidas do courier". Same flank screens, same treatment; the windscreen work stays Courier-only.
                if (!CourierMfdPages.HasFamilyDisplays(aircraft)) return;
                var displays = displaysField.GetValue(__instance) as Dictionary<string, MeshRenderer>;
                var feeds = feedsField.GetValue(__instance) as System.Collections.IList;
                if (displays == null || feeds == null) return;
                var state = States.GetOrCreateValue(__instance);
                var gear = aircraft.gearState;
                bool up = gear == LandingGear.GearState.Retracting || gear == LandingGear.GearState.LockedRetracted ||
                          (gear == LandingGear.GearState.Uninitialized && !aircraft.gearDeployed);
                bool powered = (bool)poweredField.GetValue(__instance);

                // ceiling screens: dark for good; a per-material block survives the family's renderer-wide repaints
                foreach (var name in FlankScreens)
                {
                    if (!displays.TryGetValue(name, out var s) || s == null) continue;
                    if (!state.CeilingIndex.TryGetValue(name, out var ceiling))
                    {
                        state.CeilingIndex[name] = ceiling = FindCeiling(s, aircraft.transform);
                        CurrentAirframeDamagePlugin.Log.LogInfo($"Courier screens: {name} ceiling submesh {ceiling}.");
                    }
                    if (ceiling >= 0) { s.SetPropertyBlock(Dark(), ceiling); RemoveCeiling(s, ceiling); }
                }

                if (up)
                {
                    // every frame: the family creates its feeds on the first powered frame, possibly after the gear is up
                    bool parked = false;
                    for (int i = feeds.Count - 1; i >= 0; i--)
                    {
                        var feed = feeds[i];
                        if (Array.IndexOf(FlankScreens, (string)feedName.GetValue(feed)) < 0) continue;
                        if (feedCamera.GetValue(feed) is Camera cam) cam.enabled = false;
                        feeds.RemoveAt(i); state.Parked.Add(feed); parked = true;
                    }
                    if (parked || !state.Up || !state.Started || powered != state.Powered)
                        // the family repaints every screen when the power state changes
                        foreach (var name in FlankScreens) if (displays.TryGetValue(name, out var s)) Black(s);
                    if (parked && !state.Logged) { CurrentAirframeDamagePlugin.Log.LogInfo($"Courier screens: gear up, {state.Parked.Count} flank cameras off."); state.Logged = true; }
                }
                else if (state.Up)
                {
                    foreach (var feed in state.Parked)
                    {
                        feeds.Add(feed);
                        if (displays.TryGetValue((string)feedName.GetValue(feed), out var s)) Live(s, powered ? feedTexture.GetValue(feed) as Texture : null);
                    }
                    state.Parked.Clear();
                }
                // the family indexes its rotation with cameraIndex; keep it inside the list it now has
                int index = (int)indexField.GetValue(__instance);
                if (index >= feeds.Count || index < 0) indexField.SetValue(__instance, 0);
                state.Up = up; state.Powered = powered; state.Started = true;
            }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier screens: " + e.Message); }
        }

        // Dark backing behind the nose's inward cockpit coating (item 3 above).
        private static class CockpitBacking
        {
            // 6 m (was 4): the upper side rails behind the pilot are 4.1 m from the eye, and the skin's fold there showed as pale
            // sky-lit slabs (owner, 29/11/2026: dedicated pass on the cockpit; flight-ws-flat11-20261128-172306 ws-gm090_p15,
            // picked as livery skin CURRENT_NATIVE_SURFACE_41 in flight-ws-pick2-20261129-002942).
            private const float Reach = 6f, Inset = .04f, Grow = .005f;
            private static readonly Dictionary<Mesh, Mesh> Backings = new Dictionary<Mesh, Mesh>();
            private static readonly Dictionary<Mesh, Mesh> Coatings = new Dictionary<Mesh, Mesh>();
            private static Material material;

            internal static void Build(Aircraft aircraft)
            {
                var root = aircraft.transform;
                var renderers = new List<MeshRenderer>(aircraft.GetComponentsInChildren<MeshRenderer>(true));
                if (aircraft.partLookup != null)
                    foreach (var part in aircraft.partLookup) if (part != null) renderers.AddRange(part.GetComponentsInChildren<MeshRenderer>(true));
                MeshRenderer coating = null; var skins = new List<MeshRenderer>(); var coatings = new List<MeshRenderer>();
                foreach (var r in renderers)
                {
                    if (r == null || r.transform.parent == null || !r.transform.parent.name.StartsWith("NATIVE_Shell_Nose", StringComparison.Ordinal)) continue;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (m == null) continue;
                        if (m.name.StartsWith("Owned inward cockpit coating", StringComparison.Ordinal)) { if (!coatings.Contains(r)) coatings.Add(r); coating = coating ?? r; }
                        else if (m.name.StartsWith("Owned livery paint", StringComparison.Ordinal) && !skins.Contains(r)) skins.Add(r);
                    }
                }
                if (coating == null || skins.Count == 0) { CurrentAirframeDamagePlugin.Log.LogWarning($"Courier cockpit backing: coating={coating != null} skins={skins.Count}; not built."); return; }
                if (material == null) { material = new Material(coating.sharedMaterial) { name = "Courier cockpit backing" }; material.SetFloat("_Cull", 0f); }

                int built = 0, triangles = 0;
                foreach (var skin in skins)
                {
                    if (skin.transform.Find("Courier cockpit backing") != null) continue;
                    var source = skin.GetComponent<MeshFilter>()?.sharedMesh;
                    if (source == null || !source.isReadable) continue;
                    if (!Backings.TryGetValue(source, out var mesh)) Backings[source] = mesh = Backing(source, skin.transform.InverseTransformPoint(root.TransformPoint(PilotEye)), skin.transform.InverseTransformDirection(-root.up).normalized);
                    if (mesh == null) continue;
                    var go = new GameObject("Courier cockpit backing") { layer = skin.gameObject.layer };
                    go.transform.SetParent(skin.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = material;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = coating.receiveShadows;
                    go.AddComponent<Follow>().Init(skin, coating);
                    built++; triangles += (int)mesh.GetIndexCount(0) / 3;
                }
                // the coating's own normals point every which way near the windscreen top; face them into the cabin
                foreach (var c in coatings)
                {
                    var filter = c.GetComponent<MeshFilter>(); var source = filter?.sharedMesh;
                    if (source == null || !source.isReadable || Coatings.ContainsValue(source)) continue;
                    if (!Coatings.TryGetValue(source, out var turned)) Coatings[source] = turned = Inward(source, c.transform.InverseTransformPoint(root.TransformPoint(PilotEye)));
                    filter.sharedMesh = turned;
                }
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier cockpit backing: {built} skins, {triangles} triangles; {coatings.Count} coatings face the cabin.");
            }

            // Normals halfway between "to the eye" and straight down: facing the eye alone, the backing seen through the gaps between
            // the cabin's ceiling panels caught the sky's ambient light and drew pale lines (flight-ws-id2, 85 px per view).
            // Moved straight toward the eye, the backing's seams sat exactly behind the skin's from the pilot's seat, so hairline
            // cracks between skin triangles showed the outside as single bright pixels on the dark wall (up to 190 on ~25,
            // positions changing run to run: flight-ws-cab9-20261129-012817 ws-gm120_p15). Each backing triangle now has its own
            // vertices and grows by Grow in its plane, so neighbours overlap across the seam.
            private static Mesh Backing(Mesh source, Vector3 eye, Vector3 down)
            {
                var v = source.vertices; var tri = source.triangles; var uv = source.uv; bool uvs = uv != null && uv.Length == v.Length;
                var nv = new List<Vector3>(); var nn = new List<Vector3>(); var nu = new List<Vector2>(); var keep = new List<int>();
                var p = new Vector3[3];
                for (int i = 0; i < tri.Length; i += 3)
                {
                    if (((v[tri[i]] + v[tri[i + 1]] + v[tri[i + 2]]) / 3f - eye).sqrMagnitude >= Reach * Reach) continue;
                    for (int k = 0; k < 3; k++) p[k] = v[tri[i + k]] + (eye - v[tri[i + k]]).normalized * Inset;
                    var c = (p[0] + p[1] + p[2]) / 3f;
                    for (int k = 0; k < 3; k++)
                    {
                        int s = tri[i + k]; var d = (eye - v[s]).normalized; var h = d + down; var o = p[k] - c;
                        keep.Add(nv.Count); nv.Add(o.sqrMagnitude > 1e-12f ? p[k] + o.normalized * Grow : p[k]);
                        nn.Add(h.sqrMagnitude > 1e-4f ? h.normalized : d); if (uvs) nu.Add(uv[s]);
                    }
                }
                if (keep.Count == 0) return null;
                var mesh = new Mesh { name = "Courier cockpit backing " + source.name, indexFormat = nv.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                mesh.SetVertices(nv); mesh.SetNormals(nn); if (uvs) mesh.SetUVs(0, nu);
                mesh.SetTriangles(keep, 0); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
                return mesh;
            }

            private static Mesh Inward(Mesh source, Vector3 eye)
            {
                var mesh = UnityEngine.Object.Instantiate(source); mesh.name = source.name + " (cabin normals)";
                var v = source.vertices; var n = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) n[i] = (eye - v[i]).normalized;
                mesh.normals = n;
                return mesh;
            }

            // Hidden whenever the skin or the coating is (damage, distance culling, cockpit detail off).
            private sealed class Follow : MonoBehaviour
            {
                private Renderer skin, coating, self;
                internal void Init(Renderer skin, Renderer coating) { this.skin = skin; this.coating = coating; self = GetComponent<Renderer>(); }
                private void LateUpdate()
                {
                    bool on = skin != null && coating != null && skin.enabled && !skin.forceRenderingOff && coating.enabled && !coating.forceRenderingOff && coating.gameObject.activeInHierarchy;
                    if (self.enabled != on) self.enabled = on;
                }
            }
        }
    }

    // Owner, 03/12/2026, on the BG-280 Bastion cabin (screenshot of the ELEC / APU, FUEL 1 - 8, HYD / ICE panel): "outra coisa
    // pra tirar, esses botões e seus suportes q ficam logo acima da cabeça do piloto, como no Courier". The Courier lost the
    // same console in its cabin export (21/11) and got a liner panel over the opening (CourierPresentation.CabinCeilingFiller).
    // The Bastion's bundle keeps it as one object, SHGT_Eject_Pilot (c24-overhead: rubber switches, lettering, brushed metal,
    // dark trim support, leather, greige soffit and trim, every triangle within x +-0.54, y 9.31-10.46, z 26.43-28.21; the
    // soffit spans exactly the Courier's opening). Its renderer keeps an empty copy of the mesh (no triangles), so nothing
    // that re-enables renderers brings it back, and the Courier's panel closes the ceiling: same corners (the cabins share
    // their coordinates: pilot eye (0, 8.92, 27.2) and the warning lenses in both), in the console's own greige liner
    // darkened like the Courier's cabin. The other crew hatches (SHGT_Eject_Loadmaster / _FlightEngineer) stay.
    internal static class BastionOverhead
    {
        private const string Console = "SHGT_Eject_Pilot";
        private static readonly Vector3[] Corners = { new Vector3(-.48f, 10.08f, 26.48f), new Vector3(.48f, 10.08f, 26.48f), new Vector3(.48f, 9.29f, 28.09f), new Vector3(-.48f, 9.29f, 28.09f) };
        private static readonly Color Liner = new Color(.18f, .19f, .20f, 1f);
        private static readonly Dictionary<Mesh, Mesh> Emptied = new Dictionary<Mesh, Mesh>();
        private static Material linerMaterial;

        internal static void Apply(Aircraft aircraft)
        {
            var root = aircraft.transform;
            var renderers = new List<MeshRenderer>(aircraft.GetComponentsInChildren<MeshRenderer>(true));
            if (aircraft.partLookup != null) foreach (var part in aircraft.partLookup) if (part != null) renderers.AddRange(part.GetComponentsInChildren<MeshRenderer>(true));
            MeshRenderer console = null;
            foreach (var r in renderers) if (r != null && r.name == Console) { console = r; break; }
            if (console == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Bastion overhead console: " + Console + " not found; left as is."); return; }
            if (console.transform.Find(Console + " | ceiling filler") != null) return;
            var filter = console.GetComponent<MeshFilter>(); var source = filter != null ? filter.sharedMesh : null;
            if (source == null) return;
            Material greige = null;
            foreach (var m in console.sharedMaterials) if (m != null && m.name.Contains("AcousticGreige")) { greige = m; break; }
            if (!Emptied.TryGetValue(source, out var empty))
            {
                empty = UnityEngine.Object.Instantiate(source); empty.name = source.name + " (overhead console removed)";
                for (int s = 0; s < empty.subMeshCount; s++) empty.SetTriangles(new int[0], s, false);
                Emptied[source] = empty;
            }
            filter.sharedMesh = empty;
            if (greige == null) { CurrentAirframeDamagePlugin.Log.LogWarning("Bastion overhead console: removed; liner material not found, ceiling left open."); return; }
            if (linerMaterial == null)
            {
                linerMaterial = new Material(greige) { name = greige.name + " (Bastion ceiling)" };
                if (linerMaterial.HasProperty("_BaseColor")) linerMaterial.SetColor("_BaseColor", Liner);
                if (linerMaterial.HasProperty("_Color")) linerMaterial.SetColor("_Color", Liner);
            }
            // two-sided quad 1.5 cm above the liner plane, in the console renderer's space (it carries a 100x scale)
            var normal = new Vector3(0f, 1f, .49f).normalized; var toHost = console.transform.worldToLocalMatrix * root.localToWorldMatrix;
            var p = new Vector3[4]; for (int i = 0; i < 4; i++) p[i] = toHost.MultiplyPoint3x4(Corners[i] + normal * .015f);
            var n = toHost.MultiplyVector(normal).normalized;
            var mesh = new Mesh { name = "Bastion cabin ceiling filler" };
            mesh.vertices = new[] { p[0], p[1], p[2], p[3], p[0], p[1], p[2], p[3] };
            mesh.normals = new[] { -n, -n, -n, -n, n, n, n, n };
            mesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6 }; mesh.RecalculateBounds(); mesh.RecalculateTangents();
            var go = new GameObject(Console + " | ceiling filler", typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = console.gameObject.layer; go.transform.SetParent(console.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.GetComponent<MeshRenderer>(); mr.sharedMaterial = linerMaterial; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.AddComponent<FollowEnabled>().Source = console;
            CurrentAirframeDamagePlugin.Log.LogInfo($"Bastion overhead console: {Console} emptied ({source.subMeshCount} submeshes), ceiling closed with {linerMaterial.name}.");
        }

        // the filler shows only while the cabin object it replaces would (interior / exterior view switches)
        private sealed class FollowEnabled : MonoBehaviour
        {
            internal Renderer Source; private Renderer own;
            private void LateUpdate() { if (own == null) own = GetComponent<Renderer>(); if (Source != null && own != null && own.enabled != Source.enabled) own.enabled = Source.enabled; }
        }
    }
}
