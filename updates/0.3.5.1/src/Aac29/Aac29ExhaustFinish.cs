using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29ExhaustFinish
    {
        internal const float ExitZ = 2.186f;
        private const float DuctDepth = .92f;
        private const float CoreShoulderZ = 3.438f;
        private const float FanLipZ = 3.08f;
        private const float FanBulkheadZ = 4.264f;
        private const float FanDuctEndZ = 5.20f;
        private static Material alloy, fanLiner;

        internal static void Apply(Mesh mesh, MeshRenderer renderer, Material skin)
        {
            var vertices = new List<Vector3>(mesh.vertices);
            var normals = new List<Vector3>(mesh.normals);
            var uv = new List<Vector2>(mesh.uv);
            var center = mesh.bounds.center;
            var painted = new List<int>();
            var hotSection = new List<int>();
            var bypass = new List<int>();
            var fanRing = new Dictionary<Vector3Int, Vector3>();
            var coreRing = new Dictionary<Vector3Int, Vector3>();
            var triangles = mesh.triangles;
            int wallSegments = 0;
            int removedBulkhead = 0;

            float Radius(Vector3 point) => new Vector2(point.x - center.x, point.y - center.y).magnitude;
            bool IsHotSection(Vector3 point) => point.z < 3.45f && Radius(point) < 1.70f;
            float Turn(Vector3 point) =>
                Mathf.Atan2(point.y - center.y, point.x - center.x) / (2f * Mathf.PI);
            float Around(Vector3 point, float near) => near + Mathf.Repeat(Turn(point) - near + .5f, 1f) - .5f;
            bool AtStation(Vector3 point, float z) => Mathf.Abs(point.z - z) < .018f;
            bool InFanLiner(Vector3 point) =>
                (AtStation(point, FanLipZ) || AtStation(point, FanBulkheadZ)) &&
                Radius(point) > 1.92f && Radius(point) < 2.03f;
            void RememberRing(Dictionary<Vector3Int, Vector3> ring, Vector3 point)
            {
                var key = Vector3Int.RoundToInt(point * 1000f);
                ring[key] = point;
            }
            Vector3 Facing(Vector3 point, bool inner) =>
                new Vector3(point.x - center.x, point.y - center.y, 0f).normalized * (inner ? 1f : -1f);

            void AddWall(Vector3 start, Vector3 end)
            {
                bool inner = Radius(start) < 1f;
                // The original annulus has 24 short perimeter edges per ring.
                // Longer chords triangulate its flat face and must not become walls.
                if (inner != (Radius(end) < 1f) || (end - start).sqrMagnitude > .36f * .36f)
                    return;
                int first = vertices.Count;
                vertices.Add(start);
                vertices.Add(end);
                vertices.Add(end + Vector3.forward * DuctDepth);
                vertices.Add(start + Vector3.forward * DuctDepth);
                var startNormal = Facing(start, inner);
                var endNormal = Facing(end, inner);
                normals.Add(startNormal);
                normals.Add(endNormal);
                normals.Add(endNormal);
                normals.Add(startNormal);
                float u = Turn(start);
                float v = Around(end, u);
                uv.Add(new Vector2(u, .535f));
                uv.Add(new Vector2(v, .535f));
                uv.Add(new Vector2(v, .641f));
                uv.Add(new Vector2(u, .641f));
                if (Vector3.Dot(Vector3.Cross(end - start, Vector3.forward), startNormal) > 0)
                    hotSection.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
                else
                    hotSection.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
                wallSegments++;
            }

            void ExtendFanWall(Dictionary<Vector3Int, Vector3> boundary, bool inner)
            {
                var ring = boundary.Values.OrderBy(Turn).ToArray();
                for (int i = 0; i < ring.Length; i++)
                {
                    var start = ring[i];
                    var end = ring[(i + 1) % ring.Length];
                    var startNormal = Facing(start, inner);
                    var endNormal = Facing(end, inner);
                    int first = vertices.Count;
                    vertices.Add(start);
                    vertices.Add(end);
                    vertices.Add(new Vector3(end.x, end.y, FanDuctEndZ));
                    vertices.Add(new Vector3(start.x, start.y, FanDuctEndZ));
                    normals.AddRange(new[] { startNormal, endNormal, endNormal, startNormal });
                    float u = Turn(start), v = Around(end, u);
                    float mouth = inner ? .54f : .595f;
                    uv.AddRange(new[] { new Vector2(u, mouth), new Vector2(v, mouth),
                        new Vector2(v, .641f), new Vector2(u, .641f) });
                    if (Vector3.Dot(Vector3.Cross(end - start, Vector3.forward), startNormal) > 0)
                        bypass.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
                    else
                        bypass.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
                }
            }

            // Each exported triangle owns its UV vertices. The centerbody and its
            // surrounding metal outlet sit inside the separate serrated cowl.
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                var p = vertices[a];
                var q = vertices[b];
                var r = vertices[c];
                if (InFanLiner(p) && InFanLiner(q) && InFanLiner(r))
                {
                    bool atBackP = AtStation(p, FanBulkheadZ);
                    bool atBackQ = AtStation(q, FanBulkheadZ);
                    bool atBackR = AtStation(r, FanBulkheadZ);
                    if (atBackP && atBackQ && atBackR)
                    {
                        removedBulkhead++;
                        continue;
                    }
                    if (atBackP || atBackQ || atBackR)
                    {
                        float turn = Turn((p + q + r) / 3f);
                        void SetLinerVertex(int index, Vector3 point, bool atBack)
                        {
                            if (atBack) RememberRing(fanRing, point);
                            normals[index] = Facing(point, false);
                            uv[index] = new Vector2(Around(point, turn), atBack ? .595f : .535f);
                            bypass.Add(index);
                        }
                        SetLinerVertex(a, p, atBackP);
                        SetLinerVertex(b, q, atBackQ);
                        SetLinerVertex(c, r, atBackR);
                        continue;
                    }
                }
                if (!(IsHotSection(p) && IsHotSection(q) && IsHotSection(r)))
                {
                    painted.Add(a);
                    painted.Add(b);
                    painted.Add(c);
                    continue;
                }
                hotSection.Add(a);
                hotSection.Add(b);
                hotSection.Add(c);
                if (AtStation(p, CoreShoulderZ)) RememberRing(coreRing, p);
                if (AtStation(q, CoreShoulderZ)) RememberRing(coreRing, q);
                if (AtStation(r, CoreShoulderZ)) RememberRing(coreRing, r);

                float nearest = Mathf.Min(p.z, Mathf.Min(q.z, r.z));
                float furthest = Mathf.Max(p.z, Mathf.Max(q.z, r.z));
                bool cone = nearest < 1f;
                bool back = !cone && furthest - nearest < .02f;
                if (back)
                {
                    AddWall(p, q);
                    AddWall(q, r);
                    AddWall(r, p);
                    vertices[a] = p + Vector3.forward * DuctDepth;
                    vertices[b] = q + Vector3.forward * DuctDepth;
                    vertices[c] = r + Vector3.forward * DuctDepth;
                }
                var centerOfFace = (p + q + r) / 3f;
                float faceTurn = Turn(centerOfFace);
                Vector2 Map(Vector3 point)
                {
                    float u = Radius(point) < .035f ? faceTurn : Around(point, faceTurn);
                    float v = cone ? Mathf.Lerp(.015f, .50f, Mathf.InverseLerp(.032f, ExitZ, point.z))
                        : back ? .646f
                        : Mathf.Lerp(.67f, .985f, Mathf.InverseLerp(ExitZ, 3.438f, point.z));
                    return new Vector2(u, v);
                }
                uv[a] = Map(p);
                uv[b] = Map(q);
                uv[c] = Map(r);
            }

            if (wallSegments != 48 || hotSection.Count != (120 + 48 * 2) * 3)
                throw new InvalidOperationException("AAC-29 exhaust surface partition changed.");
            if (removedBulkhead < 12 || fanRing.Count < 14 || coreRing.Count != 24)
                throw new InvalidOperationException("AAC-29 fan duct rings could not be matched.");
            // Extend both open surfaces toward the existing internal hardware.
            ExtendFanWall(fanRing, false);
            ExtendFanWall(coreRing, true);
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(painted, 0, false);
            mesh.SetTriangles(hotSection, 1, false);
            mesh.SetTriangles(bypass, 2, false);
            mesh.RecalculateTangents();
            renderer.sharedMaterials = new[] { skin, Alloy(), FanLiner() };
        }

        private static Material FanLiner()
        {
            if (fanLiner) return fanLiner;
            fanLiner = new Material(Alloy()) { name = "AAC-29 fan bypass liner" };
            fanLiner.SetColor("_BaseColor", new Color(.69f, .77f, .82f));
            fanLiner.SetFloat("_Smoothness", .70f);
            return fanLiner;
        }

        private static Material Alloy()
        {
            if (alloy) return alloy;
            const int size = 256;
            var paint = new Color32[size * size];
            var surface = new Color32[paint.Length];
            Color titanium = new Color(.47f, .48f, .47f);
            Color straw = new Color(.55f, .46f, .34f);
            Color oxide = new Color(.32f, .35f, .40f);
            Color rim = new Color(.21f, .21f, .20f);
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + .5f) / size, v = (y + .5f) / size;
                    float angle = u * 2f * Mathf.PI;
                    float flow = Mathf.PerlinNoise(15f + 4f * Mathf.Cos(angle), 18f + 4f * Mathf.Sin(angle) + v * 1.8f);
                    float grain = Mathf.PerlinNoise(22f + x * .81f, 32f + y * .47f);
                    float ash = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.59f, .47f, v + .023f * (flow - .5f)));
                    float temper = Mathf.Exp(-Mathf.Pow((v - .76f + (flow - .5f) * .035f) / .054f, 2f));
                    var tone = Color.Lerp(titanium, straw, temper * .77f);
                    tone = Color.Lerp(tone, oxide, v < .52f ? ash * .62f : temper * (1f - flow) * .33f);
                    bool duct = v >= .52f && v <= .653f;
                    float lip = duct ? Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.535f, .638f, v)) : 0f;
                    if (duct) tone = Color.Lerp(rim * 1.55f, rim * .46f, lip);
                    else if (v >= .653f)
                        tone = Color.Lerp(tone, rim, .42f * Mathf.InverseLerp(.705f, .655f, v));
                    float brush = .88f + .14f * flow + .12f * grain;
                    paint[y * size + x] = new Color(tone.r * brush, tone.g * brush, tone.b * brush, 1f);
                    float smoothness = Mathf.Lerp(.43f, .27f, Mathf.Max(lip * (v >= .52f ? 1 : 0), ash * .40f));
                    surface[y * size + x] = new Color(.76f, 0, 0, smoothness + .04f * (grain - .5f));
                }
            alloy = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "AAC-29 exhaust nickel alloy" };
            alloy.SetColor("_BaseColor", Color.white);
            alloy.SetTexture("_BaseMap", Texture("AAC-29 exhaust heat tint and brushing", size, paint, false));
            alloy.SetTexture("_MetallicGlossMap", Texture("AAC-29 exhaust metal and roughness", size, surface, true));
            alloy.SetFloat("_Smoothness", 1);
            alloy.SetFloat("_Cull", (float)CullMode.Off);
            alloy.EnableKeyword("_METALLICSPECGLOSSMAP");
            return alloy;
        }

        private static Texture2D Texture(string name, int size, Color32[] pixels, bool linear)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, linear)
            {
                name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }
}
