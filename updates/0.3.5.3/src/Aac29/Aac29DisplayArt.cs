using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Japensou.NuclearOption.CurrentDamage
{
    internal static class Aac29DisplayArt
    {
        private const int Size = 192;
        private const int Samples = 2;
        private static readonly List<Section> envelope = new List<Section>();
        private static readonly Color32 Line = new Color32(220, 240, 239, 255);
        private static readonly Color32 Steel = new Color32(104, 140, 151, 255);
        private static readonly Color32 Navy = new Color32(51, 78, 93, 255);
        private static Sprite diagram;
        private static Texture2D thumbnail;

        private sealed class Section
        {
            internal string Owner;
            internal Vector2[] Points;
            internal Color32 Color;
            internal Sprite Mask;
        }

        internal static void Install(Harmony harmony)
        {
            harmony.CreateClassProcessor(typeof(Thumbnail)).Patch();
            harmony.CreateClassProcessor(typeof(DamageDiagram)).Patch();
        }

        private static void Build()
        {
            if (diagram) return;
            // Outline traced from the empty airframe in the orthographic
            // thumbnail, divided into the baked structural damage owners.
            Pair("Engine_02", "Engine_05", Navy, 119,123, 130,123, 132,118, 132,111, 130,108, 118,108, 117,114);
            Pair("Wing_L_Root", "Wing_R_Root", Steel, 106,120, 128,109, 128,74, 106,74);
            Pair("Wing_L_Mid", "Wing_R_Mid", Steel, 128,109, 154,95, 154,74, 128,74);
            Pair("Wing_L_Outer", "Wing_R_Outer", Navy, 154,95, 176,83, 180,75, 182,67, 176,74, 154,74);
            Pair("Stabilizer_L", "Stabilizer_R", Steel, 103,33, 124,28, 124,18, 100,18);
            Pair("Fin_L_Root", "Fin_R_Root", Navy, 123,29, 125,29, 125,18, 123,18);
            Add("TailSpine", Navy, 85,59, 107,59, 106,44, 105,33, 103,31, 102,19, 96,17, 90,19, 89,31, 87,33, 86,44);
            Add("RearFuselage", Steel, 84,94, 108,94, 107,59, 85,59);
            Add("Core", Steel, 84,120, 108,120, 108,94, 84,94);
            Add("ForwardFuselage", Steel, 84,151, 108,151, 108,120, 84,120);
            Add("Nose", Navy, 84,151, 85,160, 88,167, 93,173, 96,175, 99,173, 104,167, 107,160, 108,151);

            var hud = new Raster();
            var icon = new Raster();
            for (int i = 0; i < envelope.Count; i++)
            {
                var section = envelope[i];
                hud.Polygon(section.Points, new Color32(22, 36, 42, 140), Line, 1.25f);
                icon.Polygon(section.Points, section.Color, Line, 1.6f);
                var mask = new Raster();
                mask.Polygon(section.Points, Color.white, Color.white, 0f);
                for (int j = i + 1; j < envelope.Count; j++)
                    mask.Polygon(envelope[j].Points, Color.clear, Color.clear, 0f, true);
                section.Mask = SpriteFor(mask.Texture("AAC-29 damage " + section.Owner));
            }
            foreach (var slot in Aac29Slots.Positions)
            {
                float x = 96 + slot.Position.x * 2.40f;
                float y = 96 + slot.Position.z * 2.40f;
                var cradle = Points(x-2,y-3, x+2,y-3, x+2,y+3, x-2,y+3);
                hud.Polygon(cradle, Color.clear, Line, .9f);
                icon.Polygon(cradle, Color.clear, Line, .9f);
            }
            diagram = SpriteFor(hud.Texture("AAC-29 damage outline"));
            thumbnail = LoadTopThumbnail() ?? icon.Texture("AAC-29 mission thumbnail");
        }

        internal static Texture2D DeckTexture { get { Build(); return thumbnail; } }

        private static Texture2D LoadTopThumbnail()
        {
            using (var resource = typeof(Aac29DisplayArt).Assembly.GetManifestResourceStream("AAC29.TopThumbnail"))
            {
                if (resource == null) return null;
                using (var png = new MemoryStream())
                {
                    resource.CopyTo(png);
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
                        name = "AAC-29 mission thumbnail", wrapMode = TextureWrapMode.Clamp
                    };
                    if (ImageConversion.LoadImage(texture, png.ToArray())) return texture;
                    Object.Destroy(texture);
                    return null;
                }
            }
        }

        private static void Pair(string right, string left, Color32 color, params float[] coordinates)
        {
            var points = Points(coordinates);
            envelope.Add(new Section { Owner = right, Points = points, Color = color });
            var mirror = new Vector2[points.Length];
            for (int i = 0; i < points.Length; i++) mirror[i] = new Vector2(Size - points[i].x, points[i].y);
            envelope.Add(new Section { Owner = left, Points = mirror, Color = color });
        }

        private static void Add(string owner, Color32 color, params float[] coordinates) =>
            envelope.Add(new Section { Owner = owner, Points = Points(coordinates), Color = color });

        private static Vector2[] Points(params float[] coordinates)
        {
            var points = new Vector2[coordinates.Length / 2];
            for (int i = 0; i < points.Length; i++) points[i] = new Vector2(coordinates[2*i], coordinates[2*i+1]);
            return points;
        }

        private static Sprite SpriteFor(Texture2D texture)
        {
            var sprite = Sprite.Create(texture, new Rect(0, 0, Size, Size), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            sprite.name = texture.name;
            return sprite;
        }

        [HarmonyPatch]
        private static class Thumbnail
        {
            private static System.Reflection.MethodBase TargetMethod() => AccessTools.Method(
                "NuclearOption.MissionEditorScripts.Buttons.UnitPreviewGenerator:GenerateSprite");

            private static bool Prefix(UnitDefinition __0, ref Texture2D __result)
            {
                if (!__0 || __0.jsonKey != Aac29Carrier.Key) return true;
                Build();
                __result = Object.Instantiate(thumbnail);
                return false;
            }
        }

        [HarmonyPatch(typeof(StatusDisplay), nameof(StatusDisplay.Initialize))]
        private static class DamageDiagram
        {
            private static void Prefix(Aircraft __0, Image ___aircraftBackground,
                ref List<PartStatusDisplay> ___statusDisplays, ref List<GameObject> ___failureIndicators)
            {
                if (!Aac29Carrier.Is(__0) || !___aircraftBackground) return;
                Build();
                if (___aircraftBackground.sprite == diagram) return;
                var graph = __0.GetComponent<NativePartitionController>();
                if (!graph || !graph.Ready) return;

                var background = ___aircraftBackground.rectTransform;
                ___aircraftBackground.sprite = diagram;
                ___aircraftBackground.preserveAspect = true;
                var sections = new List<PartStatusDisplay>(envelope.Count);
                foreach (var old in ___statusDisplays) if (old.partImage) old.partImage.enabled = false;
                foreach (var section in envelope)
                {
                    if (!graph.Parts.TryGetValue(section.Owner, out var part) || !part) continue;
                    var image = new GameObject(part.name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                    var rect = image.rectTransform;
                    rect.SetParent(background, false);
                    rect.anchorMin = Vector2.zero;
                    rect.anchorMax = Vector2.one;
                    rect.offsetMin = rect.offsetMax = Vector2.zero;
                    image.sprite = section.Mask;
                    image.preserveAspect = true;
                    image.raycastTarget = false;
                    image.color = new Color(1f, 1f, 0f, 0f);
                    sections.Add(new PartStatusDisplay { partImage = image, displayCondition = 1f, redStatusThreshold = 40f });
                }
                ___statusDisplays = sections;
                ReplaceEngineWarnings(background, ref ___failureIndicators);
            }
        }

        private static void ReplaceEngineWarnings(RectTransform parent, ref List<GameObject> warnings)
        {
            var oldEngines = new List<GameObject>();
            Text sample = null;
            foreach (var warning in warnings)
            {
                if (!warning) continue;
                bool donorWarning = warning.name.StartsWith("ENGINE ", System.StringComparison.Ordinal) &&
                    warning.name.EndsWith(" FIRE", System.StringComparison.Ordinal);
                if (!donorWarning && warning.name != "GE9X LEFT FIRE" && warning.name != "GE9X RIGHT FIRE") continue;
                oldEngines.Add(warning);
                if (!sample) sample = warning.GetComponentInChildren<Text>(true);
            }
            if (!sample || !sample.font) return;
            foreach (var warning in oldEngines)
            {
                warning.SetActive(false);
                warnings.Remove(warning);
            }
            warnings.Add(EngineWarning(parent, sample, "GE9X LEFT FIRE", "PORT ENGINE FIRE", 0f));
            warnings.Add(EngineWarning(parent, sample, "GE9X RIGHT FIRE", "STARBOARD ENGINE FIRE", -1f));
        }

        private static GameObject EngineWarning(RectTransform parent, Text sample, string key, string label, float line)
        {
            var warning = new GameObject(key, typeof(RectTransform));
            var caption = new GameObject("Caption", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            caption.font = sample.font;
            caption.fontSize = Mathf.Max(sample.fontSize, 9);
            caption.alignment = TextAnchor.MiddleCenter;
            caption.horizontalOverflow = HorizontalWrapMode.Overflow;
            caption.color = new Color(1f, .30f, .34f);
            caption.text = label;
            caption.raycastTarget = false;
            var rect = (RectTransform)warning.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0f);
            float height = caption.fontSize + 2f;
            rect.sizeDelta = new Vector2(parent.rect.width, height);
            rect.anchoredPosition = new Vector2(0f, line * height);
            caption.rectTransform.SetParent(rect, false);
            caption.rectTransform.anchorMin = Vector2.zero;
            caption.rectTransform.anchorMax = Vector2.one;
            caption.rectTransform.offsetMin = caption.rectTransform.offsetMax = Vector2.zero;
            warning.SetActive(false);
            return warning;
        }

        private sealed class Raster
        {
            private const int Width = Size * Samples;
            private readonly Color32[] pixels = new Color32[Width * Width];

            internal void Polygon(Vector2[] points, Color32 fill, Color32 edge, float stroke, bool erase = false)
            {
                var min = points[0];
                var max = min;
                foreach (var p in points) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
                int xMin = Mathf.Max(0, Mathf.FloorToInt((min.x-stroke) * Samples));
                int yMin = Mathf.Max(0, Mathf.FloorToInt((min.y-stroke) * Samples));
                int xMax = Mathf.Min(Width-1, Mathf.CeilToInt((max.x+stroke) * Samples));
                int yMax = Mathf.Min(Width-1, Mathf.CeilToInt((max.y+stroke) * Samples));
                for (int y = yMin; y <= yMax; y++)
                    for (int x = xMin; x <= xMax; x++)
                    {
                        var p = new Vector2((x+.5f)/Samples, (y+.5f)/Samples);
                        bool inside = false, border = false;
                        for (int i = 0, j = points.Length-1; i < points.Length; j = i++)
                        {
                            var a = points[i];
                            var b = points[j];
                            if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (b.x-a.x)*(p.y-a.y)/(b.y-a.y)) inside = !inside;
                            if (stroke <= 0f || border) continue;
                            var axis = b-a;
                            float along = Mathf.Clamp01(Vector2.Dot(p-a, axis) / axis.sqrMagnitude);
                            border = (p-a-axis*along).sqrMagnitude <= stroke*stroke*.25f;
                        }
                        if (border) pixels[y*Width+x] = edge;
                        else if (inside && (fill.a != 0 || erase)) pixels[y*Width+x] = fill;
                    }
            }

            internal Texture2D Texture(string name)
            {
                var downsampled = new Color32[Size * Size];
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        int r = 0, g = 0, b = 0, a = 0;
                        for (int j = 0; j < Samples; j++)
                            for (int i = 0; i < Samples; i++)
                            {
                                var c = pixels[(y*Samples+j)*Width+x*Samples+i];
                                r += c.r*c.a; g += c.g*c.a; b += c.b*c.a; a += c.a;
                            }
                        if (a > 0) downsampled[y*Size+x] = new Color32((byte)(r/a),(byte)(g/a),(byte)(b/a),(byte)(a/(Samples*Samples)));
                    }
                var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
                texture.SetPixels32(downsampled);
                texture.Apply();
                return texture;
            }
        }
    }
}
