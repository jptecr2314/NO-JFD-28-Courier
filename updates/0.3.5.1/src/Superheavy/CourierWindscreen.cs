using System;
using System.Collections.Generic;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 28/11/2026 (cockpit print with the dark band above the windscreen circled): "Quero acabar com esse negócio preto e
    // quero q isso daí seja mais espaço de para brisas".
    // Measured from the pilot's eye (flight-ws-base-20261128-140048): the glazing (SHGT_GlazingInterior) reaches 17° above the
    // horizon on the centreline and 13-15° at 20-35° to the side, but from inside only a slit up to about 8° was clear.
    // Hiding one renderer at a time (flight-ws-who-20261128-140411): the band is the nose crown skin, which runs behind the
    // glazing, with the 0.2.1 dark backing built from it; the cabin's upper panels and the inward coating also cover parts of it.
    // Every cockpit triangle above the horizon that lies between the eye and the glazing, seen through the glazing, is dropped
    // from copies of those meshes (the bundle meshes stay as they are). From outside the glazing now shows the cockpit behind it
    // instead of grey skin; the rest of the exterior is unchanged. The damage and livery code assign the skin new meshes
    // (holes, paint channel); a keeper cuts each new mesh the same way.
    internal static class CourierWindscreen
    {
        // Only above the horizon (the glareshield in front of the lower glazing stays) and only the front windscreen: opening the
        // side windows too left the left wall's panel edges and the pillar looking broken (owner, 28/11/2026, print of the left
        // side: "essas partes laterais ficaram estranhas D+"); the side windows stay as in 0.2.2.
        private const float Margin = .03f, Reach = 6f, Cell = 1f, MinElevation = 2f, MaxAzimuth = 50f;
        private static readonly Dictionary<Mesh, Mesh> Cut = new Dictionary<Mesh, Mesh>();
        private static readonly HashSet<Mesh> Done = new HashSet<Mesh>();

        internal static void Apply(Aircraft aircraft, Vector3 eyeLocal)
        {
            var root = aircraft.transform;
            if (root.GetComponent<Keeper>() != null) return;
            var renderers = new List<MeshRenderer>(aircraft.GetComponentsInChildren<MeshRenderer>(true));
            if (aircraft.partLookup != null)
                foreach (var part in aircraft.partLookup) if (part != null) renderers.AddRange(part.GetComponentsInChildren<MeshRenderer>(true));
            MeshRenderer glazing = null;
            foreach (var r in renderers) if (r != null && r.name == "SHGT_GlazingInterior") { glazing = r; break; }
            var glassMesh = glazing?.GetComponent<MeshFilter>()?.sharedMesh;
            if (glassMesh == null || !glassMesh.isReadable) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier windscreen: glazing not found; unchanged."); return; }
            var glass = new Glass(glassMesh, glazing.transform, root, eyeLocal);
            var eye = root.TransformPoint(eyeLocal);

            var keeper = root.gameObject.AddComponent<Keeper>();
            keeper.Init(root, glass, eyeLocal);
            int dropped = 0; var seen = new HashSet<MeshRenderer>();
            foreach (var r in renderers)
            {
                if (r == null || !seen.Add(r) || r.name.StartsWith("SHGT_", StringComparison.Ordinal) || Glazing(r)) continue;
                if ((r.bounds.ClosestPoint(eye) - eye).sqrMagnitude > Reach * Reach) continue;
                var filter = r.GetComponent<MeshFilter>(); var source = filter?.sharedMesh;
                if (source == null || !source.isReadable) continue;
                var mesh = Carved(source, filter.transform, root, glass, Cabin(r));
                if (mesh == null) continue; // nothing of it in front of the glazing
                dropped += (int)(TriangleCount(mesh) - TriangleCount(source));
                filter.sharedMesh = mesh; keeper.Watch(filter);
            }
            // The nose's internal frames (InternalPaint under NATIVE_LocalFrame_Nose_*) have GPU-only meshes, so they cannot be cut;
            // seen from the pilot's seat their pale ribs now stand in front of the opened glazing (owner, 28/11/2026: "isso aq ficou
            // estranho", flight-ws-who16-20261128-142641). They are skipped only by cameras at the pilot's seat; outside views and
            // damage holes still show them.
            int frames = 0;
            foreach (var r in seen)
            {
                if (r == null || r.transform.parent == null || !r.transform.parent.name.StartsWith("NATIVE_LocalFrame_Nose", StringComparison.Ordinal)) continue;
                var source = r.GetComponent<MeshFilter>()?.sharedMesh;
                if (source == null || source.isReadable || !Painted(r, "InternalPaint")) continue;
                SeatView.Hide(r, root, eyeLocal); frames++;
            }
            // The crew ejection hatches above the rear seats showed as dotted pale outlines on the black ceiling: their thin rim faces
            // turn up or sideways and catch the sky's ambient light (flight-ws-flat11-20261128-172306 ws-gm120_p15, picked as
            // SHGT_Eject_FlightEngineer/Loadmaster in flight-ws-pick2-20261129-002942). Every vertex of their cabin-side materials
            // takes the panel's own normal (the large faces turned to the eye); the painted outer face keeps its normals
            // (probe test flight-ws-backing-20261129-003959). Something restores the bundle mesh after spawn (flight-ws-pick3:
            // Detail_135_UV1 again), so the keeper puts the flat copy back whenever that happens.
            int hatches = 0;
            foreach (var r in seen)
            {
                if (r == null || !r.name.StartsWith("SHGT_Eject_", StringComparison.Ordinal)) continue;
                var filter = r.GetComponent<MeshFilter>(); if (filter == null) continue;
                if (Hatch(filter, eye)) hatches++;
                keeper.WatchHatch(filter);
            }
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier windscreen: {keeper.Count} cockpit meshes opened, triangles {dropped:+#;-#;0} (clipped on the glass edge); {frames} nose frame meshes hidden from the pilot's seat; {hatches} ceiling hatches shaded flat.");
        }

        private static readonly Dictionary<Mesh, Mesh> Hatches = new Dictionary<Mesh, Mesh>();
        private static readonly HashSet<Mesh> Flat = new HashSet<Mesh>();

        private static bool Hatch(MeshFilter filter, Vector3 eye)
        {
            var source = filter.sharedMesh;
            if (source == null || Flat.Contains(source)) return source != null;
            if (!Hatches.TryGetValue(source, out var flat))
            {
                Hatches[source] = flat = source.isReadable ? CabinSideFlat(source, filter.transform, filter.GetComponent<Renderer>().sharedMaterials, eye) : null;
                if (flat != null) Flat.Add(flat);
            }
            if (flat == null) return false;
            filter.sharedMesh = flat; return true;
        }

        // The rim vertices shared by the cabin side and the paint kept the paint's sideways normals, and the paint faces turned
        // to the cabin stayed white: a bright tip at the end of the hatch outline (215 on a 30 ceiling, flight-ws-cab5-20261129-
        // 011438 ws-gm090_p45/gp090_p45; ID render flight-ws-id5-20261129-011819: Detail_135_UV1). The cabin side now uses its
        // own copies of those vertices, and paint faces turned to the eye move to the dark trim with the panel's normal.
        private const float HatchOverlap = .02f;

        private static Mesh CabinSideFlat(Mesh source, Transform t, Material[] materials, Vector3 eye)
        {
            var v = source.vertices; var normals = source.normals;
            if (normals == null || normals.Length != v.Length) return null;
            var e = t.InverseTransformPoint(eye); var sum = Vector3.zero;
            var painted = new bool[v.Length]; var cabin = new bool[v.Length]; int trim = -1;
            var isPaint = new bool[source.subMeshCount];
            for (int s = 0; s < source.subMeshCount; s++)
            {
                if (s < materials.Length && materials[s] != null && trim < 0 && materials[s].name.IndexOf("DarkTrim", StringComparison.Ordinal) >= 0) trim = s;
                if (source.GetTopology(s) != MeshTopology.Triangles) continue;
                bool paint = isPaint[s] = s < materials.Length && materials[s] != null && materials[s].name.StartsWith("Paint", StringComparison.Ordinal);
                var tri = source.GetTriangles(s);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    var flags = paint ? painted : cabin;
                    flags[tri[i]] = flags[tri[i + 1]] = flags[tri[i + 2]] = true;
                    if (paint) continue;
                    var a = v[tri[i]]; var n = Vector3.Cross(v[tri[i + 1]] - a, v[tri[i + 2]] - a);
                    float area = Vector3.Cross(t.TransformVector(v[tri[i + 1]] - a), t.TransformVector(v[tri[i + 2]] - a)).magnitude * .5f;
                    if (area > .005f && Vector3.Dot(n, e - a) > 0f) sum += n.normalized * area;
                }
            }
            if (sum == Vector3.zero) return null;
            var flat = sum.normalized;
            var pos = new List<Vector3>(v); var nrm = new List<Vector3>(normals);
            // The seam around the hatch showed a sliver of the baked cabin batch behind it, lit white (InteriorBatch_8_1/9_1 in
            // the ID render flight-ws-id5-20261129-011819; baked and unreadable, so it cannot be reshaded). The cabin side grows
            // by HatchOverlap in its own plane so its edge tucks under the ceiling and covers the seam; the paint is untouched.
            var centre = Vector3.zero; int cn = 0; float reach = 0f;
            for (int i = 0; i < v.Length; i++) if (cabin[i] && !painted[i]) { centre += v[i]; cn++; }
            if (cn > 0)
            {
                centre /= cn;
                for (int i = 0; i < v.Length; i++) if (cabin[i] && !painted[i]) { var d = v[i] - centre; reach = Mathf.Max(reach, t.TransformVector(d - Vector3.Dot(d, flat) * flat).magnitude); }
                if (reach > .1f)
                {
                    float k = HatchOverlap / reach;
                    for (int i = 0; i < v.Length; i++) if (cabin[i] && !painted[i]) { var d = v[i] - centre; pos[i] = v[i] + (d - Vector3.Dot(d, flat) * flat) * k; }
                }
            }
            var tan = new List<Vector4>(); source.GetTangents(tan); var col = new List<Color>(); source.GetColors(col);
            var uv = new List<Vector4>[4]; for (int k = 0; k < 4; k++) { uv[k] = new List<Vector4>(); source.GetUVs(k, uv[k]); }
            var copies = new Dictionary<int, int>(); int changed = 0, moved = 0;
            int Own(int i)
            {
                if (!painted[i]) { if (nrm[i] != flat) { nrm[i] = flat; changed++; } return i; }
                if (copies.TryGetValue(i, out var c)) return c;
                c = pos.Count; pos.Add(pos[i]); nrm.Add(flat);
                if (tan.Count > 0) tan.Add(tan[i]);
                if (col.Count > 0) col.Add(col[i]);
                for (int k = 0; k < 4; k++) if (uv[k].Count > 0) uv[k].Add(uv[k][i]);
                changed++; return copies[i] = c;
            }
            var subs = new List<int>[source.subMeshCount];
            for (int s = 0; s < source.subMeshCount; s++) subs[s] = new List<int>();
            for (int s = 0; s < source.subMeshCount; s++)
            {
                if (source.GetTopology(s) != MeshTopology.Triangles) { subs[s].AddRange(source.GetIndices(s)); continue; }
                var tri = source.GetTriangles(s);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                    if (!isPaint[s]) { subs[s].Add(Own(a)); subs[s].Add(Own(b)); subs[s].Add(Own(c)); continue; }
                    var n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                    if (trim >= 0 && Vector3.Dot(n, e - v[a]) > 0f) { subs[trim].Add(Own(a)); subs[trim].Add(Own(b)); subs[trim].Add(Own(c)); moved++; continue; }
                    subs[s].Add(a); subs[s].Add(b); subs[s].Add(c);
                }
            }
            if (changed == 0 && moved == 0) return null;
            var mesh = UnityEngine.Object.Instantiate(source); mesh.name = source.name + " (cabin side flat)";
            mesh.indexFormat = pos.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : mesh.indexFormat;
            mesh.SetVertices(pos); mesh.SetNormals(nrm);
            if (tan.Count == pos.Count) mesh.SetTangents(tan);
            if (col.Count == pos.Count) mesh.SetColors(col);
            for (int k = 0; k < 4; k++) if (uv[k].Count == pos.Count) mesh.SetUVs(k, uv[k]);
            for (int s = 0; s < source.subMeshCount; s++) mesh.SetIndices(subs[s].ToArray(), source.GetTopology(s), s, false);
            mesh.RecalculateBounds();
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier windscreen: hatch {source.name}: {changed} cabin-side vertices flat ({copies.Count} split from the paint), {moved} paint faces turned to the cabin moved to {(trim >= 0 ? materials[trim].name : "-")}; cabin side widened {HatchOverlap * 100f:0.#} cm over {reach:0.00} m.");
            return mesh;
        }

        private static bool Painted(Renderer r, string material)
        {
            foreach (var m in r.sharedMaterials) if (m != null && m.name.StartsWith(material, StringComparison.Ordinal)) return true;
            return false;
        }

        // Per camera: renderers registered here are left out of any camera within SeatRadius of the pilot's eye, and put back
        // right after that camera renders, so their own enabled/forceRenderingOff state (damage, distance culling) is untouched.
        private static class SeatView
        {
            private const float SeatRadius = 3f;
            private static readonly List<(Renderer r, Transform root, Vector3 eye)> Entries = new List<(Renderer, Transform, Vector3)>();
            private static readonly List<Renderer> Off = new List<Renderer>();
            private static bool hooked;

            internal static void Hide(Renderer r, Transform root, Vector3 eye) { Entries.Add((r, root, eye)); Hook(); }

            private static void Hook()
            {
                if (hooked) return;
                hooked = true;
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += Begin;
                UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += End;
            }

            private static void Begin(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
            {
                Restore();
                if (camera == null) return;
                var at = camera.transform.position;
                for (int i = Entries.Count - 1; i >= 0; i--)
                {
                    var (r, root, eye) = Entries[i];
                    if (r == null || root == null) { Entries.RemoveAt(i); continue; }
                    if (r.forceRenderingOff || (at - root.TransformPoint(eye)).sqrMagnitude > SeatRadius * SeatRadius) continue;
                    r.forceRenderingOff = true; Off.Add(r);
                }
            }

            private static void End(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera) => Restore();

            private static void Restore()
            {
                foreach (var r in Off) if (r != null) r.forceRenderingOff = false;
                Off.Clear();
            }
        }

        private static bool Glazing(Renderer r)
        {
            foreach (var m in r.sharedMaterials) if (m != null && m.name.StartsWith("CockpitGlass", StringComparison.Ordinal)) return true;
            return false;
        }

        // Only the cabin's own panels get the rail dimming: the nose skin runs through the same box (native audit, 28/11/2026:
        // "Livery restored another detail level: CURRENT_NATIVE_SURFACE_40" when the skin got the extra submesh too). Matched
        // by object name: the panels' "(cabin grey)" material names are given later than this cut.
        private static bool Cabin(Renderer r) => r != null && r.name.StartsWith("GE87 Interior | Cabin", StringComparison.Ordinal);

        private static long TriangleCount(Mesh m) { long n = 0; for (int s = 0; s < m.subMeshCount; s++) n += m.GetIndexCount(s) / 3; return n; }

        // The cut copy of a mesh (cached), the mesh itself when it is already a cut one, or null when nothing of it is in the way.
        // Triangles that cross the edge of the glazing are clipped on it (crossing found by bisection on the line-of-sight test),
        // so the opening follows the glass instead of the triangle edges, and the skin keeps no hole beyond the glass.
        private static Mesh Carved(Mesh source, Transform t, Transform root, Glass glass, bool cabin)
        {
            if (Done.Contains(source)) return source;
            if (Cut.TryGetValue(source, out var cached)) return cached;
            if (Cut.Count > 512) { Cut.Clear(); Done.RemoveWhere(m => m == null); }
            Mesh mesh = null;
            if (source.isReadable && source.blendShapeCount == 0 && source.bindposes.Length == 0)
                mesh = new Clipper(source, t, root, glass, cabin).Run();
            if (mesh != null) Done.Add(mesh);
            Cut[source] = mesh;
            return mesh;
        }

        private sealed class Clipper
        {
            private readonly Mesh source; private readonly Glass glass; private readonly Matrix4x4 toRoot; private readonly bool cabin;
            private readonly List<Vector3> pos = new List<Vector3>(), nrm = new List<Vector3>();
            private readonly List<Vector4> tan = new List<Vector4>(); private readonly List<Color> col = new List<Color>();
            private readonly List<Vector4>[] uv = new List<Vector4>[4];
            private readonly List<sbyte> front = new List<sbyte>();
            private readonly Dictionary<long, int> crossings = new Dictionary<long, int>();

            internal Clipper(Mesh source, Transform t, Transform root, Glass glass, bool cabin)
            {
                this.source = source; this.glass = glass; this.cabin = cabin; toRoot = root.worldToLocalMatrix * t.localToWorldMatrix;
                source.GetVertices(pos); source.GetNormals(nrm); source.GetTangents(tan); source.GetColors(col);
                for (int k = 0; k < 4; k++) { uv[k] = new List<Vector4>(); source.GetUVs(k, uv[k]); }
                for (int i = 0; i < pos.Count; i++) front.Add(-1);
            }

            private bool Front(int i) { if (front[i] < 0) front[i] = (sbyte)(glass.InFront(toRoot.MultiplyPoint3x4(pos[i])) ? 1 : 0); return front[i] == 1; }

            // Pale tabs on the upper side rail beside the pilot (owner print, 28/11/2026: "ainda consigo perceber essas coisas
            // aqui"). Found by hiding one renderer, then one submesh, at a time (flight-ws-rail-sub-20261128-155133: the cabin's
            // "cabin grey" submeshes 8 and 10) and listing the triangles under the pale pixels (flight-ws-rail-tri-20261128-155230):
            // dozens of 0.4-190 cm² triangles at x -3.4..-3.8, y 8.8-9.0, z 27.1-27.7, 3.5 m to the side of the eye, mostly facing
            // up into the light. They are also the wall in front of the side window: dropping them opened a jagged hole to the
            // outside (flight-ws-trim-20261128-155352). A darker matte copy of their material still left their relief readable
            // (owner, 28/11/2026, print of flight-ws-dim4-20261128-160129: "continuou sem mudar quase nada"). So the tabs (small
            // faces turned up or down) get the look of the rail's other faces around them (side faces, in a slightly larger box):
            // their own vertices with the area-weighted normal of those faces (turned to the cabin), the submesh/material holding
            // most of them, and the UVs of a vertex of the largest one, i.e. the rail's own colour from the texture. Normal or
            // material alone changed nothing (flight-ws-flat2/3-20261128-1655); every face in the box is small, so "large faces"
            // gave no reference (flight-ws-flat5-20261128-165822). Same box mirrored on the other side.
            private const float DimArea = .025f;
            private static readonly Bounds DimBox = new Bounds(new Vector3(3.65f, 8.89f, 27.4f), new Vector3(.6f, .38f, .9f));

            private static readonly Bounds RailBox = new Bounds(DimBox.center, DimBox.size + new Vector3(.4f, .3f, 1.2f));

            private bool InBox(int a, int b, int c, out int side, out Vector3 n) => InBox(a, b, c, DimBox, out side, out n);

            private bool InBox(int a, int b, int c, Bounds box, out int side, out Vector3 n)
            {
                Vector3 pa = toRoot.MultiplyPoint3x4(pos[a]), pb = toRoot.MultiplyPoint3x4(pos[b]), pc = toRoot.MultiplyPoint3x4(pos[c]);
                var m = (pa + pb + pc) / 3f; side = m.x < 0f ? 0 : 1; m.x = Mathf.Abs(m.x);
                n = Vector3.Cross(pb - pa, pc - pa);
                return box.Contains(m);
            }

            // Small faces that do not face the cabin: the tabs tilted up or down, and the forward-facing sliver that showed as a dark
            // blue spike on the rail (cabin grey sub 8 tri 776, n=(.24,-.01,.97), flight-ws-pick-20261128-172154). The rail faces
            // themselves face the centreline (|n.x| near 1) and stay as they are.
            private static bool Tab(Vector3 n)
            {
                float len = n.magnitude, area = len * .5f;
                return area > 0f && area < DimArea && (Mathf.Abs(n.y) > .25f * len || Mathf.Abs(n.z) > .5f * len);
            }

            private bool Dim(int a, int b, int c, out int side) => InBox(a, b, c, out side, out var n) && Tab(n);

            // Per side (0: x < 0, 1: x > 0), the area-weighted normal of the rail's other faces in the box, turned to the
            // centreline, in mesh space; zero when there are none.
            private readonly int[] railSub = { -1, -1 }, railVertex = { -1, -1 };

            private Vector3[] RailNormals()
            {
                var sum = new Vector3[2]; var biggest = new float[2]; var area = new Dictionary<int, float>[2] { new Dictionary<int, float>(), new Dictionary<int, float>() };
                for (int s = 0; s < source.subMeshCount; s++)
                {
                    if (source.GetTopology(s) != MeshTopology.Triangles) continue;
                    var tri = source.GetTriangles(s);
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        // reference faces from a slightly larger box: inside the box itself every face is small
                        if (!InBox(tri[i], tri[i + 1], tri[i + 2], RailBox, out var side, out var n) || Tab(n)) continue;
                        if ((side == 0 ? n.x : -n.x) < 0f) n = -n;
                        refs[side].Add(new Vector3Int(tri[i], tri[i + 1], s)); refs[side].Add(new Vector3Int(tri[i + 2], -1, s));
                        sum[side] += n; var cm = (pos[tri[i]] + pos[tri[i + 1]] + pos[tri[i + 2]]) / 3f; centre[side] += cm * n.magnitude; weight[side] += n.magnitude;
                        area[side].TryGetValue(s, out var got); area[side][s] = got + n.magnitude;
                        if (railVertex[side] < 0 || n.magnitude > biggest[side]) { biggest[side] = n.magnitude; railVertex[side] = tri[i]; }
                    }
                }
                // the submesh (material) holding most of the rail's large faces on each side: the tabs are drawn with it
                for (int k = 0; k < 2; k++) { float best = 0f; foreach (var e in area[k]) if (e.Value > best) { best = e.Value; railSub[k] = e.Key; } }
                var toMesh = toRoot.inverse;
                for (int k = 0; k < 2; k++) sum[k] = sum[k] == Vector3.zero ? Vector3.zero : toMesh.MultiplyVector(sum[k]).normalized;
                for (int k = 0; k < 2; k++) if (weight[k] > 0f) centre[k] /= weight[k];
                // the rail's own vertices (its main material only) that each tab vertex borrows its surface from
                for (int k = 0; k < 2; k++)
                    foreach (var e in refs[k])
                    {
                        if (e.z != railSub[k]) continue;
                        near[k].Add(e.x); if (e.y >= 0) near[k].Add(e.y);
                    }
                return sum;
            }

            // A copy of vertex i with another normal (the tab's own vertices are shared with nothing else that way).
            private readonly Vector3[] centre = new Vector3[2]; private readonly float[] weight = new float[2];
            private readonly List<Vector3Int>[] refs = { new List<Vector3Int>(), new List<Vector3Int>() };
            private readonly List<int>[] near = { new List<int>(), new List<int>() };

            // The closest rail vertex to p: the rail is curved, so one mean plane and normal left the flattened tabs as a lighter,
            // stair-edged patch (flight-ws-flat8-20261128-170250). Each tab vertex takes the local surface, normal and UV instead.
            private int Nearest(Vector3 p, int side)
            {
                int best = -1; float d = float.MaxValue;
                foreach (var v in near[side]) { float e = (pos[v] - p).sqrMagnitude; if (e < d) { d = e; best = v; } }
                return best;
            }

            // ...and laid onto the rail's mean plane (mesh space), so they sit in the rail's shadow instead of catching the sun
            // above it (normal, material and UVs alone left them lighter than the shaded rail, flight-ws-flat6-20261128-165932).
            private const float CeilingRise = .9f, CeilingReach = 6f;
            private readonly Dictionary<int, float> ceilingWeight = new Dictionary<int, float>();
            internal readonly int[] CeilingBins = new int[5];

            private static float Step(float e0, float e1, float x) { x = Mathf.Clamp01((x - e0) / (e1 - e0)); return x * x * (3f - 2f * x); }

            // How far vertex i's normal is turned toward the eye and down: zero below the ceiling, beyond CeilingReach and for
            // normals that already face the cabin, so the change fades out instead of ending on a triangle edge. A per-triangle
            // cut-off left a saw-toothed boundary across the ceiling and darkened the broad panels it caught
            // (flight-ws-cab4-20261129-011049 ws-gm090_p15). Starting the ramp lower (.3 m) reshaded the belly and walls and
            // left the front rod's grey end dot as it was (flight-ws-cab8-20261129-012540), so it starts at .6 m.
            private float CeilingWeight(int i)
            {
                if (nrm.Count == 0) return 0f;
                if (ceilingWeight.TryGetValue(i, out var w)) return w;
                var p = toRoot.MultiplyPoint3x4(pos[i]); var e = glass.Eye;
                float zone = Step(e.y + CeilingRise - .3f, e.y + CeilingRise + .1f, p.y) * (1f - Step(CeilingReach - 1.5f, CeilingReach, (p - e).magnitude));
                w = 0f;
                if (zone > 0f)
                {
                    var t = ((e - p).normalized + Vector3.down).normalized; float a = Vector3.Dot(toRoot.MultiplyVector(nrm[i]).normalized, t);
                    CeilingBins[a < -.5f ? 0 : a < 0f ? 1 : a < .35f ? 2 : a < .75f ? 3 : 4]++;
                    w = zone * (1f - Step(.35f, .75f, a));
                }
                return ceilingWeight[i] = w;
            }

            private bool Ceiling(int a, int b, int c) => CeilingWeight(a) > 0f || CeilingWeight(b) > 0f || CeilingWeight(c) > 0f;

            // A copy of vertex i turned by its CeilingWeight toward the eye and down (one per source vertex, shared by the
            // ceiling triangles that use it); a zero weight copies the normal unchanged, so the neighbours still match.
            private int Lowered(int i, Vector3 down, Dictionary<int, int> shared)
            {
                if (nrm.Count == 0) return i;
                if (shared.TryGetValue(i, out var n)) return n;
                var h = ((toRoot.inverse.MultiplyPoint3x4(glass.Eye) - pos[i]).normalized + down).normalized;
                var turned = Vector3.Lerp(nrm[i].normalized, h, CeilingWeight(i));
                n = pos.Count; pos.Add(pos[i]); nrm.Add(turned.sqrMagnitude > 1e-4f ? turned.normalized : h);
                if (tan.Count > 0) tan.Add(tan[i]);
                if (col.Count > 0) col.Add(col[i]);
                for (int k = 0; k < 4; k++) if (uv[k].Count > 0) uv[k].Add(uv[k][i]);
                front.Add(0);
                return shared[i] = n;
            }

            private int Copy(int i, Vector3 normal, int uvFrom, int side)
            {
                int t = uvFrom >= 0 ? uvFrom : i;
                int n = pos.Count; var p = pos[i]; var o = centre[side];
                int m = Nearest(p, side);
                if (m >= 0)
                {
                    t = m; o = pos[m];
                    if (nrm.Count > 0 && nrm[m] != Vector3.zero) normal = Vector3.Dot(nrm[m], normal) < 0f ? -nrm[m].normalized : nrm[m].normalized;
                }
                p -= Vector3.Dot(p - o, normal) * normal; pos.Add(p);
                if (nrm.Count > 0) nrm.Add(normal);
                if (tan.Count > 0) tan.Add(tan[i]);
                if (col.Count > 0) col.Add(col[i]);
                for (int k = 0; k < 4; k++) if (uv[k].Count > 0) uv[k].Add(uv[k][t]);
                front.Add(0);
                return n;
            }

            // A new vertex on edge i->j (i kept, j in front) where the line of sight leaves the glazing.
            private int Cross(int i, int j)
            {
                long key = ((long)i << 32) | (uint)j;
                if (crossings.TryGetValue(key, out var n)) return n;
                Vector3 a = toRoot.MultiplyPoint3x4(pos[i]), b = toRoot.MultiplyPoint3x4(pos[j]); float lo = 0f, hi = 1f;
                for (int k = 0; k < 12; k++) { float m = (lo + hi) * .5f; if (glass.InFront(Vector3.Lerp(a, b, m))) hi = m; else lo = m; }
                float f = lo; n = pos.Count;
                pos.Add(Vector3.Lerp(pos[i], pos[j], f));
                if (nrm.Count > 0) nrm.Add(Vector3.Lerp(nrm[i], nrm[j], f).normalized);
                if (tan.Count > 0) { var tv = Vector4.Lerp(tan[i], tan[j], f); var d = new Vector3(tv.x, tv.y, tv.z).normalized; tan.Add(new Vector4(d.x, d.y, d.z, tan[i].w)); }
                if (col.Count > 0) col.Add(Color.Lerp(col[i], col[j], f));
                for (int k = 0; k < 4; k++) if (uv[k].Count > 0) uv[k].Add(Vector4.Lerp(uv[k][i], uv[k][j], f));
                front.Add(0);
                crossings[key] = n; crossings[((long)j << 32) | (uint)i] = n;
                return n;
            }

            internal Mesh Run()
            {
                var subs = new List<int[]>(); bool changed = false; var poly = new List<int>(4); int flattened = 0;
                // once only: a mesh another module rebuilt from an already flattened one keeps its tabs on the rail (flight-ws-flat9 re-flattened 128).
                var flat = cabin && source.name.IndexOf("(rail flattened)", StringComparison.Ordinal) < 0 ? RailNormals() : null; var moved = new List<int>[2] { new List<int>(), new List<int>() };
                // The cabin ceiling's thin panel edges, rods and lips turned sideways caught the sky's ambient light and drew pale
                // dashed lines on the black ceiling (flight-ws-cab2-20261129-005319 ws-gm090_p15; ID render flight-ws-id2: the
                // cabin mesh, 200+ px per view). Above CeilingRise over the eye the cabin normals that face away from the cabin are
                // turned toward halfway between the eye and straight down, on copies of the vertices; positions and UVs stay, so
                // nothing opens. Straight down took the ground's green ambient and turned the lighter ceiling rods olive
                // (flight-ws-cab3b-20261129-010356).
                bool ceiling = cabin && source.name.IndexOf("(ceiling)", StringComparison.Ordinal) < 0; int lowered = 0;
                var down = toRoot.inverse.MultiplyVector(Vector3.down).normalized; var shared = new Dictionary<int, int>();
                for (int s = 0; s < source.subMeshCount; s++)
                {
                    if (source.GetTopology(s) != MeshTopology.Triangles) { subs.Add(source.GetIndices(s)); continue; }
                    var tri = source.GetTriangles(s); var kept = new List<int>(tri.Length);
                    for (int i = 0; i < tri.Length; i += 3)
                    {
                        int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                        if (flat != null && Dim(a, b, c, out var side) && flat[side] != Vector3.zero)
                        { var into = railSub[side] >= 0 ? moved[side] : kept; int uvFrom = railVertex[side]; int ca = Copy(a, flat[side], uvFrom, side), cb = Copy(b, flat[side], uvFrom, side), cc = Copy(c, flat[side], uvFrom, side);
                          // Two-sided material: a back-wound copy would be shaded with the flipped normal and lit like the sun side
                          // (flight-ws-flat7-20261128-170052), so every copy is wound to face the cabin like the rail.
                          if (Vector3.Dot(Vector3.Cross(pos[cb] - pos[ca], pos[cc] - pos[ca]), flat[side]) < 0f) { int s0 = cb; cb = cc; cc = s0; }
                          into.Add(ca); into.Add(cb); into.Add(cc); flattened++; changed = true; continue; }
                        bool fa = Front(a), fb = Front(b), fc = Front(c);
                        if (!fa && !fb && !fc && ceiling && Ceiling(a, b, c))
                        { kept.Add(Lowered(a, down, shared)); kept.Add(Lowered(b, down, shared)); kept.Add(Lowered(c, down, shared)); lowered++; changed = true; continue; }
                        if (!fa && !fb && !fc) { kept.Add(a); kept.Add(b); kept.Add(c); continue; }
                        changed = true;
                        if (fa && fb && fc) continue;
                        // Sutherland-Hodgman against "not in front of the glazing"
                        poly.Clear(); int[] r = { a, b, c }; bool[] fr = { fa, fb, fc };
                        for (int k = 0; k < 3; k++)
                        {
                            int p = r[k], q = r[(k + 1) % 3]; bool fp = fr[k], fq = fr[(k + 1) % 3];
                            if (!fp) poly.Add(p);
                            if (fp != fq) poly.Add(fp ? Cross(q, p) : Cross(p, q));
                        }
                        for (int k = 1; k + 1 < poly.Count; k++) { kept.Add(poly[0]); kept.Add(poly[k]); kept.Add(poly[k + 1]); }
                    }
                    subs.Add(kept.ToArray());
                }
                if (!changed) return null;
                for (int k = 0; k < 2; k++)
                    if (railSub[k] >= 0 && moved[k].Count > 0) { var l = new List<int>(subs[railSub[k]]); l.AddRange(moved[k]); subs[railSub[k]] = l.ToArray(); }
                if (flattened > 0) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier windscreen: {source.name}: {flattened} rail detail triangles take the rail's shading (submesh {railSub[0]}/{railSub[1]}).");
                if (lowered > 0) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier windscreen: {source.name}: {lowered} ceiling triangles shaded facing down (normals vs cabin: {string.Join("/", CeilingBins)}).");
                var mesh = new Mesh { name = source.name + " (windscreen)" + (flattened > 0 ? " (rail flattened)" : "") + (lowered > 0 ? " (ceiling)" : ""), indexFormat = pos.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                mesh.SetVertices(pos);
                if (nrm.Count == pos.Count) mesh.SetNormals(nrm);
                if (tan.Count == pos.Count) mesh.SetTangents(tan);
                if (col.Count == pos.Count) mesh.SetColors(col);
                for (int k = 0; k < 4; k++) if (uv[k].Count == pos.Count) mesh.SetUVs(k, uv[k]);
                mesh.subMeshCount = subs.Count;
                for (int s = 0; s < subs.Count; s++) mesh.SetIndices(subs[s], source.GetTopology(s), s, false);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        // Re-cuts a watched mesh whenever other code assigns a new one (damage holes, livery channel).
        private sealed class Keeper : MonoBehaviour
        {
            private readonly List<MeshFilter> filters = new List<MeshFilter>();
            private readonly Dictionary<MeshFilter, Mesh> last = new Dictionary<MeshFilter, Mesh>();
            private readonly List<MeshFilter> hatches = new List<MeshFilter>();
            private Transform root; private Glass glass; private Vector3 eyeLocal;
            internal int Count => filters.Count;
            internal void Init(Transform root, Glass glass, Vector3 eyeLocal) { this.root = root; this.glass = glass; this.eyeLocal = eyeLocal; }
            internal void WatchHatch(MeshFilter f) => hatches.Add(f);
            internal void Watch(MeshFilter f) { filters.Add(f); last[f] = f.sharedMesh; }
            private void LateUpdate()
            {
                for (int i = 0; i < filters.Count; i++)
                {
                    var f = filters[i]; if (f == null) continue;
                    var m = f.sharedMesh; if (m == null) continue;
                    if (m == last[f]) continue;
                    try { var cut = Carved(m, f.transform, root, glass, Cabin(f.GetComponent<Renderer>())); if (cut != null && cut != m) f.sharedMesh = cut; }
                    catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier windscreen: " + e.Message); }
                    last[f] = f.sharedMesh;
                }
                foreach (var h in hatches)
                    if (h != null && h.sharedMesh != null && !Flat.Contains(h.sharedMesh))
                        try { Hatch(h, root.TransformPoint(eyeLocal)); }
                        catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier hatch: " + e.Message); }
            }
        }

        // The glazing in aircraft space, as seen from the eye: triangles bucketed by azimuth/elevation cell for the ray test.
        private sealed class Glass
        {
            private readonly Vector3 eye; private readonly Vector3[] p; private readonly int[] tri;
            internal Vector3 Eye => eye;
            private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();

            internal Glass(Mesh mesh, Transform t, Transform root, Vector3 eye)
            {
                this.eye = eye; var v = mesh.vertices; p = new Vector3[v.Length];
                for (int i = 0; i < v.Length; i++) p[i] = root.InverseTransformPoint(t.TransformPoint(v[i]));
                tri = mesh.triangles;
                for (int i = 0; i < tri.Length; i += 3)
                {
                    float az0 = float.MaxValue, az1 = float.MinValue, el0 = float.MaxValue, el1 = float.MinValue;
                    for (int k = 0; k < 3; k++) { Angles(p[tri[i + k]], out var az, out var el); az0 = Mathf.Min(az0, az); az1 = Mathf.Max(az1, az); el0 = Mathf.Min(el0, el); el1 = Mathf.Max(el1, el); }
                    if (az1 - az0 > 180f) continue; // straddles straight back; the glazing does not
                    for (int x = Mathf.FloorToInt(az0 / Cell); x <= Mathf.FloorToInt(az1 / Cell); x++)
                        for (int y = Mathf.FloorToInt(el0 / Cell); y <= Mathf.FloorToInt(el1 / Cell); y++)
                        {
                            long key = Key(x, y);
                            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<int>();
                            list.Add(i);
                        }
                }
            }

            private static long Key(int x, int y) => ((long)x << 32) ^ (uint)y;

            private void Angles(Vector3 local, out float az, out float el)
            {
                var d = local - eye; az = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; el = Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            }

            // Upper edge of the opening, per whole degree of azimuth (index az + MaxAzimuth). Following the glazing's own top edge
            // left steps and ledges where its panels meet and a vertical cut at the side limit, with a beak where that cut met the
            // ceiling (owner, 28/11/2026: "ainda tem diversas superficies q ficaram esquisitas"; flight-ws-grid-20261128-151003).
            // The edge is now the glazing's top eroded over +/-Erode degrees and averaged over +/-Smooth degrees, so it never rises
            // above the glass, then eased down from RampFrom degrees to SideTop at the side limit, which is where the cabin's
            // own window slit ends at that azimuth (4.6 degrees, read off ws-gp000_p15 of flight-ws-grid2-20261128-153123, where an
            // 8-degree end still left a step), so the line runs on into it without a step.
            // RampFrom was 28; the owner chose 42 (29/11/2026, "Aplicar C") after flight-ws-glass42-20261129-022319: more sky at the
            // sides, no step. Following the glass all the way to the side limit (50) ended in a vertical notch
            // (flight-ws-glasstop-20261129-020830).
            private const int Erode = 6, Smooth = 5; private const float RampFrom = 42f, SideTop = 4.5f;
            private float[] cap;

            private bool Through(float az, float el)
            {
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(az / Cell), Mathf.FloorToInt(el / Cell)), out var list)) return false;
                float a = az * Mathf.Deg2Rad, e = el * Mathf.Deg2Rad; var dir = new Vector3(Mathf.Cos(e) * Mathf.Sin(a), Mathf.Sin(e), Mathf.Cos(e) * Mathf.Cos(a));
                foreach (var i in list) if (Hit(dir, p[tri[i]], p[tri[i + 1]], p[tri[i + 2]], out _)) return true;
                return false;
            }

            private void BuildCap()
            {
                int n = 2 * (int)MaxAzimuth + 1, w = Erode + Smooth; var top = new float[n + 2 * w];
                for (int k = 0; k < top.Length; k++)
                {
                    float az = k - w - MaxAzimuth, t = MinElevation;
                    for (float el = 30f; el > MinElevation; el -= .1f) if (Through(az, el)) { t = el; break; }
                    top[k] = t;
                }
                var eroded = new float[n + 2 * Smooth];
                for (int k = 0; k < eroded.Length; k++) { float m = float.MaxValue; for (int j = 0; j <= 2 * Erode; j++) m = Mathf.Min(m, top[k + j]); eroded[k] = m; }
                cap = new float[n];
                for (int k = 0; k < n; k++)
                {
                    float s = 0f; for (int j = 0; j <= 2 * Smooth; j++) s += eroded[k + j]; s /= 2 * Smooth + 1;
                    float side = Mathf.Abs(k - MaxAzimuth);
                    if (side > RampFrom) { float u = (side - RampFrom) / (MaxAzimuth - RampFrom); s = Mathf.Min(s, Mathf.Lerp(s, SideTop, u * u * (3f - 2f * u))); }
                    cap[k] = Mathf.Max(MinElevation, s);
                }
                CurrentAirframeDamagePlugin.Log.LogInfo($"Courier windscreen: opening top {cap[(int)MaxAzimuth]:0.0} deg ahead, {cap[(int)(MaxAzimuth + RampFrom)]:0.0} at {RampFrom:0}, {cap[n - 1]:0.0} at {MaxAzimuth:0}.");
            }

            private float Cap(float az)
            {
                float x = Mathf.Clamp(az + MaxAzimuth, 0f, cap.Length - 1.001f); int i = (int)x;
                return Mathf.Lerp(cap[i], cap[i + 1], x - i);
            }

            // True when the point (aircraft space) is above the horizon and nearer to the eye than the glazing on the same line of sight.
            internal bool InFront(Vector3 point)
            {
                var d = point - eye; float dist = d.magnitude; if (dist < 1e-3f) return false;
                Angles(point, out var az, out var el);
                if (el < MinElevation || Mathf.Abs(az) > MaxAzimuth) return false;
                if (cap == null) BuildCap();
                if (el > Cap(az)) return false;
                if (!cells.TryGetValue(Key(Mathf.FloorToInt(az / Cell), Mathf.FloorToInt(el / Cell)), out var list)) return false;
                var dir = d / dist;
                foreach (var i in list)
                    if (Hit(dir, p[tri[i]], p[tri[i + 1]], p[tri[i + 2]], out var t) && t > dist + Margin) return true;
                return false;
            }

            private bool Hit(Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
            {
                t = 0f; var e1 = b - a; var e2 = c - a; var h = Vector3.Cross(dir, e2); float det = Vector3.Dot(e1, h);
                if (Mathf.Abs(det) < 1e-9f) return false;
                float f = 1f / det; var s = eye - a; float u = f * Vector3.Dot(s, h); if (u < 0f || u > 1f) return false;
                var q = Vector3.Cross(s, e1); float w = f * Vector3.Dot(dir, q); if (w < 0f || u + w > 1f) return false;
                t = f * Vector3.Dot(e2, q); return t > 0f;
            }
        }
    }
}
