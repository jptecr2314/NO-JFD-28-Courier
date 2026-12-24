using System;
using UnityEngine;
using UnityEngine.Audio;

namespace Japensou.NuclearOption.Type12Retro
{
    // One continuous, native rocket loop per airborne kit, not per nozzle.
    internal sealed class RetroKitAudio : MonoBehaviour
    {
        private const string ChildName = "RDK-12 thrust audio";
        private const float RequestTimeout = .35f;
        private static readonly string[] PreferredPrefabs = { "ballisticMissile1", "AShM3", "AAM2" };
        private static readonly string[] PreferredClips = { "rocket_large_loop", "rocket_med_loop" };
        private static AudioSource cachedDonor;
        private static AudioClip cachedClip;
        private static bool reportedDonor;
        private static bool reportedFailure;

        private AudioSource source;
        private float maximumVolume = .6f;
        private float requestedPower;
        private float smoothedPower;
        private float lastRequestTime;
        private bool hasRequest;
        private bool paused;
        private bool loadRequested;
        private bool failed;

        internal static RetroKitAudio Create(Transform root)
        {
            if (root == null) return null;
            GameObject child = null;
            bool created = false;
            try
            {
                Transform existing = root.Find(ChildName);
                child = existing != null ? existing.gameObject : new GameObject(ChildName);
                created = existing == null;
                if (created) child.transform.SetParent(root, false);
                var audio = child.GetComponent<RetroKitAudio>();
                if (audio != null) return audio;
                audio = child.AddComponent<RetroKitAudio>();
                audio.Initialize();
                return audio;
            }
            catch (Exception error)
            {
                if (created && child != null) UnityEngine.Object.Destroy(child);
                ReportFailure(error.Message);
                return null;
            }
        }

        private void Initialize()
        {
            AudioSource donor;
            AudioClip clip;
            ResolveNativeSound(out donor, out clip);
            if (clip == null) throw new InvalidOperationException("No native rocket loop is loaded.");

            source = GetComponent<AudioSource>();
            if (source == null) source = gameObject.AddComponent<AudioSource>();
            source.Stop();
            source.playOnAwake = false;
            source.loop = true;
            source.clip = clip;
            source.volume = 0f;
            source.pitch = .8f;
            source.spatialBlend = 1f;
            source.minDistance = 20f;
            source.maxDistance = 1500f;
            source.ignoreListenerPause = false;
            source.dopplerLevel = donor != null ? donor.dopplerLevel : .3f;
            source.priority = donor != null ? donor.priority : 128;
            source.spread = donor != null ? donor.spread : 5f;
            source.reverbZoneMix = donor != null ? donor.reverbZoneMix : 1f;

            AudioMixerGroup mixer = donor != null ? donor.outputAudioMixerGroup : null;
            if (mixer == null)
            {
                try { if (SoundManager.i != null) mixer = SoundManager.i.HeavyEffectsMixer; }
                catch (Exception) { /* A missing sound manager must not affect cargo physics. */ }
            }
            if (mixer == null) throw new InvalidOperationException("No native effects mixer is available.");
            source.outputAudioMixerGroup = mixer;
            if (donor != null)
            {
                maximumVolume = Mathf.Clamp(donor.volume, .05f, .6f);
                source.rolloffMode = donor.rolloffMode;
                source.bypassEffects = donor.bypassEffects;
                source.bypassListenerEffects = donor.bypassListenerEffects;
                source.bypassReverbZones = donor.bypassReverbZones;
                var rolloff = donor.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
                if (donor.rolloffMode == AudioRolloffMode.Custom && rolloff != null)
                    source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff);
            }
            else
            {
                // Native large-rocket attenuation shape when only its clip is available.
                source.rolloffMode = AudioRolloffMode.Custom;
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, new AnimationCurve(
                    new Keyframe(0f, 1f), new Keyframe(.2f, .5f),
                    new Keyframe(.4f, .25f), new Keyframe(1f, 0f)));
            }
            source.enabled = false;
            RequestClipData();
            if (!reportedDonor)
            {
                reportedDonor = true;
                Type12RetroKitPlugin.Report("Retro kit native thrust audio: clip=" + clip.name +
                    ", mixer=" + (mixer != null ? mixer.name : "default") + "; one source per kit.");
            }
        }

        private static void ResolveNativeSound(out AudioSource donor, out AudioClip clip)
        {
            if (cachedClip != null)
            { donor = cachedDonor; clip = cachedClip; return; }

            donor = null;
            clip = null;
            if (Encyclopedia.Lookup != null)
                foreach (string preferred in PreferredPrefabs)
                    foreach (var entry in Encyclopedia.Lookup)
                    {
                        var definition = entry.Value;
                        if (definition == null || definition.unitPrefab == null) continue;
                        var prefab = definition.unitPrefab;
                        if (!string.Equals(prefab.name, preferred, StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(entry.Key, preferred, StringComparison.OrdinalIgnoreCase)) continue;
                        foreach (var candidate in prefab.GetComponentsInChildren<AudioSource>(true))
                        {
                            if (candidate == null || candidate.clip == null || !candidate.loop) continue;
                            if (!IsRocketLoop(candidate.clip)) continue;
                            donor = cachedDonor = candidate;
                            clip = cachedClip = candidate.clip;
                            return;
                        }
                    }

            // References already owned by the game; no sample file is shipped by this mod.
            var loadedClips = Resources.FindObjectsOfTypeAll<AudioClip>();
            foreach (string preferred in PreferredClips)
                foreach (var candidate in loadedClips)
                    if (candidate != null && string.Equals(candidate.name, preferred, StringComparison.Ordinal))
                    { clip = cachedClip = candidate; return; }
        }

        private static bool IsRocketLoop(AudioClip clip)
        {
            foreach (string name in PreferredClips)
                if (string.Equals(clip.name, name, StringComparison.Ordinal)) return true;
            return false;
        }

        internal void SetPower(float normalized)
        {
            if (failed || source == null) return;
            requestedPower = float.IsNaN(normalized) || float.IsInfinity(normalized)
                ? 0f : Mathf.Clamp01(normalized);
            lastRequestTime = Time.time;
            hasRequest = true;
        }

        private void Update()
        {
            if (failed || source == null || !hasRequest) return;
            try
            {
                // FixedUpdate stops during pause. Keep the existing playback position.
                if (Time.timeScale <= 0f || Time.deltaTime <= 0f)
                {
                    if (!paused && source.isPlaying) { source.Pause(); paused = true; }
                    return;
                }
                // A lost controller must not leave a rocket sounding indefinitely.
                // Scaled time keeps a long pause from expiring a valid thrust command.
                if (Time.time - lastRequestTime > RequestTimeout) requestedPower = 0f;
                smoothedPower = Mathf.MoveTowards(smoothedPower, requestedPower,
                    Time.deltaTime * (requestedPower > smoothedPower ? 6f : 10f));
                if (smoothedPower <= .0001f)
                {
                    if (source.enabled)
                    { source.volume = 0f; source.Stop(); source.enabled = false; }
                    paused = false;
                    return;
                }
                RequestClipData();
                if (source.clip.loadState == AudioDataLoadState.Loading ||
                    source.clip.loadState == AudioDataLoadState.Unloaded) return;
                if (source.clip.loadState == AudioDataLoadState.Failed)
                    throw new InvalidOperationException("Native rocket loop could not load its audio data.");

                source.enabled = true;
                source.volume = maximumVolume * smoothedPower;
                source.pitch = Mathf.Lerp(.8f, 1.15f, smoothedPower);
                if (paused) { source.UnPause(); paused = false; }
                if (!source.isPlaying) source.Play();
            }
            catch (Exception error)
            {
                failed = true;
                Silence();
                ReportFailure(error.Message);
            }
        }

        private void RequestClipData()
        {
            if (loadRequested || source == null || source.clip == null) return;
            loadRequested = true;
            if (source.clip.loadState == AudioDataLoadState.Unloaded) source.clip.LoadAudioData();
        }

        internal void Silence()
        {
            requestedPower = smoothedPower = 0f;
            hasRequest = false;
            paused = false;
            try
            {
                if (source != null)
                { source.volume = 0f; source.Stop(); source.enabled = false; }
            }
            catch (Exception) { /* Unity can already be tearing down the AudioSource. */ }
        }

        private void OnDisable() { Silence(); }
        private void OnDestroy() { Silence(); }

        private static void ReportFailure(string message)
        {
            if (reportedFailure) return;
            reportedFailure = true;
            Type12RetroKitPlugin.Report("Retro kit audio unavailable; flight controller unchanged: " + message);
        }
    }
}
