using System.Collections.Generic;
using BepInEx.Logging;
using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    // Thin lands on the inner face of the moving doors. The part on one leaf
    // underlaps its neighbour when stowed, leaving a visible service seam in the skin.
    internal sealed class SuperheavyGearDoorSeals : MonoBehaviour
    {
        private static Material sealMaterial;
        private readonly List<Mesh> meshes = new List<Mesh>(8);
        private readonly List<Mesh> exteriorMeshes = new List<Mesh>(14);
        private readonly Dictionary<MeshFilter, SuperheavyGearExterior.Layout> exteriorLayouts = new Dictionary<MeshFilter, SuperheavyGearExterior.Layout>(14);

        internal static Mesh PaintedExterior(MonoBehaviour owner, MeshFilter filter, Mesh paint)
        {
            return owner.TryGetComponent<SuperheavyGearDoorSeals>(out var shell) &&
                shell.exteriorLayouts.TryGetValue(filter, out var layout) ? layout.Paint(paint, shell.exteriorMeshes) : paint;
        }

        internal static void Attach(Aircraft aircraft, GameObject animationHost, AnimationClip clip, ManualLogSource log)
        {
            if (aircraft.TryGetComponent<SuperheavyGearDoorSeals>(out _))
                return;
            var doors = new MeshFilter[SuperheavyGearExterior.NoseRight + 1];
            foreach (var filter in SuperheavyNativeDamage.Components<MeshFilter>(aircraft))
            {
                const string prefix = "SHGT_GearDoor_";
                string name = filter.name;
                if (name.Length != prefix.Length + 7 || !name.StartsWith(prefix, System.StringComparison.Ordinal) ||
                    !name.EndsWith("_Mesh", System.StringComparison.Ordinal) ||
                    !int.TryParse(name.Substring(prefix.Length, 2), out int index) || index < 0 || index >= doors.Length)
                    continue;
                doors[index] = filter;
            }
            if (!sealMaterial)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (!shader)
                    return;
                sealMaterial = new Material(shader) { name = "Landing gear door seal and rebate" };
                sealMaterial.SetColor("_BaseColor", new Color(.115f, .128f, .13f));
                sealMaterial.SetFloat("_Metallic", .2f);
                sealMaterial.SetFloat("_Smoothness", .28f);
                sealMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            }
            var detail = aircraft.gameObject.AddComponent<SuperheavyGearDoorSeals>();
            try
            {
                clip.SampleAnimation(animationHost, clip.length);
                for (int side = 0; side < SuperheavyGearExterior.MainLeaves; side += 6)
                    for (int lane = 0; lane < 2; lane++)
                        for (int section = 0; section < 2; section++)
                        {
                            int index = side + lane + section * 2;
                            if (doors[index] && doors[index].sharedMesh && doors[index + 2] && doors[index + 2].sharedMesh)
                                detail.AddRebate(aircraft.transform, doors[index], doors[index + 2]);
                        }
                int finished = SuperheavyGearExterior.Finish(aircraft.transform, doors, detail.exteriorLayouts, detail.exteriorMeshes, out int hinges);
                log.LogInfo($"Landing gear: {finished}/14 flush exterior leaves fitted, {hinges} exposed hinge shells removed.");
            }
            finally
            {
                clip.SampleAnimation(animationHost, 0f);
            }
            log.LogInfo($"Landing gear: {detail.meshes.Count}/8 transverse door rebates fitted.");
        }

        private void AddRebate(Transform aircraft, MeshFilter forward, MeshFilter aft)
        {
            var ahead = LocalBounds(aircraft, forward);
            var behind = LocalBounds(aircraft, aft);
            float gap = ahead.min.z - behind.max.z;
            if (gap < .009f || gap > .35f)
                return;
            float inner = Mathf.Max(ahead.min.x, behind.min.x) + .014f;
            float outer = Mathf.Min(ahead.max.x, behind.max.x) - .014f;
            if (outer - inner < .5f)
                return;

            // The factory's two side fairings are curved across the opening. Use
            // the door profile's curvature so the land remains behind the skin.
            float z0 = behind.max.z - .018f;
            float z1 = ahead.min.z + .055f;
            float y0 = Mathf.Max(ahead.min.y, behind.min.y) + .055f;
            const int cells = 6;
            var vertices = new Vector3[(cells + 1) * 2];
            var indices = new int[cells * 6];
            var door = forward.transform.parent;
            for (int i = 0; i <= cells; i++)
            {
                float x = Mathf.Lerp(inner, outer, i / (float)cells);
                float u = (Mathf.Abs(x) - 4.85f) / 1.2f;
                float y = y0 + .13f * u * u;
                vertices[2 * i] = door.InverseTransformPoint(aircraft.TransformPoint(new Vector3(x, y, z0)));
                vertices[2 * i + 1] = door.InverseTransformPoint(aircraft.TransformPoint(new Vector3(x, y, z1)));
                if (i == cells) continue;
                int first = i * 2;
                int n = i * 6;
                indices[n] = first;
                indices[n + 1] = first + 2;
                indices[n + 2] = first + 1;
                indices[n + 3] = first + 1;
                indices[n + 4] = first + 2;
                indices[n + 5] = first + 3;
            }
            var mesh = new Mesh { name = "Main door internal joint rebate", vertices = vertices, triangles = indices };
            mesh.RecalculateNormals();
            meshes.Add(mesh);
            var piece = new GameObject("Main door internal joint rebate");
            piece.transform.SetParent(door, false);
            piece.AddComponent<MeshFilter>().sharedMesh = mesh;
            piece.AddComponent<MeshRenderer>().sharedMaterial = sealMaterial;
        }

        private static Bounds LocalBounds(Transform aircraft, MeshFilter filter)
        {
            Bounds local = filter.sharedMesh.bounds;
            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var bit = new Vector3(i % 2, i / 2 % 2, i / 4);
                var corner = local.min + Vector3.Scale(local.size, bit);
                var point = aircraft.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (i == 0) bounds.center = point;
                else bounds.Encapsulate(point);
            }
            return bounds;
        }

        private void OnDestroy()
        {
            foreach (var mesh in meshes)
                if (mesh) Destroy(mesh);
            foreach (var mesh in exteriorMeshes)
                if (mesh) Destroy(mesh);
        }
    }
}
