using System;
using System.Collections.Generic;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Voice
{
    internal sealed class VoiceAudioMarker : MonoBehaviour { }
    internal sealed class VoiceSpeaker : IDisposable
    {
        internal readonly GameObject Object;
        internal readonly AudioSource Source;
        private readonly AudioClip clip;
        private readonly AudioLowPassFilter low;
        private readonly AudioEchoFilter echo;
        private readonly VoicePcmBuffer pcm = new VoicePcmBuffer();
        private float playbackVolume = 1f, targetCutoff = 22000f, targetWet = .04f, targetSpatial;
        private readonly Dictionary<uint, byte[]> pendingPcm = new Dictionary<uint, byte[]>();
        private uint expectedPcm;
        private bool rawStarted;
        private float rawStartAt, missingSince = -1f;
        internal float LastAudio;
        internal void QueuePcm(uint sequence, byte[] data)
        {
            if (data == null || data.Length != 960) return;
            float now = Time.unscaledTime;
            if (now - LastAudio > .5f)
            { pendingPcm.Clear(); expectedPcm = 0; rawStarted = false; missingSince = -1; pcm.Clear(); }
            else if (pendingPcm.Count >= 16 && !pendingPcm.ContainsKey(sequence))
            {
                // A burst over the reorder window drops the oldest frame only;
                // clearing the whole dictionary chopped speech mid-word.
                uint oldest = uint.MaxValue;
                foreach (var key in pendingPcm.Keys) if (unchecked((int)(expectedPcm - key)) > 0 || (oldest == uint.MaxValue && key < oldest)) oldest = key;
                if (oldest != uint.MaxValue) pendingPcm.Remove(oldest);
            }
            if (rawStarted && unchecked((int)(sequence - expectedPcm)) < 0) return;
            if (pendingPcm.ContainsKey(sequence)) return;
            if (expectedPcm == 0) { expectedPcm = sequence; rawStartAt = now + .03f; }
            else if (!rawStarted && unchecked((int)(sequence - expectedPcm)) < 0) expectedPcm = sequence;
            pendingPcm.Add(sequence, data); LastAudio = now;
        }
        private void DrainPcm()
        {
            if (pendingPcm.Count == 0 || Time.unscaledTime < rawStartAt) return;
            rawStarted = true;
            int concealed = 0;
            for (int guard = 0; guard < 16 && pendingPcm.Count > 0; guard++)
            {
                if (pendingPcm.TryGetValue(expectedPcm, out var data))
                {
                    pendingPcm.Remove(expectedPcm); pcm.Write(data, data.Length, concealed * 480);
                    concealed = 0; missingSince = -1;
                }
                else
                {
                    if (missingSince < 0) { missingSince = Time.unscaledTime; break; }
                    if (Time.unscaledTime - missingSince < .06f) break;
                    concealed++;
                    if (concealed >= 3)
                    {
                        // A sustained stall should recover to the nearest queued
                        // sequence, never spend seconds playing stale speech.
                        uint nearest = 0; uint distance = uint.MaxValue;
                        foreach (var key in pendingPcm.Keys)
                        { uint d = unchecked(key - expectedPcm); if (d < distance) { distance = d; nearest = key; } }
                        expectedPcm = nearest; missingSince = -1; continue;
                    }
                }
                unchecked { if (++expectedPcm == 0) expectedPcm = 1; }
            }
        }
        internal bool Underwater;
        internal VoiceSpeaker(uint player, float volume)
        {
            Object = new GameObject("Bloodlink Voice " + player);
            UnityEngine.Object.DontDestroyOnLoad(Object);
            Object.AddComponent<VoiceAudioMarker>();
            Source = Object.AddComponent<AudioSource>();
            // Start non-spatial and audible. If a snapshot or the local player
            // is not available yet, voice must still be heard rather than being
            // silently parked at the world origin with volume zero.
            Source.volume = 1f; Source.playOnAwake = false; Source.loop = true; Source.ignoreListenerPause = true;
            Source.spatialBlend = 0f; Source.dopplerLevel = 0f; Source.minDistance = 30f; Source.maxDistance = 2000f;
            Source.rolloffMode = AudioRolloffMode.Linear; Source.priority = 32;
            low = Object.AddComponent<AudioLowPassFilter>(); low.lowpassResonanceQ = 1f;
            echo = Object.AddComponent<AudioEchoFilter>(); echo.delay = 120f; echo.decayRatio = .12f; echo.wetMix = .1f; echo.dryMix = 1f;
            // A muted teammate is silent from the first sample, not from the next mix.
            pcm.Gain = VoiceGain(volume);
            clip = AudioClip.Create("Bloodlink Steam Voice", 24000, 1, 24000, true, pcm.Read);
            Source.clip = clip; Source.Play();
        }
        internal void Push(byte[] data, int length, int missingSamples = 0)
        {
            if (Time.unscaledTime - LastAudio > .5f) pcm.Clear();
            pcm.Write(data, length, missingSamples);
            LastAudio = Time.unscaledTime;
            // Restore the last mix immediately after an idle buffer clear;
            // preserve an intentional zero-volume slider.
            // Gain and acoustic transitions are smoothed by TickEffects.
        }
        internal void Clear() { pcm.Clear(); pendingPcm.Clear(); expectedPcm = 0; rawStarted = false; missingSince = -1; }
        internal void TickEffects(float delta)
        {
            DrainPcm();
            float t = 1f - Mathf.Exp(-15f * Mathf.Min(delta, .1f));
            float volume = playbackVolume; // PCM silence handles idle; do not cut buffered syllables.
            Source.volume = Mathf.Lerp(Source.volume, volume, t);
            Source.spatialBlend = Mathf.Lerp(Source.spatialBlend, targetSpatial, t);
            low.cutoffFrequency = Mathf.Lerp(low.cutoffFrequency, targetCutoff, t);
            echo.wetMix = Mathf.Lerp(echo.wetMix, targetWet, t);
        }
        // Used when the sender has no fresh snapshot. Keeping the buffer and
        // audibility avoids dropping voice merely because scene synchronisation
        // is still catching up.
        internal void Fallback(float volume, bool listenerWet)
        {
            bool water = Underwater || listenerWet;
            targetSpatial = 0f;
            pcm.Gain = VoiceGain(volume);
            playbackVolume = water ? .9f : 1f;
            targetCutoff = water ? 1100f : 22000f;
            targetWet = water ? 0f : .04f;
        }
        // A modest per-speaker gain and a hard ceiling keep speech intelligible
        // instead of multiplying quiet microphones until the knee saturates.
        internal static float VoiceGain(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume)) volume = 1f;
            return Mathf.Min(6f, 2.5f * Mathf.Clamp(volume, 0f, 2.4f));
        }
        // The slider, also while nobody is talking.
        internal void SetMixVolume(float volume) => pcm.Gain = VoiceGain(volume);
        internal void Environment(Vector3 position, Vector3 listener, bool listenerWet, float volume, bool proximity)
        {
            Object.transform.position = position;
            bool blocked = VoiceAcoustics.Blocked(listener, position);
            float distance = Vector3.Distance(position, listener);
            bool water = Underwater || listenerWet;
            float enclosed = VoiceAcoustics.Enclosure(position);
            targetSpatial = proximity ? 1f : 0f;
            float attenuation = proximity ? (blocked ? .9f : 1f) : 1f;
            pcm.Gain = VoiceGain(volume);
            playbackVolume = attenuation * (water ? .9f : 1f);
            targetCutoff = water ? 1100f : blocked ? 3500f : Mathf.Lerp(18000f, 7000f, Mathf.Clamp01(distance / 2000f) * enclosed);
            // Requested stylized open-space echo; enclosed/occluded speech is drier.
            targetWet = water ? 0f : blocked ? .025f : Mathf.Lerp(.08f, .03f, enclosed);
        }
        public void Dispose()
        {
            pcm.Clear();
            if (Source != null) { Source.Stop(); Source.clip = null; }
            if (clip != null) UnityEngine.Object.Destroy(clip);
            if (Object != null) UnityEngine.Object.Destroy(Object);
        }
    }
    internal static class VoiceAcoustics
    {
        private static readonly Vector3[] rays = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
        private static readonly RaycastHit[] hits = new RaycastHit[32];
        private static bool Geometry(Collider c) => c != null && c.GetComponentInParent<NewMovement>() == null &&
            c.GetComponentInParent<Players.RemotePlayerVisual>() == null && c.GetComponentInParent<EnemyIdentifier>() == null;
        internal static bool Blocked(Vector3 from, Vector3 to)
        {
            var v = to - from; float distance = v.magnitude;
            if (distance < .1f) return false;
            int count = Physics.RaycastNonAlloc(from, v / distance, hits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++) if (Geometry(hits[i].collider)) return true;
            return false;
        }
        internal static float Enclosure(Vector3 at)
        {
            int found = 0;
            foreach (var direction in rays)
            {
                int count = Physics.RaycastNonAlloc(at, direction, hits, 24f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < count; i++) if (Geometry(hits[i].collider)) { found++; break; }
            }
            return found / 6f;
        }
    }
}
