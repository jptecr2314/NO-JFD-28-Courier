using UnityEngine;

namespace Japensou.NuclearOption.Superheavy
{
    internal static class SuperheavyGearMetalFinish
    {
        private static readonly Finish[] Finishes =
        {
            new Finish("Zinc-grey strut coating", new Color32(208, 209, 205, 255), new Color32(104, 102, 95, 255), .04f, .56f, .68f, 256),
            new Finish("Satin alloy and hub", new Color32(177, 181, 182, 255), new Color32(86, 86, 81, 255), .47f, .50f, .63f, 256),
            new Finish("Oleo rod with seal wipe", new Color32(182, 190, 194, 255), new Color32(101, 103, 97, 255), .84f, .78f, .42f, 128),
            null, // Rubber has a tread and sidewall layout of its own.
            new Finish("Darkened steel and brake dust", new Color32(94, 97, 96, 255), new Color32(53, 52, 47, 255), .32f, .36f, .58f, 128),
            new Finish("Worn ochre witness band", new Color32(154, 122, 71, 255), new Color32(100, 78, 50, 255), .08f, .40f, .36f, 64)
        };

        internal static void Apply(Material material, int paletteSlot)
        {
            Finish finish = Finishes[paletteSlot];
            if (finish == null)
                return;
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_Metallic", finish.Metallic);
            material.SetFloat("_Smoothness", finish.Smoothness);
            material.SetTexture("_BaseMap", finish.Albedo);
            if (material.HasProperty("_SmoothnessTextureChannel"))
            {
                material.SetFloat("_SmoothnessTextureChannel", 1f);
                material.EnableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
                material.SetFloat("_Smoothness", 1f);
            }
        }

        internal static void Prepare()
        {
            foreach (Finish finish in Finishes)
                if (finish != null)
                    _ = finish.Albedo;
        }

        private sealed class Finish
        {
            internal readonly float Metallic;
            internal readonly float Smoothness;
            private readonly string name;
            private readonly Color32 clean;
            private readonly Color32 deposits;
            private readonly float dirtStrength;
            private readonly int size;
            private Texture2D albedo;

            internal Finish(string name, Color32 clean, Color32 deposits, float metallic, float smoothness, float dirtStrength, int size)
            {
                this.name = name;
                this.clean = clean;
                this.deposits = deposits;
                Metallic = metallic;
                Smoothness = smoothness;
                this.dirtStrength = dirtStrength;
                this.size = size;
            }

            internal Texture2D Albedo => albedo ? albedo : albedo = Bake();

            private Texture2D Bake()
            {
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                {
                    float axial = (y + .5f) / size;
                    for (int x = 0; x < size; x++)
                    {
                        float angle = (x + .5f) / size;
                        float depositShape = Noise(angle, axial, 12, 26, 31);
                        float depositLength = .09f + .13f * Noise(angle, axial, 10, 3, 11);
                        float atJoint = 1f - Mathf.SmoothStep(0f, 1f, axial / depositLength);
                        float oppositeJoint = 1f - Mathf.SmoothStep(0f, 1f, (1f - axial) / (.72f * depositLength));
                        float grime = dirtStrength * (atJoint + .60f * oppositeJoint) * (.49f + .51f * depositShape);
                        grime += .12f * Mathf.SmoothStep(0f, 1f, (depositShape - .60f) / .25f);

                        // Broad patching, fine casting grain and faint axial polishing.
                        float mottling = 25f * (Noise(angle, axial, 9, 14, 5) - .5f);
                        float grain = 12f * (Noise(angle, axial, size, size, 73) - .5f);
                        float buffing = 9f * (Noise(angle, axial, 89, 4, 9) - .5f);
                        float light = mottling + grain + buffing;
                        Color32 rgb = Color32.Lerp(clean, deposits, grime);
                        float gloss = Smoothness + .07f * (depositShape - .5f) - .21f * grime;
                        pixels[x + y * size] = new Color32(Byte(rgb.r + light), Byte(rgb.g + light), Byte(rgb.b + light), Byte(255f * gloss));
                    }
                }
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
                {
                    name = "Undercarriage | " + name + " base and smoothness",
                    filterMode = FilterMode.Trilinear,
                    anisoLevel = 4,
                    wrapModeU = TextureWrapMode.Repeat,
                    wrapModeV = TextureWrapMode.Clamp
                };
                texture.SetPixels32(pixels);
                texture.Apply(true, true);
                return texture;
            }
        }

        private static byte Byte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value), 0, 255);

        private static float Noise(float u, float v, int cellsU, int cellsV, int seed)
        {
            float x = u * cellsU, y = v * cellsV;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float tx = x - x0, ty = y - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);
            int x1 = (x0 + 1) % cellsU;
            return Mathf.Lerp(Mathf.Lerp(Sample(x0, y0, seed), Sample(x1, y0, seed), tx),
                Mathf.Lerp(Sample(x0, y0 + 1, seed), Sample(x1, y0 + 1, seed), tx), ty);
        }

        private static float Sample(int x, int y, int seed)
        {
            unchecked
            {
                uint hash = (uint)x * 2246822519u + (uint)y * 3266489917u + (uint)seed * 668265263u;
                hash = (hash ^ (hash >> 15)) * 2246822519u;
                hash ^= hash >> 13;
                return (hash & 65535u) / 65535f;
            }
        }
    }
}
