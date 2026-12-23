using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ULTRAKILL.Bloodlink.Players
{
    internal sealed class SpectatorController
    {
        private bool wasDead;
        private float deathStartedAt;
        private uint followedPlayerId;
        private readonly List<PlayerSnapshot> livingPlayers = new List<PlayerSnapshot>(4);
        private CameraController detachedCameraController;
        private Transform detachedCamera;
        private Transform originalCameraParent;
        private Vector3 originalCameraLocalPosition;
        private Quaternion originalCameraLocalRotation;
        private bool originalControllerEnabled;
        private bool cameraDetached;
        private Rigidbody frozenBody;
        // The body this controller holds still while its owner watches.
        internal static Rigidbody FrozenBody { get; private set; }
        private bool bodyWasKinematic;
        private bool bodyUsedGravity;
        private Vector3 cameraVelocity;

        public bool IsActive { get; private set; }
        public bool ShowHud { get; private set; }
        public string Status { get; private set; } = "Spectator";
        private bool respawnRequested;
        private int requestedTargetStep;
        private bool snapToTarget;
        public string FollowedPlayerName { get; private set; } = "";
        public ushort FollowedPlayerHealth { get; private set; }
        public int LivingTeammates => livingPlayers.Count;
        public bool ControlsEnabled { get; private set; }
        public void SwitchTarget(int step) { requestedTargetStep += step; }
        private static bool KeyPressed(Key key, KeyCode legacy)
        {
            if (!Application.isFocused) return false;
            if (Keyboard.current != null) return Keyboard.current[key].wasPressedThisFrame;
            try { return Input.GetKeyDown(legacy); } catch (System.InvalidOperationException) { return false; }
        }

        public bool ConsumeRespawnRequest()
        {
            if (!respawnRequested) return false;
            respawnRequested = false;
            return true;
        }

        public void PrepareForRespawn()
        {
            RestoreCamera();
            wasDead = false;
            IsActive = ShowHud = false;
            followedPlayerId = 0;
            respawnRequested = false; requestedTargetStep = 0;
            FollowedPlayerName = ""; FollowedPlayerHealth = 0;
        }

        public void Update(NewMovement localPlayer, NetworkService network)
        {
            if (localPlayer == null || network == null || !network.IsConnected || !localPlayer.dead ||
                ULTRAKILL.Bloodlink.Levels.LevelExitCoordinator.HasCommittedExit)
            {
                RestoreCamera();
                wasDead = false;
                IsActive = false;
                ShowHud = false;
                followedPlayerId = 0;
                respawnRequested = false; requestedTargetStep = 0; livingPlayers.Clear();
                FollowedPlayerName = ""; FollowedPlayerHealth = 0;
                return;
            }

            if (!wasDead)
            {
                wasDead = true;
                deathStartedAt = Time.unscaledTime;
            }

            var plugin = BloodlinkPlugin.Instance;
            bool normalMode = plugin != null && plugin.SelectedGameMode == 0;
            bool inputAvailable = plugin == null || !plugin.IsUiInputLocked;
            if (MonoSingleton<OptionsManager>.TryGetInstance(out var options) && options != null && (options.paused || options.frozen)) inputAvailable = false;
            ControlsEnabled = inputAvailable;
            if (plugin != null && plugin.SelectedGameMode == 1 && Time.unscaledTime - deathStartedAt < 2.1f)
            {
                ShowHud = false;
                Status = "ELIMINATED  /  spectator starts after the death sequence";
                return;
            }
            ShowHud = true;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            if (!normalMode && inputAvailable && KeyPressed(Key.R, KeyCode.R)) respawnRequested = true;
            if (normalMode) respawnRequested = false;

            if (localPlayer.deathSequence != null && localPlayer.deathSequence.gameObject.activeSelf)
                localPlayer.deathSequence.gameObject.SetActive(false);
            if (localPlayer.cc != null && localPlayer.cc.cam != null) DetachCamera(localPlayer.cc);

            livingPlayers.Clear();
            foreach (var player in network.Players.Values)
            {
                if (player.PlayerId != network.LocalPlayerId && (player.MovementFlags & 4) == 0 && player.Health > 0 &&
                    network.HasFreshPlayerSnapshot(player.PlayerId, 3f))
                    livingPlayers.Add(player);
            }
            livingPlayers.Sort(ComparePlayerIds);
            if (livingPlayers.Count == 0)
            {
                IsActive = false;
                FollowedPlayerName = ""; FollowedPlayerHealth = 0;
                Status = normalMode ? "WAITING FOR CHECKPOINT / PARTY RESTART" : "NO LIVING TEAMMATE / R TO RESPAWN";
                return;
            }

            var index = livingPlayers.FindIndex(player => player.PlayerId == followedPlayerId);
            if (index < 0) index = 0;
            if (inputAvailable)
            {
                if (KeyPressed(Key.RightBracket, KeyCode.RightBracket)) requestedTargetStep++;
                else if (KeyPressed(Key.LeftBracket, KeyCode.LeftBracket)) requestedTargetStep--;
            }
            index = ((index + requestedTargetStep) % livingPlayers.Count + livingPlayers.Count) % livingPlayers.Count;
            requestedTargetStep = 0;
            var target = livingPlayers[index];
            if (followedPlayerId != target.PlayerId) { cameraVelocity = Vector3.zero; snapToTarget = true; }
            followedPlayerId = target.PlayerId;
            IsActive = true;
            FollowedPlayerName = target.PlayerName ?? ("PLAYER " + target.PlayerId);
            FollowedPlayerHealth = target.Health;
            Status = "SPECTATING / " + FollowedPlayerName + " / " + target.Health + " HP" +
                (normalMode ? " / WAIT FOR A CHECKPOINT" : " / R TO RESPAWN");

            var cameraController = localPlayer.cc;
            if (cameraController == null || cameraController.cam == null) return;
            DetachCamera(cameraController);
        }

        private static int ComparePlayerIds(PlayerSnapshot left, PlayerSnapshot right)
        {
            return left.PlayerId.CompareTo(right.PlayerId);
        }

        private static readonly RaycastHit[] obstacleHits = new RaycastHit[32];
        public void LateUpdate(NewMovement localPlayer, NetworkService network)
        {
            if (!ShowHud || !IsActive || localPlayer == null || network == null || !network.IsConnected || !localPlayer.dead) return;
            PlayerSnapshot target = null;
            foreach (var player in network.Players.Values)
                if (player.PlayerId == followedPlayerId && (player.MovementFlags & 4) == 0 && player.Health > 0 &&
                    network.HasFreshPlayerSnapshot(player.PlayerId, 3f)) { target = player; break; }
            if (target == null || localPlayer.cc == null || localPlayer.cc.cam == null) return;

            var cameraTransform = localPlayer.cc.cam.transform;
            if (!cameraDetached) DetachCamera(localPlayer.cc);
            var position = target.Position;
            if (BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.TryGetSpectatorPose(target.PlayerId, out var presentedPosition)) position = presentedPosition;
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            var viewRotation = snapToTarget ? target.ViewRotation : Quaternion.Slerp(cameraTransform.rotation, target.ViewRotation, 1f - Mathf.Exp(-10f * dt));
            var head = position + Vector3.up * 0.65f;
            var backward = -(viewRotation * Vector3.forward);
            var distance = 3.25f;
            int obstacles = Physics.SphereCastNonAlloc(head, 0.18f, backward, obstacleHits, distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < obstacles; i++)
            {
                var hit = obstacleHits[i];
                if (hit.collider == null || hit.collider.GetComponentInParent<NewMovement>() != null ||
                    hit.collider.GetComponentInParent<RemotePlayerVisual>() != null || hit.collider.GetComponentInParent<EnemyIdentifier>() != null) continue;
                distance = Mathf.Min(distance, Mathf.Max(0.25f, hit.distance - 0.15f));
            }
            if (snapToTarget || (cameraTransform.position - (head + backward * distance)).sqrMagnitude > 625f)
            { cameraTransform.position = head + backward * distance; cameraVelocity = Vector3.zero; snapToTarget = false; }
            else cameraTransform.position = Vector3.SmoothDamp(cameraTransform.position, head + backward * distance, ref cameraVelocity, 0.13f, 120f, dt);
            cameraTransform.rotation = viewRotation;
        }

        private void DetachCamera(CameraController controller)
        {
            if (cameraDetached || controller == null || controller.cam == null) return;
            detachedCameraController = controller;
            originalControllerEnabled = controller.enabled;
            detachedCamera = controller.cam.transform;
            originalCameraParent = detachedCamera.parent;
            originalCameraLocalPosition = detachedCamera.localPosition;
            originalCameraLocalRotation = detachedCamera.localRotation;
            controller.enabled = false;
            var player = controller.GetComponentInParent<NewMovement>();
            if (player == null) player = MonoSingleton<NewMovement>.Instance;
            if (player != null && player.rb != null)
            {
                frozenBody = player.rb;
                bodyWasKinematic = frozenBody.isKinematic;
                bodyUsedGravity = frozenBody.useGravity;
                if (!frozenBody.isKinematic) { frozenBody.velocity = Vector3.zero; frozenBody.angularVelocity = Vector3.zero; }
                frozenBody.isKinematic = true; FrozenBody = frozenBody;
                frozenBody.useGravity = false;
            }
            cameraVelocity = Vector3.zero;
            detachedCamera.SetParent(null, true);
            cameraDetached = true;
        }

        private void RestoreCamera()
        {
            FrozenBody = null;
            if (frozenBody != null)
            {
                frozenBody.isKinematic = bodyWasKinematic;
                frozenBody.useGravity = bodyUsedGravity;
                frozenBody = null;
            }
            if (!cameraDetached) return;
            if (detachedCamera != null)
            {
                detachedCamera.SetParent(originalCameraParent, false);
                detachedCamera.localPosition = originalCameraLocalPosition;
                detachedCamera.localRotation = originalCameraLocalRotation;
            }
            if (detachedCameraController != null) detachedCameraController.enabled = originalControllerEnabled;
            detachedCameraController = null;
            detachedCamera = null;
            originalCameraParent = null;
            cameraDetached = false;
            cameraVelocity = Vector3.zero;
        }
    }
}
