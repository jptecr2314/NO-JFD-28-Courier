using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29EngineStructure
    {
        private static Material fracture, frame, core, lines;
        private static Texture2D metalGrain;
        private static Material Fracture => Finish(ref fracture, "AAC-29 exposed mount alloy", new Color(.29f, .24f, .20f), .62f);
        private static Material Frame => Finish(ref frame, "AAC-29 engine structural alloy", new Color(.27f, .29f, .30f), .52f);
        private static Material Core => Finish(ref core, "AAC-29 compressor casing", new Color(.12f, .14f, .15f), .56f);
        private static Material Lines => Finish(ref lines, "AAC-29 accessory plumbing", new Color(.32f, .23f, .15f), .46f);

        internal static Renderer[] Build(Transform owner, Vector3 axis, Bounds shape)
        {
            var draft = new Draft();
            var hardware = new Draft();
            var frames = new Draft();
            var longerons = new Draft();
            var plumbing = new Draft();
            Vector3 Along(float t) => new Vector3(axis.x, axis.y, Mathf.Lerp(shape.min.z, shape.max.z, t));
            // Keep the first frame recessed in the taper ahead of the exhaust.
            // The smaller aft cowling is open from the rear.
            var z = new[] { .322f, .40f, .48f, .59f, .70f, .78f };
            var radii = new[] { 1.52f, 1.91f, 2.20f, 2.39f, 2.43f, 2.38f };
            var coreRadius = new[] { .66f, .85f, 1.05f, 1.18f, 1.34f, 1.39f };
            float railLength = 0f;
            for (int i = 0; i < z.Length; i++)
            {
                Vector3 center = Along(z[i]);
                frames.Ring(center, radii[i], radii[i] - .16f, .13f, i * .19f);
                hardware.Ring(center, coreRadius[i] + .08f, coreRadius[i], .11f);
                if (i == 0) continue;
                Vector3 previous = Along(z[i - 1]);
                draft.Tube(previous, center, coreRadius[i - 1], coreRadius[i], 24);
                for (int rail = 0; rail < 12; rail++)
                {
                    float a = rail * Mathf.PI / 6f;
                    var outward = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                    var side = new Vector3(-outward.y, outward.x, 0);
                    Vector3 start = previous + outward * (radii[i - 1] - .10f);
                    Vector3 end = center + outward * (radii[i] - .10f);
                    float pattern = railLength / .82f + rail * .147f;
                    longerons.Strut(start, end, outward * .095f, side * .040f, pattern);
                    if (rail % 3 == 0)
                    {
                        Vector3 p = previous + outward * (coreRadius[i - 1] + .20f) + side * .17f;
                        Vector3 q = center + outward * (coreRadius[i] + .20f) + side * .17f;
                        plumbing.Tube(p, q, .055f, .055f, 8);
                        if (i % 2 == 0) hardware.Strut(q - outward * .13f, q + outward * .11f, Vector3.forward * .07f, side * .105f);
                    }
                }
                railLength += new Vector2(center.z - previous.z, radii[i] - radii[i - 1]).magnitude;
            }
            // Support vanes span the bypass duct so the tear opens onto hardware
            // at several depths even when the viewed side of the engine rolls.
            for (int k = 0; k < 16; k++)
            {
                float a = k * Mathf.PI / 8f;
                var radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0);
                var tangent = new Vector3(-radial.y, radial.x, 0);
                hardware.Strut(Along(.70f) + radial * 1.34f + tangent * .19f,
                    Along(.74f) + radial * 2.37f, Vector3.forward * .16f, tangent * .037f);
            }
            var structure = MeshObject(owner, "AAC-29 bypass frames and stators",
                Draft.StructuralMesh(frames, longerons, hardware), Aac29EngineInteriorFinish.Frames);
            structure.sharedMaterials = new[] { Aac29EngineInteriorFinish.Frames, Aac29EngineInteriorFinish.Rails, Frame };
            return new[] {
                MeshObject(owner, "AAC-29 compressor casing", draft.Mesh("AAC-29 compressor casing"), Core),
                structure,
                MeshObject(owner, "AAC-29 hydraulic and accessory lines", plumbing.Mesh("AAC-29 hydraulic and accessory lines"), Lines)
            };
        }

        internal static GameObject ExposedMount(Transform owner, Vector3 center, Vector3 up, Vector3 longitudinal)
        {
            var draft = new Draft();
            var across = Vector3.Cross(up, longitudinal).normalized;
            draft.Strut(center - longitudinal * 1.34f, center + longitudinal * 1.34f, across * .61f, up * .095f);
            foreach (float end in new[] { -.74f, .78f })
            {
                var anchor = center + longitudinal * end;
                draft.Strut(anchor + up * .05f, anchor - up * .31f, across * .26f, longitudinal * .22f);
                draft.Tube(anchor + across * .35f, anchor + across * .45f - up * .34f, .076f, .063f, 8);
            }
            return MeshObject(owner, "AAC-29 exposed engine mount", draft.Mesh("AAC-29 exposed engine mount"), Fracture).gameObject;
        }

        private static Material Finish(ref Material material, string name, Color color, float metal)
        {
            if (material) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            material.SetColor("_BaseColor", color);
            material.SetTexture("_BaseMap", MetalGrain());
            material.SetFloat("_Metallic", metal);
            material.SetFloat("_Smoothness", .37f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            return material;
        }

        private static Texture2D MetalGrain()
        {
            if (metalGrain) return metalGrain;
            const int size = 128;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float patches = Mathf.PerlinNoise(11f + x / 24f, 17f + y / 25f);
                    float brushing = Mathf.PerlinNoise(x / 54f, y * .67f);
                    byte value = (byte)(188f + patches * 34f + brushing * 25f);
                    pixels[y * size + x] = new Color32(value, value, value, 255);
                }
            metalGrain = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "AAC-29 brushed and heat-stained metal", wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            metalGrain.SetPixels32(pixels);
            metalGrain.Apply(true, true);
            return metalGrain;
        }

        internal static void MetalUv(Mesh mesh)
        {
            var positions = mesh.vertices;
            var normals = mesh.normals;
            var uv = new Vector2[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                var p = positions[i];
                var n = normals[i];
                uv[i] = Mathf.Abs(n.z) > .7f ? new Vector2(p.x, p.y) * 1.37f
                    : new Vector2(p.z * 1.4f, (p.x + p.y) * 1.3f);
            }
            mesh.uv = uv;
        }

        internal static Renderer MeshObject(Transform owner, string name, Mesh mesh, Material material)
        {
            var item = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            item.layer = owner.gameObject.layer;
            item.transform.SetParent(owner, false);
            item.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = item.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        private sealed class Draft
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<int> indices = new List<int>();
            private readonly List<Vector2> uv = new List<Vector2>();

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0 = 0f, float u1 = 1f)
            {
                int i = vertices.Count;
                vertices.Add(a);
                vertices.Add(b);
                vertices.Add(c);
                vertices.Add(d);
                indices.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
                uv.Add(new Vector2(u0, 0f));
                uv.Add(new Vector2(u1, 0f));
                uv.Add(new Vector2(u1, 1f));
                uv.Add(new Vector2(u0, 1f));
            }

            private static Vector3 Corner(Vector3 center, Vector3 x, Vector3 y, int i) =>
                center + (i == 0 || i == 3 ? -x : x) + (i < 2 ? -y : y);

            internal void Strut(Vector3 start, Vector3 end, Vector3 halfWidth, Vector3 halfHeight, float? phase = null)
            {
                for (int i = 0; i < 4; i++)
                {
                    int next = (i + 1) % 4;
                    if (phase.HasValue)
                    {
                        float startU = phase.Value;
                        float endU = startU + Vector3.Distance(start, end) / .82f;
                        Quad(Corner(start, halfWidth, halfHeight, next), Corner(end, halfWidth, halfHeight, next),
                            Corner(end, halfWidth, halfHeight, i), Corner(start, halfWidth, halfHeight, i), startU, endU);
                    }
                    else Quad(Corner(start, halfWidth, halfHeight, i), Corner(start, halfWidth, halfHeight, next),
                        Corner(end, halfWidth, halfHeight, next), Corner(end, halfWidth, halfHeight, i));
                }
                Quad(Corner(start, halfWidth, halfHeight, 3), Corner(start, halfWidth, halfHeight, 2),
                    Corner(start, halfWidth, halfHeight, 1), Corner(start, halfWidth, halfHeight, 0));
                Quad(Corner(end, halfWidth, halfHeight, 0), Corner(end, halfWidth, halfHeight, 1),
                    Corner(end, halfWidth, halfHeight, 2), Corner(end, halfWidth, halfHeight, 3));
            }

            internal void Ring(Vector3 center, float outer, float inner, float width, float phase = 0f)
            {
                Vector3 near = center - Vector3.forward * (width * .5f);
                Vector3 far = center + Vector3.forward * (width * .5f);
                int repeats = Mathf.RoundToInt(outer * 3.5f);
                Tube(near, far, outer, outer, 24, repeats, phase);
                Tube(far, near, inner, inner, 24, repeats, phase);
                Tube(near, near, inner, outer, 24, repeats, phase);
                Tube(far, far, outer, inner, 24, repeats, phase);
            }

            internal void Tube(Vector3 start, Vector3 end, float r0, float r1, int sides, float repeats = 1f, float phase = 0f)
            {
                var axis = (end - start).normalized;
                if (axis == Vector3.zero) axis = Vector3.forward;
                Vector3 x = Vector3.Cross(Mathf.Abs(axis.y) < .8f ? Vector3.up : Vector3.right, axis).normalized;
                Vector3 y = Vector3.Cross(axis, x);
                Vector3 Radial(int index)
                {
                    float a = index * Mathf.PI * 2f / sides;
                    return x * Mathf.Cos(a) + y * Mathf.Sin(a);
                }
                for (int i = 0; i < sides; i++)
                {
                    var a = Radial(i);
                    var b = Radial(i + 1);
                    Quad(start + a * r0, start + b * r0, end + b * r1, end + a * r1,
                        phase + repeats * i / sides, phase + repeats * (i + 1) / sides);
                }
            }

            internal static Mesh StructuralMesh(Draft frames, Draft rails, Draft supports)
            {
                var sections = new[] { frames, rails, supports };
                var mesh = new Mesh { name = "AAC-29 finished internal structure", subMeshCount = sections.Length };
                mesh.SetVertices(sections.SelectMany(section => section.vertices).ToList());
                int offset = 0;
                for (int i = 0; i < sections.Length; i++)
                {
                    var section = sections[i];
                    mesh.SetTriangles(section.indices, i, false, offset);
                    offset += section.vertices.Count;
                }
                mesh.RecalculateNormals();
                MetalUv(mesh);
                var uv = mesh.uv;
                frames.uv.CopyTo(uv, 0);
                rails.uv.CopyTo(uv, frames.vertices.Count);
                mesh.uv = uv;
                mesh.RecalculateTangents();
                mesh.RecalculateBounds();
                return mesh;
            }

            internal Mesh Mesh(string name)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(vertices);
                mesh.SetTriangles(indices, 0);
                mesh.RecalculateNormals();
                MetalUv(mesh);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
