using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private enum ReplayLoadStage { None, PreparingData, WaitingForPreviousLoad, LoadingScene, WaitingForCamera, LoadingResources, Playing }
        private ReplayLoadStage replayLoadStage;
        private int replayObservedScene = -1, replayObservedFrame, replaySceneBeforeLoad;

        private void PrepareReplaySceneRequest()
        {
            CancelReplaySceneRequest();
            replayLoadScene = SceneHelper.SanitizeLevelPath((replayInfo.scene ?? "").Trim());
            if (!IsReplayCampaignScene(replayLoadScene))
                throw new System.IO.InvalidDataException("The recording does not contain a supported scene address.");
            replayLoadStage = ReplayLoadStage.PreparingData;
            replayLoadStarted = Time.unscaledTime;
            replayLoading = true;
            SceneManager.sceneLoaded += ObserveReplayScene;
        }

        private void ObserveReplayScene(Scene scene, LoadSceneMode mode)
        {
            if (!replayLoading || replayLoadStage != ReplayLoadStage.LoadingScene || mode != LoadSceneMode.Single) return;
            if (scene.handle == replaySceneBeforeLoad || !scene.IsValid() || !scene.isLoaded) return;
            if (!string.Equals(SceneHelper.SanitizeLevelPath(SceneHelper.CurrentScene ?? ""), replayLoadScene, StringComparison.Ordinal)) return;
            // Addressable scene.name can be a GUID. Bind the load event/handle,
            // never compare the Unity asset name with the Addressables key.
            replayObservedScene = scene.handle;
            replayObservedFrame = Time.frameCount;
            replayLoadStage = ReplayLoadStage.WaitingForCamera;
            ULTRAKILL.Bloodlink.Replays.ReplaySceneLoadProgressPatch.Armed = false;
            Logger.LogInfo("Replay: scene bound to '" + replayLoadScene + "', Unity name='" + scene.name + "', handle=" + scene.handle + ".");
        }

        private void TickReplaySceneRequest()
        {
            if (network.IsRunning || network.IsConnected)
                throw new InvalidOperationException("Leave the online room before watching a replay.");
            if (Time.unscaledTime - replayLoadStarted > (replayLoadStage == ReplayLoadStage.PreparingData ? 300f : 90f))
                throw new TimeoutException("Replay timed out at " + replayLoadStage + ". No recording was applied to an unrelated scene.");
            if (replayLoadStage == ReplayLoadStage.PreparingData)
            {
                if (!FinishReplayOpening() || !replayFrames.IsPrepared || !replayFrames.TryGetPair(0, out var first, out _)) return;
                replayLoadStarted = Time.unscaledTime;
                if (first.players.Length == 0) throw new System.IO.InvalidDataException("Replay has no recorded players.");
                if (replayInfo.format >= 9 && (first.objects == null || first.objects.Length == 0)) throw new System.IO.InvalidDataException("Replay has no world-state baseline.");
                replayLoadStage = ReplayLoadStage.WaitingForPreviousLoad;
            }
            if (replayLoadStage == ReplayLoadStage.WaitingForPreviousLoad)
            {
                if (SceneHelper.PendingScene != null) return;
                replaySceneBeforeLoad = SceneManager.GetActiveScene().handle;
                replayLoadStage = ReplayLoadStage.LoadingScene;
                Logger.LogInfo("Replay: issuing one native scene load for '" + replayLoadScene + "'.");
                ULTRAKILL.Bloodlink.Replays.ReplaySceneLoadProgressPatch.Arm();
                SceneHelper.LoadSceneAsync(replayLoadScene);
                return;
            }
            if (replayLoadStage == ReplayLoadStage.LoadingResources)
            {
                Time.timeScale = 0f;
                if (SceneManager.GetActiveScene().handle != replayObservedScene) throw new InvalidOperationException("The replay scene changed while loading its resources.");
                if (!ReplayResourcesAreReady() || !ReplayStartFramesReady()) return;
                SceneManager.sceneLoaded -= ObserveReplayScene; BeginReplayWorld(); replayLoadStage = ReplayLoadStage.Playing; return;
            }
            if (replayLoadStage != ReplayLoadStage.WaitingForCamera || SceneHelper.PendingScene != null ||
                Time.frameCount < replayObservedFrame + 2) return;
            var active = SceneManager.GetActiveScene();
            if (!active.IsValid() || !active.isLoaded || active.handle != replayObservedScene)
                throw new InvalidOperationException("Another scene replaced the replay load before playback could start.");
            if (!string.Equals(SceneHelper.SanitizeLevelPath(SceneHelper.CurrentScene ?? ""), replayLoadScene, StringComparison.Ordinal))
                throw new InvalidOperationException("Another level request replaced the replay scene.");
            if (!ReplayCameraIsReady()) return;
            BeginReplayResourceLoads();
            replayLoadStage = ReplayLoadStage.LoadingResources;
        }

        private void DrawReplayLoading()
        {
            float width = Mathf.Max(250f, Mathf.Min(820f, Screen.width - 40f));
            string chapter = replaySegments.Count > 0 ? "LEVEL " + (replaySegmentIndex + 1) + "/" + replaySegments.Count + " // " : "";
            GUI.Box(new Rect(20, 20, width, 96), "BLOODLINK // " + chapter + (replayLoadScene ?? "?"));
            GUI.Label(new Rect(32, 48, width - 24, 22), replayLoadStage == ReplayLoadStage.PreparingData && replayFrames != null ? replayFrames.PreparationStatus : "Loading the recorded scene and camera.");
            if (GUI.Button(new Rect(32, 78, 190, 28), "CANCEL REPLAY"))
            {
                ReleaseReplayPlayback(); SetPanelVisible(true); ShowTerminalScreen(3);
            }
        }

        private void CancelReplaySceneRequest()
        {
            SceneManager.sceneLoaded -= ObserveReplayScene;
            replayLoadStage = ReplayLoadStage.None;
            replayObservedScene = -1;
            ULTRAKILL.Bloodlink.Replays.ReplaySceneLoadProgressPatch.Disarm();
        }
    }
}


