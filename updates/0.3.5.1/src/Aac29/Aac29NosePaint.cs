using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    public sealed class Aac29NosePaint : MonoBehaviour
    {
        private sealed class Region
        {
            internal int Mip, X, Y, Width, Height;
            internal byte[] Bc1;
        }

        private static readonly Lazy<Dictionary<string, Region[]>> Corrections =
            new Lazy<Dictionary<string, Region[]>>(ReadCorrections);
        private Texture2D original, cleaned;
        private int mipLimit;

        internal Texture2D Select(Texture2D source)
        {
            if (!source) { Release(); original = null; return source; }
            int limit = source.activeMipmapLimit;
            if (original == source && mipLimit == limit) return cleaned ? cleaned : source;
            Release();
            original = source;
            mipLimit = limit;
            if (source.format != TextureFormat.DXT1 || source.width != 8192 || source.height != 4096 ||
                (SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0 || !Corrections.Value.TryGetValue(source.name, out var regions))
                return source;

            // Keep the imported atlas compressed. The small BC1 regions replace
            // the nose numbers on this airframe only, including its lower mips.
            var result = new Texture2D(source.width, source.height, source.graphicsFormat, source.mipmapCount,
                source.mipmapLimitGroup, TextureCreationFlags.MipChain | TextureCreationFlags.DontInitializePixels)
            {
                name = source.name + " AAC-29 nose",
                ignoreMipmapLimit = source.ignoreMipmapLimit,
                wrapModeU = source.wrapModeU,
                wrapModeV = source.wrapModeV,
                anisoLevel = source.anisoLevel,
                filterMode = source.filterMode,
                mipMapBias = source.mipMapBias
            };
            result.Apply(false, true);
            Graphics.CopyTexture(source, result);
            foreach (var region in regions)
            {
                if (region.Mip < limit || region.Mip >= source.mipmapCount) continue;
                var patch = new Texture2D(region.Width, region.Height, source.graphicsFormat, 1, TextureCreationFlags.None);
                try
                {
                    patch.LoadRawTextureData(region.Bc1);
                    patch.Apply(false, true);
                    // Unity offsets the destination coordinates by its mip limit.
                    Graphics.CopyTexture(patch, 0, 0, 0, 0, region.Width, region.Height,
                        result, 0, region.Mip - limit, region.X << limit, region.Y << limit);
                }
                finally { Destroy(patch); }
            }
            cleaned = result;
            return cleaned;
        }

        private void OnDestroy() => Release();

        private void Release()
        {
            if (cleaned) Destroy(cleaned);
            cleaned = null;
        }

        private static Dictionary<string, Region[]> ReadCorrections()
        {
            using (var stream = typeof(Aac29NosePaint).Assembly.GetManifestResourceStream("AAC29.NosePaint"))
            using (var reader = new BinaryReader(stream))
            {
                if (reader.ReadUInt32() != 0x41323950) throw new InvalidDataException("AAC-29 nose paint version.");
                var result = new Dictionary<string, Region[]>(StringComparer.Ordinal);
                int count = reader.ReadByte();
                for (int i = 0; i < count; i++)
                {
                    string name = reader.ReadString();
                    var regions = new Region[reader.ReadByte()];
                    for (int j = 0; j < regions.Length; j++)
                    {
                        var region = new Region { Mip = reader.ReadByte(), X = reader.ReadUInt16(), Y = reader.ReadUInt16(),
                            Width = reader.ReadUInt16(), Height = reader.ReadUInt16() };
                        region.Bc1 = reader.ReadBytes(region.Width * region.Height / 2);
                        regions[j] = region;
                    }
                    result.Add(name, regions);
                }
                return result;
            }
        }
    }
}
