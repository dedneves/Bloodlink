using System;
using System.Collections.Generic;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Visibility is a projection, not a request to execute boss methods or awaken
    // arbitrary gameplay subtrees. Only geometry-only branches may be enabled.
    internal sealed partial class EnemyVisualBinding : IDisposable
    {
        private sealed class MeshBinding
        {
            internal Renderer Renderer;
            internal EnemySimplifier Simplifier;
            internal bool OriginalEnraged;
            internal int OriginalLayer,LastLayer;internal bool LayerControlled;
            internal ulong Key;
            internal bool OriginalEnabled, OriginalOffscreen, Controlled;
            internal float NextActivationTry;
        }
        private struct Activation { internal GameObject Target; internal bool WasActive; }
        private readonly Dictionary<AudioSource, bool> visualAudioAwake = new Dictionary<AudioSource, bool>();
        private readonly EnemyIdentifier owner;
        private readonly Dictionary<Renderer, MeshBinding> remembered = new Dictionary<Renderer, MeshBinding>();
        private readonly Dictionary<ulong, MeshBinding> byKey = new Dictionary<ulong, MeshBinding>();
        private readonly List<MeshBinding> ordered = new List<MeshBinding>();
        private readonly List<Activation> activations = new List<Activation>();
        private readonly HashSet<GameObject> activated = new HashSet<GameObject>();
        private readonly List<Renderer> removedRenderers = new List<Renderer>();
        private readonly List<Renderer> rendererDiscoveryScratch = new List<Renderer>();
        private readonly HashSet<ulong> collisions = new HashSet<ulong>();
        private EnemyMeshState[] lastCaptured, remote;
        private readonly HashSet<ulong> remoteKeys = new HashSet<ulong>();
        private float nextDiscovery;
        private bool released, warned, warnedUnsafe, statusControlled;
        private byte lastStatus, remoteStatus;
        private ushort lastSpecial, remoteSpecial;
        private bool hookIgnoreControlled, beforeHookIgnore;
        private int lastBlessings, remoteBlessings;
        private readonly int originalBlessings;
        private readonly bool originalSandified, originalBlessed;
        internal EnemyVisualBinding(EnemyIdentifier enemy)
        { owner = enemy; originalSandified = enemy.sandified; originalBlessed = enemy.blessed; originalBlessings = enemy.blessings; }

        private bool Owned(Component c) => c != null && c.GetComponentInParent<EnemyIdentifier>(true) == owner;
        // Between two discoveries (which settle ownership) a part can only have
        // been destroyed or torn off. Asked for every part on every frame.
        private bool Attached(Component c) => c != null && c.transform.IsChildOf(owner.transform);
        private void Discover()
        {
            if (owner == null || Time.unscaledTime < nextDiscovery) return;
            nextDiscovery = Time.unscaledTime + 1f + (owner.GetInstanceID() & 7) * .02f;
            byKey.Clear(); ordered.Clear(); collisions.Clear();
            removedRenderers.Clear();
            foreach (var pair in remembered) if (!Owned(pair.Key)) removedRenderers.Add(pair.Key);
            foreach (var renderer in removedRenderers) remembered.Remove(renderer);
            removedRenderers.Clear();
            owner.GetComponentsInChildren(true, rendererDiscoveryScratch);
            foreach (var renderer in rendererDiscoveryScratch)
            {
                if (!Owned(renderer) || !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                MeshBinding b;
                if (!remembered.TryGetValue(renderer, out b))
                {
                    b = new MeshBinding
                    {
                        Renderer = renderer,OriginalLayer=renderer.gameObject.layer,
                        Key = ComponentKey(owner.transform, renderer),
                        OriginalEnabled = renderer.enabled,
                        OriginalOffscreen = renderer is SkinnedMeshRenderer skinned && skinned.updateWhenOffscreen
                    };
                    b.Simplifier = renderer.GetComponent<EnemySimplifier>();
                    b.OriginalEnraged = b.Simplifier != null && b.Simplifier.enraged;
                    remembered.Add(renderer, b);
                }
                if (b.Key == 0 || collisions.Contains(b.Key)) continue;
                if (byKey.ContainsKey(b.Key)) { byKey.Remove(b.Key); collisions.Add(b.Key); continue; }
                byKey.Add(b.Key, b);
            }
            ordered.AddRange(byKey.Values);
            ordered.Sort((a, b) => a.Key.CompareTo(b.Key));
            if (ordered.Count > EnemyPresentationCodec.MaximumMeshes)
            {
                if (!warned) { warned = true; Debug.LogWarning("Bloodlink enemy mesh limit reached: " + owner.name); }
                ordered.RemoveRange(EnemyPresentationCodec.MaximumMeshes, ordered.Count - EnemyPresentationCodec.MaximumMeshes);
            }
        }

        internal static string LiveRelativePath(Transform root, Transform target)
        {
            var segments = new Stack<string>();
            for (var t = target; t != null && t != root; t = t.parent)
            {
                int ordinal = 0, own = t.GetSiblingIndex(); string name = t.name; var parent = t.parent;
                for (int i = 0; i < own; i++) if (parent.GetChild(i).name == name) ordinal++;
                segments.Push(StableHierarchyPath.EncodeSegment(name, ordinal));
            }
            return string.Join("/", segments.ToArray());
        }
        private static ulong ComponentKey(Transform root, Renderer renderer)
        {
            var peers = renderer.GetComponents<Renderer>();
            int index = Array.IndexOf(peers, renderer);
            string relative = null;
            string rootPath, componentPath;
            if (ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.HasPrimedIdentity(root) &&
                ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.HasPrimedIdentity(renderer.transform) &&
                ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.TryBuildPath(root, out rootPath) &&
                ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.TryBuildPath(renderer.transform, out componentPath))
            {
                if (componentPath == rootPath) relative = "";
                else if (componentPath.StartsWith(rootPath + "/", StringComparison.Ordinal)) relative = componentPath.Substring(rootPath.Length + 1);
            }
            // Reading every sibling name is only needed without a load-time path.
            if (relative == null) relative = LiveRelativePath(root, renderer.transform);
            string path = relative + "@Renderer:" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                foreach (byte value in Encoding.UTF8.GetBytes(path)) { hash ^= value; hash *= 1099511628211UL; }
                return hash == 0 ? 1UL : hash;
            }
        }

        internal EnemyMeshState[] Capture(bool force, out EnemyEffectState[] effects)
        {
            Discover();
            effects = CaptureEffects(force, out var effectsChanged);
            bool changed = force || effectsChanged || lastCaptured == null || lastCaptured.Length != ordered.Count || lastStatus != Status() || lastBlessings != owner.blessings || lastSpecial != CaptureSpecial() || lastLook != CaptureLook();
            for (int i = 0; i < ordered.Count && !changed; i++)
                changed = lastCaptured[i].Key != ordered[i].Key || lastCaptured[i].Flags != Flags(ordered[i]) || lastCaptured[i].LayerToken!=LayerToken(ordered[i].Renderer);
            if (!changed) { effects = null; return null; }
            if (effects == null) effects = lastEffectCapture ?? Array.Empty<EnemyEffectState>();
            var result = new EnemyMeshState[ordered.Count];
            for (int i = 0; i < result.Length; i++) result[i] = new EnemyMeshState { Key = ordered[i].Key, Flags = Flags(ordered[i]),LayerToken=LayerToken(ordered[i].Renderer) };
            if (!force) { lastCaptured = result; lastStatus = Status(); lastBlessings = owner.blessings; lastSpecial = CaptureSpecial(); lastLook = CaptureLook(); }
            return result;
        }
        internal byte Status() => owner == null ? (byte)0 : (byte)((owner.sandified ? 1 : 0) | (owner.blessed ? 2 : 0) | BuffFlags());
        private static byte Flags(MeshBinding b)
        {
            var r = b.Renderer;
            return r == null ? (byte)0 : (byte)((r.enabled ? 1 : 0) | (r.gameObject.activeInHierarchy ? 2 : 0) |
                (b.Simplifier != null && b.Simplifier.enraged ? 4 : 0));
        }

        internal void Receive(EnemyMeshState[] meshes, EnemyEffectState[] effects, byte statusFlags, int blessings, ushort special, byte look)
        {
            if (released) return;
            remoteLook = look;
            // BindVisual is visited every rendering frame while a network state
            // is unchanged. Do not rebuild projection lookup sets each time.
            if (ReferenceEquals(remote, meshes) && ReferenceEquals(remoteEffects, effects) && remoteSpecial == special && remoteStatus == statusFlags && remoteBlessings == blessings) return;
            remote = meshes; remoteSpecial = special; remoteStatus = statusFlags; remoteBlessings = blessings;
            remoteKeys.Clear();
            foreach (var mesh in meshes) remoteKeys.Add(mesh.Key);
            ReceiveEffects(effects);
            Discover();
        }
        internal void Apply()
        {
            if (owner == null || !owner.gameObject.activeInHierarchy) return;
            if (released || owner.dead) { if (ScriptedDeathPoses) ApplyBossPoses(); return; }
            ApplyBossPoses();
            ApplySpecial();
            ApplyEffects();
            if (remote == null) return;
            ApplyLook();
            Discover();
            owner.sandified = (remoteStatus & 1) != 0;
            owner.blessed = (remoteStatus & 2) != 0;
            owner.blessings = remoteBlessings;
            statusControlled = true;
            // Disappearing components remain hidden once they have been part
            // of this projection; they must not leave their previous mesh drawn.
            foreach (var b in ordered)
                if (b.Controlled && !remoteKeys.Contains(b.Key) && Attached(b.Renderer)) b.Renderer.enabled = false;
            foreach (var mesh in remote)
            {
                MeshBinding binding;
                if (!byKey.TryGetValue(mesh.Key, out binding) || !Attached(binding.Renderer)) continue;
                bool visible = (mesh.Flags & 3) == 3;
                var renderer = binding.Renderer;
                if (visible && !renderer.gameObject.activeInHierarchy)
                {
                    if (Time.unscaledTime < binding.NextActivationTry) continue;
                    binding.NextActivationTry = Time.unscaledTime + 1f;
                    if (!EnableGeometryPath(renderer.transform))
                    {
                        if (!warnedUnsafe)
                        { warnedUnsafe = true; Debug.LogWarning("Bloodlink visual branch needs a specific adapter: " + owner.name + "/" + renderer.name); }
                        continue;
                    }
                }
                binding.Controlled = true;
                if(mesh.LayerToken>0){binding.LayerControlled=true;binding.LastLayer=mesh.LayerToken-1;if(renderer.gameObject.layer!=binding.LastLayer)renderer.gameObject.layer=binding.LastLayer;}
                if (binding.Simplifier != null) binding.Simplifier.enraged = (mesh.Flags & 4) != 0;
                if (renderer.enabled != visible) renderer.enabled = visible;
                // Only a rig whose bones arrive from the host can leave its
                // authored bounds. Forcing it on all of them skinned the whole
                // arena on every frame, behind the camera included.
                if (visible && bossPoses.Length != 0 && renderer is SkinnedMeshRenderer skinned && !skinned.updateWhenOffscreen) skinned.updateWhenOffscreen = true;
            }
        }
        private bool EnableGeometryPath(Transform target)
        {
            var authority = owner.GetComponent<EnemyReplicaAuthority>();
            var path = new Stack<Transform>();
            for (var t = target; t != null && t != owner.transform; t = t.parent)
                if (!t.gameObject.activeSelf) path.Push(t);
            // Check all branches before activation. Colliders, attack scripts,
            // events and unknown components remain refused; owned visual animators
            // are prepared below with events/root motion suppressed.
            foreach (var t in path)
                foreach (var c in t.GetComponentsInChildren<Component>(true))
                    if (!(c is Transform || c is MeshFilter || c is Renderer || c is EnemySimplifier || c is Animator ||
                        c is Collider && Owned(c) || c is EnemyIdentifierIdentifier && Owned(c) || c is Light || c is ParticleSystem ||
                        c is ULTRAKILL.Portal.PortalAwareRenderer || c is ULTRAKILL.Portal.PortalAwareRendererIgnore ||
                        c is ULTRAKILL.Portal.PortalAwareRendererTarget || c is PortalAwareLight ||
                        c is ULTRAKILL.Portal.PortalAwareParticleSystem || c is ChangeMaterials || c is Spin || c is AudioSource ||
                        c is Rigidbody body && Owned(body) && body.isKinematic || authority != null && authority.IsSuppressedVisualController(c))) return false;
            foreach (var t in path)
            {
                foreach (var audio in t.GetComponentsInChildren<AudioSource>(true))
                {
                    // One-shots are delivered by the host audio relay. Loops
                    // still use their native play-on-enable presentation.
                    if (audio.loop) continue;
                    if (!visualAudioAwake.ContainsKey(audio)) visualAudioAwake.Add(audio, audio.playOnAwake);
                    audio.playOnAwake = false;
                }
                foreach (var animator in t.GetComponentsInChildren<Animator>(true))
                {
                    if (authority == null || !Owned(animator)) return false;
                    // Prepare before OnEnable: visual animation cannot emit native
                    // attack events or move the replica through root motion.
                    authority.SetReplicatedAnimatorEnabled(animator, animator.enabled);
                }
            }
            while (path.Count > 0)
            {
                var t = path.Pop();
                if (activated.Add(t.gameObject)) activations.Add(new Activation { Target = t.gameObject, WasActive = t.gameObject.activeSelf });
                t.gameObject.SetActive(true);
            }
            return true;
        }
        internal void ReleaseForDeath()
        {
            if (released) return;
            Restore(false); released = true; remote = null;
        }
        private void Restore(bool restoreStatus = true)
        {
            RestoreBossPoses();
            RestoreSpecial(restoreStatus);
            RestoreEffects(restoreStatus);
            RestoreLook();
            if (restoreStatus && statusControlled && owner != null)
            { owner.sandified = originalSandified; owner.blessed = originalBlessed; owner.blessings = originalBlessings; }
            statusControlled = false;
            foreach (var pair in visualAudioAwake) if (pair.Key != null) pair.Key.playOnAwake = pair.Value;
            visualAudioAwake.Clear();
            foreach (var b in remembered.Values)
                if (b.Controlled && Owned(b.Renderer))
                {
                    b.Renderer.enabled = b.OriginalEnabled;
                    if(restoreStatus&&b.LayerControlled&&b.Renderer.gameObject.layer==b.LastLayer)b.Renderer.gameObject.layer=b.OriginalLayer;
                    b.LayerControlled=false;
                    if (restoreStatus && b.Simplifier != null) b.Simplifier.enraged = b.OriginalEnraged;
                    if (b.Renderer is SkinnedMeshRenderer skinned) skinned.updateWhenOffscreen = b.OriginalOffscreen;
                    b.Controlled = false;
                }
            for (int i = activations.Count - 1; i >= 0; i--)
                if (activations[i].Target != null) activations[i].Target.SetActive(activations[i].WasActive);
            activations.Clear(); activated.Clear();
        }
        public void Dispose()
        {
            if (!released) Restore();
            released = true; remote = lastCaptured = null;
            remembered.Clear(); byKey.Clear(); ordered.Clear(); remoteKeys.Clear(); activations.Clear(); activated.Clear(); removedRenderers.Clear();
            rememberedEffects.Clear(); effectsByKey.Clear(); orderedEffects.Clear(); remoteEffectKeys.Clear(); lastEffectCapture = null;
        }
    }
}
