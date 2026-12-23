using System;
using System.Collections;
using System.Linq;
using Gravity;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private readonly PartyRestartBarrier partyRestartBarrier = new PartyRestartBarrier();
        private PartyRestartData partyRestart;
        private Coroutine partyRestartCoroutine;
        private bool partyRestartInProgress, partyNativeReset, checkpointReviveAuthorized, partyResetPrepared;
        private bool partyReloadFromStart, pendingCoopInputActivation;
        private int partyReloadOldHandle;
        private float partyRestartAt, partyRestartReadyRetry, partyPreviousTimeScale = 1f;
        private uint completedPartyRestart;
        internal bool ApplyingNativePartyReset => partyNativeReset;

        private void BeginNormalPartyRestart(bool manual = false, bool fromStart = false)
        {
            if (!network.IsHost || (!manual && !IsNormalCoop) || partyRestartInProgress || partyReloadFromStart || SceneLoadPatch.IsTransitionInProgress) return;
            var checkpoint = fromStart ? null : CheckpointCoordinator.GetCurrentCheckpoint(SceneHelper.CurrentScene);
            if (network.WorldEpoch == ushort.MaxValue)
            { FailPartyRestart("Restart generation exhausted; reconnect the party."); return; }
            var epoch = (uint)network.WorldEpoch + 1u;
            var path = checkpoint != null ? CheckpointCoordinator.GetStablePath(checkpoint) : "";
            if (checkpoint != null && string.IsNullOrEmpty(path))
            { FailPartyRestart("Cannot identify the party checkpoint; no unsafe respawn was performed."); return; }
            var data = PartyRestartCodec.Decode(PartyRestartCodec.Encode(epoch, PartyRestartStage.Prepare, SceneHelper.CurrentScene, path ?? ""));
            network.SetSceneSnapshotSyncReady(false);
            network.SetWorldEpoch((ushort)epoch);
            network.BroadcastReliable(MessageType.PartyRestart, PartyRestartCodec.Encode(epoch, PartyRestartStage.Prepare, data.Scene, data.CheckpointPath));
            StartLocalPartyRestart(data);
            AddSystemChat("party-wipe:" + epoch, "Party wiped. Restarting the checkpoint and encounter.", "O grupo morreu. Reiniciando o checkpoint e o encontro.");
        }

        private float nextMenuRestart;
        internal void RequestMenuRestart(bool mission)
        {
            if (!network.IsConnected || Time.unscaledTime < nextMenuRestart) return;
            nextMenuRestart = Time.unscaledTime + 1f;
            if (network.IsHost) BeginNormalPartyRestart(true, mission);
            else network.SendToHost(MessageType.RestartRequest, new[] { mission ? (byte)1 : (byte)0 });
        }

        private void ReceiveMenuRestart(uint sender, byte[] payload)
        {
            if (!network.IsHost || payload == null || payload.Length != 1 || payload[0] > 1 ||
                !network.Players.ContainsKey(sender) || !network.HasFreshPlayerSnapshot(sender, 3f)) return;
            RequestMenuRestart(payload[0] == 1);
        }

        private void ReceivePartyRestart(uint sender, byte[] payload)
        {
            if (!network.IsConnected) return;
            var data = PartyRestartCodec.Decode(payload);
            if (data.Epoch > ushort.MaxValue || data.Scene != SceneHelper.CurrentScene) return;
            if (network.IsHost)
            {
                if (!partyRestartInProgress || partyRestart == null || data.Epoch != partyRestart.Epoch || data.Stage != PartyRestartStage.Ready ||
                    data.CheckpointPath != partyRestart.CheckpointPath) return;
                partyRestartBarrier.MarkReady(sender, data.Epoch);
                return;
            }
            if (sender != 1) return;
            if (data.Stage == PartyRestartStage.Prepare)
            {
                if (data.Epoch <= completedPartyRestart || data.Epoch < network.WorldEpoch) return;
                if (partyRestartInProgress)
                {
                    if (partyRestart.Epoch == data.Epoch && partyResetPrepared) SendPartyRestartReady();
                    return;
                }
                if (partyReloadFromStart || data.Epoch == network.WorldEpoch) return;
                network.SetSceneSnapshotSyncReady(false);
                network.SetWorldEpoch((ushort)data.Epoch);
                StartLocalPartyRestart(data);
            }
            else if (partyRestartInProgress && partyRestart != null && data.Epoch == partyRestart.Epoch && data.CheckpointPath == partyRestart.CheckpointPath)
            {
                if (data.Stage == PartyRestartStage.Start && partyResetPrepared) FinishPartyRestart();
                else if (data.Stage == PartyRestartStage.Abort) FailPartyRestart("Host aborted checkpoint reset.");
            }
        }

        private void StartLocalPartyRestart(PartyRestartData data)
        {
            partyRestart = data;
            SetPanelVisible(false);
            if (chatTyping) CloseChatInput();
            if (MonoSingleton<OptionsManager>.TryGetInstance(out var options) && options != null && options.paused) options.UnPause();
            partyRestartAt = Time.unscaledTime;
            if (string.IsNullOrEmpty(data.CheckpointPath))
            {
                // Before the first checkpoint, use the existing synchronized scene
                // reload/barrier instead of inventing a partial world reset.
                partyReloadFromStart = true;
                partyReloadOldHandle = SceneManager.GetActiveScene().handle;
                spectator.PrepareForRespawn();
                if (network.IsHost)
                {
                    partyNativeReset = true;
                    try { SceneHelper.RestartSceneAsync(); }
                    finally { partyNativeReset = false; }
                }
                return;
            }
            partyRestartInProgress = true;
            partyResetPrepared = false;
            partyPreviousTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            Time.timeScale = 0f;
            if (network.IsHost) partyRestartBarrier.Begin(data.Epoch, network.Players.Keys, network.LocalPlayerId);
            partyRestartCoroutine = StartCoroutine(PrepareNativePartyCheckpoint());
        }

        private IEnumerator PrepareNativePartyCheckpoint()
        {
            // Give the main-thread packet dispatch time to finish before native
            // callbacks destroy and clone room hierarchies.
            yield return null;
            try
            {
                var checkpoint = CheckpointCoordinator.FindByStablePath(partyRestart.CheckpointPath);
                if (checkpoint == null || localPlayer == null) throw new InvalidOperationException("The shared checkpoint is missing on this peer.");
                CheckpointCoordinator.ResetPendingForPartyRestart();
                // The room copies the host restores must exist here as well.
                if (!network.IsHost) CheckpointActivationPatch.ApplyHostCommit(checkpoint);
                spectator.PrepareForRespawn();
                MonoSingleton<StatsManager>.Instance.currentCheckPoint = checkpoint;
                EnemyReplicaFactory.ClearRuntimeReplicasForCheckpoint();
                partyNativeReset = true;
                try
                {
                    MonoSingleton<StatsManager>.Instance.Restart();
                    if (checkpoint.newRooms.Count == 0) CompleteNativeEmptyCheckpoint(checkpoint);
                    ValidateNativeCheckpointRespawn(checkpoint);
                }
                finally { partyNativeReset = false; }
                Time.timeScale = 0f;
                localPlayer.activated = false;
                localPlayer.cc.activated = false;
                localPlayer.rb.isKinematic = true;
            }
            catch (Exception error) { FailPartyRestart(error.Message); yield break; }
            yield return null;
            yield return null;
            try
            {
                ResetWorldAfterNativeCheckpoint();
                partyResetPrepared = true;
                partyRestartReadyRetry = Time.unscaledTime + 1f;
                if (network.IsHost) partyRestartBarrier.MarkReady(network.LocalPlayerId, partyRestart.Epoch);
                else SendPartyRestartReady();
            }
            catch (Exception error) { FailPartyRestart(error.Message); }
            partyRestartCoroutine = null;
        }

        private void CompleteNativeEmptyCheckpoint(CheckPoint checkpoint)
        {
            // OnRespawn restores map variables, stats, doors and transient objects,
            // but its final respawn is inside ResetRoom and skipped for zero rooms.
            // Complete only that native tail; never run it after a room reset.
            if (checkpoint.toActivate != null) checkpoint.toActivate.SetActive(true);
            checkpoint.onRestart?.Invoke();
            if (checkpoint == null || localPlayer == null || localPlayer.rb == null || localPlayer.cc == null || localPlayer.gc == null)
                throw new InvalidOperationException("The checkpoint restart callback removed required player or checkpoint state.");
            var movement = localPlayer;
            var body = movement.rb;
            var camera = movement.cc;
            var position = checkpoint.transform.position + checkpoint.transform.up * 1.25f;
            movement.transform.position = position;
            body.velocity = Vector3.zero;
            body.SetCustomGravityMode(false);
            camera.gravityRotation = Quaternion.identity;
            camera.gravityVec = Physics.gravity.normalized;
            camera.rotationOffset = Quaternion.identity;
            camera.transitionRotationZ = camera.transitionRotationZSmooth = 0f;
            camera.tiltRotationZ = camera.tiltRotationZSmooth = 0f;
            float yaw = checkpoint.transform.eulerAngles.y + .01f + checkpoint.additionalSpawnRotation;
            if (movement.transform.parent != null && movement.transform.parent.gameObject.CompareTag("Moving"))
                yaw -= movement.transform.parent.rotation.eulerAngles.y;
            camera.ResetCamera(yaw);
            camera.ApplyRotations();
            body.SetCustomGravity(checkpoint.gravity);
            body.SetCustomGravityMode(true);
            movement.gc.heavyFall = false;
            camera.Transform(Matrix4x4.identity, checkpoint.gravity);
            camera.activated = true;
            body.position = position;
            movement.enabled = true;
            movement.Respawn();
            movement.GetHealth(0, true);
            camera.StopShake();
            movement.ActivatePlayer();
        }

        private void ValidateNativeCheckpointRespawn(CheckPoint checkpoint)
        {
            if (localPlayer == null || checkpoint == null || localPlayer.dead)
                throw new InvalidOperationException("Native checkpoint reset did not revive the local player.");
            var position = localPlayer.transform.position;
            var expected = checkpoint.transform.position + checkpoint.transform.up * 1.25f;
            var distanceSquared = (position - expected).sqrMagnitude;
            if (float.IsNaN(distanceSquared) || float.IsInfinity(distanceSquared) || distanceSquared > 64f)
                throw new InvalidOperationException("Native checkpoint reset left the player outside the checkpoint spawn area.");
        }

        private void ResetWorldAfterNativeCheckpoint()
        {
            // Old corpses, IDs, tombstones, receipts and presentation bindings
            // belong to the previous attempt, even though this is the same scene.
            enemySync.ResetForLevel(); enemyProjectileSync.Reset(); EnemyMeleeSync.Reset();
            doorStateSync.ResetForScene(); worldObjectSync.Reset(); sceneObjectStateSync.Reset();
            ItemSync.Reset(); NativeMechanisms.Reset(); ResetSharedWorld();
            LevelProgressionCoordinator.Reset(); WaveIntegrityVerifier.Reset(); EncounterRecovery.Reset(); OutOfWorldGuard.Reset();
            LevelExitCoordinator.Reset(); SceneChangeAuthority.Reset();
            SecretMissionSync.Reset(); weaponPickupSync.Reset();
            SceneIndex.MarkStale();
            SceneObjectIdentity.PrimeScene(SceneManager.GetActiveScene());
            sceneObjectStateSync.OnSceneChanged(); weaponPickupSync.CaptureScene();
            pendingDamage.Clear(); pendingRemoteAnimations.Clear(); pendingClientSecretBonus = null;
            collectedSecretBonuses.Clear(); pendingSecretBonusRelays.Clear();
            pendingClientSecretBonusKey = ""; pendingClientSecretBonusExpiresAt = pendingClientSecretBonusNextAt = 0f;
            ResetVitalsSession(); playerVitalsRequestSequences.Clear(); damageRequestSequences.Clear();
            hasLastSafePlayerPosition = false; hasPreviousNetworkPlayerPosition = false; pendingLocalPositionCorrection = Vector3.zero;
            automaticWorldResyncStarted = false; automaticResyncsRemaining = 0;
            ClearRemotePlayers();
            network.ResetLocalPrediction();
        }

        private void SendPartyRestartReady() => network.SendToHost(MessageType.PartyRestart,
            PartyRestartCodec.Encode(partyRestart.Epoch, PartyRestartStage.Ready, partyRestart.Scene, partyRestart.CheckpointPath));

        private void UpdatePartyRestart()
        {
            try { TickPartyRestart(); }
            catch (Exception error) { FailPartyRestart(error.Message); }
        }
        private void TickPartyRestart()
        {
            if (!network.IsConnected) { if (partyRestartInProgress || partyReloadFromStart) ResetPartyRestart(); return; }
            if (partyReloadFromStart)
            {
                if (SceneLoadPatch.CanManuallyReady) SceneLoadPatch.MarkLocalReady();
                if (SceneManager.GetActiveScene().handle != partyReloadOldHandle && network.SceneSnapshotSyncReady && !SceneLoadPatch.IsTransitionInProgress)
                { completedPartyRestart = partyRestart.Epoch; partyReloadFromStart = false; partyRestart = null;
                  teamWipeTimer = 0f; restartRequested = false; RestoreCoopGameplayCursor(); }
                else if (Time.unscaledTime - partyRestartAt > 90f) FailPartyRestart("Party restart scene load timed out.");
                return;
            }
            if (!partyRestartInProgress) return;
            Time.timeScale = 0f;
            if (Time.unscaledTime - partyRestartAt > 30f) { FailPartyRestart("Checkpoint reset did not complete on every peer."); return; }
            if (network.IsHost)
            {
                partyRestartBarrier.Prune(network.Players.Keys.ToArray());
                if (!partyRestartBarrier.AllReady) return;
                network.BroadcastReliable(MessageType.PartyRestart, PartyRestartCodec.Encode(partyRestart.Epoch, PartyRestartStage.Start, partyRestart.Scene, partyRestart.CheckpointPath));
                FinishPartyRestart();
            }
            else if (partyResetPrepared && Time.unscaledTime >= partyRestartReadyRetry)
            { partyRestartReadyRetry = Time.unscaledTime + 1f; SendPartyRestartReady(); }
        }

        private void FinishPartyRestart()
        {
            try { CompletePartyRestart(); }
            catch (Exception error) { FailPartyRestart(error.Message); }
        }
        private void CompletePartyRestart()
        {
            completedPartyRestart = partyRestart.Epoch;
            partyRestartInProgress = false; partyResetPrepared = false;
            Time.timeScale = 1f;
            spectator.PrepareForRespawn();
            if (localPlayer != null)
            { localPlayer.rb.isKinematic = false; localPlayer.cc.enabled = true; localPlayer.ActivatePlayer(); }
            network.SetSceneSnapshotSyncReady(true);
            pendingLocalVitals = null;
            if (network.IsHost)
            {
                network.ReviveReservedSeats(true);
                foreach (var player in network.Players.Values.ToArray())
                {
                    network.AllowPlayerReposition(player.PlayerId);
                    network.SetAuthoritativePlayerVitals(player.PlayerId, network.MaximumPlayerHealth, false);
                    if (player.PlayerId == network.LocalPlayerId) continue;
                    if (partyRestartBarrier.Contains(player.PlayerId)) SendInitialEnemySnapshot(player.PlayerId);
                    else network.SendToPlayer(player.PlayerId, MessageType.JoinSessionState, JoinSessionStateCodec.Encode(SceneHelper.CurrentScene, (byte)SessionDifficulty));
                }
            }
            else BeginAutomaticWorldResync();
            partyRestart = null;
            partyRestartBarrier.Reset();
            teamWipeTimer = 0f; restartRequested = false;
            SetLoadingOverlayInputState(false);
            RestoreCoopGameplayCursor();
        }

        private void FailPartyRestart(string reason)
        {
            Logger.LogError("Party checkpoint reset failed: " + reason);
            if (network.IsHost && partyRestart != null)
                network.BroadcastReliable(MessageType.PartyRestart, PartyRestartCodec.Encode(partyRestart.Epoch, PartyRestartStage.Abort, partyRestart.Scene, partyRestart.CheckpointPath));
            DisconnectSession();
            status = "Checkpoint restart failed: " + reason;
        }

        private void ResetPartyRestart()
        {
            if (partyRestartCoroutine != null) StopCoroutine(partyRestartCoroutine);
            partyRestartCoroutine = null;
            if (partyRestartInProgress)
            {
                Time.timeScale = partyPreviousTimeScale;
                if (localPlayer != null && localPlayer.rb != null)
                {
                    localPlayer.rb.isKinematic = false;
                    if (!localPlayer.dead) { localPlayer.cc.enabled = true; localPlayer.ActivatePlayer(); }
                    else if (localPlayer.deathSequence != null) localPlayer.deathSequence.gameObject.SetActive(true);
                }
            }
            partyRestartInProgress = partyNativeReset = partyResetPrepared = partyReloadFromStart = checkpointReviveAuthorized = false;
            partyRestart = null; completedPartyRestart = 0; pendingCoopInputActivation = false; partyRestartBarrier.Reset();
        }

        private void RestoreCoopGameplayCursor()
        {
            pendingCoopInputActivation = true;
            CompleteDeferredCoopInput();
            RequestGameplayInputRestore();
        }

        private void CompleteDeferredCoopInput()
        {
            if (!pendingCoopInputActivation || partyRestartInProgress || partyReloadFromStart || localPlayer == null || localPlayer.dead) return;
            bool ui = IsUiInputLocked;
            if (MonoSingleton<OptionsManager>.TryGetInstance(out var options) && options != null)
                ui |= options.paused || options.frozen || options.mainMenu;
            if (ui) return;
            EnforceMultiplayerPanelInputStatePatch.Restore(GameStateManager.Instance, false, false, true);
            if (MonoSingleton<InputManager>.TryGetInstance(out var input) && input.InputSource != null) input.InputSource.Enable();
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            pendingCoopInputActivation = false;
        }

        private void ReviveNormalCheckpointParty()
        {
            if (!network.IsHost || !IsNormalCoop || partyRestartInProgress || partyReloadFromStart) return;
            bool livingTeammate = localPlayer != null && !localPlayer.dead || network.Players.Values.Any(player =>
                player.PlayerId != network.LocalPlayerId && player.Health > 0 && (player.MovementFlags & 4) == 0 && network.HasFreshPlayerSnapshot(player.PlayerId, 3f));
            if (!livingTeammate) return;
            network.ReviveReservedSeats(false);
            foreach (var player in network.Players.Values.ToArray())
            {
                if ((player.MovementFlags & 4) == 0 && player.Health > 0) continue;
                if (player.PlayerId == network.LocalPlayerId && localPlayer != null && localPlayer.dead)
                {
                    checkpointReviveAuthorized = true;
                    try { localPlayer.Respawn(); localPlayer.hp = network.MaximumPlayerHealth; }
                    finally { checkpointReviveAuthorized = false; }
                }
                network.SetAuthoritativePlayerVitals(player.PlayerId, network.MaximumPlayerHealth, false);
            }
        }
    }
}
