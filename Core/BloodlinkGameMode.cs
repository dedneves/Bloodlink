using BepInEx.Configuration;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.UI;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private ConfigEntry<int> gameModeConfig;
        private ConfigEntry<string> languageConfig;
        private ConfigEntry<float> hudMotionConfig;
        private byte remoteGameMode;
        private ChessManager positionedChessBoard;
        private bool chessPlayerPositioned, chessMatchOffered;
        private bool chessSceneInitialized;
        private float nextChessPositionAttempt;
        private uint chessArrivalToken;
        private readonly System.Collections.Generic.Dictionary<uint, float> chessArrivalRequests =
            new System.Collections.Generic.Dictionary<uint, float>();
        internal int SelectedGameMode => network.IsConnected && !network.IsHost ? remoteGameMode : gameModeConfig.Value;

        internal bool IsNormalCoop => SelectedGameMode == 0;

        private void InitializeModPreferences()
        {
            gameModeConfig = Config.Bind("Multiplayer", "GameMode", 0, new ConfigDescription(
                "0: Normal - checkpoint revives and native party-wipe resets; 1: Museum chess; 2: Chaos - free respawn.", new AcceptableValueRange<int>(0, 2)));
            languageConfig = Config.Bind("Interface", "Language", "en", new ConfigDescription(
                "Interface language.", new AcceptableValueList<string>("en", "pt-BR")));
            hudMotionConfig = Config.Bind("Interface", "HudMotion", 1f, new ConfigDescription(
                "Sway strength of the extra 3D BLOODLINK panels (session status and teammates). The next-map card follows the native weapon HUD instead. 0 disables the movement, 1 matches the native HUD language.",
                new AcceptableValueRange<float>(0f, 1f)));
            BloodlinkLocalization.Portuguese = languageConfig.Value == "pt-BR";
        }

        private void SetModLanguage(string language)
        {
            languageConfig.Value = language;
            BloodlinkLocalization.Portuguese = language == "pt-BR";
            terminalNextRefresh = 0f; // every label translates itself
        }

        private void UpdateChessGameMode()
        {
            if (!IsConnected || SelectedGameMode != 1 || SceneHelper.CurrentScene != "CreditsMuseum2")
            {
                positionedChessBoard = null;
                chessPlayerPositioned = chessMatchOffered = false;
                chessSceneInitialized = false;
                chessArrivalRequests.Clear();
                return;
            }
            if (SceneLoadPatch.IsGameLoading || localPlayer == null) return;
            if (localPlayer.dead) { chessPlayerPositioned = false; return; }
            if (SceneLoadPatch.CanManuallyReady) SceneLoadPatch.MarkLocalReady();
            if (SceneLoadPatch.IsTransitionInProgress || !network.SceneSnapshotSyncReady) return;
            ChessManager board;
            if (!MonoSingleton<ChessManager>.TryGetInstance(out board) || board.colBounds.size.sqrMagnitude < 0.1f) return;
            if (positionedChessBoard != board)
            {
                positionedChessBoard = board;
                chessPlayerPositioned = chessMatchOffered = false;
                chessSceneInitialized = false;
                chessArrivalRequests.Clear();
                unchecked { if (++chessArrivalToken == 0) chessArrivalToken = 1; }
            }
            if (!chessSceneInitialized)
            {
                if (!InitializeChessMuseum()) return;
                chessSceneInitialized = true;
            }
            if (!chessPlayerPositioned && Time.unscaledTime >= nextChessPositionAttempt)
            {
                nextChessPositionAttempt = Time.unscaledTime + 1f;
                if (IsHost)
                {
                    if (TryChessSpawn(network.LocalPlayerId, out var standing)) CompleteChessArrival(standing);
                }
                else network.SendToHost(MessageType.ChessArrival, ChessArrivalCodec.Request(chessArrivalToken));
            }
            // Once per arrival: afterwards VS BOT and VS PLAYER decide.
            if (IsHost && chessPlayerPositioned && !chessMatchOffered && network.Players.Count >= 2)
            { chessMatchOffered = true; if (!MuseumChessSession.Active) MuseumChessSession.RequestStart(); }
        }

        private bool InitializeChessMuseum()
        {
            if (localPlayer == null || localPlayer.cc == null || SceneLoadPatch.ShowReadinessUi) return false;
            // READY can finish earlier in this Update. Restore its captured state
            // before native activation, so it cannot restore the old pit lock later.
            SetLoadingOverlayInputState(false);
            UpdateNativeReadiness();
            if (!localPlayer.activated || !localPlayer.cc.activated)
            {
                // Direct arrival skips the entrance pit's PlayerActivator trigger.
                // Use the native API to release pit-falling and activate movement,
                // camera, weapon, fists and the delayed HUD relay together.
                foreach (var activator in FindObjectsOfType<PlayerActivator>(true))
                {
                    if (activator.gameObject.scene != localPlayer.gameObject.scene || activator.activated) continue;
                    activator.Activate();
                    if (localPlayer.activated && localPlayer.cc.activated) break;
                }
            }
            if (!localPlayer.activated || !localPlayer.cc.activated) return false;
            OnLevelStart levelStart;
            if (!MonoSingleton<OnLevelStart>.TryGetInstance(out levelStart)) return false;
            // Museum's onStart activates __Lights. Merely teleporting past the
            // first door leaves the entire map dark; do not force global lighting.
            levelStart.StartLevel(false, false);
            Logger.LogInfo("Chess Museum entry initialized through native player activation and level-start events.");
            return true;
        }


        private bool TryChessSpawn(uint playerId, out Vector3 standing)
        {
            standing = Vector3.zero;
            if (positionedChessBoard == null) return false;
            var bounds = positionedChessBoard.colBounds;
            var side = playerId == network.LocalPlayerId ? -1f : 1f;
            foreach (var distance in new[] { 3f, 4.5f, 6f })
            {
                var edge = new Vector3(bounds.center.x + (playerId > 2 ? 2f : 0f), bounds.min.y + 2f,
                    side < 0 ? bounds.min.z - distance : bounds.max.z + distance);
                if (TryFindStandingPosition(edge, out standing)) return true;
            }
            return false;
        }

        private void CompleteChessArrival(Vector3 standing)
        {
            if (positionedChessBoard == null) return;
            var direction = Vector3.ProjectOnPlane(positionedChessBoard.colBounds.center - standing, Vector3.up);
            RecoverLocalPlayer(standing, direction.sqrMagnitude > 0.01f ? Quaternion.LookRotation(direction) : Quaternion.identity,
                "chess table spawn");
            chessPlayerPositioned = true;
            MuseumChessSession.RequestStart();
        }

        private void ReceiveChessArrival(uint senderId, byte[] payload)
        {
            if (SelectedGameMode != 1 || SceneHelper.CurrentScene != "CreditsMuseum2" ||
                positionedChessBoard == null || !chessSceneInitialized || SceneLoadPatch.IsGameLoading || !network.SceneSnapshotSyncReady) return;
            if (IsHost)
            {
                if (senderId == network.LocalPlayerId || !network.Players.ContainsKey(senderId)) return;
                var token = ChessArrivalCodec.ReadRequest(payload);
                if (chessArrivalRequests.TryGetValue(senderId, out var previous) && Time.unscaledTime - previous < 0.5f) return;
                chessArrivalRequests[senderId] = Time.unscaledTime;
                if (!TryChessSpawn(senderId, out var standing)) return;
                network.AllowPlayerReposition(senderId);
                network.SendToPlayer(senderId, MessageType.ChessArrival, ChessArrivalCodec.Grant(token, standing));
            }
            else if (senderId == 1 && !chessPlayerPositioned)
            {
                var token = ChessArrivalCodec.ReadGrant(payload, out var standing);
                if (token == chessArrivalToken && TryFindStandingPosition(standing, out var verified))
                    CompleteChessArrival(verified);
            }
        }
    }
}
