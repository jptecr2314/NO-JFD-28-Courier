using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    // Owner, 30/11/2026: the two lifts under the dorsal fighter were plain grey blocks ("todo esse design dele tá muito tosco,
    // dava pra fazer algo muito melhor"; "uma pintura/textura baseada na camuflagem da aeronave"). Each lift is now a small
    // hydraulic mechanism built at runtime (no bundle change):
    //   - a low lift well on the spine (dark rim around a recessed floor; lift1 showed a flat fairing in the spine's paint
    //     reading as a bright slab);
    //   - a three-stage telescopic ram (painted housing, two chrome stages with collars) and two side guide dampers;
    //   - a cross beam and two rubber pads that meet the fighter's belly, each pad at the belly height measured above it.
    // The painted parts wear the Courier's own paint (owner, 30/11/2026: "Do Courier"), sampled on the spine right under each
    // lift at the Courier's texel density; the fighter's livery is only the fallback when the spine paint cannot be read.
    // On the AAC-29, the heavy launcher uses the same livery slot and finish as its fighter cradles.
    // The beam group rises by the full lift; the middle stage by half of it, like a real telescopic jack.
    internal sealed class CourierDorsalLift
    {
        private GameObject root;
        private readonly List<Transform> beams = new List<Transform>(), middles = new List<Transform>();
        private readonly List<Material> owned = new List<Material>();
        private readonly List<Mesh> meshes = new List<Mesh>();

        internal Material FighterPaint { get; private set; }
        // true when at least one lift fell back to the fighter's livery (no readable Courier paint under it)
        internal bool UsesFighterPaint { get; private set; }

        // Courier-local frame: x right, y up, z forward. zs: lift stations; top: highest skin under the footprint (fallback).
        internal static CourierDorsalLift Build(Aircraft carrier, UnitPart under, GameObject model, float[] zs, float top, float bellyFallback, Vector3 fighterCentre, string report, bool heavy)
        {
            var lift = new CourierDorsalLift();
            Dictionary<Mesh, Mesh> readback = null;
#if AAC29_CARRIER
            if (heavy) readback = new Dictionary<Mesh, Mesh>();
#endif
            try { lift.Make(carrier, under, model, zs, top, bellyFallback, fighterCentre, report, readback); }
            catch (Exception e) { CurrentAirframeDamagePlugin.Log.LogWarning("Courier dorsal lift: " + e); lift.Destroy(); return null; }
            finally
            {
                if (readback != null)
                    foreach (var mesh in readback.Values)
                        if (mesh) Object.Destroy(mesh);
            }
            return lift;
        }

        private void Make(Aircraft carrier, UnitPart under, GameObject model, float[] zs, float top, float bellyFallback, Vector3 fighterCentre, string report, Dictionary<Mesh, Mesh> readback)
        {
            bool heavy = readback != null;
            var ct = carrier.transform;
            float widthScale = heavy ? 1.65f : 1f;
            float padHalfX = .42f * widthScale;
            float guideX = .60f * widthScale;
            float cylinderScale = heavy ? 1.24f : 1f;
            Vector2 CrossSection(float halfWidth, float halfLength) => new Vector2(halfWidth * widthScale, halfLength);
            string rootName = "Courier dorsal lifts";
#if AAC29_CARRIER
            if (heavy) rootName = "AAC-29 heavy aircraft launcher";
#endif
            root = new GameObject(rootName);
            root.transform.SetParent(under.transform, false);
            root.transform.SetPositionAndRotation(ct.position, ct.rotation);
            var ls = under.transform.lossyScale;
            root.transform.localScale = new Vector3(Inv(ls.x), Inv(ls.y), Inv(ls.z));

            var fighterRs = model.GetComponentsInChildren<MeshRenderer>(true).ToList();
            var carrierSurface = heavy ? carrier.GetComponentsInChildren<MeshRenderer>(false) : under.GetComponentsInChildren<MeshRenderer>(true);
            var courierRs = carrierSurface.Where(r => !r.transform.IsChildOf(model.transform) &&
                (!heavy || (r.enabled && r.GetComponentInParent<UnitPart>()?.parentUnit == carrier))).ToList();
            var mine = new HashSet<Collider>();
            foreach (var p in carrier.partLookup) if (p != null) foreach (var c in p.GetComponentsInChildren<Collider>(true)) mine.Add(c);

            Material baseUrp = courierRs.Select(r => r.sharedMaterial).FirstOrDefault(m => m != null && m.HasProperty("_BaseColor") && m.HasProperty("_Metallic"));
            Material chrome, metal, rubber, well;
#if AAC29_CARRIER
            var finish = heavy ? Aac29Meshes.CradleFinish() : default;
            if (heavy)
            {
                chrome = finish.Chrome;
                metal = well = finish.Hardware;
                rubber = finish.Pads;
            }
            else
#endif
            {
                chrome = Plain(baseUrp, new Color(.86f, .88f, .91f), .85f, .8f, "Courier lift chrome");
                metal = Plain(baseUrp, new Color(.20f, .21f, .22f), .7f, .5f, "Courier lift collar");
                rubber = Plain(baseUrp, new Color(.055f, .055f, .06f), 0f, .22f, "Courier lift pad");
                well = Plain(baseUrp, new Color(.15f, .16f, .17f), .35f, .35f, "Courier lift well");
            }
            var log = new List<string>();
            var sync = heavy ? null : root.AddComponent<PaintSync>();
            // One livery sample for every painted part: the fuselage side, where the camouflage shows (lift2: the belly
            // sample under the intake fell on a white marking, so one housing came out white and the other dark).
            var side = heavy ? default : RayMeshes(fighterRs, ct.TransformPoint(new Vector3(8f, fighterCentre.y, fighterCentre.z)),
                -ct.right, 16f, m => m != null && m.HasProperty("_Livery"));
            if (side.ok) { FighterPaint = new Material(side.material) { name = "Courier lift fighter paint" }; owned.Add(FighterPaint); }
            var fighterMap = Mapper(side, ct, .8f);

            for (int i = 0; i < zs.Length; i++)
            {
                float z = zs[i];
                // spine under the lift: the Courier's painted skin (mesh hit gives the paint UV); colliders as fallback
                var skin = RayMeshes(courierRs, ct.TransformPoint(new Vector3(0f, top + 6f, z)), -ct.up, 14f, _ => true);
                float yb = skin.ok ? ct.InverseTransformPoint(skin.point).y : ColliderTop(ct, mine, z, top);
                if (heavy && !skin.ok) yb = Mathf.Max(yb, top - .3f);
                // the fighter's belly above the lift, at the centre and under each pad
                float Belly(float x, out MeshHit h)
                {
                    h = RayMeshes(fighterRs, ct.TransformPoint(new Vector3(x, yb - 1f, z)), ct.up, 12f, _ => true, readback);
                    return h.ok ? ct.InverseTransformPoint(h.point).y : bellyFallback;
                }
                float bl = Belly(-padHalfX, out _), br = Belly(padHalfX, out _), bc = Belly(0f, out _);
                Material courierPaint = !heavy && skin.ok && skin.material != null ? new Material(skin.material) { name = "Courier lift spine paint" } : null;
                if (courierPaint != null) { owned.Add(courierPaint); sync.Track(courierPaint, skin.renderer, skin.submesh); }
                var bodyPaint = courierPaint ?? FighterPaint ?? metal;
                var paintMap = courierPaint != null ? Mapper(skin, ct, 1f) : fighterMap;
#if AAC29_CARRIER
                if (heavy)
                {
                    bodyPaint = finish.Paint;
                    paintMap = Aac29CradleUv;
                }
#endif
                if (courierPaint == null && FighterPaint != null) UsesFighterPaint = true;

                Func<Vector3, Vector3, Vector2> none = (p, n) => Vector2.zero;

                float plateTop = yb + .04f, padH = .07f;
                float beamTop = Mathf.Min(bl, br, bc) - padH, beamH = .16f;
                float gap = beamTop - beamH - plateTop;
                if (gap < .1f) { beamH = Mathf.Max(.08f, beamH - (.1f - gap)); gap = beamTop - beamH - plateTop; }
                float beamBottom = beamTop - beamH, housingTop = plateTop + Mathf.Max(.04f, gap * .9f);
                float lift = 2.2f, la = lift * .5f + gap + .2f, lb = lift * .5f + gap + .35f, lr = lift + gap + .3f;

                // fixed: low lift well on the spine (dark rim around a recessed floor), main housing and guide housings
                // (Courier paint), collars
                var fixedB = new MeshBuilder(4);
                fixedB.Frustum(0, new Vector3(0f, yb - .17f, z), new Vector2(.64f, .8f), new Vector2(.58f, .74f), .21f, none);
                fixedB.Frustum(3, new Vector3(0f, yb - .17f, z), CrossSection(.5f, .66f), CrossSection(.5f, .66f), .215f, none);
                fixedB.Cylinder(1, new Vector3(0f, plateTop - .02f, z), .3f * cylinderScale, housingTop - plateTop + .02f, 28, true, paintMap);
                fixedB.Cylinder(2, new Vector3(0f, housingTop - .045f, z), .33f * cylinderScale, .045f, 28, true, none);
                foreach (float gx in new[] { -guideX, guideX })
                {
                    fixedB.Cylinder(1, new Vector3(gx, plateTop - .02f, z), .08f, Mathf.Max(.05f, gap * .75f) + .02f, 16, true, paintMap);
                    fixedB.Frustum(1, new Vector3(gx * .58f, plateTop - .01f, z), CrossSection(.36f, .12f), CrossSection(.34f, .10f), .05f, paintMap);
                }
                Part("Courier dorsal lift base " + i, fixedB, new[] { well, bodyPaint, metal, rubber }, Vector3.zero);

                // middle stage: painted sleeve with its own collar, rises by half the lift (lift3: a chrome middle stage
                // left the camouflage only on the short housing and the beam)
                var midB = new MeshBuilder(2);
                midB.Cylinder(0, new Vector3(0f, housingTop - la, z), .22f * cylinderScale, la, 24, false, paintMap);
                midB.Cylinder(1, new Vector3(0f, housingTop - .035f, z), .245f * cylinderScale, .035f, 24, true, none);
                middles.Add(Part("Courier dorsal lift stage " + i, midB, new[] { bodyPaint, metal }, Vector3.zero));

                // beam group: inner stage, guide rods, cross beam (Courier paint), pads (rubber, each to its own belly)
                var beamB = new MeshBuilder(3);
                beamB.Cylinder(0, new Vector3(0f, beamBottom - lb, z), .155f * cylinderScale, lb + .02f, 20, false, none);
                foreach (float gx in new[] { -guideX, guideX })
                {
                    beamB.Cylinder(0, new Vector3(gx, beamBottom - lr, z), .042f, lr + .02f, 12, false, none);
                    beamB.Cylinder(2, new Vector3(gx, beamBottom - .09f, z), .065f, .09f, 14, true, none);
                }
                beamB.Frustum(1, new Vector3(0f, beamBottom, z), CrossSection(.66f, .30f), CrossSection(.74f, .36f), beamH, paintMap);
                beamB.Cylinder(2, new Vector3(0f, beamBottom - .05f, z), .19f, .05f, 20, true, none);
                foreach (var (px, bb) in new[] { (-padHalfX, bl), (padHalfX, br) })
                    beamB.Frustum(2, new Vector3(px, beamTop - .01f, z), new Vector2(.17f, .36f), new Vector2(.15f, .34f), Mathf.Max(.03f, bb - beamTop + .015f), none);
                beams.Add(Part("Courier dorsal lift beam " + i, beamB, new[] { chrome, bodyPaint, rubber }, Vector3.zero));

                string paint = courierPaint != null ? $"{skin.material.name} uv {skin.uv.ToString("F3")} ({skin.uvPerMetre:F3}/m)"
                    : FighterPaint != null ? "fighter (fallback)" : "plain";
#if AAC29_CARRIER
                if (heavy) paint = "AAC-29 cradle livery";
#endif
                log.Add($"z {z:F1}: spine {yb:F2}{(skin.ok ? "" : " (collider)")}, belly L/C/R {bl:F2}/{bc:F2}/{br:F2}, rest gap {gap:F2} m, paint {paint}");
            }
            CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal lift: {zs.Length} hydraulic lifts{(report != null ? " for " + report : "")}, " +
                $"livery sample {(side.ok ? $"{side.material.name} uv {side.uv.ToString("F3")} ({side.uvPerMetre:F3}/m)" : "none")}; " + string.Join("; ", log) + ".");
        }

#if AAC29_CARRIER
        // Match the fighter cradle's atlas and scale (tools/aac29/export_game_meshes.py).
        private static Vector2 Aac29CradleUv(Vector3 position, Vector3 normal)
        {
            var local = position - Aac29Slots.Bomber.Position;
            return new Vector2(.345f + local.x * .015f + local.y * .009f,
                .435f + local.z * .016f + local.y * .009f);
        }

#endif
        // d: lift in metres along the Courier's up axis.
        internal void SetLift(float d)
        {
            foreach (var b in beams) if (b != null) b.localPosition = Vector3.up * d;
            foreach (var m in middles) if (m != null) m.localPosition = Vector3.up * (d * .5f);
        }

        internal void Paint(Texture livery, float gloss)
        {
            if (!UsesFighterPaint || FighterPaint == null || livery == null) return;
            FighterPaint.SetTexture("_Livery", livery);
            if (FighterPaint.HasProperty("_Glossiness")) FighterPaint.SetFloat("_Glossiness", gloss);
        }

        internal void Destroy()
        {
            if (root != null) Object.Destroy(root);
            foreach (var m in owned) if (m != null) Object.Destroy(m);
            foreach (var m in meshes) if (m != null) Object.Destroy(m);
            owned.Clear(); meshes.Clear(); beams.Clear(); middles.Clear(); root = null;
        }

        private Transform Part(string name, MeshBuilder b, Material[] mats, Vector3 at)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = at;
            var mesh = b.ToMesh(name);
            meshes.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.On; mr.receiveShadows = true;
            return go.transform;
        }

        private Material Plain(Material template, Color color, float metallic, float smooth, string name)
        {
            Material m;
            if (template != null) m = new Material(template);
            else { var sh = Shader.Find("Universal Render Pipeline/Lit"); if (sh == null) return null; m = new Material(sh); }
            m.name = name;
            foreach (var t in new[] { "_BaseMap", "_MainTex", "_MetallicGlossMap", "_BumpMap", "_OcclusionMap", "_DetailAlbedoMap", "_DetailNormalMap" })
                if (m.HasProperty(t)) m.SetTexture(t, null);
            foreach (var c in new[] { "_BaseColor", "_Color" }) if (m.HasProperty(c)) m.SetColor(c, color);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            foreach (var s in new[] { "_Smoothness", "_Glossiness" }) if (m.HasProperty(s)) m.SetFloat(s, smooth);
            m.DisableKeyword("_METALLICSPECGLOSSMAP"); m.DisableKeyword("_NORMALMAP"); m.DisableKeyword("_OCCLUSIONMAP");
            owned.Add(m);
            return m;
        }

        private static float Inv(float s) => Mathf.Abs(s) > 1e-4f ? 1f / s : 1f;

        private static float ColliderTop(Transform ct, HashSet<Collider> mine, float z, float fallback)
        {
            float best = float.MinValue;
            foreach (var h in Physics.RaycastAll(ct.TransformPoint(new Vector3(0f, 40f, z)), -ct.up, 80f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (mine.Contains(h.collider)) best = Mathf.Max(best, ct.InverseTransformPoint(h.point).y);
            return best == float.MinValue ? fallback : best;
        }

        // Planar mapping around the sampled point, at the surface's own texel density (scale < 1 enlarges the pattern a bit
        // so a part does not run off a small UV island).
        private static Func<Vector3, Vector3, Vector2> Mapper(MeshHit hit, Transform ct, float scale)
        {
            if (!hit.ok) return (p, n) => Vector2.zero;
            var c = ct.InverseTransformPoint(hit.point); var uv0 = hit.uv; float k = hit.uvPerMetre * scale;
            return (p, n) =>
            {
                var a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z)); var d = p - c;
                Vector2 q = a.y >= a.x && a.y >= a.z ? new Vector2(d.x, d.z) : a.x >= a.z ? new Vector2(d.z, d.y) : new Vector2(d.x, d.y);
                return uv0 + q * k;
            };
        }

        internal struct MeshHit
        {
            public bool ok; public float dist; public Vector3 point; public Vector2 uv; public float uvPerMetre; public Material material; public Renderer renderer; public int submesh;
        }

        // Nearest triangle hit over readable meshes (the carried copy has no colliders; the Courier's paint UV needs the mesh).
        private static MeshHit RayMeshes(List<MeshRenderer> rs, Vector3 origin, Vector3 dir, float max, Func<Material, bool> want,
            Dictionary<Mesh, Mesh> readback = null)
        {
            var best = new MeshHit { dist = max };
            foreach (var r in rs)
            {
                if (r == null) continue;
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf != null ? mf.sharedMesh : null;
                if (mesh == null || (!mesh.isReadable && readback == null)) continue;
                // world box from the mesh bounds (Renderer.bounds is empty while the carried copy is still inactive)
                var l2w = r.transform.localToWorldMatrix; var mb = mesh.bounds;
                var b = new Bounds(l2w.MultiplyPoint3x4(mb.center), Vector3.zero);
                for (int i = 0; i < 8; i++) b.Encapsulate(l2w.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
                b.Expand(.5f);
                if (!b.IntersectRay(new Ray(origin, dir), out float enter) || enter > best.dist) continue;
                if (!mesh.isReadable)
                {
                    if (!readback.TryGetValue(mesh, out var readable))
                    {
                        try { readable = Japensou.NuclearOption.Assets.NativeMeshCopy.Read(mesh); }
                        catch (Exception) { readable = null; }
                        readback.Add(mesh, readable);
                    }
                    if (!readable) continue;
                    mesh = readable;
                }
                var verts = mesh.vertices; var uvs = mesh.uv; bool hasUv = uvs != null && uvs.Length == verts.Length;
                var w = new Vector3[verts.Length];
                for (int i = 0; i < verts.Length; i++) w[i] = l2w.MultiplyPoint3x4(verts[i]);
                var mats = r.sharedMaterials;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                    var mat = s < mats.Length ? mats[s] : null;
                    if (!want(mat)) continue;
                    var tris = mesh.GetTriangles(s);
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        var a = w[tris[t]]; var e1 = w[tris[t + 1]] - a; var e2 = w[tris[t + 2]] - a;
                        var pv = Vector3.Cross(dir, e2); float det = Vector3.Dot(e1, pv);
                        if (Mathf.Abs(det) < 1e-9f) continue;
                        float inv = 1f / det; var tv = origin - a;
                        float u = Vector3.Dot(tv, pv) * inv; if (u < 0f || u > 1f) continue;
                        var qv = Vector3.Cross(tv, e1); float v = Vector3.Dot(dir, qv) * inv; if (v < 0f || u + v > 1f) continue;
                        float d = Vector3.Dot(e2, qv) * inv; if (d <= 0f || d >= best.dist) continue;
                        best.ok = true; best.dist = d; best.point = origin + dir * d; best.material = mat; best.renderer = r; best.submesh = s;
                        if (hasUv)
                        {
                            Vector2 ua = uvs[tris[t]], ub = uvs[tris[t + 1]], uc = uvs[tris[t + 2]];
                            best.uv = ua * (1f - u - v) + ub * u + uc * v;
                            float wa = Vector3.Cross(e1, e2).magnitude, ta = Mathf.Abs((ub.x - ua.x) * (uc.y - ua.y) - (ub.y - ua.y) * (uc.x - ua.x));
                            best.uvPerMetre = wa > 1e-8f ? Mathf.Sqrt(ta / wa) : 0f;
                        }
                        else { best.uv = Vector2.zero; best.uvPerMetre = 0f; }
                    }
                }
            }
            return best;
        }

        // The Courier's livery is applied after the lifts are built (palacourier-20261130-143118: a PALA Desert Camo Courier
        // with lifts still in BDF Matte Gray), and changes when the livery is changed: each painted lift material follows
        // the spine material it was sampled from, checked twice a second.
        private sealed class PaintSync : MonoBehaviour
        {
            private readonly List<(Material paint, Renderer src, int sub, Material last)> items = new List<(Material, Renderer, int, Material)>();
            private float next;
            private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            private static readonly int BaseMap = Shader.PropertyToID("_BaseMap"), MainTex = Shader.PropertyToID("_MainTex");

            internal void Track(Material paint, Renderer src, int sub) { if (paint != null && src != null) items.Add((paint, src, sub, null)); }

            private void LateUpdate()
            {
                if (Time.unscaledTime < next) return;
                next = Time.unscaledTime + .5f;
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it.paint == null || it.src == null) continue;
                    var mats = it.src.sharedMaterials;
                    var cur = it.sub < mats.Length ? mats[it.sub] : null;
                    if (cur == null) continue;
                    // palacourier2: the livery reaches the skin through the renderer's property block, the shared material
                    // keeps SHGT_Paint_bdf-matte; the block's base map wins when it has one
                    Texture tex = null;
                    if (it.src.HasPropertyBlock())
                    {
                        it.src.GetPropertyBlock(block, it.sub); tex = block.GetTexture(BaseMap) ?? block.GetTexture(MainTex);
                        if (tex == null) { it.src.GetPropertyBlock(block); tex = block.GetTexture(BaseMap) ?? block.GetTexture(MainTex); }
                    }
                    if (tex == null && cur.HasProperty(BaseMap)) tex = cur.GetTexture(BaseMap);
                    var mine = it.paint.HasProperty(BaseMap) ? it.paint.GetTexture(BaseMap) : null;
                    if (cur == it.last && tex == mine) continue;
                    var name = it.paint.name;
                    if (it.paint.shader != cur.shader) it.paint.shader = cur.shader;
                    it.paint.CopyPropertiesFromMaterial(cur);
                    it.paint.name = name;
                    if (tex != null) { if (it.paint.HasProperty(BaseMap)) it.paint.SetTexture(BaseMap, tex); if (it.paint.HasProperty(MainTex)) it.paint.SetTexture(MainTex, tex); }
                    items[i] = (it.paint, it.src, it.sub, cur);
                    if (tex != mine) CurrentAirframeDamagePlugin.Log.LogInfo($"Courier dorsal lift: paint follows the Courier livery ({(tex != null ? tex.name : "material")}).");
                }
            }
        }

        // Small mesh builder: flat-shaded frustum boxes and smooth cylinders (y up), several submeshes, a UV mapping per call.
        private sealed class MeshBuilder
        {
            private readonly List<Vector3> v = new List<Vector3>(), n = new List<Vector3>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly List<int>[] tris;

            internal MeshBuilder(int submeshes) { tris = new List<int>[submeshes]; for (int i = 0; i < submeshes; i++) tris[i] = new List<int>(); }

            private int Add(Vector3 p, Vector3 normal, Func<Vector3, Vector3, Vector2> map) { v.Add(p); n.Add(normal); uv.Add(map(p, normal)); return v.Count - 1; }

            // Unity front faces wind clockwise seen from outside: order each triangle so its normal matches 'outward'.
            private void Tri(int sub, int a, int b, int c, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), outward) >= 0f) { tris[sub].Add(a); tris[sub].Add(b); tris[sub].Add(c); }
                else { tris[sub].Add(a); tris[sub].Add(c); tris[sub].Add(b); }
            }

            private void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 centre, Func<Vector3, Vector3, Vector2> map)
            {
                var normal = Vector3.Cross(b - a, c - a).normalized;
                var mid = (a + b + c + d) * .25f;
                if (Vector3.Dot(normal, mid - centre) < 0f) normal = -normal;
                int ia = Add(a, normal, map), ib = Add(b, normal, map), ic = Add(c, normal, map), id = Add(d, normal, map);
                Tri(sub, ia, ib, ic, normal); Tri(sub, ia, ic, id, normal);
            }

            // Box with a bottom of half-size lo (x, z) at 'baseCentre' and a top of half-size hi, 'h' high.
            internal void Frustum(int sub, Vector3 baseCentre, Vector2 lo, Vector2 hi, float h, Func<Vector3, Vector3, Vector2> map)
            {
                Vector3 B(float sx, float sz) => baseCentre + new Vector3(sx * lo.x, 0f, sz * lo.y);
                Vector3 T(float sx, float sz) => baseCentre + new Vector3(sx * hi.x, h, sz * hi.y);
                var c = baseCentre + Vector3.up * (h * .5f);
                Quad(sub, T(-1, -1), T(1, -1), T(1, 1), T(-1, 1), c, map);
                Quad(sub, B(-1, -1), B(1, -1), B(1, 1), B(-1, 1), c, map);
                Quad(sub, B(-1, -1), B(1, -1), T(1, -1), T(-1, -1), c, map);
                Quad(sub, B(-1, 1), B(1, 1), T(1, 1), T(-1, 1), c, map);
                Quad(sub, B(-1, -1), B(-1, 1), T(-1, 1), T(-1, -1), c, map);
                Quad(sub, B(1, -1), B(1, 1), T(1, 1), T(1, -1), c, map);
            }

            internal void Cylinder(int sub, Vector3 baseCentre, float r, float h, int seg, bool caps, Func<Vector3, Vector3, Vector2> map)
            {
                int start = v.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg; var radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Add(baseCentre + radial * r, radial, map); Add(baseCentre + radial * r + Vector3.up * h, radial, map);
                }
                for (int i = 0; i < seg; i++)
                {
                    int a0 = start + i * 2, a1 = a0 + 1, b0 = a0 + 2, b1 = a0 + 3;
                    var outward = n[a0] + n[b0];
                    Tri(sub, a0, b0, b1, outward); Tri(sub, a0, b1, a1, outward);
                }
                if (!caps) return;
                foreach (var (y, normal) in new[] { (h, Vector3.up), (0f, Vector3.down) })
                {
                    int c = Add(baseCentre + Vector3.up * y, normal, map), first = v.Count;
                    for (int i = 0; i <= seg; i++)
                    {
                        float a = i * Mathf.PI * 2f / seg;
                        Add(baseCentre + new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), normal, map);
                    }
                    for (int i = 0; i < seg; i++) Tri(sub, c, first + i, first + i + 1, normal);
                }
            }

            internal Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                if (v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv);
                m.subMeshCount = tris.Length;
                for (int i = 0; i < tris.Length; i++) m.SetTriangles(tris[i], i);
                m.RecalculateBounds(); m.RecalculateTangents();
                return m;
            }
        }
    }
}
