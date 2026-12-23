using System;
using System.Linq;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private GUIStyle replayStatusTitle, replayStatusLine, replayStatusSmall;
        private Sprite nextLevelPreview;
        private string nextLevelScene, nextLevelNumber, nextLevelName, nextLevelState;
        private float nextLevelRefreshAt, nextLevelPreviewRetry;
        private int nextLevelPreviewScene = int.MinValue;
        private string networkNextDestination;
        private string networkNextDestinationScene;
        private float networkNextDestinationAt;
        private string nextDestinationPublished;
        private float nextDestinationLastPublishAt;
        internal const float NextDestinationFreshness = 6f;
        private void ClearNextDestination()
        {
            networkNextDestination = null; networkNextDestinationAt = 0f;
            nextDestinationPublished = null; nextDestinationLastPublishAt = 0f;
        }
        private void ReceiveNextDestination(byte[] payload)
        {
            try
            {
                var scene = NextDestinationCodec.Decode(payload);
                networkNextDestination = scene;
                networkNextDestinationScene = SceneHelper.CurrentScene;
                networkNextDestinationAt = Time.unscaledTime;
            }
            catch (Exception error) { Logger.LogDebug("Discarded invalid next destination: " + error.Message); }
        }
        internal void PublishNextDestination(string scene)
        {
            if (!network.IsConnected || !network.IsHost || string.IsNullOrWhiteSpace(scene)) return;
            bool changed = scene != nextDestinationPublished;
            bool stale = Time.unscaledTime - nextDestinationLastPublishAt >= 2f;
            if (!changed && !stale) return;
            try { network.BroadcastReliable(MessageType.NextDestination, NextDestinationCodec.Encode(scene)); nextDestinationPublished = scene; nextDestinationLastPublishAt = Time.unscaledTime; }
            catch (Exception error) { Logger.LogWarning("Next destination broadcast failed: " + error.Message); }
        }
        private static bool DestinationFresh(float receivedAt) => Time.unscaledTime - receivedAt <= NextDestinationFreshness;

        private void DrawBloodlinkStatusPanel()
        {
            if(nativeInfoCanvas!=null)return;
            EnsureMenuStyles();
            EnsureReplayStatusStyles();
            var width = Mathf.Clamp(Screen.width * 0.28f, 280f, 430f);
            var rect = new Rect(12f, 12f, width, 52f);
            DrawHudRect(rect, new Color(.18f, .18f, .19f, .76f));
            DrawHudRect(new Rect(rect.x, rect.y, 3f, rect.height), new Color(.9f, .12f, .16f, .92f));
            GUI.Label(new Rect(rect.x + 13f, rect.y + 5f, rect.width - 20f, 22f), StatusTitle(), replayStatusTitle);
            GUI.Label(new Rect(rect.x + 13f, rect.y + 27f, rect.width - 20f, 19f), StatusLine(), replayStatusLine);
        }

        private string StatusTitle() => Localize(replayActive || replayLoading ? "BLOODLINK // REPLAY" : network.IsConnected
            ? (network.IsHost ? "BLOODLINK // HOST" : "BLOODLINK // CLIENT")
            : network.IsRunning ? "BLOODLINK // CONNECTING" : "BLOODLINK // OFFLINE");
        // The name of the room is the host's own text and is never translated.
        private string StatusLine() => replayActive || replayLoading
            ? Localize(replayLoading ? "LOADING RECORDING" : (replayPaused ? "PAUSED" : "PLAYBACK") + "  //  " + FormatReplayTime())
            : network.IsConnected
                ? (string.IsNullOrEmpty(network.LobbyName) ? Localize("ROOM ") + (CurrentOnlineRoomId ?? "---") : network.LobbyName) +
                  Localize("  //  " + network.Players.Count + " PLAYERS  //  " + network.PingMilliseconds + " MS")
                : Localize(network.IsRunning ? status : "F8 REPLAY  //  " + menuKeyConfig.Value + " MENU");

        private void EnsureReplayStatusStyles()
        {
            if (replayStatusTitle != null) return;
            var font = terminalFont != null ? terminalFont.sourceFontFile : null;
            replayStatusTitle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15, fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Clip,
                font = font, normal = { textColor = Color.white }
            };
            replayStatusLine = new GUIStyle(GUI.skin.label)
            {
                fontSize = 11, wordWrap = false, clipping = TextClipping.Clip, font = font,
                normal = { textColor = new Color(.82f, .84f, .86f, 1f) }
            };
            replayStatusSmall = new GUIStyle(replayStatusLine) { fontSize = 10, normal = { textColor = new Color(.72f, .74f, .76f) } };
        }

        private string FormatReplayTime()
        {
            var total = Mathf.Max(0f, ReplayTotalSeconds);
            var now = Mathf.Clamp(ReplayGlobalClock, 0f, total);
            return TimeSpan.FromSeconds(now).ToString(@"mm\:ss") + " / " + TimeSpan.FromSeconds(total).ToString(@"mm\:ss");
        }

        private void DrawNextLevelHud(bool replay)
        {
            if(nativeInfoCanvas!=null)return;
            if (showPanel || loadingOverlayInputActive || (replay && replayHideControls)) return;
            if (Time.unscaledTime >= nextLevelRefreshAt)
            {
                nextLevelRefreshAt = Time.unscaledTime + .5f;
                RefreshNextLevelInfo(replay);
            }
            const float width = 304f;
            const float height = 82f;
            var x = 12f;
            var y = 72f;
            DrawHudRect(new Rect(x, y, width, height), new Color(.18f, .18f, .19f, .76f));
            DrawHudRect(new Rect(x, y, width, 1f), new Color(.9f, .12f, .16f, .9f));
            if (nextLevelPreview != null)
            {
                var texture = nextLevelPreview.texture;
                var rect = nextLevelPreview.textureRect;
                if (texture != null)
                    GUI.DrawTextureWithTexCoords(new Rect(x + 8f, y + 9f, 92f, 62f), texture,
                        new Rect(rect.x / texture.width, rect.y / texture.height, rect.width / texture.width, rect.height / texture.height));
            }
            else
            {
                DrawHudRect(new Rect(x + 8f, y + 9f, 92f, 62f), new Color(.08f, .08f, .09f, .95f));
                GUI.Label(new Rect(x + 8f, y + 34f, 92f, 20f), "?", replayStatusTitle);
            }
            GUI.Label(new Rect(x + 108f, y + 5f, width - 116f, 19f), Localize("NEXT LEVEL"), replayStatusSmall);
            GUI.Label(new Rect(x + 108f, y + 21f, width - 116f, 24f),
                string.IsNullOrEmpty(nextLevelNumber) ? Localize("UNKNOWN DESTINATION") : nextLevelNumber, replayStatusTitle);
            GUI.Label(new Rect(x + 108f, y + 42f, width - 116f, 18f),
                string.IsNullOrEmpty(nextLevelName) ? Localize("NO CONFIRMED DESTINATION") : nextLevelName, replayStatusLine);
            GUI.Label(new Rect(x + 108f, y + 59f, width - 116f, 16f), Localize(nextLevelState), replayStatusSmall);
        }

        private void RefreshNextLevelInfo(bool replay)
        {
            nextLevelPreview = null;
            nextLevelScene = null;
            nextLevelNumber = null;
            nextLevelName = null;
            nextLevelState = replay ? "FROM RECORDED SEGMENTS" : "FROM CURRENT PROGRESSION";
            if (replay)
            {
                if (replaySegments.Count > replaySegmentIndex + 1)
                { nextLevelScene = replaySegments[replaySegmentIndex + 1].Info.scene; nextLevelState = "NEXT RECORDED SEGMENT"; }
                else
                { nextLevelName="NO LATER SEGMENT SAVED"; nextLevelState="END OF RECORDING";return; }
            }
            else if (network.IsConnected && !network.IsHost && networkNextDestination != null && networkNextDestinationScene == SceneHelper.CurrentScene && DestinationFresh(networkNextDestinationAt))
            {
                // The host resolves secret exits, FinalRank targets and level
                // defaults. Its published destination is authoritative for the
                // session route; local FinalRank/StockMapInfo values are only a
                // fallback while the host has not resolved one.
                nextLevelScene = networkNextDestination; nextLevelState = "HOST DESTINATION";
            }
            if (string.IsNullOrEmpty(nextLevelScene))
            {
                var finalRank = NextDestinationFinalRank();
                if (finalRank != null && !string.IsNullOrWhiteSpace(finalRank.targetLevelName) &&
                    finalRank.targetLevelName != "Main Menu")
                    nextLevelScene = finalRank.targetLevelName;
            }
            if (string.IsNullOrEmpty(nextLevelScene) && StockMapInfo.Instance != null)
            { nextLevelScene = StockMapInfo.Instance.nextSceneName;nextLevelState="LEVEL DEFAULT / UNCONFIRMED"; }
            if (!replay && string.IsNullOrWhiteSpace(nextLevelScene))
            {
                nextLevelScene = PredictNextLevel();
                nextLevelState = "PREDICTED / LEVEL EXIT";
            }
            if (!replay && network.IsConnected && network.IsHost && !string.IsNullOrEmpty(nextLevelScene))
                PublishNextDestination(nextLevelScene);
            if (nextLevelScene == "Main Menu" || nextLevelScene == "EarlyAccessEnd")
            {
                nextLevelName = Localize(nextLevelScene == "EarlyAccessEnd" ? "END OF AVAILABLE CONTENT" : "RETURN TO MENU");
                nextLevelNumber = "END";
                nextLevelState = "NO NEXT LEVEL";
                return;
            }
            if (string.IsNullOrEmpty(nextLevelScene))
            {
                nextLevelName = Localize("DESTINATION NOT PROVIDED BY THIS LEVEL");
                nextLevelState = replay ? "NO LATER SEGMENT SAVED" : "WAITING FOR HOST/LEVEL EXIT";
                return;
            }
            var mission = MissionForScene(nextLevelScene);
            if (mission > 0)
            {
                nextLevelNumber = SecretMissionCatalog.NumberLabel(mission);
                nextLevelName = SecretMissionCatalog.NameLabel(mission);
                // Two Resources.FindObjectsOfTypeAll passes (every loaded asset).
                // The level-select panels that carry the artwork exist only in
                // menu scenes, so a miss inside a level is retried once per scene
                // instead of every ten seconds for the whole level.
                int previewScene=UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
                if (!terminalMapSprites.ContainsKey(mission)&&Time.unscaledTime>=nextLevelPreviewRetry&&nextLevelPreviewScene!=previewScene)
                {nextLevelPreviewRetry=Time.unscaledTime+10f;CaptureTerminalMapSprites(false);if(!terminalMapSprites.ContainsKey(mission))nextLevelPreviewScene=previewScene;}
                if (terminalMapSprites.TryGetValue(mission, out var preview)) nextLevelPreview = preview;
            }
            else
            {
                nextLevelNumber = nextLevelScene;
                nextLevelName = nextLevelScene;
            }

        }

        private int predictionSceneHandle = -1;
        private FinalRank[] destinationRankBindings = Array.Empty<FinalRank>();
        private int destinationRankScene = -1;
        private float destinationRankSearch;
        private FinalRank NextDestinationFinalRank()
        {
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (destinationRankScene != scene)
            {
                // FindInActiveScene walked every transform recursively: a 20-30 ms
                // host HUD spike every 5 s in Fraud. The native object index is
                // cheap; FinalRank objects do not change during a level.
                destinationRankScene = scene; destinationRankSearch = Time.unscaledTime + 30f;
                destinationRankBindings = SceneQuery.Find<FinalRank>(true);
            }
            else if (Time.unscaledTime >= destinationRankSearch && SceneQuery.TryFindPeriodic<FinalRank>(true, out var ranks))
            { destinationRankSearch = Time.unscaledTime + 30f; destinationRankBindings = ranks; }
            foreach (var rank in destinationRankBindings)
                if (rank != null && rank.gameObject.scene.handle == scene && rank.gameObject.activeInHierarchy) return rank;
            return null;
        }
        private float predictionScanAt;
        private FinalPit[] predictionPits = Array.Empty<FinalPit>();
        private string PredictNextLevel()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (predictionSceneHandle != scene.handle)
            {
                predictionSceneHandle = scene.handle; predictionScanAt = Time.unscaledTime + 2f;
                // Query the native component index instead of recursively
                // walking every transform in a large Fraud map every two seconds.
                predictionPits = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<FinalPit>(true);
            }
            else if (Time.unscaledTime >= predictionScanAt && ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic<FinalPit>(true, out var pits))
            { predictionScanAt = Time.unscaledTime + 2f; predictionPits = pits; }
            var candidates = predictionPits.Where(pit => pit != null && pit.gameObject.scene==scene && !pit.fakeEnd && !ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.IsCheckpointBackup(pit.transform))
                .Select(pit => string.IsNullOrWhiteSpace(pit.targetLevelName) ? null : SceneHelper.SanitizeLevelPath(pit.targetLevelName));
            var target = ULTRAKILL.Bloodlink.UI.NextLevelPrediction.Select(SceneHelper.CurrentScene, candidates);
            return target ?? ULTRAKILL.Bloodlink.UI.NextLevelPrediction.Select(SceneHelper.CurrentScene,
                ULTRAKILL.Bloodlink.UI.NextLevelPrediction.AuthoredTargets(SceneHelper.CurrentScene));
        }

        private static int MissionForScene(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return -1;
            scene=SceneHelper.SanitizeLevelPath(scene);
            foreach (var mission in availableMissions)
                if (SecretMissionCatalog.SceneName(mission) == scene) return mission;
            return -1;
        }
        // Host-side validation for client-requested scene changes: the target
        // must be a real installed scene (catalog/Addressables), never an
        // arbitrary string forced onto the party.
        internal bool AuthorizesSceneDestination(string scene)
        {
            if (string.IsNullOrWhiteSpace(scene)) return false;
            scene = SceneHelper.SanitizeLevelPath(scene);
            if (scene.Length > 128 || scene == "DontDestroyOnLoad") return false;
            if (MissionForScene(scene) > 0) return true;
            try
            {
                var helper = MonoSingleton<SceneHelper>.Instance;
                if (helper != null && helper.IsSceneSpecial(scene)) return true;
                return UnityEngine.AddressableAssets.Addressables.ResourceLocators.Any(locator =>
                    locator.Locate(scene, null, out var locations) && locations.Count > 0);
            }
            catch (Exception error) { Logger.LogDebug("Scene destination check failed: " + error.Message); return false; }
        }
    }
}


