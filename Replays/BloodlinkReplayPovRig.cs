using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;
using UnityEngine.Rendering;

namespace ULTRAKILL.Bloodlink.Core
{
    // The recording player's own weapon, arm, whiplash and carried item, moved
    // part by part exactly as they were in front of the camera.
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplayPovNode { internal Transform T; internal GameObject G; internal Renderer Renderer; internal ReplayMotionTrack Motion; internal ReplayStateTrack State, Look; internal int StateIndex = -2, LookIndex = -2; internal bool Placed; }
        private sealed class ReplayPovRig
        {
            internal GameObject Object; internal Transform Hand, Hook; internal LineRenderer Rope; internal int RopePoints; internal List<LineRenderer> PortalRope;
            internal ReplayPovNode Base; internal readonly List<ReplayPovNode> Nodes = new List<ReplayPovNode>();
        }
        private sealed class ReplayPovWeapon { internal GameObject Object; internal Vector3 RestPosition; internal Quaternion RestRotation; internal ReplayPovRig Rig; internal readonly List<Animator> Animators = new List<Animator>(); }
        private readonly Dictionary<string, ReplayPovRig> replayPovArms = new Dictionary<string, ReplayPovRig>(StringComparer.Ordinal);
        private readonly Dictionary<string, ReplayPovWeapon> replayPovWeapons = new Dictionary<string, ReplayPovWeapon>(StringComparer.Ordinal);
        private readonly HashSet<string> replayPovArmsShown = new HashSet<string>(StringComparer.Ordinal);
        private ReplayPovRig replayPovGunRig;
        private GameObject replayHeldCopy, replayHeldOriginal;
        private string replayHeldPath;

        private string ReplayStateNow(string key) => replayFrames?.States?.At(key, replayClock, out _);
        // Only the recorder's own rig was in front of a camera here.
        private bool ReplayRigRecorded(int pov) => pov >= 0 && replayInfo != null && pov == unchecked((int)replayInfo.recordedBy) && ReplayStateNow("gun") != null;

        private ReplayPovNode BindReplayPovNode(Transform target, string path)
        {
            ReplayMotionTrackFor("@vm/" + path, out var motion);
            var state = replayFrames.States.Find("vm/" + path); var look = replayFrames.States.Find("look/" + path);
            return motion == null && state == null && look == null ? null : new ReplayPovNode { T = target, G = target.gameObject, Renderer = target.GetComponent<Renderer>(), Motion = motion, State = state, Look = look };
        }
        private ReplayPovRig BindReplayPovRig(GameObject copy, string key)
        {
            var root = BindReplayPovNode(copy.transform, key);
            if (root?.Motion == null) return null;
            var rig = new ReplayPovRig { Object = copy, Base = root };
            VisitReplayRig(copy.transform, key, (child, path) => { var node = BindReplayPovNode(child, path); if (node != null) rig.Nodes.Add(node); });
            return rig;
        }

        private void ApplyReplayPovRig(ReplayPovRig rig)
        {
            ApplyReplayPovNode(rig.Base, true);
            foreach (var node in rig.Nodes) ApplyReplayPovNode(node, false);
            if (rig.Rope == null || rig.Hand == null || rig.Hook == null) return;
            ApplyReplayPortalRope(rig);
            if (!rig.Rope.enabled) return;
            // HookArm.UpdateLineRendererPositions: the rope whips for a moment after
            // the throw and its texture stretches with the distance.
            int count = Mathf.Max(2, rig.RopePoints);
            if (rig.Rope.positionCount != count) rig.Rope.positionCount = count;
            rig.Rope.useWorldSpace = true;
            Vector3 hand = rig.Hand.position, hook = rig.Hook.position, up = rig.Object.transform.up; float stretch = Vector3.Distance(hand, hook) / 300f;
            float thrown = rig.Base.State != null && rig.Base.StateIndex >= 0 ? replayClock - rig.Base.State.Times[rig.Base.StateIndex] : float.MaxValue;
            rig.Rope.SetPosition(0, hand); rig.Rope.SetPosition(count - 1, hook);
            for (int i = 1; i < count - 1; i++) rig.Rope.SetPosition(i, Vector3.Lerp(hand, hook, (float)i / count) + up * ReplayRope.Offset(i, thrown));
            StretchReplayRope(rig.Rope, stretch);
        }
        private void StretchReplayRope(LineRenderer rope, float stretch)
        {
            rope.textureScale = new Vector2(stretch + 1f, 1f);
            var block = replayLookBlock ??= new MaterialPropertyBlock();
            rope.GetPropertyBlock(block); block.SetVector(ReplayLookIds.TextureArea, new Vector4(1f, 1f, -stretch * 10f, 1f)); rope.SetPropertyBlock(block);
        }
        private void ApplyReplayPovNode(ReplayPovNode node, bool root)
        {
            if (node.T == null) return;
            if (node.State != null)
            {
                int index = node.State.IndexAt(replayClock);
                if (index != node.StateIndex)
                {
                    node.StateIndex = index;
                    if (index >= 0 && int.TryParse(node.State.Values[index], out var flags))
                    {
                        if (!root && node.G.activeSelf != ((flags & 1) != 0)) node.G.SetActive((flags & 1) != 0);
                        if (node.Renderer != null) node.Renderer.enabled = (flags & 2) != 0;
                    }
                }
            }
            ApplyReplayPovLook(node);
            if (node.Motion == null || node.Placed && node.Motion.Times.Length == 1 || !node.Motion.EvaluateHeld(replayClock, out var position, out var rotation, out var scale)) return;
            node.Placed = true;
            node.T.SetLocalPositionAndRotation(position, rotation);
            if (node.T.localScale != scale) node.T.localScale = scale;
        }

        // A copy for the camera only: no scripts, physics or sound, on the layer
        // the game draws it on.
        private GameObject CreateReplayViewmodel(GameObject source, string name, Action<GameObject> beforeStrip = null)
        {
            var sourceRenderers = source.GetComponentsInChildren<Renderer>(true);
            var guard = new GameObject("Replay viewmodel construction");
            guard.SetActive(false);
            GameObject copy = null;
            try
            {
                copy = Instantiate(source, guard.transform, false);
                copy.name = name;
                CopyReplayLooks(sourceRenderers, copy); CollectReplayLookAssets(source);
                beforeStrip?.Invoke(copy);
                foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true)) if (behaviour != null) DestroyImmediate(behaviour);
                foreach (var collider in copy.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                foreach (var body in copy.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
                foreach (var audio in copy.GetComponentsInChildren<AudioSource>(true)) { audio.Stop(); audio.enabled = false; }
                foreach (var particles in copy.GetComponentsInChildren<ParticleSystem>(true))
                { var main = particles.main; main.playOnAwake = false; particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
                var renderers = copy.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    if (renderers[i] == null) continue;
                    renderers[i].enabled = true; renderers[i].shadowCastingMode = ShadowCastingMode.Off; renderers[i].receiveShadows = false;
                    // Keep the authored weapon layer so the camera's culling mask
                    // renders it exactly like the live viewmodel instead of
                    // forcing everything onto layer 0.
                    if (sourceRenderers.Length != 0 && sourceRenderers[Math.Min(i, sourceRenderers.Length - 1)] is Renderer original && original != null) renderers[i].gameObject.layer = original.gameObject.layer;
                }
                copy.transform.SetParent(replayCamera.transform, false);
                return copy;
            }
            catch (Exception)
            {
                if (copy != null) Destroy(copy);
                throw;
            }
            finally { Destroy(guard); }
        }

        private GameObject ReplayArmSource(string key)
        {
            if (key == "arm/hook") return MonoSingleton<HookArm>.TryGetInstance(out var hook) && hook != null ? hook.gameObject : null;
            if (!MonoSingleton<FistControl>.TryGetInstance(out var fist) || fist == null || !int.TryParse(key.Substring(4), out var number)) return null;
            int order = fist.spawnedArmNums != null ? fist.spawnedArmNums.IndexOf(number) : -1;
            if (order >= 0 && order < fist.spawnedArms.Count && fist.spawnedArms[order] != null) return fist.spawnedArms[order];
            // The viewer does not have this arm equipped.
            var asset = number == 0 ? fist.blueArm : number == 1 ? fist.redArm : number == 3 ? fist.goldArm : null;
            return asset != null ? asset.ToAsset() : null;
        }

        private void ShowReplayPovArm(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith("arm/", StringComparison.Ordinal)) return;
            if (!replayPovArms.TryGetValue(key, out var rig))
            {
                replayPovArms[key] = null;
                try
                {
                    var source = ReplayArmSource(key);
                    if (source == null) return;
                    Transform hand = null, hook = null;
                    var copy = CreateReplayViewmodel(source, "Replay POV " + key, item => { var native = item.GetComponent<HookArm>(); if (native != null) { hand = native.hand; hook = native.hook; } });
                    foreach (var animator in copy.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                    rig = BindReplayPovRig(copy, key);
                    if (rig == null) { Destroy(copy); return; }
                    rig.Hand = hand; rig.Hook = hook; rig.Rope = hand != null && hook != null ? copy.GetComponent<LineRenderer>() : null; rig.RopePoints = rig.Rope != null ? rig.Rope.positionCount : 0;
                    replayPovArms[key] = rig;
                }
                catch (Exception error) { Logger.LogWarning("Replay POV arm: " + error.Message); return; }
            }
            if (rig == null || rig.Object == null) return;
            replayPovArmsShown.Add(key);
            if (!rig.Object.activeSelf) rig.Object.SetActive(true);
            ApplyReplayPovRig(rig);
        }

        private void UpdateReplayPovArms(bool recorded)
        {
            replayPovArmsShown.Clear();
            if (recorded) { ShowReplayPovArm(ReplayStateNow("arm")); ShowReplayPovArm(ReplayStateNow("hook")); }
            foreach (var pair in replayPovArms)
                if (pair.Value != null && pair.Value.Object != null && pair.Value.Object.activeSelf && !replayPovArmsShown.Contains(pair.Key)) pair.Value.Object.SetActive(false);
        }

        // A skull or torch in the recorder's hand. The scene object is not drawn
        // meanwhile: here its parent is the hand of the viewer's own body. Whether
        // it exists at this moment stays the recording's decision.
        private readonly List<Renderer> replayHeldHidden = new List<Renderer>();
        private readonly List<KeyValuePair<Light, int>> replayHeldLights = new List<KeyValuePair<Light, int>>();
        private void HideReplayHeldOriginal(bool hide)
        {
            if (hide)
            {
                if (replayHeldOriginal == null || replayHeldHidden.Count != 0 || replayHeldLights.Count != 0) return;
                foreach (var renderer in replayHeldOriginal.GetComponentsInChildren<Renderer>(true))
                    if (!renderer.forceRenderingOff) { renderer.forceRenderingOff = true; replayHeldHidden.Add(renderer); }
                foreach (var light in replayHeldOriginal.GetComponentsInChildren<Light>(true))
                { replayHeldLights.Add(new KeyValuePair<Light, int>(light, light.cullingMask)); light.cullingMask = 0; }
                return;
            }
            foreach (var renderer in replayHeldHidden) if (renderer != null) renderer.forceRenderingOff = false;
            foreach (var light in replayHeldLights) if (light.Key != null) light.Key.cullingMask = light.Value;
            replayHeldHidden.Clear(); replayHeldLights.Clear();
        }
        private void DropReplayHeldCopy() { HideReplayHeldOriginal(false); if (replayHeldCopy.activeSelf) replayHeldCopy.SetActive(false); }
        private void UpdateReplayHeldItem()
        {
            string path = ReplayStateNow("held");
            if (string.IsNullOrEmpty(path)) path = null;
            if (!string.Equals(path, replayHeldPath, StringComparison.Ordinal))
            {
                ClearReplayHeldItem();
                replayHeldPath = path;
                if (path != null && replayTargets.TryGetValue(path, out var original) && original != null)
                {
                    replayHeldOriginal = original.gameObject;
                    try { replayHeldCopy = CreateReplayViewmodel(replayHeldOriginal, "Replay carried item"); replayHeldCopy.transform.SetParent(null, false); }
                    catch (Exception error) { Logger.LogWarning("Replay carried item: " + error.Message); }
                }
            }
            if (path == null || replayHeldCopy == null) return;
            uint owner = replayInfo.recordedBy; bool own = replayPov == unchecked((int)owner);
            Vector3 eye; Quaternion look;
            if (own) replayCamera.transform.GetPositionAndRotation(out eye, out look);
            else if (!TryReplayFastMotion(ReplayMotionName(owner, 1), out eye, out look, out _)) { DropReplayHeldCopy(); return; }
            if (!ReplayMotionTrackFor("@vm/held/" + path, out var track) || !track.EvaluateHeld(replayClock, out var position, out var rotation, out var scale)) { DropReplayHeldCopy(); return; }
            HideReplayHeldOriginal(true);
            if (!replayHeldCopy.activeSelf) replayHeldCopy.SetActive(true);
            replayHeldCopy.transform.SetPositionAndRotation(eye + look * position, look * rotation); replayHeldCopy.transform.localScale = scale;
            int layer = own ? 13 : 0;
            if (replayHeldCopy.layer != layer) foreach (var part in replayHeldCopy.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = layer;
        }
        private void ClearReplayHeldItem()
        {
            HideReplayHeldOriginal(false);
            if (replayHeldCopy != null) Destroy(replayHeldCopy);
            replayHeldCopy = replayHeldOriginal = null; replayHeldPath = null;
        }

        private void ClearReplayPovRigs()
        {
            foreach (var rig in replayPovArms.Values) if (rig != null && rig.Object != null) Destroy(rig.Object);
            replayPovArms.Clear(); replayPovArmsShown.Clear(); replayPovGunRig = null;
            foreach (var weapon in replayPovWeapons.Values) if (weapon != null && weapon.Object != null) Destroy(weapon.Object);
            replayPovWeapons.Clear(); replayLookAssets.Clear();
            ClearReplayHeldItem();
        }
    }
}
