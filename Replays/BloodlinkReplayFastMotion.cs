using System;
using System.Collections.Generic;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable] private sealed class ReplayMotion
        { public string path; public float t, fov; public Vector3 p, s; public Quaternion r; }
        private readonly List<ReplayMotion> replayPendingMotion = new List<ReplayMotion>();
        private readonly Dictionary<uint, string[]> replayMotionNames = new Dictionary<uint, string[]>();
        private sealed class ReplayMotionBinding { internal string Path; internal ReplayMotionTrack Track; internal Transform Target; internal GameObject Object; }
        private readonly List<ReplayMotionBinding> replayMotionBindings = new List<ReplayMotionBinding>();
        private readonly Stack<ReplayMotionBinding> replayMotionBindingPool = new Stack<ReplayMotionBinding>();
        private readonly HashSet<string> replayMotionBound = new HashSet<string>(ReplayReferenceComparer.Instance);
        private int replayMotionIndex = -1;

        // "@player/<id>", "@view/<id>", "@hud/<id>" without per-sample concatenation.
        private string ReplayMotionName(uint player, int kind)
        {
            if (!replayMotionNames.TryGetValue(player, out var names))
                replayMotionNames[player] = names = new[] { "@player/" + player, "@view/" + player, "@hud/" + player };
            return names[kind];
        }

        private void AddReplayMotion(string path, float t, Vector3 position, Quaternion rotation, Vector3 scale, float fov = 0f)
        {
            var motion = replayPools.Motions.Take();
            motion.path = path; motion.t = t; motion.p = position; motion.r = rotation; motion.s = scale; motion.fov = fov;
            replayPendingMotion.Add(motion);
        }

        // 60 Hz track of cameras, bodies, HUD sway and fast projectiles. Every
        // path string is cached; each sample is one small pooled record.
        private void CaptureReplayFastMotion()
        {
            if (!replayMotionClock.Due(Time.unscaledTimeAsDouble)) return;
            if (replayPendingMotion.Count >= 8192) return;
            float t = Time.unscaledTime - replayStarted;
            CaptureReplayNativeHudMotion();
            if (localPlayer != null)
            {
                var body = localPlayer.transform; body.GetPositionAndRotation(out var position, out var rotation);
                AddReplayMotion(ReplayMotionName(network.LocalPlayerId, 0), t, position, rotation, Vector3.one);
                if (localPlayer.cc != null && localPlayer.cc.cam != null)
                {
                    var camera = localPlayer.cc.cam; camera.transform.GetPositionAndRotation(out var cameraPosition, out var cameraRotation);
                    AddReplayMotion(ReplayMotionName(network.LocalPlayerId, 1), t, cameraPosition, cameraRotation, Vector3.one, camera.fieldOfView);
                }
            }
            foreach (var pair in remoteViews)
            {
                if (pair.Value == null || replayPendingMotion.Count >= 8192 || !pair.Value.gameObject.activeInHierarchy) continue;
                pair.Value.transform.GetPositionAndRotation(out var position, out var rotation);
                AddReplayMotion(ReplayMotionName(pair.Key, 0), t, position, rotation, Vector3.one);
            }
            for (int i = replayFastRecords.Count - 1; i >= 0; i--)
            {
                var record = replayFastRecords[i];
                if (record.T == null)
                {
                    int last = replayFastRecords.Count - 1; replayFastRecords[i] = replayFastRecords[last]; replayFastRecords.RemoveAt(last);
                    continue;
                }
                if (replayPendingMotion.Count >= 8192 || !record.G.activeInHierarchy) continue;
                record.T.GetLocalPositionAndRotation(out var position, out var rotation);
                AddReplayMotion(record.Path, t, position, rotation, record.T.localScale);
            }
        }
        private void ClearReplayFastMotionPlayback()
        {
            foreach (var binding in replayMotionBindings) { binding.Track = null; binding.Target = null; binding.Object = null; binding.Path = null; replayMotionBindingPool.Push(binding); }
            replayMotionBindings.Clear(); replayMotionBound.Clear(); replayMotionIndex = -1;
        }
        private bool ReplayMotionTrackFor(string path, out ReplayMotionTrack track)
        {
            track = null;
            var tracks = replayFrames?.MotionTracks;
            return tracks != null && path != null && tracks.TryGetValue(path, out track);
        }
        private void ApplyReplayFastMotion()
        {
            if (replayMotionIndex != replayIndex)
            {
                foreach (var binding in replayMotionBindings) { binding.Track = null; binding.Target = null; binding.Object = null; binding.Path = null; replayMotionBindingPool.Push(binding); }
                replayMotionBindings.Clear(); replayMotionBound.Clear();
                replayMotionIndex = replayIndex;
                // Samples of the current interval are flushed into the next frame.
                BindReplayMotionPaths(replayA.motionPaths);
                if (!ReferenceEquals(replayA, replayB)) BindReplayMotionPaths(replayB.motionPaths);
            }
            foreach (var binding in replayMotionBindings)
            {
                var target = binding.Target;
                if (target == null || !binding.Object.activeInHierarchy) continue;
                if (!binding.Track.Evaluate(replayClock, out var position, out var rotation, out var scale, out _)) continue;
                target.SetLocalPositionAndRotation(position, rotation);
                target.localScale = scale;
            }
        }
        private void BindReplayMotionPaths(string[] paths)
        {
            foreach (var path in paths ?? Array.Empty<string>())
            {
                if (!replayMotionBound.Add(path)) continue;
                if (!ReplayMotionTrackFor(path, out var track) || !replayTargets.TryGetValue(path, out var target) || target == null) continue;
                var binding = replayMotionBindingPool.Count > 0 ? replayMotionBindingPool.Pop() : new ReplayMotionBinding();
                binding.Path = path; binding.Track = track; binding.Target = target; binding.Object = target.gameObject;
                replayMotionBindings.Add(binding);
            }
        }
        private bool TryReplayFastMotion(string path, out Vector3 position, out Quaternion rotation, out float fov)
        {
            position = Vector3.zero; rotation = Quaternion.identity; fov = 90f;
            if (!ReplayMotionTrackFor(path, out var track)) return false;
            return track.Evaluate(replayClock, out position, out rotation, out _, out fov);
        }
    }
}
