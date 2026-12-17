using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29Meshes
    {
        private sealed class Entry
        {
            internal Mesh Mesh;
            internal Material Material;
        }

        private static Dictionary<string, List<Entry>> assets;

        private static void Load()
        {
            if (assets != null) return;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("AAC-29 needs the game's URP Lit shader.");
            var result = new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
            var materials = new Dictionary<(Color, bool), Material>();
            using (var stream = typeof(Aac29Meshes).Assembly.GetManifestResourceStream("AAC29.Meshes"))
            using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
            using (var reader = new BinaryReader(gzip))
            {
                if (reader.ReadUInt32() != 0x41323902) throw new InvalidDataException("AAC-29 mesh archive version.");
                int rows = reader.ReadInt32();
                if (rows < 20 || rows > 256) throw new InvalidDataException("AAC-29 mesh group count.");
                for (int row = 0; row < rows; row++)
                {
                    string name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
                    bool painted = reader.ReadBoolean();
                    var color = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    int vertexCount = reader.ReadInt32(), indexCount = reader.ReadInt32();
                    if (vertexCount < 3 || vertexCount > 250000 || indexCount < 3 || indexCount > 900000 || indexCount % 3 != 0)
                        throw new InvalidDataException("AAC-29 mesh dimensions: " + name);
                    var vertices = new Vector3[vertexCount];
                    var normals = new Vector3[vertexCount];
                    for (int i = 0; i < vertexCount; i++)
                    {
                        vertices[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        normals[i] = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        if (!Finite(vertices[i]) || !Finite(normals[i])) throw new InvalidDataException("AAC-29 nonfinite vertex: " + name);
                    }
                    Vector2[] paintUv = null;
                    if (painted)
                    {
                        paintUv = new Vector2[vertexCount];
                        for (int i = 0; i < vertexCount; i++) paintUv[i] = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    }
                    var triangles = new int[indexCount];
                    for (int i = 0; i < indexCount; i++)
                    {
                        triangles[i] = reader.ReadInt32();
                        if (triangles[i] < 0 || triangles[i] >= vertexCount) throw new InvalidDataException("AAC-29 mesh index: " + name);
                    }
                    var mesh = new Mesh { name = "AAC-29 " + name, indexFormat = vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    mesh.vertices = vertices;
                    mesh.normals = normals;
                    if (painted) mesh.uv = paintUv;
                    mesh.triangles = triangles;
                    mesh.RecalculateBounds();
                    if (!materials.TryGetValue((color, painted), out var material))
                    {
                        material = new Material(shader) { name = painted ? "SHGT_LiveryPaintTwoSided" : "AAC-29 engine and cradle finish" };
                        material.SetColor("_BaseColor", color);
                        bool chrome = color.r > .7f && color.b > .7f;
                        material.SetFloat("_Metallic", painted ? 0f : chrome ? .8f : .25f);
                        material.SetFloat("_Smoothness", chrome ? .75f : .35f);
                        materials.Add((color, painted), material);
                    }
                    if (!result.TryGetValue(name, out var entries)) result.Add(name, entries = new List<Entry>());
                    entries.Add(new Entry { Mesh = mesh, Material = material });
                }
                if (gzip.ReadByte() != -1) throw new InvalidDataException("Unexpected AAC-29 mesh archive data.");
            }
            assets = result;
        }

        private static bool Finite(Vector3 v) => !(float.IsNaN(v.sqrMagnitude) || float.IsInfinity(v.sqrMagnitude));

        internal static Transform Attach(string key, Transform aircraft, Transform owner)
        {
            Load();
            if (!assets.TryGetValue(key, out var entries)) return null;
            var root = new GameObject("AAC-29 " + key).transform;
            root.SetParent(aircraft, false);
            root.SetParent(owner, true);
            foreach (var entry in entries)
            {
                var part = new GameObject(entry.Mesh.name);
                part.layer = owner.gameObject.layer;
                part.transform.SetParent(root, false);
                part.AddComponent<MeshFilter>().sharedMesh = entry.Mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = entry.Material;
            }
            return root;
        }

        internal static (Material Paint, Material Chrome, Material Hardware, Material Pads) CradleFinish()
        {
            Load();
            const string reference = "dorsal-2";
            var beam = assets[reference + "/beam"].Select(entry => entry.Material);
            var bare = beam.Where(material => material.name != "SHGT_LiveryPaintTwoSided")
                .OrderBy(material => material.GetColor("_BaseColor").grayscale).ToArray();
            return (beam.Single(material => material.name == "SHGT_LiveryPaintTwoSided"), bare.Last(),
                assets[reference + "/fixed"].Select(entry => entry.Material)
                    .Single(material => material.name != "SHGT_LiveryPaintTwoSided"),
                bare.First());
        }

        internal static Bounds BoundsOf(string key)
        {
            Load();
            var entries = assets[key];
            var result = entries[0].Mesh.bounds;
            foreach (var entry in entries.Skip(1)) result.Encapsulate(entry.Mesh.bounds);
            return result;
        }
    }
}
