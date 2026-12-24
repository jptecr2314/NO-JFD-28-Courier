using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.Superheavy
{
    internal sealed class SuperheavyGearBayDetail : MonoBehaviour
    {
        private const int Primer = 0, Rib = 1, Bracket = 2, Latch = 3;
        private const float Lip = .0035f;
        private static readonly float[] SectionMidpoints = { 2.401f, -2.478f, -7.356f };
        private static readonly float[] NoseStations = { .05f, .20f, .40f, .60f, .80f, .95f };
        private static readonly float[] NoseHeight = { 3.0344f, 2.9647f, 2.9059f, 2.8732f, 2.8581f, 2.8549f };
        private static readonly float[] NoseWidths = { .12f, .22f, .32f, .42f, .52f, .62f, .72f, .80f, .84f };
        private static readonly float[] NoseCamber = { .030f, .012f, 0f, -.012f, -.024f, -.032f, -.038f, -.044f, -.046f };
        private static Material finish;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>(17);

        internal static void Attach(Aircraft aircraft, Transform host, ManualLogSource log)
        {
            if (aircraft.TryGetComponent<SuperheavyGearBayDetail>(out _) || !ReadyMaterial())
                return;

            var frames = SuperheavyNativeDamage.Components<Transform>(aircraft);
            var detail = aircraft.gameObject.AddComponent<SuperheavyGearBayDetail>();
            int leaves = 0;
            for (int index = 0; index < 40; index++)
            {
                if (index >= 12 && index < 38)
                    continue;

                bool nose = index >= 38;
                bool inner = index % 2 == 0;
                float side = (nose ? index == 38 : index < 6) ? 1f : -1f;
                float hinge = side * (nose ? 1.30f : inner ? 3.65f : 6.05f);
                float lengthAxis = nose ? 24.395f : SectionMidpoints[index % 6 / 2];
                var anchor = new Vector3(hinge, nose ? 2.822f : 3.06f, lengthAxis);
                var pivot = FindLeaf(aircraft.transform, frames, host, index, anchor);
                if (!pivot)
                    continue;

                float inward = (nose || !inner ? -1f : 1f) * side;
                Vector3 Skin(float width, float along, float inset)
                {
                    float y = nose
                        ? Sample(NoseStations, NoseHeight, (26.60f - along) / 4.41f) + Sample(NoseWidths, NoseCamber, width)
                        : inner ? 3.18668f - .11015f * width : 3.18513f - .10880f * width;
                    return new Vector3(hinge + inward * width, y + Lip + inset, along);
                }

                var doors = new Surface(nose);
                float low = nose ? 22.49f : lengthAxis - 2.20f;
                float high = nose ? 26.30f : lengthAxis + 2.20f;
                BuildLeaf(doors, Skin, low, high, nose);
                detail.Add(pivot, aircraft.transform, $"Gear bay interior lining {index:00}", doors);
                leaves++;
            }

            if (leaves != 0)
            {
                var mainOwner = FindOwner(aircraft, "Core", "Belly", host);
                var noseOwner = FindOwner(aircraft, "Nose", "Belly", host);
                foreach (float side in new[] { -1f, 1f })
                {
                    var main = new Surface();
                    BuildMainWell(main, side);
                    detail.Add(mainOwner, aircraft.transform, "Main gear well structure " + (side < 0f ? "port" : "starboard"), main);
                }

                var nose = new Surface();
                BuildNoseWell(nose);
                detail.Add(noseOwner, aircraft.transform, "Nose gear well structure", nose);
            }

            log.LogInfo($"Gear bay interior {aircraft.definition.jsonKey}: {leaves}/14 moving liners, " +
                        $"{Math.Max(0, detail.ownedMeshes.Count - leaves)}/3 fixed wells, " +
                        $"{detail.ownedMeshes.Sum(mesh => (long)mesh.GetIndexCount(0) / 3)} triangles.");
        }

        private static Transform FindLeaf(Transform airframe, IEnumerable<Transform> frames, Transform host,
            int index, Vector3 expected)
        {
            string id = $"SHGT_GearDoor_{index:00}";
            foreach (var path in new[] { id + "_Motion", id })
            {
                var candidates = frames.Where(t => t && t.name == path).OrderByDescending(t => t.IsChildOf(host));
                var match = candidates.FirstOrDefault(t => (airframe.InverseTransformPoint(t.position) - expected).sqrMagnitude < .16f);
                if (match) return match;
            }

            return null;
        }

        private static Transform FindOwner(Aircraft aircraft, string section, string position, Transform fallback)
        {
            var owner = aircraft.partLookup.FirstOrDefault(p => p && p.name.IndexOf(section, StringComparison.OrdinalIgnoreCase) >= 0 &&
                p.name.IndexOf(position, StringComparison.OrdinalIgnoreCase) >= 0);
            return owner ? owner.transform : fallback;
        }

        private static float Sample(float[] positions, float[] values, float at)
        {
            for (int i = 1; i < positions.Length; i++)
                if (at <= positions[i])
                    return Mathf.Lerp(values[i - 1], values[i], Mathf.InverseLerp(positions[i - 1], positions[i], at));
            return values[values.Length - 1];
        }

        private static void BuildLeaf(Surface mesh, Func<float, float, float, Vector3> skin, float a, float b, bool nose)
        {
            // The leaf skin is curved. Pressings follow its measured surface and
            // keep out of the slot shutters and existing perimeter seam.
            mesh.Profile(skin, .148f, .838f, a, b, .004f, Primer);
            mesh.Profile(skin, .16f, .246f, a + .01f, b - .01f, .024f, Rib);
            mesh.Profile(skin, .743f, .829f, a + .01f, b - .01f, .024f, Rib);
            for (int i = 0; i < 5; i++)
            {
                float z = Mathf.Lerp(a + .10f, b - .10f, i / 4f);
                mesh.Profile(skin, .238f, .752f, z - .037f, z + .037f, .023f, Rib);
                mesh.Profile(skin, .246f, .309f, z - .069f, z + .069f, .015f, Bracket);
                mesh.Profile(skin, .681f, .746f, z - .069f, z + .069f, .015f, Bracket);
            }

            // Two formed diagonal braces bridge the longitudinal stringers; the
            // change of direction keeps the seams legible from the wheel well.
            mesh.Diagonal(skin, .265f, .73f, a + .18f, Mathf.Lerp(a, b, .48f) - .11f);
            mesh.Diagonal(skin, .73f, .265f, Mathf.Lerp(a, b, .52f) + .11f, b - .18f);
            if (nose)
            {
                float z = Mathf.Lerp(a, b, .55f);
                mesh.Profile(skin, .31f, .56f, z - .047f, z + .047f, .011f, Latch);
            }
        }

        private static void BuildMainWell(Surface mesh, float side)
        {
            const float fore = 4.63f, aft = -9.58f;
            mesh.Box(new Vector3(side * 4.85f, 5.039f, (fore + aft) * .5f), new Vector3(2.21f, .033f, fore - aft), Primer);
            foreach (float width in new[] { 3.767f, 5.933f })
            {
                // Seat the roof stringers along the liner, clear of the moving actuator pins.
                mesh.Box(new Vector3(side * width, 5.035f, (fore + aft) * .5f), new Vector3(.068f, .035f, fore - aft), Rib);
                mesh.Box(new Vector3(side * (width + (width < 4f ? .088f : -.088f)), 5.042f, (fore + aft) * .5f),
                    new Vector3(.025f, .018f, fore - aft - .23f), Bracket);
            }

            for (int i = 0; i < 7; i++)
            {
                float z = 4.48f - 2.10f * i;
                mesh.Box(new Vector3(side * 4.85f, 5.018f, z), new Vector3(2.02f, .054f, .132f), Rib);
                foreach (float x in new[] { 3.767f, 5.933f })
                {
                    mesh.Box(new Vector3(side * x, 5.031f, z), new Vector3(.073f, .038f, .24f), Bracket);
                    mesh.Box(new Vector3(side * x, 5.008f, z), new Vector3(.049f, .013f, .11f), Rib);
                }
            }
        }

        private static void BuildNoseWell(Surface mesh)
        {
            const float center = 24.395f, top = 5.23f;
            mesh.Box(new Vector3(0f, top - .011f, center), new Vector3(2.32f, .032f, 4.19f), Primer);
            foreach (float side in new[] { -1f, 1f })
            {
                mesh.Box(new Vector3(side * 1.11f, top - .036f, center), new Vector3(.137f, .070f, 4.13f), Rib);
                mesh.Box(new Vector3(side * .96f, top - .025f, center), new Vector3(.032f, .033f, 3.95f), Bracket);
            }
            foreach (float z in new[] { 22.52f, 23.64f, 24.93f, 26.35f })
            {
                mesh.Box(new Vector3(0f, top - .033f, z), new Vector3(2.20f, .063f, .15f), Rib);
                foreach (float side in new[] { -1f, 1f })
                    mesh.Box(new Vector3(side * 1.082f, top - .071f, z), new Vector3(.16f, .035f, .22f), Bracket);
            }
        }

        private void Add(Transform parent, Transform airframe, string label, Surface geometry)
        {
            if (!parent) return;
            var obj = new GameObject(label);
            obj.transform.SetParent(parent, false);
            var mesh = geometry.Build(obj.transform.worldToLocalMatrix * airframe.localToWorldMatrix, label);
            ownedMeshes.Add(mesh);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = finish;
            renderer.receiveShadows = true;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            var lod = obj.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.022f, new Renderer[] { renderer }) });
            lod.RecalculateBounds();
        }

        private void OnDestroy()
        {
            foreach (var mesh in ownedMeshes)
                if (mesh) Destroy(mesh);
        }

        private static bool ReadyMaterial()
        {
            if (finish) return true;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) return false;
            finish = new Material(shader) { name = "Gear wells - chromate and forged aluminum", enableInstancing = true };
            finish.SetFloat("_Metallic", .26f);
            finish.SetFloat("_Smoothness", .36f);
            var colors = new[] { new Color32(110, 122, 114, 255), new Color32(146, 154, 146, 255),
                new Color32(59, 68, 73, 255), new Color32(171, 132, 64, 255) };
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, true)
                { name = "Gear well primer microtexture", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[64 * 64];
            for (int v = 0; v < 64; v++)
                for (int u = 0; u < 64; u++)
                {
                    var color = colors[u / 32 + 2 * (v / 32)];
                    int grain = ((u * 97 + v * 83 + u * v * 13) % 9) - 4;
                    pixels[v * 64 + u] = new Color32((byte)(color.r + grain), (byte)(color.g + grain), (byte)(color.b + grain), 255);
                }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            finish.SetTexture("_BaseMap", texture);
            return true;
        }

        private sealed class Surface
        {
            private readonly List<Vector3> points = new List<Vector3>();
            private readonly List<int> indices = new List<int>();
            private readonly List<Vector2> uv = new List<Vector2>();
            private readonly bool curved;

            internal Surface(bool curved = false) => this.curved = curved;

            internal void Profile(Func<float, float, float, Vector3> skin, float u0, float u1,
                float z0, float z1, float relief, int style)
            {
                int count = curved ? Mathf.Max(1, Mathf.CeilToInt((z1 - z0) / .25f)) : 1;
                for (int i = 0; i < count; i++)
                {
                    float a = Mathf.Lerp(z0, z1, i / (float)count), b = Mathf.Lerp(z0, z1, (i + 1f) / count);
                    Quad(skin(u0, a, relief), skin(u0, b, relief), skin(u1, b, relief), skin(u1, a, relief), Vector3.up, style);
                    Quad(skin(u0, a, 0f), skin(u0, b, 0f), skin(u0, b, relief), skin(u0, a, relief),
                        skin(u0 - .02f, a, 0f) - skin(u0, a, 0f), style);
                    Quad(skin(u1, a, relief), skin(u1, b, relief), skin(u1, b, 0f), skin(u1, a, 0f),
                        skin(u1 + .02f, a, 0f) - skin(u1, a, 0f), style);
                }
                Quad(skin(u0, z0, 0f), skin(u0, z0, relief), skin(u1, z0, relief), skin(u1, z0, 0f), Vector3.back, style);
                Quad(skin(u1, z1, 0f), skin(u1, z1, relief), skin(u0, z1, relief), skin(u0, z1, 0f), Vector3.forward, style);
            }

            internal void Diagonal(Func<float, float, float, Vector3> skin, float u0, float u1, float z0, float z1)
            {
                int count = curved ? 8 : 1;
                for (int i = 0; i < count; i++)
                {
                    float u = Mathf.Lerp(u0, u1, i / (float)count), uNext = Mathf.Lerp(u0, u1, (i + 1f) / count);
                    float z = Mathf.Lerp(z0, z1, i / (float)count), zNext = Mathf.Lerp(z0, z1, (i + 1f) / count);
                    Quad(skin(u - .039f, z, .014f), skin(uNext - .039f, zNext, .014f),
                        skin(uNext + .039f, zNext, .014f), skin(u + .039f, z, .014f), Vector3.up, Rib);
                }
            }

            internal void Box(Vector3 center, Vector3 dimensions, int style)
            {
                var a = center - dimensions * .5f;
                var b = center + dimensions * .5f;
                var c = new Vector3(a.x, a.y, b.z);
                var d = new Vector3(a.x, b.y, a.z);
                var e = new Vector3(a.x, b.y, b.z);
                var f = new Vector3(b.x, a.y, a.z);
                var g = new Vector3(b.x, a.y, b.z);
                var h = new Vector3(b.x, b.y, a.z);
                Quad(a, c, g, f, Vector3.down, style);
                Quad(d, h, b, e, Vector3.up, style);
                Quad(a, d, e, c, Vector3.left, style);
                Quad(f, g, b, h, Vector3.right, style);
                Quad(c, e, b, g, Vector3.forward, style);
                Quad(a, f, h, d, Vector3.back, style);
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, int style)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0f)
                    (b, d) = (d, b);
                int n = points.Count;
                points.Add(a); points.Add(b); points.Add(c); points.Add(d);
                indices.Add(n); indices.Add(n + 1); indices.Add(n + 2);
                indices.Add(n); indices.Add(n + 2); indices.Add(n + 3);
                float u = (style % 2) * .5f + .08f, v = (style / 2) * .5f + .08f;
                uv.Add(new Vector2(u, v)); uv.Add(new Vector2(u + .34f, v));
                uv.Add(new Vector2(u + .34f, v + .34f)); uv.Add(new Vector2(u, v + .34f));
            }

            internal Mesh Build(Matrix4x4 frame, string label)
            {
                for (int i = 0; i < points.Count; i++) points[i] = frame.MultiplyPoint3x4(points[i]);
                if (frame.determinant < 0f)
                    for (int i = 0; i < indices.Count; i += 3)
                        (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
                var mesh = new Mesh { name = label };
                mesh.SetVertices(points);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
