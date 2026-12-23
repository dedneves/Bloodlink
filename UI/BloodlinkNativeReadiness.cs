using TMPro;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private GameObject terminalReadinessRoot;
        private TMP_Text terminalReadinessStatus;
        private GameObject terminalRestartRoot;
        private TMP_Text terminalRestartStatus;
        private float nextRestartLabel;
        private Button terminalReadyButton, terminalCancelLoadButton;

        private void BuildNativeReadiness()
        {
            var bounds = TerminalLayout.Readiness;
            var root = TerminalRect("Bloodlink level synchronization", terminalCanvas.transform, 0, 0, bounds.Width, bounds.Height);
            root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
            root.anchoredPosition = Vector2.zero;
            terminalReadinessRoot = root.gameObject;
            root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, terminalOpacity);
            TerminalBorder(root);
            TerminalLabel(root, "BLOODLINK  //  LEVEL SYNC", 24, 20, bounds.Width - 48, 36, 24);
            TerminalLine(root, 24, 66, bounds.Width - 48, new Color(1, 1, 1, 0.65f));
            terminalReadinessStatus = TerminalLabel(root, "", 24, 82, bounds.Width - 48, 210, 18);
            var ready = TerminalLayout.ReadyButton;
            terminalReadyButton = TerminalButton(root, "READY", ready.X, ready.Y, ready.Width, ready.Height, () =>
            {
                if (!SceneLoadPatch.CanManuallyReady) return;
                SceneLoadPatch.MarkLocalReady();
                RefreshNativeReadiness();
            });
            var menu = TerminalLayout.ReadyMenuButton;
            TerminalButton(root, "MENU", menu.X, menu.Y, menu.Width, menu.Height, () => SetPanelVisible(true));
            terminalCancelLoadButton = TerminalButton(root, "CANCEL LEVEL CHANGE", 24, 372, 336, 32, () =>
            {
                if (SceneLoadPatch.CanCancelHostTransition) SceneLoadPatch.CancelHostTransitionByUser();
                RefreshNativeReadiness();
            });
            TerminalButton(root, "LEAVE ROOM", 380, 372, 336, 32, ExitReadinessScreen);
        }

        private void RefreshNativeReadiness()
        {
            SetLoadingOverlayInputState(SceneLoadPatch.ShowReadinessUi);
            UpdateNativeReadiness();
        }

        private void UpdateNativeReadiness()
        {
            if (!NativeTerminalReady) return;
            // SceneHelper owns the loading screen and its input until activation completes.
            // Closing the menu also restores its captured game state before READY opens.
            if (SceneLoadPatch.IsGameLoading && showPanel)
            {
                SetPanelVisible(false);
                return;
            }
            var showSync = SceneLoadPatch.ShowReadinessUi && !showPanel;
            var showRestart = partyRestartInProgress && !showPanel && !showSync && !SceneLoadPatch.IsGameLoading;
            var needsCanvas = showPanel || showSync || showRestart;
            if (showRestart && terminalRestartRoot == null)
            {
                var root = TerminalRect("Bloodlink checkpoint restoration", terminalCanvas.transform, 0, 0, 640, 150);
                root.anchorMin = root.anchorMax = root.pivot = new Vector2(.5f, .5f);
                root.anchoredPosition = Vector2.zero;
                root.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, terminalOpacity);
                root.GetComponent<Image>().raycastTarget = false;
                TerminalBorder(root);
                TerminalLabel(root, "BLOODLINK  //  SMILEOS 2.0", 24, 16, 592, 32, 24);
                TerminalLine(root, 24, 55, 592, new Color(1, 1, 1, .65f));
                terminalRestartStatus = TerminalLabel(root, "", 24, 72, 592, 60, 20);
                terminalRestartRoot = root.gameObject;
            }
            // A passive checkpoint notice and an interactive menu can share
            // this canvas. Canvas visibility alone does not identify input ownership.
            var wantsInput = showPanel || showSync;
            if (wantsInput) CaptureTerminalInput();
            else if (terminalInputCaptured) RestoreTerminalInput();
            if (terminalRestartRoot != null)
            {
                terminalRestartRoot.SetActive(showRestart);
                if (showRestart && Time.unscaledTime >= nextRestartLabel)
                {
                nextRestartLabel = Time.unscaledTime + .1f;
                terminalRestartStatus.text = Localize("RESTARTING CHECKPOINT") +
                    (network.IsHost ? " // " + partyRestartBarrier.ReadyCount + "/" + partyRestartBarrier.Count :
                    partyResetPrepared ? " // WAITING FOR HOST" : " // RESTORING WORLD");
                }
            }
            if (needsCanvas && !terminalCanvas.activeSelf)
            {
                terminalCanvas.SetActive(true);
            }
            terminalPanel.gameObject.SetActive(showPanel);
            if (showSync)
            {
                if (terminalReadinessRoot == null) BuildNativeReadiness();
                terminalReadinessRoot.SetActive(true);
                NativeMenuKit.SetCaption(terminalReadinessStatus, SceneLoadPatch.LoadingStatus);
                terminalReadyButton.interactable = SceneLoadPatch.CanManuallyReady;
                NativeMenuKit.SetCaption(terminalReadyButton, SceneLoadPatch.IsLocallyReady ? "READY [OK]" : "READY");
                terminalCancelLoadButton.gameObject.SetActive(SceneLoadPatch.CanCancelHostTransition);
            }
            else if (terminalReadinessRoot != null) terminalReadinessRoot.SetActive(false);
            if (needsCanvas && !showRestart) EnsureTerminalInput();
            else if (!needsCanvas && terminalCanvas.activeSelf)
            {
                terminalCanvas.SetActive(false);
            }
        }
    }
}
