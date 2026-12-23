using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Levels;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private Camera cinemaCamera;
        private Transform cinemaParent;
        private Vector3 cinemaLocalPosition, cinemaPosition, cinemaVelocity, cinemaAngles;
        private Quaternion cinemaLocalRotation, cinemaRotation;
        private float cinemaFov;
        private bool cinemaControllerEnabled, cinemaMovementEnabled, cinemaKinematic, cinemaGravity;
        private Rigidbody cinemaBody;
        private CameraController cinemaController;
        private NewMovement cinemaMovement;
        private CursorLockMode cinemaCursor;
        private bool cinemaCursorVisible, cinemaHideControls;
        private readonly Dictionary<Canvas, bool> cinemaCanvases = new Dictionary<Canvas, bool>();
        private void UpdateCinemaShortcuts()
        {
            for (int i = finishingReplayWrites.Count - 1; i >= 0; i--)
                if (finishingReplayWrites[i].IsFinished)
                {
                    var error = finishingReplayWrites[i].Error;
                    if (error != null) { Logger.LogError("Replay save: " + error); AddSystemChat("replay-save-failed", "REPLAY SAVE FAILED: " + error.Message, "FALHA AO SALVAR REPLAY: " + error.Message, 0); }
                    finishingReplayWrites.RemoveAt(i);
                }
            if (replayActive || replayLoading) return;
            if (cinemaCamera != null && (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.F6)))
            { bloodlinkEscapeConsumedFrame = Time.frameCount; EndCinemaCamera(); return; }
            if (chatTyping || showPanel || loadingOverlayInputActive) return;
            if (Input.GetKeyDown(KeyCode.F8))
            {
                EnsureReplayConfiguration(); replayRecordingEnabled.Value = !replayRecordingEnabled.Value;
                if (!replayRecordingEnabled.Value) StopReplayRecording(); else { replayRecordingFault = false; replayFaultScene = null; replayError = ""; }
                AddSystemChat("cinema-record", replayRecordingEnabled.Value ? "REPLAY RECORDING ENABLED. F8 TO STOP." : "REPLAY RECORDING STOPPED.",
                    replayRecordingEnabled.Value ? "GRAVACAO DE REPLAY ATIVADA. F8 PARA PARAR." : "GRAVACAO DE REPLAY ENCERRADA.", 0);
            }
            if (Input.GetKeyDown(KeyCode.F6)) BeginCinemaCamera();
        }
        private void BeginCinemaCamera()
        {
            if (spectator.IsActive || (MonoSingleton<OptionsManager>.TryGetInstance(out var options) && options != null && (options.paused || options.frozen))) return;
            if (localPlayer == null || localPlayer.dead || localPlayer.levelOver || localPlayer.cc == null || localPlayer.cc.cam == null ||
                !string.IsNullOrEmpty(SceneHelper.PendingScene) || SceneLoadPatch.IsGameLoading || Time.timeScale <= 0) return;
            try
            {
                cinemaCamera = localPlayer.cc.cam; cinemaController = localPlayer.cc; cinemaMovement = localPlayer;
                cinemaControllerEnabled = cinemaController.enabled; cinemaMovementEnabled = cinemaMovement.enabled;
                cinemaBody = localPlayer.rb; if (cinemaBody != null) { cinemaKinematic = cinemaBody.isKinematic; cinemaGravity = cinemaBody.useGravity; }
                var t = cinemaCamera.transform; cinemaParent = t.parent; cinemaLocalPosition = t.localPosition; cinemaLocalRotation = t.localRotation;
                cinemaPosition = t.position; cinemaRotation = t.rotation; cinemaAngles = t.eulerAngles; cinemaFov = cinemaCamera.fieldOfView;
                cinemaCursor = Cursor.lockState; cinemaCursorVisible = Cursor.visible; cinemaHideControls = false; cinemaVelocity = Vector3.zero;
                cinemaController.enabled = false; cinemaMovement.enabled = false;
                if (cinemaBody != null) { if (!cinemaBody.isKinematic) cinemaBody.velocity = Vector3.zero; cinemaBody.isKinematic = true; }
                t.SetParent(null, true);
                foreach (var canvas in FindObjectsOfType<Canvas>())
                    if (canvas.gameObject.scene == localPlayer.gameObject.scene && canvas.gameObject != terminalCanvas)
                    { cinemaCanvases[canvas] = canvas.enabled; canvas.enabled = false; }
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
            }
            catch (Exception e) { Logger.LogWarning("Cinema camera: " + e.Message); EndCinemaCamera(); }
        }
        private void TickCinemaCamera()
        {
            if (cinemaCamera == null) return;
            if (cinemaMovement == null || cinemaMovement.dead || !string.IsNullOrEmpty(SceneHelper.PendingScene)) { EndCinemaCamera(); return; }
            if (Input.GetKeyDown(KeyCode.F10)) cinemaHideControls = !cinemaHideControls;
            float dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            if (!IsPanelOrChatOpen())
            {
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
                cinemaAngles.x = Mathf.Clamp(Mathf.DeltaAngle(0f, cinemaAngles.x) - Input.GetAxisRaw("Mouse Y") * 1.5f, -89.5f, 89.5f); cinemaAngles.y += Input.GetAxisRaw("Mouse X") * 1.5f;
                cinemaAngles.z += ((Input.GetKey(KeyCode.Z) ? 1 : 0) - (Input.GetKey(KeyCode.X) ? 1 : 0)) * 45 * dt;
                cinemaRotation = Quaternion.Slerp(cinemaRotation, Quaternion.Euler(cinemaAngles), 1 - Mathf.Exp(-12 * dt));
                var direction = new Vector3((Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0),
                    (Input.GetKey(KeyCode.E) ? 1 : 0) - (Input.GetKey(KeyCode.Q) ? 1 : 0), (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0));
                float speed = Input.GetKey(KeyCode.LeftShift) ? 24 : Input.GetKey(KeyCode.LeftControl) ? 2 : 8;
                var wanted = cinemaRotation * Vector3.ClampMagnitude(direction, 1) * speed;
                cinemaVelocity = Vector3.Lerp(cinemaVelocity, wanted, 1 - Mathf.Exp(-8 * dt)); cinemaPosition += cinemaVelocity * dt;
                cinemaCamera.fieldOfView = Mathf.Clamp(cinemaCamera.fieldOfView - Input.mouseScrollDelta.y * 2, 15, 120);
            }
            cinemaCamera.transform.SetPositionAndRotation(cinemaPosition, cinemaRotation);
        }
        private bool IsPanelOrChatOpen() => showPanel || chatTyping || loadingOverlayInputActive;
        private void EndCinemaCamera()
        {
            bool active = cinemaCamera != null || cinemaMovement != null;
            if (cinemaCamera != null)
            {
                cinemaCamera.transform.SetParent(cinemaParent, false); cinemaCamera.transform.localPosition = cinemaLocalPosition;
                cinemaCamera.transform.localRotation = cinemaLocalRotation; cinemaCamera.fieldOfView = cinemaFov;
            }
            if (cinemaBody != null) { cinemaBody.isKinematic = cinemaKinematic; cinemaBody.useGravity = cinemaGravity; }
            if (cinemaController != null) cinemaController.enabled = cinemaControllerEnabled;
            if (cinemaMovement != null) cinemaMovement.enabled = cinemaMovementEnabled;
            foreach (var pair in cinemaCanvases) if (pair.Key != null) pair.Key.enabled = pair.Value;
            cinemaCanvases.Clear(); cinemaCamera = null; cinemaMovement = null; cinemaController = null; cinemaBody = null;
            if (active) { Cursor.lockState = cinemaCursor; Cursor.visible = cinemaCursorVisible; RestoreNativeRenderTargets(); RequestGameplayInputRestore(); }
        }
        [HarmonyPatch(typeof(OptionsManager), "Update")]
        private static class CinemaPauseOwnershipPatch
        {
            private static bool Prefix() => Instance == null || (!Instance.replayActive && !Instance.replayLoading && Instance.cinemaCamera == null);
        }
    }
}
