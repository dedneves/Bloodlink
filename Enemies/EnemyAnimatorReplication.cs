using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    public sealed partial class EnemySyncRegistry
    {
        private sealed class AnimatorBinding
        {
            internal Animator Animator;
            internal ulong Key;
            internal RuntimeAnimatorController Controller;
            internal AnimatorControllerParameter[] Parameters = Array.Empty<AnimatorControllerParameter>();
            internal readonly Dictionary<int, AnimatorControllerParameterType> ParameterTypes = new Dictionary<int, AnimatorControllerParameterType>();
            internal EnemyAnimatorParameter[] ParameterSample = Array.Empty<EnemyAnimatorParameter>();
            internal int ParameterFrame = -1;
            internal bool LayerLimitWarned;
            internal readonly HashSet<int> MissingStates = new HashSet<int>();
            internal uint AppliedFrame;
            internal bool HasAppliedFrame;
        }
        private sealed class AnimatorGroup
        {
            internal float NextSearch;
            internal readonly List<AnimatorBinding> Ordered = new List<AnimatorBinding>();
            internal readonly Dictionary<Animator, AnimatorBinding> Remembered = new Dictionary<Animator, AnimatorBinding>();
            internal readonly Dictionary<ulong, AnimatorBinding> ByKey = new Dictionary<ulong, AnimatorBinding>();
            internal readonly HashSet<ulong> Collisions = new HashSet<ulong>();
            internal readonly List<Animator> Removed = new List<Animator>();
            internal readonly List<Animator> DiscoveryScratch = new List<Animator>();
            internal readonly AnimatorBinding Empty = new AnimatorBinding();
            internal AnimatorBinding Primary;
            internal EnemyAnimatorState[] Samples = Array.Empty<EnemyAnimatorState>();
            internal bool LimitWarned;
            internal int PrimaryFrame = -1;
        }
        private readonly Dictionary<EnemyIdentifier, AnimatorGroup> animatorBindings = new Dictionary<EnemyIdentifier, AnimatorGroup>();

        private AnimatorGroup GetAnimatorGroup(EnemyIdentifier enemy)
        {
            if (!animatorBindings.TryGetValue(enemy, out var group))
            { group = new AnimatorGroup(); animatorBindings.Add(enemy, group); }
            if (Time.unscaledTime >= group.NextSearch)
            {
                group.NextSearch = Time.unscaledTime + .5f + (enemy.GetInstanceID() & 7) * .02f;
                group.Removed.Clear();
                foreach (var pair in group.Remembered)
                    if (pair.Key == null || pair.Key.GetComponentInParent<EnemyIdentifier>(true) != enemy) group.Removed.Add(pair.Key);
                foreach (var animator in group.Removed) group.Remembered.Remove(animator);
                group.Removed.Clear(); group.ByKey.Clear(); group.Ordered.Clear(); group.Collisions.Clear();
                enemy.GetComponentsInChildren(true, group.DiscoveryScratch);
                foreach (var animator in group.DiscoveryScratch)
                {
                    if (animator.GetComponentInParent<EnemyIdentifier>(true) != enemy || animator.runtimeAnimatorController == null) continue;
                    if (!group.Remembered.TryGetValue(animator, out var binding))
                    {
                        binding = new AnimatorBinding { Animator = animator, Key = AnimatorKey(enemy.transform, animator) };
                        group.Remembered.Add(animator, binding);
                    }
                    if (group.Collisions.Contains(binding.Key)) continue;
                    if (group.ByKey.ContainsKey(binding.Key)) { group.ByKey.Remove(binding.Key); group.Collisions.Add(binding.Key); continue; }
                    group.ByKey.Add(binding.Key, binding);
                }
                group.Ordered.AddRange(group.ByKey.Values);
                group.Ordered.Sort((a, b) =>
                {
                    int active = b.Animator.isActiveAndEnabled.CompareTo(a.Animator.isActiveAndEnabled);
                    return active != 0 ? active : a.Key.CompareTo(b.Key);
                });
                if (group.Ordered.Count > EnemyPresentationCodec.MaximumAnimators)
                {
                    if (!group.LimitWarned) { group.LimitWarned = true; Debug.LogWarning("Bloodlink enemy animator limit reached: " + enemy.name + " (" + group.Ordered.Count + "/" + EnemyPresentationCodec.MaximumAnimators + ")"); }
                    group.Ordered.RemoveRange(EnemyPresentationCodec.MaximumAnimators, group.Ordered.Count - EnemyPresentationCodec.MaximumAnimators);
                }
                group.PrimaryFrame = -1;
            }
            if (group.PrimaryFrame == Time.frameCount) return group;
            group.PrimaryFrame = Time.frameCount;
            var native = enemy.GetComponent<global::Enemy>();
            var authoredPrimary = native != null ? native.anim : null;
            group.Primary = group.Empty; int best = -1;
            // The primary is only the legacy fallback. Modern tracks address
            // every rig by identity, not a client-side visibility guess.
            foreach (var binding in group.Ordered)
            {
                var animator = binding.Animator;
                if (animator == null) continue;
                RefreshAnimatorController(binding);
                int score = EnemyAnimationSyncPolicy.CandidateScore(animator.gameObject.activeInHierarchy, false, animator == authoredPrimary, animator.enabled);
                if (score > best) { group.Primary = binding; best = score; }
            }
            return group;
        }

        private static ulong AnimatorKey(Transform root, Animator animator)
        {
            string relative = null;
            if (SceneObjectIdentity.HasPrimedIdentity(root) && SceneObjectIdentity.HasPrimedIdentity(animator.transform) &&
                SceneObjectIdentity.TryBuildPath(root, out var rootPath) && SceneObjectIdentity.TryBuildPath(animator.transform, out var path))
            {
                if (path == rootPath) relative = "";
                else if (path.StartsWith(rootPath + "/", StringComparison.Ordinal)) relative = path.Substring(rootPath.Length + 1);
            }
            if (relative == null) relative = EnemyVisualBinding.LiveRelativePath(root, animator.transform);
            int index = Array.IndexOf(animator.GetComponents<Animator>(), animator);
            return EnemyAnimationSyncPolicy.ComponentKey(relative, index);
        }
        private static void RefreshAnimatorController(AnimatorBinding binding)
        {
            var controller = binding.Animator != null ? binding.Animator.runtimeAnimatorController : null;
            if (binding.Controller == controller) return;
            binding.Controller = controller; binding.LayerLimitWarned = false; binding.ParameterFrame = -1; binding.MissingStates.Clear(); binding.HasAppliedFrame = false;
            binding.Parameters = controller != null ? binding.Animator.parameters : Array.Empty<AnimatorControllerParameter>();
            binding.ParameterTypes.Clear();
            foreach (var parameter in binding.Parameters) binding.ParameterTypes[parameter.nameHash] = parameter.type;
        }
        private int CaptureAnimation(EnemyIdentifier enemy, out float normalizedTime)
        {
            normalizedTime = 0f; var animator = GetAnimatorGroup(enemy).Primary.Animator;
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null || animator.layerCount == 0) return 0;
            var state = animator.GetCurrentAnimatorStateInfo(0);
            normalizedTime = Mathf.Min(.999999f, EnemyAnimationSyncPolicy.SampleTime(state.normalizedTime, state.loop));
            return state.fullPathHash;
        }
        private EnemyAnimatorParameter[] CaptureAnimationParameters(EnemyIdentifier enemy) => CaptureParameters(GetAnimatorGroup(enemy).Primary);
        private EnemyAnimatorParameter[] CaptureParameters(AnimatorBinding binding)
        {
            var animator = binding.Animator;
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return Array.Empty<EnemyAnimatorParameter>();
            if (binding.ParameterFrame == Time.frameCount) return binding.ParameterSample;
            binding.ParameterFrame = Time.frameCount;
            parameterScratch.Clear();
            foreach (var parameter in binding.Parameters)
            {
                if (parameterScratch.Count >= EnemyAnimatorParameterCodec.MaximumParameters) break;
                float value;
                if (parameter.type == AnimatorControllerParameterType.Float) value = animator.GetFloat(parameter.nameHash);
                else if (parameter.type == AnimatorControllerParameterType.Int) value = animator.GetInteger(parameter.nameHash);
                else if (parameter.type == AnimatorControllerParameterType.Bool) value = animator.GetBool(parameter.nameHash) ? 1 : 0;
                else continue;
                if (!Finite(value) || parameter.type == AnimatorControllerParameterType.Int && value >= 2147483648f) continue;
                parameterScratch.Add(new EnemyAnimatorParameter { Hash = parameter.nameHash, Type = (byte)parameter.type, Value = value });
            }
            if (binding.ParameterSample.Length != parameterScratch.Count) binding.ParameterSample = new EnemyAnimatorParameter[parameterScratch.Count];
            parameterScratch.CopyTo(binding.ParameterSample);
            return binding.ParameterSample;
        }
        private static float AnimationSpeed(Animator animator) => EnemyAnimationSyncPolicy.PlaybackSpeed(animator != null ? animator.speed : 1,
            animator != null && animator.updateMode == AnimatorUpdateMode.UnscaledTime ? 1 : Time.timeScale);
        private float CaptureAnimationSpeed(EnemyIdentifier enemy) => AnimationSpeed(GetAnimatorGroup(enemy).Primary.Animator);

        private static void ApplyParameters(AnimatorBinding binding, EnemyAnimatorParameter[] parameters)
        {
            if (parameters == null) return;
            foreach (var parameter in parameters)
            {
                if (!binding.ParameterTypes.TryGetValue(parameter.Hash, out var type) || (byte)type != parameter.Type) continue;
                if (parameter.Type == 1) binding.Animator.SetFloat(parameter.Hash, parameter.Value);
                else if (parameter.Type == 3) binding.Animator.SetInteger(parameter.Hash, (int)parameter.Value);
                else if (parameter.Type == 4) binding.Animator.SetBool(parameter.Hash, parameter.Value != 0);
            }
        }
        private void ApplyAnimation(EnemyIdentifier enemy, int hash, float time, float speed, EnemyAnimatorParameter[] parameters, bool applyBasePose = true)
        {
            var binding = GetAnimatorGroup(enemy).Primary; var animator = binding.Animator;
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null || animator.layerCount == 0) return;
            var authority = enemy.GetComponent<EnemyReplicaAuthority>(); authority?.RememberPlayback(animator);
            authority?.SetReplicatedAnimatorEnabled(animator, true); animator.speed = speed; ApplyParameters(binding, parameters);
            if (!applyBasePose || hash == 0 || !animator.HasState(0, hash)) return;
            var current = animator.GetCurrentAnimatorStateInfo(0);
            if (current.fullPathHash != hash || EnemyAnimationSyncPolicy.Difference(current.normalizedTime, time, current.loop) >= .1f) animator.Play(hash, 0, time);
        }

        private EnemyAnimatorState[] CaptureLayers(EnemyIdentifier enemy)
        {
            var group = GetAnimatorGroup(enemy); int count = group.Ordered.Count;
            if (group.Samples.Length != count)
            {
                group.Samples = new EnemyAnimatorState[count];
                for (int i = 0; i < count; i++) group.Samples[i] = new EnemyAnimatorState();
            }
            for (int rig = 0; rig < count; rig++)
            {
                var binding = group.Ordered[rig]; var animator = binding.Animator; var sample = group.Samples[rig];
                sample.Key = binding.Key; sample.Enabled = animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null;
                sample.Speed = AnimationSpeed(animator); sample.Parameters = CaptureParameters(binding);
                int layers = sample.Enabled ? Math.Min(animator.layerCount, EnemyPresentationCodec.MaximumLayers) : 0;
                if (animator != null && animator.layerCount > EnemyPresentationCodec.MaximumLayers && !binding.LayerLimitWarned)
                { binding.LayerLimitWarned = true; Debug.LogWarning("Bloodlink enemy animation layer limit reached: " + enemy.name + " rig=" + binding.Key + " (" + animator.layerCount + "/" + EnemyPresentationCodec.MaximumLayers + ")"); }
                if (sample.Layers.Length != layers) sample.Layers = new EnemyAnimationLayer[layers];
                for (int layer = 0; layer < layers; layer++)
                {
                    var state = animator.GetCurrentAnimatorStateInfo(layer);
                    var snapshot = new EnemyAnimationLayer { Hash = state.fullPathHash, Time = EnemyAnimationSyncPolicy.SampleTime(state.normalizedTime, state.loop),
                        Loop = state.loop, Weight = Mathf.Clamp01(animator.GetLayerWeight(layer)) };
                    if (animator.IsInTransition(layer))
                    {
                        var next = animator.GetNextAnimatorStateInfo(layer); var transition = animator.GetAnimatorTransitionInfo(layer);
                        if (next.fullPathHash != 0 && Finite(transition.duration) && transition.duration > 0 && transition.duration <= 60)
                        {
                            snapshot.InTransition = true; snapshot.NextHash = next.fullPathHash; snapshot.NextLoop = next.loop;
                            snapshot.NextTime = EnemyAnimationSyncPolicy.SampleTime(next.normalizedTime, next.loop);
                            snapshot.NextLength = Mathf.Clamp(next.length, .0001f, 3600);
                            snapshot.TransitionTime = Mathf.Clamp01(transition.normalizedTime); snapshot.TransitionDuration = transition.duration;
                            snapshot.FixedDuration = transition.durationUnit == DurationUnit.Fixed;
                        }
                    }
                    sample.Layers[layer] = snapshot;
                }
            }
            return group.Samples;
        }

        private bool ApplyLayers(EnemyIdentifier enemy, EnemyAnimatorState[] states, uint frame, bool deathPlayback = false)
        {
            if (states == null || states.Length == 0) return true;
            var group = GetAnimatorGroup(enemy); var authority = enemy.GetComponent<EnemyReplicaAuthority>(); bool applied = true;
            foreach (var state in states)
            {
                AnimatorBinding binding;
                if (state.Key == 1) binding = group.Primary;
                else if (!group.ByKey.TryGetValue(state.Key, out binding)) { applied = false; continue; }
                var animator = binding.Animator;
                if (animator == null || animator.runtimeAnimatorController == null) { applied = false; continue; }
                RefreshAnimatorController(binding);
                // Another rig may still be waiting for geometry activation. Do
                // not restart this rig's blend every frame while retrying it.
                if (binding.HasAppliedFrame && binding.AppliedFrame == frame) continue;
                if (deathPlayback) animator.enabled = state.Enabled;
                else { authority?.RememberPlayback(animator); authority?.SetReplicatedAnimatorEnabled(animator, state.Enabled); }
                if (!state.Enabled) { binding.AppliedFrame = frame; binding.HasAppliedFrame = true; continue; }
                if (!animator.isActiveAndEnabled) { applied = false; continue; }
                animator.speed = state.Speed; ApplyParameters(binding, state.Parameters);
                for (int layer = 0; layer < Math.Min(state.Layers.Length, animator.layerCount); layer++)
                {
                    var snapshot = state.Layers[layer]; animator.SetLayerWeight(layer, snapshot.Weight);
                    if (snapshot.Hash == 0) continue;
                    if (!animator.HasState(layer, snapshot.Hash))
                    {
                        if (binding.MissingStates.Count < 32 && binding.MissingStates.Add(snapshot.Hash))
                            Debug.LogWarning("Bloodlink enemy animator state missing: " + enemy.name + " rig=" + state.Key + " layer=" + layer + " state=" + snapshot.Hash);
                        continue;
                    }
                    var current = animator.GetCurrentAnimatorStateInfo(layer);
                    if (snapshot.InTransition && snapshot.NextHash != 0 && animator.HasState(layer, snapshot.NextHash))
                    {
                        // Both states and the real blend phase are required.
                        // Jumping directly to GetNextState discarded every blend.
                        animator.Play(snapshot.Hash, layer, snapshot.Time);
                        if (snapshot.FixedDuration) animator.CrossFadeInFixedTime(snapshot.NextHash, snapshot.TransitionDuration, layer, snapshot.NextTime * snapshot.NextLength, snapshot.TransitionTime);
                        else animator.CrossFade(snapshot.NextHash, snapshot.TransitionDuration, layer, snapshot.NextTime, snapshot.TransitionTime);
                    }
                    else if (current.fullPathHash != snapshot.Hash || animator.IsInTransition(layer) ||
                        EnemyAnimationSyncPolicy.Difference(current.normalizedTime, snapshot.Time, snapshot.Loop) >= .1f)
                        animator.Play(snapshot.Hash, layer, snapshot.Time);
                }
                binding.AppliedFrame = frame; binding.HasAppliedFrame = true;
            }
            return applied;
        }
    }
}
