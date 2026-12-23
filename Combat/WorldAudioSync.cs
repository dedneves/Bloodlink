using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal sealed class WorldAudioSync
    {
        private const float MaximumClipDuration = 8f;
        private const float MaximumSourceDistanceFromPlayer = 180f;
        private readonly Dictionary<int, int> emittedFrameBySourceAndClip = new Dictionary<int, int>();
        private readonly Dictionary<string, AudioClip> clipCache = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private float nextClipDiscovery;
        // Object.name allocates a new managed string on every read. The rescan
        // below visits every loaded AudioClip (thousands) whenever an unknown
        // name arrives; remember each instance's name so a rescan reads only
        // clips loaded since the previous one. Instance IDs are not reused.
        private readonly Dictionary<int, string> clipNames = new Dictionary<int, string>();
        private readonly Dictionary<string, float> clipMisses = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<uint, float> recentSoundFingerprints = new Dictionary<uint, float>();
        private readonly WeaponFireRateLimiter eventRateLimiter = new WeaponFireRateLimiter(40f, 64f);

        public void Reset()
        {
            emittedFrameBySourceAndClip.Clear();
            recentSoundFingerprints.Clear(); clipMisses.Clear();
            eventRateLimiter.Clear();
        }

        public bool ShouldSendLocal(AudioSource source, AudioClip clip, float volumeScale, out byte[] payload, uint ownerPlayerId, int frame)
        {
            payload = null;
            if (IsApplyingRemote || source == null || clip == null || ownerPlayerId == 0 || !IsFinite(volumeScale) || volumeScale <= 0f) return false;
            // A burst of effects starts the same sound many times in one frame: the
            // repeats end here, before anything walks the hierarchy.
            var key = unchecked(source.GetInstanceID() * 397 ^ clip.GetInstanceID());
            int lastFrame;
            if (emittedFrameBySourceAndClip.TryGetValue(key, out lastFrame) && lastFrame >= frame) return false;
            float length = clip.length, volume = source.volume * volumeScale;
            if (source.loop || length <= 0f || length > MaximumClipDuration || volume < 0.01f || volume > 2f) return false;
            // While a tracked source plays, the game moves its spatial blend into its own
            // filter and leaves zero on the AudioSource.
            float blend = source.GetSpatialBlend();
            if (blend < 0.05f) return false;
            float pitch = source.GetPitch();
            if (pitch < 0.1f || pitch > 3f ||
                source.GetComponentInParent<PlayerAnimations>() != null ||
                source.GetComponentInParent<NewMovement>() != null ||
                source.GetComponentInParent<RemotePlayerVisual>() != null ||
                source.GetComponentInParent<ULTRAKILL.Bloodlink.Enemies.RemotePrimeEffectMarker>() != null ||
                source.GetComponentInParent<ULTRAKILL.Bloodlink.Enemies.RemoteShockwaveMarker>() != null ||
                source.GetComponentInParent<ULTRAKILL.Bloodlink.Enemies.RemoteEnemyExplosionLifetime>() != null ||
                source.GetComponentInParent<ULTRAKILL.Bloodlink.Enemies.RemoteFraudAttackMarker>() != null)
                return false;

            if (!eventRateLimiter.TryAccept(ownerPlayerId, Time.unscaledTime)) return false;
            emittedFrameBySourceAndClip[key] = Time.frameCount;
            if (emittedFrameBySourceAndClip.Count > 1024) emittedFrameBySourceAndClip.Clear();

            try
            {
                var sound = new WorldAudioEvent
                {
                    OwnerPlayerId = ownerPlayerId,
                    ClipName = clip.name,
                    Position = source.transform.position,
                    Volume = volume,
                    Pitch = pitch,
                    SpatialBlend = blend,
                    MinDistance = Mathf.Clamp(source.minDistance, 0f, 1000f),
                    MaxDistance = Mathf.Clamp(source.maxDistance, 1f, 10000f),
                    LinearRolloff = source.rolloffMode != AudioRolloffMode.Logarithmic
                };
                payload = WorldAudioCodec.Encode(sound);
                RememberFingerprint(sound, Time.unscaledTime);
                return true;
            }
            catch { payload = null; return false; }
        }

        public bool TryRelay(uint senderId, byte[] payload, NetworkService network, float now)
        {
            if (network == null || !network.IsHost || senderId == 0 ||
                !eventRateLimiter.TryAccept(senderId, now)) return false;
            var sound = WorldAudioCodec.Decode(payload);
            if (sound.OwnerPlayerId != senderId) return false;
            var fingerprint = GetFingerprint(sound);
            float lastHeard;
            if (recentSoundFingerprints.TryGetValue(fingerprint, out lastHeard) && now - lastHeard < 0.18f) return false;
            RememberFingerprint(sound, now);
            PlayerSnapshot sender;
            if (!network.Players.TryGetValue(senderId, out sender) || sender == null ||
                (sound.Position - sender.Position).sqrMagnitude > MaximumSourceDistanceFromPlayer * MaximumSourceDistanceFromPlayer)
                return false;
            network.BroadcastUnreliable(MessageType.WorldAudio, payload);
            // The host is a listener too.
            Play(sound);
            return true;
        }

        public void RemovePlayer(uint playerId) { eventRateLimiter.Remove(playerId); }

        public void PlayRemote(byte[] payload, uint localPlayerId)
        {
            var sound = WorldAudioCodec.Decode(payload);
            if (sound.OwnerPlayerId == localPlayerId) return;
            var now = Time.unscaledTime;
            var fingerprint = GetFingerprint(sound);
            float lastHeard;
            if (recentSoundFingerprints.TryGetValue(fingerprint, out lastHeard) && now - lastHeard < 0.3f) return;
            RememberFingerprint(sound, now);
            Play(sound);
        }

        private void Play(WorldAudioEvent sound)
        {
            var clip = ResolveClip(sound.ClipName);
            if (clip == null) return;

            var gameObject = new GameObject("Bloodlink Remote Audio - " + sound.ClipName);
            gameObject.transform.position = sound.Position;
            var source = gameObject.AddComponent<AudioSource>();
            source.clip = clip;
            var mixer = MonoSingleton<AudioMixerController>.Instance;
            if (mixer != null) source.outputAudioMixerGroup = mixer.allGroup;
            source.volume = sound.Volume;
            source.pitch = sound.Pitch;
            source.spatialBlend = sound.SpatialBlend;
            source.rolloffMode = sound.LinearRolloff ? AudioRolloffMode.Linear : AudioRolloffMode.Logarithmic;
            source.minDistance = sound.MinDistance;
            source.maxDistance = Mathf.Max(sound.MaxDistance, sound.MinDistance + .1f);
            IsApplyingRemote = true;
            try { source.Play(tracked: true); } // Tracked sounds are also heard through portals.
            finally { IsApplyingRemote = false; }
            UnityEngine.Object.Destroy(gameObject, Mathf.Max(0.1f, clip.length / Mathf.Max(0.1f, Mathf.Abs(sound.Pitch)) + 0.15f));
        }

        private AudioClip ResolveClip(string name)
        {
            AudioClip clip;
            if (clipCache.TryGetValue(name, out clip) && clip != null) return clip;
            // A clip absent on this machine used to trigger a scan of every loaded
            // AudioClip once per second for as long as that sound kept arriving.
            if (clipMisses.TryGetValue(name, out var retryAt) && Time.unscaledTime < retryAt) return null;
            if (Time.unscaledTime >= nextClipDiscovery)
            {
                nextClipDiscovery = Time.unscaledTime + 5f;
                var clips = ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<AudioClip>(true);
                for (var i = 0; i < clips.Length; i++)
                {
                    var candidate = clips[i];
                    if (candidate == null) continue;
                    int id = candidate.GetInstanceID();
                    if (!clipNames.TryGetValue(id, out var clipName))
                    {
                        if (clipNames.Count >= 32768) clipNames.Clear();
                        clipNames[id] = clipName = candidate.name;
                    }
                    clipCache[clipName] = candidate;
                }
            }
            if (clipCache.TryGetValue(name, out clip) && clip != null) return clip;
            if (clipMisses.Count > 1024) clipMisses.Clear();
            clipMisses[name] = Time.unscaledTime + 15f;
            return null;
        }

        private void RememberFingerprint(WorldAudioEvent sound, float now)
        {
            recentSoundFingerprints[GetFingerprint(sound)] = now;
            if (recentSoundFingerprints.Count > 512) recentSoundFingerprints.Clear();
        }

        private static uint GetFingerprint(WorldAudioEvent sound)
        {
            unchecked
            {
                uint hash = 2166136261;
                var name = sound.ClipName ?? string.Empty;
                for (var i = 0; i < name.Length; i++) { hash ^= name[i]; hash *= 16777619; }
                hash ^= (uint)Mathf.RoundToInt(sound.Position.x * 2f); hash *= 16777619;
                hash ^= (uint)Mathf.RoundToInt(sound.Position.y * 2f); hash *= 16777619;
                hash ^= (uint)Mathf.RoundToInt(sound.Position.z * 2f); hash *= 16777619;
                return hash;
            }
        }

        internal static bool IsApplyingRemote { get; private set; }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
