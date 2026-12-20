using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29NacelleFinish
    {
        // The export wraps one revolution across this span, with the seam above the engine.
        private const float ChartU = .273f;
        private const float Revolution = .132f;
        private const int UndamagedAlpha = 139;
        private static Material port, starboard;

        internal static Material Skin(Mesh shell, bool right)
        {
            if (right)
                return starboard ? starboard : starboard = CreateSkin(shell, true);
            return port ? port : port = CreateSkin(shell, false);
        }

        internal static void SmoothBarrelLighting(Mesh shell, Vector3 axis)
        {
            // Axial normal samples from the reference barrel at half-metre intervals.
            // The inlet roll and rear taper keep the normals authored for their own shape.
            var tilt = new[] { -.237f, -.224f, -.212f, -.187f, -.154f, -.092f, -.052f,
                -.011f, .050f, .091f, .132f, .192f, .233f };
            var points = shell.vertices;
            var normals = shell.normals;
            for (int i = 0; i < points.Length; i++)
            {
                var point = points[i];
                var outward = new Vector3(point.x - axis.x, point.y - axis.y, 0).normalized;
                float blend = Smooth(4.4f, 5.5f, point.z) * (1 - Smooth(9.35f, 10.5f, point.z)) *
                    Smooth(.72f, .89f, Vector3.Dot(normals[i], outward));
                if (blend <= 0) continue;
                float sample = Mathf.Clamp((point.z - 4.5f) * 2, 0, tilt.Length - 1.001f);
                int station = (int)sample;
                float axial = Mathf.Lerp(tilt[station], tilt[station + 1], sample - station);
                var target = outward * Mathf.Sqrt(1 - axial * axial) + Vector3.forward * axial;
                normals[i] = Vector3.Slerp(normals[i], target, blend);
            }
            shell.normals = normals;
        }


        private static Material CreateSkin(Mesh shell, bool right)
        {
            var stock = Encyclopedia.i.aircraft.Single(a => a && a.unitName.Contains("Darkreach"));
            var reference = stock.unitPrefab.GetComponentsInChildren<MeshRenderer>(true)
                .SelectMany(renderer => renderer.sharedMaterials)
                .First(material => material && material.name == "SFB_skin" &&
                    material.shader.name == "Shader Graphs/AircraftSkin");

            var uv = shell.uv;
            var chart = Rect.MinMaxRect(uv.Min(p => p.x), uv.Min(p => p.y), uv.Max(p => p.x), uv.Max(p => p.y));
            var source = right ? new Rect(.52734f, .31348f, .34375f, .22168f)
                : new Rect(.03516f, .04297f, .30273f, .19531f);
            var coatSample = ReadCrop(reference.GetTexture("_BasecolorDmg"), source, false);
            var normalSample = ReadCrop(reference.GetTexture("_NormalDmg"), source, true);
            try
            {
                var result = new Material(reference) { name = "AAC-29 native damage skin " + (right ? "starboard" : "port") };
                result.SetTexture("_Basecolor", Texture2D.grayTexture);
                result.SetTexture("_Livery", Texture2D.grayTexture);
                result.SetTexture("_Normal", Texture2D.normalTexture);
                result.SetTexture("_Metallic", Texture2D.blackTexture);
                result.SetTexture("_AO", Texture2D.whiteTexture);
                ApplyDamageMaps(result, chart, coatSample, normalSample, right);
                return result;
            }
            finally
            {
                Object.Destroy(coatSample);
                Object.Destroy(normalSample);
            }
        }

        private static void ApplyDamageMaps(Material skin, Rect chart, Texture2D coatSample, Texture2D normalSample, bool right)
        {
            int atlasSize = right ? 3072 : 2048;
            const int padding = 16;
            var min = new Vector2Int(Mathf.FloorToInt(chart.xMin * atlasSize) - padding,
                Mathf.FloorToInt(chart.yMin * atlasSize) - padding);
            var max = new Vector2Int(Mathf.CeilToInt(chart.xMax * atlasSize) + padding,
                Mathf.CeilToInt(chart.yMax * atlasSize) + padding);
            var region = new RectInt(min, max - min);
            var coat = new Color32[region.width * region.height];
            var normals = new Color32[coat.Length];

            for (int y = 0; y < region.height; y++)
            {
                float length = Mathf.InverseLerp(chart.yMin, chart.yMax, (region.y + y + .5f) / atlasSize);
                // Keep the thicker intake lip mostly unbroken. Short openings follow the mid-cowl frame.
                float lip = 1 - .69f * Smooth(.83f, .98f, length);
                float frame = right ? .70f : .48f;
                for (int x = 0; x < region.width; x++)
                {
                    float turn = Mathf.Repeat(((region.x + x + .5f) / atlasSize - ChartU) / Revolution, 1f);
                    float flank = right ? turn : 1f - turn;
                    float crown = Smooth(.016f, .105f, Mathf.Min(turn, 1f - turn));
                    float cluster = Patch(flank, right ? .72f : .78f, .13f) *
                        Patch(length, right ? .61f : .52f, .23f);
                    float amount = lip * crown * (.64f + .40f * cluster);
                    var sample = new Vector2(flank, length);
                    if (right)
                    {
                        // Disturb the atlas outline by a few texels in each direction, not the shell geometry.
                        sample.x += (Mathf.PerlinNoise(13f + flank * 89f, 39f + length * 71f) - .5f) * .013f;
                        sample.y += (Mathf.PerlinNoise(49f + flank * 103f, 13f + length * 92f) - .5f) * .019f;
                    }
                    Color32 nativeCoat = coatSample.GetPixelBilinear(sample.x, sample.y);
                    Color32 nativeNormal = normalSample.GetPixelBilinear(sample.x, sample.y);
                    float irregular = Mathf.PerlinNoise(17.4f + flank * 67f, 23.9f + length * 31f);
                    float split = Patch(length, frame + (irregular - .5f) * .024f, .011f) *
                        Smooth(.46f, .75f, irregular) * cluster;
                    float alpha = Mathf.LerpUnclamped(UndamagedAlpha, nativeCoat.a, amount) - split * 27f;
                    // Only the damaged map gets this faint soot, tapering towards the exhaust.
                    float soot = right ? 0 : cluster * Mathf.InverseLerp(.78f, .31f, length) * (.55f + irregular * .45f);
                    float exposed = right ? 0 : Smooth(118f, 123f, alpha) * (1 - Smooth(124f, 132f, alpha)) * cluster;
                    int i = y * region.width + x;
                    coat[i] = new Color32(Coat(nativeCoat.r, amount, soot, exposed, 137),
                        Coat(nativeCoat.g, amount, soot, exposed, 145),
                        Coat(nativeCoat.b, amount, soot, exposed, 149), ToByte(alpha));

                    // Keep the fine native normal detail close to the surface of the sheet.
                    // The cutouts and actual interior provide the depth.
                    float relief = amount * .43f;
                    normals[i] = new Color32(255, ToByte(128f + (nativeNormal.g - 128f) * relief),
                        ToByte(128f + (nativeNormal.b - 128f) * relief),
                        ToByte(128f + (nativeNormal.a - 128f) * relief * (right ? 1f : -1f)));
                }
            }
            if (right) RefineStarboard(coat, normals, region.width, region.height);
            string side = right ? "starboard" : "port";
            skin.SetTexture("_BasecolorDmg", Atlas("AAC-29 " + side + " damage paint", atlasSize, region, coat, false));
            skin.SetTexture("_NormalDmg", Atlas("AAC-29 " + side + " damage normal", atlasSize, region, normals, true));
        }

        private static void RefineStarboard(Color32[] coat, Color32[] normals, int width, int height)
        {
            var rounded = new byte[coat.Length];
            var distance = new float[coat.Length];
            for (int y = 1; y < height - 1; y++)
                for (int x = 1; x < width - 1; x++)
                {
                    int i = y * width + x;
                    float mean = (coat[i].a * 4 + (coat[i - 1].a + coat[i + 1].a +
                        coat[i - width].a + coat[i + width].a) * 2 + coat[i - width - 1].a +
                        coat[i - width + 1].a + coat[i + width - 1].a + coat[i + width + 1].a) / 16f;
                    // Smooth the steep corners in the clip field, retaining the deeper pits.
                    rounded[i] = ToByte(Mathf.Lerp(coat[i].a, mean, .85f * Smooth(106, 123, coat[i].a)));
                }

            const float radius = 10f;
            const float diagonal = 1.4142f;
            for (int i = 0; i < distance.Length; i++)
                distance[i] = rounded[i] > 0 && rounded[i] <= 124 ? 0 : radius;
            for (int y = 1; y < height - 1; y++)
                for (int x = 1; x < width - 1; x++)
                {
                    int i = y * width + x;
                    float near = Mathf.Min(distance[i - 1], distance[i - width]) + 1;
                    float corner = Mathf.Min(distance[i - width - 1], distance[i - width + 1]) + diagonal;
                    distance[i] = Mathf.Min(distance[i], Mathf.Min(near, corner));
                }
            for (int y = height - 2; y > 0; y--)
                for (int x = width - 2; x > 0; x--)
                {
                    int i = y * width + x;
                    float near = Mathf.Min(distance[i + 1], distance[i + width]) + 1;
                    float corner = Mathf.Min(distance[i + width - 1], distance[i + width + 1]) + diagonal;
                    distance[i] = Mathf.Min(distance[i], Mathf.Min(near, corner));
                    var paint = coat[i];
                    float local = 1 - Smooth(1f, radius, distance[i]);
                    float wear = .90f * local;
                    float grain = .73f + .27f * Mathf.PerlinNoise(x * .17f + 19f, y * .21f + 8f);
                    float metal = (1 - Smooth(1f, 2.9f, distance[i])) *
                        Smooth(122, 126, rounded[i]) * (1 - Smooth(127, 132, rounded[i])) * .34f;
                    float soot = local * grain * (1 - metal) * .38f;
                    byte Shade(byte value, float exposed) =>
                        ToByte(Mathf.Lerp(Mathf.Lerp(255, value, wear) * (1 - soot), exposed, metal));
                    coat[i] = new Color32(Shade(paint.r, 156), Shade(paint.g, 164), Shade(paint.b, 167), rounded[i]);

                    // The donor panel seams should not appear as raised lines on this cowl.
                    // Retain a small amount of relief only at the exposed metal edge.
                    var normal = normals[i];
                    float rimRelief = .35f * (1 - Smooth(0f, 2.9f, distance[i]));
                    normals[i] = new Color32(255, ToByte(Mathf.Lerp(128, normal.g, rimRelief)),
                        ToByte(Mathf.Lerp(128, normal.b, rimRelief)), ToByte(Mathf.Lerp(128, normal.a, rimRelief)));
                }
        }


        private static byte Coat(byte native, float amount, float soot, float exposed, float metal)
        {
            float color = Mathf.Lerp(255, native, amount) * (1f - .24f * soot);
            return ToByte(Mathf.Lerp(color, metal, .58f * exposed));
        }

        private static float Smooth(float min, float max, float value) =>
            Mathf.SmoothStep(0, 1, Mathf.InverseLerp(min, max, value));

        private static float Patch(float position, float center, float radius)
        {
            float t = Mathf.Clamp01(1f - Mathf.Abs(position - center) / radius);
            return t * t * (3f - 2f * t);
        }

        private static byte ToByte(float value) => (byte)Mathf.Clamp(Mathf.RoundToInt(value), 0, 255);

        private static Texture2D Atlas(string name, int atlasSize, RectInt region, Color32[] pixels, bool linear)
        {
            var texture = new Texture2D(atlasSize, atlasSize, TextureFormat.RGBA32, true, linear)
            {
                name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8
            };
            texture.SetPixels32(region.x, region.y, region.width, region.height, pixels);
            texture.Apply(true, false);
            if (SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)) texture.Compress(true);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D ReadCrop(Texture source, Rect crop, bool linear)
        {
            const int width = 768, height = 512;
            var readWrite = linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.sRGB;
            var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, readWrite);
            var active = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = !linear && QualitySettings.activeColorSpace == ColorSpace.Linear;
                Graphics.Blit(source, target, crop.size, crop.min);
                RenderTexture.active = target;
                var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, linear)
                    { wrapMode = TextureWrapMode.Clamp };
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                return texture;
            }
            finally
            {
                RenderTexture.active = active;
                GL.sRGBWrite = srgb;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
