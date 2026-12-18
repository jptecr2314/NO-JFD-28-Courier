using System;
using System.Collections.Generic;
using UnityEngine;

namespace Japensou.NuclearOption.Type12Retro
{
    // Owns only the authored cosmetic frame. Vehicle physics and native cargo
    // activation remain the caller's responsibility, independent of this effect.
    internal static class RetroKitRelease
    {
        private static bool reportedFailure;

        internal static void Detach(GameObject frame, Vector3 inheritedVelocity)
        {
            if (frame == null) return;
            var tag = frame.GetComponent<RetroKitModelTag>();
            // Never treat a vehicle or another caller-owned object as debris.
            if (tag == null) { ReportFailure("Cosmetic frame tag missing; release skipped."); return; }
            if (frame.GetComponent<RetroKitReleaseAnimation>() != null) return;
            try
            {
                var release = frame.AddComponent<RetroKitReleaseAnimation>();
                release.Begin(tag, inheritedVelocity);
            }
            catch (Exception error)
            {
                // Even a shader/animation failure must leave no burning frame.
                try { RetroKitReleaseAnimation.StopCosmetics(tag); } catch (Exception) { }
                if (frame != null) { frame.SetActive(false); UnityEngine.Object.Destroy(frame); }
                ReportFailure(error.Message);
            }
        }

        internal static void ReportFailure(string message)
        {
            if (reportedFailure) return;
            reportedFailure = true;
            Type12RetroKitPlugin.Report("Retro frame release visual unavailable; vehicle handoff unchanged: " + message);
        }
    }

    internal sealed class RetroKitReleaseAnimation : MonoBehaviour
    {
        private sealed class Surface
        {
            internal MeshRenderer Renderer;
            internal Transform Transform;
            internal Vector3 Position, Scale, Centre;
            internal Quaternion Rotation;
            internal MaterialPropertyBlock[] Blocks;
            internal Color[] BaseColors, Colors;
            internal bool[] HasBaseColor, HasColor;
            internal bool Alpha;
            internal float Duration;
        }

        private const float SlideSeconds = .45f;
        private const float StructureFadeSeconds = .30f;
        private const float PodFadeSeconds = .80f;
        private const float MaximumLifetime = 1.10f;
        private readonly List<Surface> surfaces = new List<Surface>();
        private readonly Dictionary<Material, Material> materialCopies = new Dictionary<Material, Material>();
        private readonly Transform[] pods = new Transform[4];
        private readonly Vector3[] podPositions = new Vector3[4];
        private GlobalPosition origin;
        private Vector3 velocity;
        private float startedAt;
        private bool started, cleaning;

        internal void Begin(RetroKitModelTag tag, Vector3 inheritedVelocity)
        {
            StopCosmetics(tag);
            tag.enabled = false;
            var hiddenRods = new HashSet<Transform>();
            if (tag.Rods != null)
                foreach (var rod in tag.Rods)
                    if (rod != null && rod.Strut != null)
                    { hiddenRods.Add(rod.Strut); rod.Strut.gameObject.SetActive(false); }

            for (int index = 0; index < pods.Length; index++)
            {
                if (tag.Pods == null || index >= tag.Pods.Length) continue;
                pods[index] = tag.Pods[index];
                if (pods[index] != null) podPositions[index] = pods[index].localPosition;
            }
            foreach (var renderer in tag.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer == null || hiddenRods.Contains(renderer.transform)) continue;
                bool pod = false;
                foreach (var item in pods)
                    if (item != null && renderer.transform.IsChildOf(item)) { pod = true; break; }
                Capture(renderer, pod ? PodFadeSeconds : StructureFadeSeconds);
            }

            // The old LOD bounds belong to the tank-mounted/deployed frame.
            // This brief independent effect uses the renderers' own culling.
            var lod = tag.GetComponent<LODGroup>();
            if (lod != null) lod.enabled = false;
            origin = transform.position.ToGlobalPosition();
            velocity = IsFinite(inheritedVelocity) ? Vector3.ClampMagnitude(inheritedVelocity, 8f) : Vector3.zero;
            // Keep the current world pose/scale and scene, with no reference to
            // the departing tank. Scene unload naturally removes this root.
            transform.SetParent(null, true);
            startedAt = Time.time;
            started = true;
            // Independent watchdog if an update is interrupted or disabled.
            // Scaled time deliberately freezes the release while paused.
            UnityEngine.Object.Destroy(gameObject, MaximumLifetime);
        }

        internal static void StopCosmetics(RetroKitModelTag tag)
        {
            if (tag == null) return;
            if (tag.Jets != null)
                foreach (var jet in tag.Jets) if (jet != null) jet.Power = 0f;
            foreach (var effects in tag.GetComponentsInChildren<RetroKitEffects>(true))
                if (effects != null) effects.enabled = false;
            foreach (var audio in tag.GetComponentsInChildren<RetroKitAudio>(true))
                if (audio != null) audio.Silence();
            foreach (var line in tag.GetComponentsInChildren<LineRenderer>(true))
                if (line != null) line.enabled = false;
            foreach (var light in tag.GetComponentsInChildren<Light>(true))
                if (light != null) light.enabled = false;
            foreach (var particles in tag.GetComponentsInChildren<ParticleSystem>(true))
                if (particles != null) particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        private void Capture(MeshRenderer renderer, float duration)
        {
            var materials = renderer.sharedMaterials;
            bool alpha = materials.Length > 0;
            foreach (var material in materials)
                if (material == null || (!material.HasProperty("_Surface") && !material.HasProperty("_Mode")) ||
                    (!material.HasProperty("_BaseColor") && !material.HasProperty("_Color"))) alpha = false;
            var surface = new Surface
            {
                Renderer = renderer, Transform = renderer.transform,
                Position = renderer.transform.localPosition, Rotation = renderer.transform.localRotation,
                Scale = renderer.transform.localScale, Duration = duration, Alpha = alpha,
                Blocks = new MaterialPropertyBlock[materials.Length],
                BaseColors = new Color[materials.Length], Colors = new Color[materials.Length],
                HasBaseColor = new bool[materials.Length], HasColor = new bool[materials.Length]
            };
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) surface.Centre = filter.sharedMesh.bounds.center;
            // Add before assigning clones so teardown also covers partial work.
            surfaces.Add(surface);
            if (alpha)
            {
                for (int index = 0; index < materials.Length; index++)
                {
                    var original = materials[index];
                    Material copy;
                    if (!materialCopies.TryGetValue(original, out copy))
                    {
                        copy = new Material(original) { name = original.name + " release fade" };
                        materialCopies.Add(original, copy);
                        ConfigureTransparent(copy);
                    }
                    materials[index] = copy;
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block, index);
                    surface.Blocks[index] = block;
                    surface.HasBaseColor[index] = copy.HasProperty("_BaseColor");
                    surface.HasColor[index] = copy.HasProperty("_Color");
                    if (surface.HasBaseColor[index]) surface.BaseColors[index] = copy.GetColor("_BaseColor");
                    if (surface.HasColor[index]) surface.Colors[index] = copy.GetColor("_Color");
                }
                renderer.sharedMaterials = materials;
            }
            renderer.enabled = true;
        }

        private static void SetFloat(Material material, string property, float value)
        { if (material.HasProperty(property)) material.SetFloat(property, value); }

        private static void ConfigureTransparent(Material material)
        {
            bool urp = material.HasProperty("_Surface");
            SetFloat(material, "_Surface", 1f);
            SetFloat(material, "_Blend", 0f);
            SetFloat(material, "_Mode", 2f);
            SetFloat(material, "_AlphaClip", 0f);
            SetFloat(material, "_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            SetFloat(material, "_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            SetFloat(material, "_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            SetFloat(material, "_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            SetFloat(material, "_ZWrite", 0f);
            material.DisableKeyword("_ALPHATEST_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.DisableKeyword("_ALPHAMODULATE_ON");
            if (urp) material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            else material.EnableKeyword("_ALPHABLEND_ON");
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.SetShaderPassEnabled("DepthOnly", false);
        }

        private void LateUpdate()
        {
            if (!started || cleaning) return;
            try
            {
                float elapsed = Mathf.Max(0f, Time.time - startedAt);
                if (elapsed >= PodFadeSeconds + .05f) { Cleanup(true); return; }
                // GlobalPosition is immune to an origin shift between frames.
                // Native FloatingOrigin already shifts scene roots; never also
                // apply its shift to this stored global coordinate.
                float driftTime = .25f * (1f - Mathf.Exp(-elapsed / .25f));
                transform.position = (origin + velocity * driftTime).ToLocalPosition();
                float slide = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / SlideSeconds));
                for (int index = 0; index < pods.Length; index++)
                    if (pods[index] != null)
                        pods[index].localPosition = podPositions[index] + Vector3.right * ((index < 2 ? -1f : 1f) * .65f * slide);
                foreach (var surface in surfaces) Fade(surface, elapsed);
            }
            catch (Exception error)
            {
                RetroKitRelease.ReportFailure(error.Message);
                Cleanup(true);
            }
        }

        private static void Fade(Surface surface, float elapsed)
        {
            if (surface.Renderer == null) return;
            float amount = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / surface.Duration));
            if (amount <= .0001f) { surface.Renderer.enabled = false; return; }
            if (surface.Alpha)
            {
                for (int index = 0; index < surface.Blocks.Length; index++)
                {
                    var block = surface.Blocks[index];
                    if (surface.HasBaseColor[index])
                    { var color = surface.BaseColors[index]; color.a *= amount; block.SetColor("_BaseColor", color); }
                    if (surface.HasColor[index])
                    { var color = surface.Colors[index]; color.a *= amount; block.SetColor("_Color", color); }
                    surface.Renderer.SetPropertyBlock(block, index);
                }
            }
            else if (surface.Transform != null)
            {
                // Unknown opaque shader: shrink around this mesh's own centre,
                // rather than the tank-centred origin of authored pod vertices.
                surface.Transform.localScale = surface.Scale * amount;
                surface.Transform.localPosition = surface.Position +
                    surface.Rotation * Vector3.Scale(surface.Centre, surface.Scale) * (1f - amount);
            }
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        private void Cleanup(bool destroyRoot)
        {
            if (cleaning) return;
            cleaning = true;
            foreach (var material in materialCopies.Values)
                if (material != null) UnityEngine.Object.Destroy(material);
            materialCopies.Clear();
            if (destroyRoot && gameObject != null)
            { gameObject.SetActive(false); UnityEngine.Object.Destroy(gameObject); }
        }

        private void OnDisable() { Cleanup(true); }
        private void OnDestroy() { Cleanup(false); }
    }
}
