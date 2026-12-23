using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable]
        private sealed class ReplayEvent
        {
            public float t; public string kind, clip, payload; public Vector3 position; public float volume, pitch, spatial; public bool trace; public Vector3 end;
        }
        [Serializable] private sealed class ReplayView { public uint player; public Vector3 position; public Quaternion rotation; public float fov, received; public ReplayHudStats hud; public bool hasNativeHudPose; public Vector3 nativeHudPosition; public Quaternion nativeHudRotation; public float nativeHudFov; }
        private readonly Dictionary<uint, ReplayView> replaySharedViews = new Dictionary<uint, ReplayView>();
        private void PublishReplayView(Camera camera)
        {
            // Every participant captures its own native HUD pose (GunCanvas
            // relative to the HUD camera) so recorded POVs of other players are
            // real data, not the recorder's local fallback.
            bool hasPose = false; Vector3 hudPosition = Vector3.zero; Quaternion hudRotation = Quaternion.identity; float hudFov = 90f;
            var hud = HudController.Instance;
            if (hud != null && hud.gunCanvas != null && MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) && pipeline.hudCam != null)
            {
                hasPose = true;
                hudPosition = pipeline.hudCam.transform.InverseTransformPoint(hud.gunCanvas.transform.position);
                hudRotation = Quaternion.Inverse(pipeline.hudCam.transform.rotation) * hud.gunCanvas.transform.rotation;
                hudFov = pipeline.hudCam.fieldOfView;
            }
            var view = new ReplayView { player = network.LocalPlayerId, position = camera.transform.position, rotation = camera.transform.rotation, fov = camera.fieldOfView, received = Time.unscaledTime, hud = CaptureReplayHudStats(),
                hasNativeHudPose = hasPose, nativeHudPosition = hudPosition, nativeHudRotation = hudRotation, nativeHudFov = hudFov };
            replaySharedViews[view.player] = view;
            using (var memory = new MemoryStream()) using (var writer = new BinaryWriter(memory))
            {
                writer.Write(view.player); writer.Write(view.position.x); writer.Write(view.position.y); writer.Write(view.position.z);
                writer.Write(view.rotation.x); writer.Write(view.rotation.y); writer.Write(view.rotation.z); writer.Write(view.rotation.w); writer.Write(view.fov); ReplayHudCodec.Write(writer, view.hud);
                writer.Write(view.hasNativeHudPose);
                if (view.hasNativeHudPose)
                {
                    writer.Write(view.nativeHudPosition.x); writer.Write(view.nativeHudPosition.y); writer.Write(view.nativeHudPosition.z);
                    writer.Write(view.nativeHudRotation.x); writer.Write(view.nativeHudRotation.y); writer.Write(view.nativeHudRotation.z); writer.Write(view.nativeHudRotation.w);
                    writer.Write(view.nativeHudFov);
                }
                bool extra = view.hud != null && (Time.unscaledTime >= replayNextHudExtra || ReplayHudCodec.ExtraChanged(replaySentHud, view.hud));
                ReplayHudCodec.WriteExtra(writer, extra ? view.hud : null);
                if (extra) { replaySentHud = view.hud; replayNextHudExtra = Time.unscaledTime + .33f; }
                var bytes = memory.ToArray(); if (network.IsHost) network.BroadcastUnreliable(MessageType.ReplayCamera, bytes); else network.SendUnreliableToHost(MessageType.ReplayCamera, bytes);
            }
        }
        private void ReceiveReplayView(uint sender, byte[] bytes)
        {
            if (bytes == null || (bytes.Length < 37 || bytes.Length > 320 + ReplayHudCodec.MaxExtraBytes) || (!network.IsHost && sender != 1)) return;
            using (var memory = new MemoryStream(bytes)) using (var reader = new BinaryReader(memory))
            {
                var view = new ReplayView { player = reader.ReadUInt32(), position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), fov = reader.ReadSingle(), received = Time.unscaledTime };
                view.hud = ReplayHudCodec.Read(reader);
                if (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    view.hasNativeHudPose = reader.ReadBoolean();
                    if (view.hasNativeHudPose)
                    {
                        view.nativeHudPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        view.nativeHudRotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                        view.nativeHudFov = reader.ReadSingle();
                    }
                }
                bool extended = reader.BaseStream.Position < reader.BaseStream.Length && ReplayHudCodec.ReadExtra(reader, view.hud);
                if (reader.BaseStream.Position != reader.BaseStream.Length) return;
                if (network.IsHost && view.player != sender) return;
                if (!network.Players.TryGetValue(view.player, out var player)) return;
                float distance = (view.position - player.Position).sqrMagnitude;
                float magnitude = view.rotation.x * view.rotation.x + view.rotation.y * view.rotation.y + view.rotation.z * view.rotation.z + view.rotation.w * view.rotation.w;
                if (float.IsNaN(distance) || float.IsInfinity(distance) || distance > 900 || float.IsNaN(magnitude) || Mathf.Abs(magnitude - 1) > .05f || float.IsNaN(view.fov) || view.fov < 10 || view.fov > 170) return;
                if (view.hasNativeHudPose)
                {
                    float hudMagnitude = view.nativeHudRotation.x * view.nativeHudRotation.x + view.nativeHudRotation.y * view.nativeHudRotation.y + view.nativeHudRotation.z * view.nativeHudRotation.z + view.nativeHudRotation.w * view.nativeHudRotation.w;
                    if (view.nativeHudPosition.sqrMagnitude > 2500f || float.IsNaN(hudMagnitude) || Mathf.Abs(hudMagnitude - 1) > .05f ||
                        float.IsNaN(view.nativeHudFov) || view.nativeHudFov < 10f || view.nativeHudFov > 170f)
                        view.hasNativeHudPose = false;
                }
                if (replaySharedViews.TryGetValue(view.player, out var last))
                {
                    // Too soon after the previous one: only its news are worth keeping.
                    if (Time.unscaledTime - last.received < .05f) { if (!extended || last.hud == null) return; view.received = last.received; }
                    if (!extended) ReplayHudCodec.KeepExtra(last.hud, view.hud);
                }
                replaySharedViews[view.player] = view; if (network.IsHost) network.BroadcastUnreliable(MessageType.ReplayCamera, bytes);
            }
        }
        private ReplayHudStats replaySentHud;
        private float replayNextHudExtra;
        private readonly List<ReplayEvent> replayPendingEvents = new List<ReplayEvent>();
        private readonly Dictionary<long, int> replayAudioDedup = new Dictionary<long, int>();
        private readonly Dictionary<string, AudioClip> replayAudioClips = new Dictionary<string, AudioClip>();
        private sealed class ReplayEffect { internal GameObject Object; internal float Until, Pitch, Speed; internal AudioSource Audio; }
        // Payload of a sound only the recorder heard: from the own body (others
        // hear it from where that player stands) or from the own screen.
        private const string ReplayOwnSound = "own", ReplayHudSound = "hud";
        private readonly List<ReplayEffect> replayEffects = new List<ReplayEffect>();
        private Material replayTraceMaterial;
        private float replayLastEventClock = -1;
        private bool replaySeeking;
        internal void RecordReplayAudio(AudioSource source, AudioClip clip, float scale, int since = int.MaxValue, bool oneShot = false, float delay = 0f)
        {
            // A looping source is sampled as a loop; a one-shot on it is not part of that.
            if (replayWriter == null || replayActive || source == null || clip == null || source.loop && !oneShot || replayPendingEvents.Count >= 512 || source.GetComponent<Voice.VoiceAudioMarker>() != null) return;
            long key = ((long)source.GetInstanceID() << 32) ^ (uint)clip.GetInstanceID();
            if (replayAudioDedup.TryGetValue(key, out var frame) && frame >= Mathf.Min(since, Time.frameCount)) return;
            if (replayAudioDedup.Count > 4096) replayAudioDedup.Clear(); replayAudioDedup[key] = Time.frameCount;
            float spatial = source.GetSpatialBlend();
            // The screen first: the level hangs its canvas under the player.
            string listener = spatial >= .05f ? null : source.GetComponentInParent<Canvas>() != null ? ReplayHudSound : source.GetComponentInParent<NewMovement>() != null ? ReplayOwnSound : null;
            replayPendingEvents.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted + Mathf.Clamp(delay, 0f, 5f), kind = "audio", payload = listener, clip = clip.name, position = source.transform.position, volume = Mathf.Clamp01(source.volume * scale), pitch = source.GetPitch(), spatial = spatial,
                end = new Vector3(source.minDistance, source.maxDistance, source.rolloffMode == AudioRolloffMode.Logarithmic ? 0f : 1f) });
        }
        private static void ApplyReplayAudioRange(AudioSource audio, Vector3 range)
        {
            if (range.y <= 0f) return; // Older recordings carry no range.
            audio.rolloffMode = range.z > 0f ? AudioRolloffMode.Linear : AudioRolloffMode.Logarithmic;
            audio.minDistance = range.x; audio.maxDistance = Mathf.Max(range.y, range.x + .1f);
        }
        private void RecordReplayAnimation(uint owner, PlayerAnimationEvent animation)
        {
            if (replayWriter == null || replayActive || replayPendingEvents.Count >= 512) return;
            replayPendingEvents.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = "animation", payload = Convert.ToBase64String(PlayerAnimationCodec.EncodeRelay(owner, animation)) });
        }
        private void RecordReplayFire(uint owner, WeaponFireEvent fire)
        {
            if (replayWriter == null || replayActive || replayPendingEvents.Count >= 512) return;
            Vector3 origin = Vector3.zero;
            if (owner == network.LocalPlayerId && localPlayer != null && localPlayer.cc != null && localPlayer.cc.cam != null) origin = localPlayer.cc.cam.transform.position;
            else if (replaySharedViews.TryGetValue(owner, out var view)) origin = view.position;
            else if (network.Players.TryGetValue(owner, out var player)) origin = player.Position + Vector3.up * 1.1f;
            var direction = fire.AimRotation * Vector3.forward;
            bool trace = fire.WeaponSlot == 1 || fire.WeaponSlot == 4;
            Vector3 end = origin + direction * 150f;
            if (trace && Physics.Raycast(origin, direction, out var hit, 150f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) end = hit.point;
            replayPendingEvents.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = "fire", position = origin, end = end, trace = trace, payload = Convert.ToBase64String(WeaponFireCodec.EncodeRelay(owner, fire)) });
        }
        private int replayEventCursor;
        private bool replayDiscontinuity;
        // Decided once per rendered frame, before the target sample is applied:
        // a seek first drops what was playing and then rebuilds loops and actors.
        private void BeginReplayFrame()
        {
            replayDiscontinuity = replaySeeking || replayLastEventClock < 0 || replayClock < replayLastEventClock ||
                replayClock - replayLastEventClock > Mathf.Max(1f, replaySpeed);
            if (!replayDiscontinuity) return;
            ClearReplayEffects(); ClearReplayLoops();
            var events = replayFrames.Events; int low = 0, high = events.Length;
            while (low < high) { int middle = (low + high) >> 1; if (events[middle].t <= replayClock) low = middle + 1; else high = middle; }
            replayEventCursor = low;
            // What started before the target and still sounds there goes on.
            int resumed = 0;
            for (int i = low - 1; i >= 0 && resumed < 24 && replayClock - events[i].t < 15f; i--)
                if (events[i].kind == "audio" && PlayReplaySound(events[i], replayClock - events[i].t)) resumed++;
        }
        private bool PlayReplaySound(ReplayEvent ev, float elapsed)
        {
            if (!replayAudioClips.TryGetValue(ev.clip ?? "", out var clip) || clip == null) return false;
            float start = elapsed * Mathf.Abs(ev.pitch);
            if (start >= clip.length - .02f) return false;
            bool elsewhere = replayPov != unchecked((int)replayInfo.recordedBy);
            if (elsewhere && ev.payload == ReplayHudSound) return false;
            var go = new GameObject("Replay audio"); go.transform.position = ev.position; var audio = go.AddComponent<AudioSource>();
            audio.clip = clip; audio.volume = ev.volume; audio.pitch = Mathf.Clamp(ev.pitch * replaySpeed, -3, 3); audio.spatialBlend = ev.spatial; ApplyReplayAudioRange(audio, ev.end);
            if (elsewhere && ev.payload == ReplayOwnSound) { audio.spatialBlend = 1f; audio.minDistance = Mathf.Max(audio.minDistance, 4f); }
            audio.Play();
            if (start > .05f) audio.time = start;
            if (replayPaused) audio.Pause();
            replayEffects.Add(new ReplayEffect { Object = go, Audio = audio, Pitch = ev.pitch, Speed = replaySpeed, Until = Time.unscaledTime + (clip.length - start) / Mathf.Max(.1f, Mathf.Abs(audio.pitch)) + .1f });
            return true;
        }
        private void ClearReplayEffects()
        {
            foreach (var effect in replayEffects) if (effect.Object != null) Destroy(effect.Object); replayEffects.Clear();
        }
        private void ReplayTransientEvents()
        {
            if (replayDiscontinuity) ResetReplayPovViewmodelPose();
            else
            {
                // The cursor visits every event once, whatever the playback speed.
                var events = replayFrames.Events;
                while (replayEventCursor < events.Length && events[replayEventCursor].t <= replayClock)
                {
                    var ev = events[replayEventCursor++];
                    if (ev.kind == "audio") PlayReplaySound(ev, 0f);
                    else if (ev.kind == "animation")
                    {
                        try { var animation = PlayerAnimationCodec.DecodeRelay(Convert.FromBase64String(ev.payload)); if (replayActors.TryGetValue(animation.OwnerPlayerId, out var actor) && actor != null) actor.PlayPlayerAnimation(animation); } catch (Exception e) { Logger.LogWarning("Replay animation: " + e.Message); }
                    }
                    else if (ev.kind == "fire")
                    {
                        try
                        {
                            var fire = WeaponFireCodec.DecodeRelay(Convert.FromBase64String(ev.payload));
                            if (!replayActors.TryGetValue(fire.OwnerPlayerId, out var actor) || actor == null) continue;
                            actor.PlayWeaponFire(fire.WeaponSlot, fire.WeaponVariation, fire.FireKind, fire.AimRotation, fire.WeaponAlternate);
                            if (replayPov == (int)fire.OwnerPlayerId) PlayReplayPovViewmodelFire(fire);
                            // Beams, muzzle flashes and their lights are recorded as the
                            // objects they are; only old files need a stand-in.
                            if (replayInfo.format >= ReplayFormat.Binary) continue;
                            var owner = replayA.players.FirstOrDefault(p => p.PlayerId == fire.OwnerPlayerId); if (owner == null) continue;
                            Vector3 origin = replayInfo.format >= 9 ? ev.position : owner.Position + Vector3.up * .65f, direction = fire.AimRotation * Vector3.forward;
                            Vector3 end = replayInfo.format >= 9 ? ev.end : Physics.Raycast(origin, direction, out var hit, 150, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.point : origin + direction * 150;
                            // The recorded ray starts at the view camera for accurate aim,
                            // but a muzzle flash/tracer must start at the avatar, not at eye level.
                            Vector3 muzzle = actor.transform.position + Vector3.up * 1.2f + direction * .35f;
                            var flashObject = new GameObject("Replay muzzle light"); flashObject.transform.position = muzzle;
                            var flashLight = flashObject.AddComponent<Light>(); flashLight.color = new Color(1f, .55f, .15f); flashLight.intensity = 2f; flashLight.range = 3f;
                            replayEffects.Add(new ReplayEffect { Object = flashObject, Until = Time.unscaledTime + .05f / Mathf.Max(.25f, replaySpeed) });
                            if (replayInfo.format >= 9 && !ev.trace) continue;
                            if (replayTraceMaterial == null) { var shader = Shader.Find("Sprites/Default"); if (shader != null) replayTraceMaterial = new Material(shader); }
                            if (replayTraceMaterial == null) continue;
                            var go = new GameObject("Replay shot trace"); var trace = go.AddComponent<LineRenderer>(); trace.sharedMaterial = replayTraceMaterial;
                            trace.positionCount = 2; trace.SetPosition(0, muzzle); trace.SetPosition(1, end); trace.startWidth = .025f; trace.endWidth = .005f; trace.startColor = trace.endColor = new Color(1, .7f, .2f, .8f);
                            replayEffects.Add(new ReplayEffect { Object = go, Until = Time.unscaledTime + .07f / Mathf.Max(.25f, replaySpeed) });
                        }
                        catch (Exception e) { Logger.LogWarning("Replay shot skipped: " + e.Message); }
                    }
                }
            }
            for (int i = replayEffects.Count - 1; i >= 0; i--)
            {
                var effect = replayEffects[i];
                if (effect.Object == null || (!replayPaused && Time.unscaledTime >= effect.Until)) { if (effect.Object != null) Destroy(effect.Object); replayEffects.RemoveAt(i); continue; }
                if (replayPaused) { effect.Until += Time.unscaledDeltaTime; if (effect.Audio != null) effect.Audio.Pause(); }
                else if (effect.Audio != null)
                {
                    effect.Audio.UnPause();
                    if (effect.Speed == replaySpeed) continue;
                    // The speed changed while this sound was playing.
                    effect.Speed = replaySpeed; effect.Audio.pitch = Mathf.Clamp(effect.Pitch * replaySpeed, -3, 3);
                    effect.Until = Time.unscaledTime + (effect.Audio.clip.length - effect.Audio.time) / Mathf.Max(.1f, Mathf.Abs(effect.Audio.pitch)) + .1f;
                }
            }
            replayLastEventClock = replayClock; replaySeeking = false;
        }
    }
}

