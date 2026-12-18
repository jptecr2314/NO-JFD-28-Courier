using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal sealed class CourierInteriorPanels : MonoBehaviour
    {
        private sealed class PanelSet
        {
            internal readonly string Resource, Region;
            internal readonly Dictionary<string, Dictionary<string, Mesh>> Meshes =
                new Dictionary<string, Dictionary<string, Mesh>>(StringComparer.OrdinalIgnoreCase);
            internal readonly Dictionary<string, Material> Materials =
                new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            internal PanelSet(string resource, string region)
            {
                Resource = resource;
                Region = region;
            }
        }

        private static readonly PanelSet[] Sets =
        {
            new PanelSet("Courier.WingLiners.", "wing"),
            new PanelSet("Courier.FuselagePanels.", "fuselage")
        };
        private readonly List<(AeroPart owner, MeshRenderer renderer)> panels =
            new List<(AeroPart owner, MeshRenderer renderer)>();

        internal void Bind(NativePartitionController graph, Aircraft aircraft)
        {
            if (panels.Count != 0)
                return;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader)
                return;
            string variant = aircraft.definition.jsonKey;
            foreach (var set in Sets)
            {
                LoadMeshes(set);
                if (!set.Meshes.TryGetValue(variant, out var sections))
                    continue;
                var material = MaterialFor(set, variant, shader);
                foreach (var section in sections)
                {
                    if (!graph.Parts.TryGetValue(section.Key, out var owner) || !owner)
                        continue;
                    var child = new GameObject("Internal " + set.Region + " panels | " + section.Key);
                    child.layer = owner.gameObject.layer;
                    child.transform.SetParent(owner.transform, false);
                    child.AddComponent<MeshFilter>().sharedMesh = section.Value;
                    var renderer = child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.enabled = false;
                    panels.Add((owner, renderer));
                }
            }
        }

        private void LateUpdate()
        {
            foreach (var panel in panels)
            {
                if (!panel.renderer || !panel.owner)
                    continue;
                bool visible = panel.owner.hitPoints < 80f || panel.owner.IsDetached();
                if (panel.renderer.enabled != visible)
                    panel.renderer.enabled = visible;
            }
        }

        private static void LoadMeshes(PanelSet set)
        {
            if (set.Meshes.Count != 0)
                return;
            using (var stream = typeof(CourierInteriorPanels).Assembly.GetManifestResourceStream(set.Resource + "Mesh"))
            using (var input = new BinaryReader(stream ?? throw new InvalidDataException(set.Resource + "Mesh")))
            {
                if (input.ReadInt32() != 1)
                    throw new InvalidDataException("Unsupported interior panel mesh format.");
                int variantCount = input.ReadInt32();
                for (int v = 0; v < variantCount; v++)
                {
                    string key = input.ReadString();
                    int sectionCount = input.ReadInt32();
                    var sections = new Dictionary<string, Mesh>(sectionCount);
                    for (int s = 0; s < sectionCount; s++)
                    {
                        string id = input.ReadString();
                        int vertexCount = input.ReadInt32();
                        var vertices = new Vector3[vertexCount];
                        var uv = new Vector2[vertexCount];
                        for (int i = 0; i < vertexCount; i++)
                        {
                            vertices[i] = new Vector3(input.ReadSingle(), input.ReadSingle(), input.ReadSingle());
                            uv[i] = new Vector2(input.ReadSingle(), input.ReadSingle());
                        }
                        var indices = new int[input.ReadInt32()];
                        for (int i = 0; i < indices.Length; i++)
                            indices[i] = input.ReadInt32();
                        var mesh = new Mesh { name = "Textured " + set.Region + " liners | " + key + " | " + id };
                        mesh.vertices = vertices;
                        mesh.uv = uv;
                        mesh.triangles = indices;
                        mesh.RecalculateNormals();
                        mesh.RecalculateTangents();
                        sections.Add(id, mesh);
                    }
                    set.Meshes.Add(key, sections);
                }
            }

        }

        private static Material MaterialFor(PanelSet set, string variant, Shader shader)
        {
            if (set.Materials.TryGetValue(variant, out var material))
                return material;
            material = new Material(shader) { name = "Mechanical " + set.Region + " panels | " + variant };
            material.SetTexture("_BaseMap", ReadTexture(set, variant + ".base", false));
            material.SetTexture("_BumpMap", ReadTexture(set, variant + ".normal", true));
            material.SetTexture("_MetallicGlossMap", ReadTexture(set, variant + ".finish", true));
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.SetFloat("_BumpScale", .62f);
            material.SetFloat("_Metallic", .35f);
            material.SetFloat("_Smoothness", .58f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            set.Materials.Add(variant, material);
            return material;
        }

        private static Texture2D ReadTexture(PanelSet set, string name, bool linear)
        {
            using (var source = typeof(CourierInteriorPanels).Assembly.GetManifestResourceStream(set.Resource + name))
            using (var bytes = new MemoryStream())
            {
                if (source == null)
                    throw new InvalidDataException(set.Resource + name);
                source.CopyTo(bytes);
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
                {
                    name = "Courier family " + set.Region + " panel " + name,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4
                };
                if (set.Region == "fuselage")
                    texture.wrapModeU = TextureWrapMode.Repeat;
                if (!ImageConversion.LoadImage(texture, bytes.ToArray()))
                    throw new InvalidDataException(set.Resource + name);
                texture.Compress(true);
                texture.Apply(false, true);
                return texture;
            }
        }
    }
}
