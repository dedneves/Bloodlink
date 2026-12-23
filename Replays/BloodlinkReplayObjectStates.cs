using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Players;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable]
        private sealed class ReplayObjectState
        { public string path; public bool active, pose; public Vector3 p, s; public Quaternion r; public bool[] renderers; }

        // Playback binding of one recorded path to a scene (or proxy) object.
        private sealed class ReplayTargetBinding
        {
            internal Transform Target; internal GameObject Object; internal string Name;
            internal Renderer Renderer; internal Renderer[] Renderers; internal Light Light;
            internal bool Found, Skip, WorldKnown, World, LightKnown; internal int Generation;
        }
        private sealed class ReplayPoseMotion { internal ReplayTargetBinding Binding; internal ReplayPose From, To; internal bool Scale; }
        private sealed class ReplayObjectMotion { internal ReplayTargetBinding Binding; internal ReplayObjectState From, To; internal bool Scale; }
        private readonly Dictionary<string, ReplayTargetBinding> replayBindings = new Dictionary<string, ReplayTargetBinding>(ReplayReferenceComparer.Instance);
        private readonly List<ReplayPoseMotion> replayMovingPoses = new List<ReplayPoseMotion>();
        private readonly List<ReplayObjectMotion> replayMovingObjects = new List<ReplayObjectMotion>();
        private readonly Stack<ReplayPoseMotion> replayPoseMotionPool = new Stack<ReplayPoseMotion>();
        private readonly Stack<ReplayObjectMotion> replayObjectMotionPool = new Stack<ReplayObjectMotion>();
        private readonly HashSet<string> replayFullPosePaths = new HashSet<string>(StringComparer.Ordinal);
        // Parent each re-parented playback target had before the replay moved
        // it; a pose without a parent (or a seek back) restores it.
        private readonly Dictionary<Transform, Transform> replayOriginalParents = new Dictionary<Transform, Transform>();
        private int replayTargetsGeneration, replayAppliedIndex = -1;

        private static List<T> ReplaySceneComponents<T>() where T : Component
        {
            var result = new List<T>(); var part = new List<T>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects()) { root.GetComponentsInChildren(true, part); result.AddRange(part); }
            return result;
        }
        private static bool IsReplayWorldObject(Transform target)
        {
            if (target == null) return false;
            var canvas = target.GetComponentInParent<Canvas>(true);
            return target.GetComponentInParent<NewMovement>(true) == null &&
                target.GetComponentInParent<RemotePlayerVisual>(true) == null &&
                (canvas == null || canvas.renderMode == RenderMode.WorldSpace) && target.GetComponentInParent<Camera>(true) == null;
        }
        private void ClearReplayObjectCapture()
        {
            ResetReplayDiscovery();
            ResetReplayCapture();
        }
        private void ClearReplayObjectPlayback()
        {
            ClearReplayFastMotionPlayback();
            ReleaseReplayMotion();
            replayBindings.Clear(); replayFullPosePaths.Clear(); replayAppliedIndex = -1; replayOriginalParents.Clear();
        }

        private ReplayTargetBinding ResolveReplayBinding(string path)
        {
            if (path == null) return null;
            if (replayBindings.TryGetValue(path, out var binding))
            {
                // Re-resolve destroyed targets and paths missing before a proxy
                // or legacy replica was created for them.
                if (binding.Found ? binding.Target != null : binding.Generation == replayTargetsGeneration) return binding;
            }
            else { binding = new ReplayTargetBinding(); replayBindings[path] = binding; }
            binding.Generation = replayTargetsGeneration;
            binding.WorldKnown = binding.LightKnown = false; binding.Light = null;
            if (replayTargets.TryGetValue(path, out var target) && target != null)
            {
                binding.Found = true; binding.Target = target; binding.Object = target.gameObject; binding.Name = target.name;
                binding.Renderer = target.GetComponent<Renderer>(); binding.Renderers = target.GetComponents<Renderer>();
                binding.Skip = replayCamera != null && (target == replayCamera.transform || target.IsChildOf(replayCamera.transform));
            }
            else { binding.Found = false; binding.Target = null; binding.Object = null; binding.Renderer = null; binding.Renderers = Array.Empty<Renderer>(); }
            return binding;
        }

        private void ApplyReplayPose(ReplayPose pose)
        {
            var binding = ResolveReplayBinding(pose.path);
            if (binding == null || binding.Target == null || binding.Skip || !string.Equals(binding.Name, pose.name, StringComparison.Ordinal)) return;
            ApplyReplayParent(binding.Target, pose.parent);
            binding.Target.SetLocalPositionAndRotation(pose.p, pose.r);
            binding.Target.localScale = pose.s;
            if (binding.Object.activeSelf != pose.active) binding.Object.SetActive(pose.active);
            if (binding.Renderer != null && !(binding.Renderer is ParticleSystemRenderer) && binding.Renderer.enabled != pose.visible) binding.Renderer.enabled = pose.visible;
        }

        // Format 12: a limb/gib/debris pose is local to the parent it was moved
        // to. "/" is the scene root; null is the parent implied by the path.
        private void ApplyReplayParent(Transform target, string parentPath)
        {
            Transform desired;
            if (string.IsNullOrEmpty(parentPath))
            {
                if (!replayOriginalParents.TryGetValue(target, out desired)) return;
            }
            else if (parentPath == "/") desired = null;
            else
            {
                var parentBinding = ResolveReplayBinding(parentPath);
                desired = parentBinding != null && parentBinding.Target != null ? parentBinding.Target : EnsureReplayTransform(parentPath);
                if (desired == null) return;
            }
            if (ReferenceEquals(target.parent, desired) || (desired != null && desired.IsChildOf(target))) return;
            if (!replayOriginalParents.ContainsKey(target)) replayOriginalParents[target] = target.parent;
            target.SetParent(desired, false);
            if (string.IsNullOrEmpty(parentPath)) replayOriginalParents.Remove(target);
        }

        internal static bool ReplaySameParent(string a, string b) => string.Equals(a ?? "", b ?? "", StringComparison.Ordinal);

        private bool IsReplayBindingWorld(ReplayTargetBinding binding)
        {
            if (!binding.WorldKnown) { binding.World = IsReplayWorldObject(binding.Target); binding.WorldKnown = true; }
            return binding.World;
        }

        private void ApplyReplayObject(ReplayObjectState state)
        {
            var binding = ResolveReplayBinding(state.path);
            if (binding == null || binding.Target == null || !IsReplayBindingWorld(binding)) return;
            if (state.pose) { binding.Target.SetLocalPositionAndRotation(state.p, state.r); binding.Target.localScale = state.s; }
            if (binding.Object.activeSelf != state.active) binding.Object.SetActive(state.active);
            var flags = state.renderers ?? Array.Empty<bool>();
            for (int i = 0; i < flags.Length && i < binding.Renderers.Length; i++)
                if (binding.Renderers[i] != null && !(binding.Renderers[i] is ParticleSystemRenderer)) binding.Renderers[i].enabled = flags[i];
        }

        // Sequential playback: snap the objects that changed in this sample.
        private void ApplyReplaySampleTransitions(ReplaySample sample)
        {
            EnsureReplayVisualList(sample.VisualNext);
            EnsureReplayLightProxies(sample.LightNext);
            foreach (var state in sample.ObjectNext) ApplyReplayObject(state);
            foreach (var pose in sample.PoseNext) ApplyReplayPose(pose);
            foreach (var light in sample.LightNext) ApplyReplayLightState(light);
        }

        // Seek/start: rebuild the complete recorded state once.
        private void ApplyReplayFullState(int index)
        {
            var snapshot = replayFrames.ExpandFull(index);
            EnsureReplayVisualList(snapshot.visuals);
            EnsureReplayLightProxies(snapshot.lights);
            replayFullPosePaths.Clear();
            foreach (var pose in snapshot.poses ?? Array.Empty<ReplayPose>()) replayFullPosePaths.Add(pose.path);
            foreach (var state in snapshot.objects ?? Array.Empty<ReplayObjectState>()) replayFullPosePaths.Add(state.path);
            foreach (var pair in replayProxyPaths) if (pair.Key != null && pair.Key.activeSelf && !replayFullPosePaths.Contains(pair.Value)) pair.Key.SetActive(false);
            replayFullPosePaths.Clear();
            foreach (var state in snapshot.objects ?? Array.Empty<ReplayObjectState>()) ApplyReplayObject(state);
            foreach (var pose in snapshot.poses ?? Array.Empty<ReplayPose>()) ApplyReplayPose(pose);
            foreach (var light in snapshot.lights ?? Array.Empty<ReplayLight>()) ApplyReplayLightState(light);
        }

        private void ReleaseReplayMotion()
        {
            foreach (var motion in replayMovingPoses) { motion.Binding = null; motion.From = motion.To = null; replayPoseMotionPool.Push(motion); }
            foreach (var motion in replayMovingObjects) { motion.Binding = null; motion.From = motion.To = null; replayObjectMotionPool.Push(motion); }
            replayMovingPoses.Clear(); replayMovingObjects.Clear();
        }

        private static bool ReplayRotationDiffers(Quaternion a, Quaternion b) => Mathf.Abs(Quaternion.Dot(a, b)) < .999999f;

        // The objects that change between the current and the next sample are
        // the only ones interpolated per rendered frame.
        private void BindReplayMotion(ReplaySample next)
        {
            ReleaseReplayMotion();
            if (next == null) return;
            for (int i = 0; i < next.PoseNext.Length; i++)
            {
                var from = next.PosePrev[i]; var to = next.PoseNext[i];
                // Local poses under different parents are not comparable.
                if (from == null || from.active != to.active || !ReplaySameParent(from.parent, to.parent) || (to.p - from.p).sqrMagnitude >= 2500f) continue;
                bool scale = to.s != from.s;
                if (to.p == from.p && !scale && !ReplayRotationDiffers(from.r, to.r)) continue;
                var binding = ResolveReplayBinding(to.path);
                if (binding.Target == null || binding.Skip || !string.Equals(binding.Name, to.name, StringComparison.Ordinal)) continue;
                var motion = replayPoseMotionPool.Count > 0 ? replayPoseMotionPool.Pop() : new ReplayPoseMotion();
                motion.Binding = binding; motion.From = from; motion.To = to; motion.Scale = scale; replayMovingPoses.Add(motion);
            }
            for (int i = 0; i < next.ObjectNext.Length; i++)
            {
                var from = next.ObjectPrev[i]; var to = next.ObjectNext[i];
                if (from == null || !from.pose || !to.pose || from.active != to.active || (to.p - from.p).sqrMagnitude >= 2500f) continue;
                bool scale = to.s != from.s;
                if (to.p == from.p && !scale && !ReplayRotationDiffers(from.r, to.r)) continue;
                var binding = ResolveReplayBinding(to.path);
                if (binding.Target == null || !IsReplayBindingWorld(binding)) continue;
                var motion = replayObjectMotionPool.Count > 0 ? replayObjectMotionPool.Pop() : new ReplayObjectMotion();
                motion.Binding = binding; motion.From = from; motion.To = to; motion.Scale = scale; replayMovingObjects.Add(motion);
            }
        }

        private void InterpolateReplayMotion(float blend)
        {
            foreach (var motion in replayMovingObjects)
            {
                var target = motion.Binding.Target; if (target == null) continue;
                target.SetLocalPositionAndRotation(Vector3.LerpUnclamped(motion.From.p, motion.To.p, blend), Quaternion.Slerp(motion.From.r, motion.To.r, blend));
                if (motion.Scale) target.localScale = Vector3.LerpUnclamped(motion.From.s, motion.To.s, blend);
            }
            foreach (var motion in replayMovingPoses)
            {
                var target = motion.Binding.Target; if (target == null) continue;
                target.SetLocalPositionAndRotation(Vector3.LerpUnclamped(motion.From.p, motion.To.p, blend), Quaternion.Slerp(motion.From.r, motion.To.r, blend));
                if (motion.Scale) target.localScale = Vector3.LerpUnclamped(motion.From.s, motion.To.s, blend);
            }
        }
    }
}
