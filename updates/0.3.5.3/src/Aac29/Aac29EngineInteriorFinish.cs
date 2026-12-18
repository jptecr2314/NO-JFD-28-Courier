using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29EngineInteriorFinish
    {
        private const int Size = 256;
        private static Material frames, rails;

        internal static Material Frames => frames ? frames : frames = Build(true);
        internal static Material Rails => rails ? rails : rails = Build(false);

        private static Material Build(bool frame)
        {
            string name = frame ? "AAC-29 machined engine frames" : "AAC-29 riveted engine longerons";
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
            var albedo = new Color32[Size * Size];
            var metal = new Color32[Size * Size];
            var normal = new Color32[Size * Size];
            var height = new float[Size * Size];
            var baseColor = frame ? new Color(.43f, .46f, .47f) : new Color(.35f, .36f, .34f);
            var edgeColor = frame ? new Color(.56f, .56f, .52f) : new Color(.50f, .48f, .44f);
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + .5f) / Size;
                    float v = (y + .5f) / Size;
                    float edgeDistance = Mathf.Min(v, 1f - v);
                    float shoulder = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.06f, .28f, edgeDistance));
                    float groove = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.006f, .023f, Mathf.Abs(edgeDistance - .22f)));
                    float angle = u * 2f * Mathf.PI;
                    float sweep = Mathf.Cos(angle), phase = Mathf.Sin(angle);
                    float grain = Mathf.PerlinNoise(13f + sweep * 1.1f, 4f + v * 180f + phase * 1.1f);
                    float oil = Mathf.PerlinNoise(21f + sweep, 10f + v * 15f + phase) * (.25f + .58f * shoulder);

                    float station = Mathf.Repeat(u * (frame ? 2f : 3f), 1f) - .50f;
                    float fastenerRow = Mathf.Min(Mathf.Abs(v - .18f), Mathf.Abs(v - .82f));
                    float alongMetal = station * (frame ? 4.6f : 2.2f);
                    float rivet = Mathf.Sqrt(alongMetal * alongMetal + fastenerRow * fastenerRow);
                    float washer = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.045f, .075f, rivet));
                    float head = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.024f, .054f, rivet));
                    float bolt = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.008f, .024f, rivet));
                    int i = y * Size + x;

                    var color = Color.Lerp(baseColor, edgeColor, .77f * shoulder);
                    color *= .91f + grain * .19f - oil * .30f - groove * .11f;
                    color = Color.Lerp(color, new Color(.23f, .20f, .16f), washer * .68f);
                    color = Color.Lerp(color, edgeColor * 1.13f, head * .91f);
                    color = Color.Lerp(color, baseColor * .75f, bolt * .48f);
                    color.a = 1f;
                    albedo[i] = color;

                    float smoothness = .29f + .19f * shoulder + .16f * head - .13f * oil;
                    float metallic = .62f + .21f * head - .24f * washer * (1f - head);
                    metal[i] = new Color(metallic, 0f, 0f, smoothness);
                    height[i] = .12f * shoulder - .052f * groove - .07f * washer + .23f * head - .04f * bolt + .009f * grain;
                }
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    int left = (x + Size - 1) % Size, right = (x + 1) % Size;
                    int below = Mathf.Max(0, y - 1), above = Mathf.Min(Size - 1, y + 1);
                    var vector = new Vector3((height[y * Size + left] - height[y * Size + right]) * 4.5f,
                        (height[below * Size + x] - height[above * Size + x]) * 4.5f, 1f).normalized;
                    normal[y * Size + x] = new Color(vector.x * .5f + .5f, vector.y * .5f + .5f, vector.z * .5f + .5f);
                }

            material.SetTexture("_BaseMap", Texture(name + " color", albedo, false));
            material.SetTexture("_MetallicGlossMap", Texture(name + " metal and roughness", metal, true));
            material.SetTexture("_BumpMap", Texture(name + " fastener relief", normal, true));
            material.SetFloat("_Smoothness", .78f);
            material.SetFloat("_BumpScale", .80f);
            material.SetFloat("_Cull", (float)CullMode.Off);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.EnableKeyword("_NORMALMAP");
            return material;
        }

        private static Texture2D Texture(string name, Color32[] pixels, bool linear)
        {
            var image = new Texture2D(Size, Size, TextureFormat.RGBA32, true, linear)
            {
                name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear, anisoLevel = 4
            };
            image.SetPixels32(pixels);
            image.Apply(true, true);
            return image;
        }
    }
}
