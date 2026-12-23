using System;
using System.Collections.Generic;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    internal static class SuperheavyGearExterior
    {
        internal const int MainLeaves = 12;
        internal const int NoseLeft = 38;
        internal const int NoseRight = 39;
        private const float MainTransverseSeam = .022f;
        private const float MainCentreSeam = .019f;

        private sealed class Door
        {
            internal MeshFilter Filter;
            internal Vector3[] Points;
            internal List<int>[] Indices;
            internal bool[] Skin;
            internal Bounds Panel;
            internal int HiddenHinges;
        }

        internal sealed class Layout
        {
            internal Mesh Original;
            internal Mesh Exterior;
            internal readonly Dictionary<Mesh, Mesh> Painted = new Dictionary<Mesh, Mesh>();

            internal Mesh Paint(Mesh paint, List<Mesh> owned)
            {
                if (!paint || paint == Original || paint == Exterior)
                    return paint == Original ? Exterior : paint;
                if (Painted.TryGetValue(paint, out Mesh saved))
                    return saved;
                if (!paint.isReadable || paint.vertexCount != Original.vertexCount || paint.subMeshCount != Original.subMeshCount)
                    return Painted[paint] = paint;
                Vector3[] expected = Original.vertices;
                Vector3[] actual = paint.vertices;
                for (int i = 0; i < actual.Length; i++)
                    if ((actual[i] - expected[i]).sqrMagnitude > .000001f)
                        return Painted[paint] = paint;
                Mesh finish = UnityEngine.Object.Instantiate(paint);
                finish.name = paint.name + " | flush landing gear exterior";
                finish.vertices = Exterior.vertices;
                for (int sub = 0; sub < finish.subMeshCount; sub++)
                    finish.SetTriangles(Exterior.GetTriangles(sub), sub, false);
                finish.RecalculateBounds();
                owned.Add(finish);
                return Painted[paint] = finish;
            }
        }

        internal static int Finish(Transform airframe, MeshFilter[] filters, Dictionary<MeshFilter, Layout> layouts,
            List<Mesh> owned, out int hingeIslands)
        {
            var doors = new Door[filters.Length];
            for (int index = 0; index < doors.Length; index++)
                if (index < MainLeaves || index == NoseLeft || index == NoseRight)
                    doors[index] = ReadDoor(airframe, filters[index], index >= NoseLeft);

            hingeIslands = 0;
            int count = 0;
            for (int index = 0; index < doors.Length; index++)
            {
                Door door = doors[index];
                if (door == null)
                    continue;

                if (index < MainLeaves)
                {
                    int section = index % 6;
                    Door forward = section >= 2 ? doors[index - 2] : null;
                    Door aft = section < 4 ? doors[index + 2] : null;
                    Door across = doors[index ^ 1];
                    ShapeMainSeams(door, forward, aft, across, (index & 1) == 0);
                }
                else
                {
                    ShapeNoseRim(door);
                }

                Mesh original = door.Filter.sharedMesh;
                Mesh finish = UnityEngine.Object.Instantiate(original);
                finish.name = original.name + " | flush landing gear exterior";
                Matrix4x4 local = door.Filter.transform.worldToLocalMatrix * airframe.localToWorldMatrix;
                Vector3[] vertices = original.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    if (door.Skin[i])
                        vertices[i] = local.MultiplyPoint3x4(door.Points[i]);
                finish.vertices = vertices;
                for (int sub = 0; sub < door.Indices.Length; sub++)
                    finish.SetTriangles(door.Indices[sub], sub, false);
                finish.RecalculateBounds();
                door.Filter.sharedMesh = finish;
                layouts.Add(door.Filter, new Layout { Original = original, Exterior = finish });
                owned.Add(finish);
                hingeIslands += door.HiddenHinges;
                count++;
            }
            return count;
        }

        private static void ShapeMainSeams(Door door, Door forward, Door aft, Door across, bool inboard)
        {
            Bounds panel = door.Panel;
            float minX = Mathf.Min(Mathf.Abs(panel.min.x), Mathf.Abs(panel.max.x));
            float maxX = Mathf.Max(Mathf.Abs(panel.min.x), Mathf.Abs(panel.max.x));
            float growForward = forward == null ? 0f : Extension(forward.Panel.min.z - panel.max.z, MainTransverseSeam);
            float growAft = aft == null ? 0f : Extension(panel.min.z - aft.Panel.max.z, MainTransverseSeam);
            float growCentre = 0f;
            if (across != null)
            {
                Bounds other = across.Panel;
                float otherEdge = inboard ? Mathf.Min(Mathf.Abs(other.min.x), Mathf.Abs(other.max.x)) :
                    Mathf.Max(Mathf.Abs(other.min.x), Mathf.Abs(other.max.x));
                growCentre = Extension(inboard ? otherEdge - maxX : minX - otherEdge, MainCentreSeam);
            }

            for (int i = 0; i < door.Points.Length; i++)
            {
                if (!door.Skin[i])
                    continue;
                Vector3 point = door.Points[i];
                float x = Mathf.Abs(point.x);
                float toCentreSeam = inboard ? maxX - x : x - minX;
                point.z += growForward * EdgeWeight(panel.max.z - point.z, .13f) -
                    growAft * EdgeWeight(point.z - panel.min.z, .13f);
                point.x += Mathf.Sign(point.x) * (inboard ? 1f : -1f) * growCentre * EdgeWeight(toCentreSeam, .065f);
                if (!inboard)
                {
                    // Align the outside edge to the fixed pod's inclined lip.
                    // Leave a visible seam and preserve the original hinge line.
                    float atRim = EdgeWeight(maxX - x, .085f);
                    point.x += Mathf.Sign(point.x) * .005f * atRim;
                    point.y += .005f * atRim;
                }
                door.Points[i] = point;
            }
        }

        private static void ShapeNoseRim(Door door)
        {
            // The closed door follows the loft. Narrow the forward and
            // hinge-side seams where the vertical cut wall was exposed.
            float outer = Mathf.Max(Mathf.Abs(door.Panel.min.x), Mathf.Abs(door.Panel.max.x));
            for (int i = 0; i < door.Points.Length; i++)
            {
                if (!door.Skin[i])
                    continue;
                Vector3 point = door.Points[i];
                point.z += .003f * EdgeWeight(door.Panel.max.z - point.z, .075f);
                point.x += Mathf.Sign(point.x) * .003f * EdgeWeight(outer - Mathf.Abs(point.x), .075f);
                door.Points[i] = point;
            }
        }

        private static float Extension(float gap, float seam) => gap < .110f ? Mathf.Max(0f, (gap - seam) * .5f) : 0f;
        private static float EdgeWeight(float distance, float width) => 1f - Mathf.SmoothStep(0f, 1f, distance / width);

        private static Door ReadDoor(Transform airframe, MeshFilter filter, bool nose)
        {
            if (!filter || !filter.sharedMesh || !filter.sharedMesh.isReadable)
                return null;
            Mesh mesh = filter.sharedMesh;
            Matrix4x4 toAirframe = airframe.worldToLocalMatrix * filter.transform.localToWorldMatrix;
            Vector3[] points = mesh.vertices;
            if (points.Length == 0)
                return null;
            var parents = new int[points.Length];
            var welded = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < points.Length; i++)
            {
                // The FBX has separate vertices across UV and hard-normal seams.
                var key = Vector3Int.RoundToInt(toAirframe.MultiplyPoint3x4(points[i]) * 5000f);
                if (!welded.TryGetValue(key, out int index))
                    welded.Add(key, index = i);
                parents[i] = index;
                points[i] = toAirframe.MultiplyPoint3x4(points[i]);
            }
            var triangles = new int[mesh.subMeshCount][];
            for (int sub = 0; sub < triangles.Length; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles)
                    return null;
                int[] indices = triangles[sub] = mesh.GetTriangles(sub);
                for (int t = 0; t < indices.Length; t += 3)
                {
                    int root = Root(parents, indices[t]);
                    parents[Root(parents, indices[t + 1])] = root;
                    parents[Root(parents, indices[t + 2])] = root;
                }
            }

            var components = new Dictionary<int, Bounds>();
            for (int i = 0; i < points.Length; i++)
            {
                int root = Root(parents, i);
                if (!components.TryGetValue(root, out Bounds bounds))
                    bounds = new Bounds(points[i], Vector3.zero);
                bounds.Encapsulate(points[i]);
                components[root] = bounds;
            }
            int skin = -1;
            float skinArea = 0f;
            var hingeRoots = new HashSet<int>();
            Vector3 hinge = airframe.InverseTransformPoint(filter.transform.parent.position);
            foreach (var entry in components)
            {
                Bounds bounds = entry.Value;
                Vector3 size = bounds.size;
                float footprint = size.x * size.z;
                if (footprint > skinArea)
                {
                    skinArea = footprint;
                    skin = entry.Key;
                }
                // The two main pins or four nose pin/arm shells were baked in
                // with the painted skin. Keep the broad skin and the inner rib.
                if (size.z > .015f && size.z < .29f && size.x > .03f && size.x < .19f &&
                    size.y > .04f && size.y < .16f && Mathf.Abs(bounds.center.x - hinge.x) < .13f)
                    hingeRoots.Add(entry.Key);
            }
            if (skinArea < 3f || hingeRoots.Count != (nose ? 4 : 2))
                return null;

            var door = new Door
            {
                Filter = filter,
                Points = points,
                Panel = components[skin],
                HiddenHinges = hingeRoots.Count,
                Skin = new bool[points.Length],
                Indices = new List<int>[triangles.Length],
            };
            for (int i = 0; i < points.Length; i++)
                door.Skin[i] = Root(parents, i) == skin;
            for (int sub = 0; sub < triangles.Length; sub++)
            {
                int[] slice = triangles[sub];
                var remaining = door.Indices[sub] = new List<int>(slice.Length);
                for (int t = 0; t < slice.Length; t += 3)
                {
                    if (hingeRoots.Contains(Root(parents, slice[t])))
                        continue;
                    remaining.Add(slice[t]);
                    remaining.Add(slice[t + 1]);
                    remaining.Add(slice[t + 2]);
                }
            }
            return door;
        }

        private static int Root(int[] parents, int vertex)
        {
            while (parents[vertex] != vertex)
            {
                parents[vertex] = parents[parents[vertex]];
                vertex = parents[vertex];
            }
            return vertex;
        }
    }
}
