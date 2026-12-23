using System;
using System.Collections.Generic;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed partial class EnemyVisualBinding
    {
        private sealed class EffectBinding
        {
            internal Component Component;
            internal ParticleSystem Particles;
            internal Light Light;
            internal TrailRenderer Trail;
            internal ulong Key;
            internal bool OriginalPlaying, OriginalEmission, OriginalLightEnabled, OriginalTrail, OriginalTrailEnabled, Controlled;
            internal bool HasAppliedFlags;
            internal byte AppliedFlags;
            internal int OriginalLayer,LastLayer;internal bool LayerControlled;
        }

        private readonly Dictionary<Component, EffectBinding> rememberedEffects = new Dictionary<Component, EffectBinding>();
        private readonly Dictionary<ulong, EffectBinding> effectsByKey = new Dictionary<ulong, EffectBinding>();
        private readonly List<EffectBinding> orderedEffects = new List<EffectBinding>();
        private readonly List<Component> removedEffects = new List<Component>();
        private readonly HashSet<ulong> effectCollisions = new HashSet<ulong>();
        private readonly HashSet<ulong> remoteEffectKeys = new HashSet<ulong>();
        private EnemyEffectState[] lastEffectCapture;
        private EnemyEffectState[] remoteEffects;
        private float nextEffectDiscovery;
        private bool warnedEffectLimit;
        private readonly List<ParticleSystem> particleDiscoveryScratch = new List<ParticleSystem>();
        private readonly List<Light> lightDiscoveryScratch = new List<Light>();
        private readonly List<TrailRenderer> trailDiscoveryScratch = new List<TrailRenderer>();

        private void DiscoverEffects()
        {
            if (owner == null || Time.unscaledTime < nextEffectDiscovery) return;
            nextEffectDiscovery = Time.unscaledTime + 1f + (owner.GetInstanceID() & 7) * .02f;
            effectsByKey.Clear();
            orderedEffects.Clear();
            effectCollisions.Clear();
            removedEffects.Clear();
            foreach (var pair in rememberedEffects) if (!Owned(pair.Key)) removedEffects.Add(pair.Key);
            foreach (var component in removedEffects) rememberedEffects.Remove(component);
            removedEffects.Clear();
            owner.GetComponentsInChildren(true, particleDiscoveryScratch);
            foreach (var particles in particleDiscoveryScratch)
                RememberEffect(particles);
            owner.GetComponentsInChildren(true, lightDiscoveryScratch);
            foreach (var light in lightDiscoveryScratch)
                RememberEffect(light);
            owner.GetComponentsInChildren(true, trailDiscoveryScratch);
            foreach (var trail in trailDiscoveryScratch)
                RememberEffect(trail);
            orderedEffects.AddRange(effectsByKey.Values);
            orderedEffects.Sort((a, b) => a.Key.CompareTo(b.Key));
            if (orderedEffects.Count > EnemyPresentationCodec.MaximumEffects)
            {
                if (!warnedEffectLimit)
                { warnedEffectLimit = true; Debug.LogWarning("Bloodlink enemy effect limit reached: " + owner.name + " (" + orderedEffects.Count + "/" + EnemyPresentationCodec.MaximumEffects + ")"); }
                orderedEffects.RemoveRange(EnemyPresentationCodec.MaximumEffects, orderedEffects.Count - EnemyPresentationCodec.MaximumEffects);
            }
        }

        private void RememberEffect(Component component)
        {
            if (component == null || !Owned(component)) return;
            var particles = component as ParticleSystem; var light = component as Light; var trail = component as TrailRenderer;
            EffectBinding binding;
            if (!rememberedEffects.TryGetValue(component, out binding))
            {
                binding = new EffectBinding
                {
                    Component = component,OriginalLayer=component.gameObject.layer,
                    Particles = particles,
                    Light = light, Trail = trail, OriginalTrail = trail != null && trail.emitting, OriginalTrailEnabled = trail != null && trail.enabled,
                    Key = EffectKey(owner.transform, component),
                    OriginalPlaying = particles != null && particles.isPlaying,
                    OriginalEmission = particles != null && particles.emission.enabled,
                    OriginalLightEnabled = light != null && light.enabled
                };
                rememberedEffects.Add(component, binding);
            }
            if (binding.Key == 0 || effectCollisions.Contains(binding.Key)) return;
            if (effectsByKey.ContainsKey(binding.Key)) { effectsByKey.Remove(binding.Key); effectCollisions.Add(binding.Key); return; }
            effectsByKey.Add(binding.Key, binding);
        }

        private static ulong EffectKey(Transform root, Component component)
        {
            var segments = new Stack<string>();
            for (var t = component.transform; t != null && t != root; t = t.parent)
            {
                int ordinal = 0;
                for (int i = 0; i < t.GetSiblingIndex(); i++) if (t.parent.GetChild(i).name == t.name) ordinal++;
                segments.Push(StableHierarchyPath.EncodeSegment(t.name, ordinal));
            }
            int index;
            string suffix;
            if (component is ParticleSystem particles)
            {
                index = Array.IndexOf(component.GetComponents<ParticleSystem>(), particles);
                suffix = "@Particle:";
            }
            else if (component is Light light)
            {
                index = Array.IndexOf(component.GetComponents<Light>(), light);
                suffix = "@Light:";
            }
            else if (component is TrailRenderer trail)
            {
                index = Array.IndexOf(component.GetComponents<TrailRenderer>(), trail);
                suffix = "@Trail:";
            }
            else return 0;
            string path = string.Join("/", segments.ToArray()) + suffix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                foreach (byte value in Encoding.UTF8.GetBytes(path)) { hash ^= value; hash *= 1099511628211UL; }
                return hash == 0 ? 1UL : hash;
            }
        }

        internal EnemyEffectState[] CaptureEffects(bool force, out bool changed)
        {
            DiscoverEffects();
            changed = force || lastEffectCapture == null || lastEffectCapture.Length != orderedEffects.Count;
            if (!changed)
                for (int i = 0; i < orderedEffects.Count; i++)
                    if (lastEffectCapture[i].Key != orderedEffects[i].Key || lastEffectCapture[i].Flags != EffectFlags(orderedEffects[i]) || lastEffectCapture[i].LayerToken!=LayerToken(orderedEffects[i].Component))
                    { changed = true; break; }
            if (!changed) return null;
            var result = new EnemyEffectState[orderedEffects.Count];
            for (int i = 0; i < result.Length; i++) result[i] = new EnemyEffectState { Key = orderedEffects[i].Key, Flags = EffectFlags(orderedEffects[i]),LayerToken=LayerToken(orderedEffects[i].Component) };
            lastEffectCapture = result;
            return result;
        }

        // A destroyed effect component left in the binding list threw from
        // .gameObject and aborted the snapshot broadcast of every enemy.
        internal static byte LayerToken(Component component) => component == null ? (byte)0 : (byte)(component.gameObject.layer + 1);
        private static byte EffectFlags(EffectBinding binding)
        {
            // Presence bit preserves legacy replay flags 0-7. isPlaying and
            // Light.enabled alone do not imply an active authored hierarchy.
            byte flags = (byte)(16 | (binding.Component != null && binding.Component.gameObject.activeInHierarchy ? 8 : 0));
            if (binding.Particles != null)
            {
                if (binding.Particles.isPlaying) flags |= 1;
                if (binding.Particles.emission.enabled) flags |= 2;
            }
            if (binding.Light != null && binding.Light.enabled) flags |= 4;
            if (binding.Trail != null) { if (binding.Trail.emitting) flags |= 2; if (binding.Trail.enabled) flags |= 4; }
            return flags;
        }

        internal void ReceiveEffects(EnemyEffectState[] effects)
        {
            remoteEffects = effects ?? Array.Empty<EnemyEffectState>();
            remoteEffectKeys.Clear();
            foreach (var effect in remoteEffects) remoteEffectKeys.Add(effect.Key);
            DiscoverEffects();
        }

        private void ApplyEffects()
        {
            if (remoteEffects == null) return;
            DiscoverEffects();
            foreach (var binding in orderedEffects)
            {
                if (!binding.Controlled || remoteEffectKeys.Contains(binding.Key)) continue;
                if (binding.Particles != null && binding.Particles.isPlaying) binding.Particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                if (binding.Light != null) binding.Light.enabled = false;
                if (binding.Trail != null) binding.Trail.emitting = false;
                binding.HasAppliedFlags = false;
            }
            foreach (var effect in remoteEffects)
            {
                EffectBinding binding;
                if (!effectsByKey.TryGetValue(effect.Key, out binding) || !Attached(binding.Component)) continue;
                binding.Controlled = true;
                if(effect.LayerToken>0){binding.LayerControlled=true;binding.LastLayer=effect.LayerToken-1;if(binding.Component.gameObject.layer!=binding.LastLayer)binding.Component.gameObject.layer=binding.LastLayer;}
                bool active = (effect.Flags & 16) == 0 || (effect.Flags & 8) != 0;
                // Native one-shots must be allowed to finish. Replaying Play
                // every render frame when they end locally restarts the burst
                // indefinitely until another reliable state is received.
                bool changed = !binding.HasAppliedFlags || binding.AppliedFlags != effect.Flags;
                if (!changed) continue;
                if (binding.Particles != null)
                {
                    var playing = active && (effect.Flags & 1) != 0;
                    if (playing && !binding.Particles.gameObject.activeInHierarchy && !EnableGeometryPath(binding.Particles.transform)) continue;
                    if (!active) binding.Particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    else if (playing != binding.Particles.isPlaying)
                    {
                        // Every child has its own host track. A parent's Play or
                        // Stop must not overwrite a different child state.
                        if (playing) binding.Particles.Play(false);
                        else binding.Particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    }
                    var emission = binding.Particles.emission;
                    emission.enabled = active && (effect.Flags & 2) != 0;
                }
                if (binding.Light != null)
                {
                    bool enabled = active && (effect.Flags & 4) != 0;
                    if (enabled && !binding.Light.gameObject.activeInHierarchy && !EnableGeometryPath(binding.Light.transform)) continue;
                    binding.Light.enabled = enabled;
                }
                if (binding.Trail != null)
                {
                    // Swings and lunges: the native script switches the trail on for the strike.
                    bool emitting = active && (effect.Flags & 6) == 6;
                    if (emitting && !binding.Trail.gameObject.activeInHierarchy && !EnableGeometryPath(binding.Trail.transform)) continue;
                    if (emitting && !binding.Trail.enabled) binding.Trail.Clear();
                    binding.Trail.enabled = (effect.Flags & 4) != 0; binding.Trail.emitting = emitting;
                }
                binding.HasAppliedFlags = true; binding.AppliedFlags = effect.Flags;
            }
        }

        private void RestoreEffects(bool restoreLayer=true)
        {
            foreach (var binding in rememberedEffects.Values)
            {
                if (!binding.Controlled) continue;
                if (binding.Particles != null)
                {
                    if (binding.OriginalPlaying) binding.Particles.Play(false);
                    else binding.Particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    var emission = binding.Particles.emission;
                    emission.enabled = binding.OriginalEmission;
                }
                if (binding.Light != null) binding.Light.enabled = binding.OriginalLightEnabled;
                if (binding.Trail != null) { binding.Trail.enabled = binding.OriginalTrailEnabled; binding.Trail.emitting = binding.OriginalTrail; }
                if(restoreLayer&&binding.LayerControlled&&binding.Component!=null&&binding.Component.gameObject.layer==binding.LastLayer)binding.Component.gameObject.layer=binding.OriginalLayer;
                binding.LayerControlled=false;binding.Controlled = false;
                binding.HasAppliedFlags = false;
            }
            remoteEffects = null;
            remoteEffectKeys.Clear();
        }
    }
}
