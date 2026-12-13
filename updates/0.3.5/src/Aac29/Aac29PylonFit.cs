using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29PylonFit
    {
        internal static void AlignAftLip(Transform nacelle, Vector3 axis)
        {
            var filter = PaintedShell(nacelle);
            var source = filter.sharedMesh;
            var vertices = source.vertices;
            var normals = source.normals;
            int adjusted = 0;
            for (int i = 0; i < vertices.Length; i++)
            {
                var point = vertices[i];
                if (point.z < 2.74f || point.z >= 3.052f) continue;
                var radial = new Vector3(point.x - axis.x, point.y - axis.y, 0f);
                if (radial.sqrMagnitude < 1.70f * 1.70f) continue;
                var outward = radial.normalized;
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, .83f, outward.y));
                if (blend <= 0f) continue;
                point.z = Mathf.Lerp(point.z, 3.052f, blend);
                vertices[i] = point;
                normals[i] = Vector3.Slerp(normals[i], outward, .36f * blend).normalized;
                adjusted++;
            }
            if (adjusted == 0) throw new System.InvalidOperationException("AAC-29 aft cowl edge could not be fitted.");
            var shaped = Object.Instantiate(source);
            shaped.name = source.name + " fitted aft lip";
            shaped.vertices = vertices;
            shaped.normals = normals;
            shaped.RecalculateBounds();
            filter.sharedMesh = shaped;
        }

        internal static Renderer Build(Transform owner, Transform pylon, Vector3 axis)
        {
            var skin = PaintedShell(owner);
            var nacelle = new SkinSection(skin.sharedMesh);
            var support = new SkinSection(pylon.GetComponentInChildren<MeshFilter>(true).sharedMesh);
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var paint = new List<int>();
            var seal = new List<int>();
            const int rows = 21, columns = 11;
            const float buriedEdge = -.026f;
            const float aftStart = 2.36f, aftEnd = 3.84f, forwardEnd = 6.32f;
            const float aftWidth = .54f, shoulderWidth = 1.10f;
            int capSize = rows * columns;
            foreach (bool upper in new[] { true, false })
                for (int j = 0; j < rows; j++)
                {
                    float along = j / (rows - 1f);
                    float z = Mathf.Lerp(aftStart, forwardEnd, along);
                    float aftBlend = Mathf.InverseLerp(aftStart, aftEnd, z);
                    float halfWidth = z < aftEnd
                        ? Mathf.Lerp(aftWidth, shoulderWidth, Mathf.SmoothStep(0f, 1f, aftBlend))
                        : Mathf.Lerp(shoulderWidth, .47f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(aftEnd, forwardEnd, z)));
                    float endBlend = Mathf.SmoothStep(0f, 1f, Mathf.Min(along, 1f - along) / .22f);
                    for (int i = 0; i < columns; i++)
                    {
                        float width = Mathf.Lerp(-1f, 1f, i / (columns - 1f));
                        float x = axis.x + width * halfWidth;
                        var surface = nacelle.Sample(x, z, highest: true);
                        var panel = support.Sample(axis.x + width * .30f, z, highest: false);
                        float rise = Mathf.Clamp(panel.Height - surface.Height + .045f, .048f, .42f);
                        float shoulder = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Abs(width));
                        // Span the step between the exhaust skin and main cowl.
                        // These two sections straddle the scalloped aft lip.
                        if (z < aftEnd)
                        {
                            var exhaust = nacelle.Sample(axis.x + width * aftWidth, aftStart, highest: true);
                            var cowl = nacelle.Sample(axis.x + width * shoulderWidth, aftEnd, highest: true);
                            float fair = Mathf.Lerp(exhaust.Height, cowl.Height, aftBlend);
                            rise = Mathf.Max(rise, fair - surface.Height + .075f);
                        }
                        // Taper the skirt into the actual cowl. Its perimeter and
                        // seams sit under the visible shell even at the narrow ends.
                        float offset = upper ? buriedEdge + endBlend * shoulder * rise : -.068f;
                        vertices.Add(new Vector3(x, surface.Height + offset, z));
                        uvs.Add(surface.Uv);
                    }
                }

            void Quad(List<int> list, int a, int b, int c, int d)
                => list.AddRange(new[] { a, b, c, a, c, d });

            for (int j = 0; j < rows - 1; j++)
            {
                int a = j * columns, b = a + columns, end = columns - 1;
                for (int i = 0; i < end; i++) Quad(paint, a + i, b + i, b + i + 1, a + i + 1);
                Quad(seal, a, a + capSize, b + capSize, b);
                Quad(seal, b + end, b + capSize + end, a + capSize + end, a + end);
            }
            int last = capSize - columns;
            for (int i = 0; i < columns - 1; i++)
            {
                Quad(seal, i, i + 1, i + 1 + capSize, i + capSize);
                Quad(seal, last + i + 1, last + i, last + i + capSize, last + i + 1 + capSize);
            }
            var mesh = new Mesh { name = "AAC-29 nacelle pylon saddle", subMeshCount = 2 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(paint, 0);
            mesh.SetTriangles(seal, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            var finish = skin.GetComponent<MeshRenderer>().sharedMaterial;
            var renderer = Aac29EngineStructure.MeshObject(owner, "AAC-29 nacelle pylon saddle", mesh, finish);
            renderer.sharedMaterials = new[] { finish, finish };
            return renderer;
        }

        private static MeshFilter PaintedShell(Transform owner) => owner.GetComponentsInChildren<MeshFilter>(true)
            .Single(filter => filter.GetComponent<MeshRenderer>().sharedMaterial.name == "SHGT_LiveryPaintTwoSided");

        private sealed class SkinSection
        {
            private readonly Vector3[] positions;
            private readonly Vector2[] uv;
            private readonly int[] indices;

            internal SkinSection(Mesh mesh)
            {
                positions = mesh.vertices;
                uv = mesh.uv;
                indices = mesh.triangles;
            }

            internal (float Height, Vector2 Uv) Sample(float x, float z, bool highest)
            {
                float height = highest ? float.NegativeInfinity : float.PositiveInfinity;
                Vector2 texel = Vector2.zero;
                for (int i = 0; i < indices.Length; i += 3)
                {
                    var a = positions[indices[i]];
                    var u = positions[indices[i + 1]] - a;
                    var v = positions[indices[i + 2]] - a;
                    float determinant = u.x * v.z - u.z * v.x;
                    if (Mathf.Abs(determinant) < 1e-6f) continue;
                    float dx = x - a.x, dz = z - a.z;
                    float b = (dx * v.z - dz * v.x) / determinant;
                    float c = (u.x * dz - u.z * dx) / determinant;
                    if (b < 0f || c < 0f || b + c > 1f) continue;
                    float y = a.y + b * u.y + c * v.y;
                    if (highest ? y <= height : y >= height) continue;
                    height = y;
                    texel = uv[indices[i]] * (1f - b - c) + uv[indices[i + 1]] * b + uv[indices[i + 2]] * c;
                }
                if (float.IsInfinity(height))
                    throw new System.InvalidOperationException($"AAC-29 pylon seam has no skin at x={x:F2} z={z:F2}.");
                return (height, texel);
            }
        }
    }
}
