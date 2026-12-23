using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Enemies
{
    public sealed partial class EnemySyncRegistry
    {
        private readonly Dictionary<EnemyIdentifier, EnemyVisualBinding> visualBindings = new Dictionary<EnemyIdentifier, EnemyVisualBinding>();
        private readonly Dictionary<uint, EnemyVisualState> remoteVisuals = new Dictionary<uint, EnemyVisualState>();
        private readonly Dictionary<uint, float> nextVisualCapture = new Dictionary<uint, float>();
        private uint visualRevision;
        private readonly HashSet<uint> invalidVisualWarnings = new HashSet<uint>();
        private EnemyVisualBinding VisualBinding(EnemyIdentifier enemy)
        {
            EnemyVisualBinding binding;
            if (!visualBindings.TryGetValue(enemy, out binding))
            { binding = new EnemyVisualBinding(enemy); visualBindings.Add(enemy, binding); }
            return binding;
        }
        // One enemy's broken presentation must not abort the snapshot broadcast of
        // every other enemy (an exception here escaped EnemySyncRegistry.Update).
        private float nextVisualCaptureWarning;
        private void CaptureVisual(NetworkService n, EnemyIdentifier enemy, uint id, uint? recipient = null)
        {
            try { CaptureVisualCore(n, enemy, id, recipient); }
            catch (Exception error)
            {
                if (UnityEngine.Time.unscaledTime < nextVisualCaptureWarning) return;
                nextVisualCaptureWarning = UnityEngine.Time.unscaledTime + 10f;
                ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Enemy visual capture skipped for " + (enemy != null ? enemy.name : "?") + ": " + error.GetType().Name + " " + error.Message);
            }
        }
        private void CaptureVisualCore(NetworkService n, EnemyIdentifier enemy, uint id, uint? recipient = null)
        {
            if (enemy == null || enemy.dead) return;
            if (n.IsHost)
            {
                NativeEnemyEffectResources.ObserveAttached(enemy);
                if (enemy.enemyType == EnemyType.Wicked) NativeHostAttackContact.Register(enemy.gameObject);
            }
            float next;
            if (!recipient.HasValue && nextVisualCapture.TryGetValue(id, out next) && Time.unscaledTime < next) return;
            nextVisualCapture[id] = Time.unscaledTime + .1f;
            var meshes = VisualBinding(enemy).Capture(recipient.HasValue, out var effects);
            if (meshes == null) return;
            unchecked { if (++visualRevision == 0) visualRevision = 1; }
            uint key; stableKeyByEnemyId.TryGetValue(id, out key);
            var state = new EnemyVisualState
            {
                Scene = SceneManager.GetActiveScene().name,
                NetworkId = id,
                StableKey = key,
                Type = enemy.enemyType,
                Revision = visualRevision,
                Blessings = enemy.blessings,
                SpecialFlags = VisualBinding(enemy).CaptureSpecial(),
                StatusFlags = VisualBinding(enemy).Status(),
                Look = VisualBinding(enemy).CaptureLook(),
                Meshes = meshes,
                Effects = effects
            };
            byte[] bytes;
            try { bytes = EnemyPresentationCodec.Encode(state); }
            catch (System.IO.InvalidDataException error)
            {
                if (invalidVisualWarnings.Add(id)) Debug.LogWarning("Bloodlink invalid enemy visual state: " + enemy.name + ": " + error.Message);
                return;
            }
            if (recipient.HasValue) n.SendToPlayer(recipient.Value, MessageType.EnemyVisualState, bytes);
            else n.BroadcastReliable(MessageType.EnemyVisualState, bytes);
        }
        public void ReceiveVisualState(byte[] payload)
        {
            var state = EnemyPresentationCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene) || despawnedNetworkIds.Contains(state.NetworkId)) return;
            EnemyVisualState previous;
            if (remoteVisuals.TryGetValue(state.NetworkId, out previous) && !IsNewer(state.Revision, previous.Revision)) return;
            EnemyWireState pose;
            if (latestRemoteStates.TryGetValue(state.NetworkId, out pose) && !VisualMatches(state, pose)) return;
            if (remoteVisuals.Count >= 4096 && !remoteVisuals.ContainsKey(state.NetworkId)) return;
            remoteVisuals[state.NetworkId] = state;
        }
        private static bool VisualMatches(EnemyVisualState visual, EnemyWireState pose) =>
            visual.Type == pose.Type && (visual.StableKey == 0 || pose.StableKey == 0 || visual.StableKey == pose.StableKey);
        private void BindVisual(EnemyIdentifier enemy, EnemyWireState pose)
        {
            VisualBinding(enemy).ReceiveBossPoses(pose.BossPoses);
            EnemyVisualState visual;
            if (remoteVisuals.TryGetValue(pose.NetworkId, out visual) && VisualMatches(visual, pose))
                VisualBinding(enemy).Receive(visual.Meshes, visual.Effects, visual.StatusFlags, visual.Blessings, visual.SpecialFlags, visual.Look);
        }
        internal void LateUpdatePresentation(NetworkService n)
        {
            if (n == null || !n.IsConnected || n.IsHost || !n.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation) return;
            foreach (var binding in visualBindings.Values) binding.Apply();
        }
        private void RemoveVisualBinding(EnemyIdentifier enemy)
        {
            EnemyVisualBinding binding;
            if (visualBindings.TryGetValue(enemy, out binding)) { binding.Dispose(); visualBindings.Remove(enemy); }
        }
        private void ClearVisualBindings()
        {
            foreach (var binding in visualBindings.Values) binding.Dispose();
            visualBindings.Clear(); invalidVisualWarnings.Clear(); remoteVisuals.Clear(); nextVisualCapture.Clear(); visualRevision = 0;
        }
    }
}
