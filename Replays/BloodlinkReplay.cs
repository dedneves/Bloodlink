using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable] private sealed class ReplayInfo { public int format = ULTRAKILL.Bloodlink.Replays.ReplayFormat.Current; public int droppedFrames, protocol; public string build, scene, level, date, session, unityScene; public uint recordedBy; public string[] players, assets; public ReplayIdentity[] identities; public float duration; }
        [Serializable] private sealed class ReplayIdentity { public uint player; public ulong steamId; public string name; }
        // parent (format 12): recorded path of the current parent when the object
        // was re-parented after it was first recorded (limbs to the gore zone,
        // breakable debris); null keeps the parent implied by the path.
        [Serializable] private sealed class ReplayPose { public string path, name, parent; public Vector3 p, s; public Quaternion r; public bool active, visible; }
        [Serializable] private sealed class ReplayEnemy { public string path, name; public int type; public Vector3 p; public Quaternion r; }
        // clock: Time.unscaledTime of the sample (format 10+); places network
        // view arrival times on the recording timeline.
        [Serializable] private sealed class ReplayFrame { public float t; public float clock; public float timescale = 1f; public PlayerSnapshot[] players; public ReplayPose[] poses; public ReplayEnemy[] enemies; public ReplayEvent[] events; public ReplayView[] views; public ReplayVisual[] visuals; public ReplayParticles[] particles; public ReplayLine[] lines; public ReplayLoop[] loops; public ReplayLight[] lights; public ReplayEnvironment environment; public ReplayObjectState[] objects; public ReplayMotion[] motion;
            // World objects with a high-rate track in this sample (playback).
            [NonSerialized] internal string[] motionPaths; }
        private BepInEx.Configuration.ConfigEntry<bool> replayRecordingEnabled;
        private float replayNextCameraPublish, replayStableSince = -1, replayLevelOverAt;
        private BepInEx.Configuration.ConfigEntry<bool> replayDetailedCapture;
        private string ReplayFolder => Path.Combine(BepInEx.Paths.ConfigPath, "BloodlinkReplays");
        private ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter replayWriter;
        private readonly List<ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter> finishingReplayWrites = new List<ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter>();
        private ReplayInfo replayInfo;
        private string replayDirectory, replayScene, replayLoadScene;
        private float replayStarted, replayLastMetadata;
        private readonly HashSet<string> replayParticipants = new HashSet<string>();
        private readonly Dictionary<string, Transform> replayTargets = new Dictionary<string, Transform>();
        private readonly Dictionary<uint, RemotePlayerVisual> replayActors = new Dictionary<uint, RemotePlayerVisual>();
        private ULTRAKILL.Bloodlink.Replays.ReplayFileReader replayReader;
        private readonly List<float> replayTimes = new List<float>();
        private int replayQueuedFrames;
        private float replayLastAcceptedTime;
        private ReplayFrame replayA, replayB;
        private int replayIndex = -1, replayPov = -1;
        private Camera replayCamera;
        private bool replayActive, replayLoading, replayPaused, replayMouse, replayHideControls;
        private bool replayExitRequested;
        private float replayClock, replaySpeed = 1, replayLoadStarted, replayPreviousScale, replayNextCameraDiagnostics;
        private Vector3 replayFreeAngles, replayCameraVelocity;
        private string replayError = "";
        private bool replayRecordingFault;
        private string replayFaultScene;
        private static string ReplayPath(Transform t)
        {
            var plugin = Instance;
            if ((plugin == null || !plugin.replayActive || plugin.replayInfo.format >= 4) && SceneObjectIdentity.TryBuildPath(t, out var stable)) return stable;
            var parts = new List<string>(); while (t != null) { parts.Add(t.GetSiblingIndex().ToString()); t = t.parent; }
            parts.Reverse(); return string.Join("/", parts);
        }
        private static Transform ResolveReplayPath(string path)
        {
            var indices = path.Split('/'); if (!int.TryParse(indices[0], out var root)) return null;
            var roots = SceneManager.GetActiveScene().GetRootGameObjects(); if (root < 0 || root >= roots.Length) return null;
            Transform t = roots[root].transform;
            for (int i = 1; i < indices.Length; i++) { if (!int.TryParse(indices[i], out var n) || n < 0 || n >= t.childCount) return null; t = t.GetChild(n); }
            return t;
        }
        private readonly Dictionary<uint, ReplayIdentity> replayIdentityParticipants = new Dictionary<uint, ReplayIdentity>();
        private ReplayIdentity[] CaptureReplayIdentities()
        {
            foreach (var player in network.Players.Values)
            {
                var steam = network.SteamUserId(player.PlayerId);
                if (steam == 0 && replayIdentityParticipants.TryGetValue(player.PlayerId, out var previous)) steam = previous.steamId;
                replayIdentityParticipants[player.PlayerId] = new ReplayIdentity { player = player.PlayerId, name = player.PlayerName, steamId = steam };
            }
            return replayIdentityParticipants.Values.OrderBy(p => p.player).ToArray();
        }
        private bool TryGetReplaySteamId(uint playerId, out ulong steamId)
        {
            steamId = 0;
            if (replayInfo?.identities != null)
                foreach (var identity in replayInfo.identities)
                    if (identity != null && identity.player == playerId && identity.steamId != 0) { steamId = identity.steamId; return true; }
            return false;
        }
        private void QueueReplayMetadata()
        {
            if (replayWriter == null || replayInfo == null) return;
            // Never hand the worker the ReplayInfo object mutated by Update.
            // These arrays/identity DTOs are replaced, not edited, after capture.
            var snapshot = new ReplayInfo { format = replayInfo.format, droppedFrames = replayInfo.droppedFrames, protocol = replayInfo.protocol,
                build = replayInfo.build, scene = replayInfo.scene, level = replayInfo.level, date = replayInfo.date, session = replayInfo.session,
                unityScene = replayInfo.unityScene, recordedBy = replayInfo.recordedBy, players = replayInfo.players,
                assets = replayInfo.assets, identities = replayInfo.identities, duration = replayInfo.duration };
            replayWriter.SetMetadata(snapshot, value => ULTRAKILL.Bloodlink.Replays.ReplayJson.ToJson(value, true));
        }
        private void StopReplayRecording(bool lastSample = false)
        {
            if (replayWriter == null) return;
            var finishing = replayWriter;
            try
            {
                // What happened since the last sample (the exit, the final shot).
                if (lastSample && replayBaselineRemaining == 0 && localPlayer != null && SceneHelper.CurrentScene == replayScene) CaptureReplaySample();
                replayInfo.duration = Mathf.Max(0f, replayLastAcceptedTime);
                replayInfo.players = replayParticipants.ToArray(); replayInfo.assets = CaptureReplayAssetManifest(); QueueReplayMetadata();
            }
            finally
            {
                // A metadata failure must still close the worker/queue and free
                // the recorder's capture references rather than retry forever.
                replayWriter = null; finishing.Dispose(); finishingReplayWrites.Add(finishing);
                finishingReplayWrites.RemoveAll(writer => writer.IsFinished);
                ClearReplayObjectCapture();
            }
        }
        private void UpdateReplay()
        {
            try
            {
                EnsureReplayConfiguration();
                if (replayLoading) { TickReplaySceneRequest(); UpdateReplayNativeUi(); return; }
                if (replayActive) { TickReplay(); UpdateReplayNativeUi(); return; }
                if (replayUiRoot != null && replayUiRoot.activeSelf) HideReplayNativeUi();
                if (!network.IsConnected && replayWriter == null) { replaySessionId = null; replayRecordingFault = false; }
                string scene = SceneHelper.CurrentScene;
                if (network.IsConnected && network.Players.Count > 1 && network.SceneSnapshotSyncReady && localPlayer != null && localPlayer.cc != null && localPlayer.cc.cam != null && Time.unscaledTime >= replayNextCameraPublish)
                {
                    // 15 Hz stays above the receiver's 50 ms flood guard; playback
                    // interpolates these by arrival time.
                    replayNextCameraPublish = Time.unscaledTime + 1f / 15f; PublishReplayView(localPlayer.cc.cam);
                }
                if (localPlayer == null || !localPlayer.levelOver) replayLevelOverAt = Time.unscaledTime;
                bool ready = ULTRAKILL.Bloodlink.Replays.ReplayCapturePolicy.CanCapture(true, network.IsConnected, network.SceneSnapshotSyncReady, localPlayer != null && ULTRAKILL.Bloodlink.Replays.ReplayCapturePolicy.RecordsPlayer(localPlayer.levelOver, Time.unscaledTime - replayLevelOverAt, replayWriter != null, localPlayer.levelOver ? ReplayAssistSpeed() : 1f), SceneLoadPatch.IsTransitionInProgress || SceneLoadPatch.ShowReadinessUi, !string.IsNullOrEmpty(SceneHelper.PendingScene), scene);
                if (!ready) replayStableSince = -1; else if (replayStableSince < 0) replayStableSince = Time.unscaledTime;
                bool record = replayRecordingEnabled.Value && !(replayRecordingFault && replayFaultScene == scene) && ready && Time.unscaledTime - replayStableSince >= ULTRAKILL.Bloodlink.Replays.ReplayCapturePolicy.SettleSeconds;
                if (replayWriter != null && (!record || scene != replayScene)) StopReplayRecording(!replayRecordingFault);
                if (!record) return;
                if (replayWriter == null)
                {
                    if (string.IsNullOrEmpty(replaySessionId)) replaySessionId = Guid.NewGuid().ToString("N");
                    replayRequiredAssets.Clear();
                    ClearReplayObjectCapture();
                    replayIdentityParticipants.Clear();
                    replayScene = scene; replayQueuedFrames = 0; replayLastAcceptedTime = 0f; replayParticipants.Clear(); replayStarted = Time.unscaledTime; replayLastMetadata = 0; replayPendingEvents.Clear(); replayPendingMotion.Clear();
                    replayDirectory = Path.Combine(ReplayFolder, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")); Directory.CreateDirectory(replayDirectory);
                    replayInfo = new ReplayInfo { protocol = NetworkMessage.CurrentProtocolVersion, session = replaySessionId, build = PluginVersion, scene = scene, level = scene, unityScene = SceneManager.GetActiveScene().name, recordedBy = network.LocalPlayerId, date = DateTime.UtcNow.ToString("O"), players = network.Players.Values.Select(p => p.PlayerName).ToArray(), identities = CaptureReplayIdentities() };
                    replayWriter = new ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter(Path.Combine(replayDirectory, "frames.blr"), true);
                    QueueReplayMetadata();
                    StartReplayCapture();
                    CaptureReplayCover();
                }
                // Discovery, spawn registration, budgeted polling, fixed-rate
                // sampling. Serialization, compression and IO run on the writer.
                TickReplayCapture();
            }
            catch (Exception e)
            {
                replayError = e.Message; Logger.LogError("Replay: " + e);
                if (replayWriter != null) { replayRecordingFault = true; replayFaultScene = SceneHelper.CurrentScene; AddSystemChat("replay-error", "Replay recording stopped: " + e.Message, "A gravacao do replay parou: " + e.Message, 30f); }
                try { StopReplayRecording(); } catch (Exception close) { Logger.LogError("Replay close: " + close.Message); }
                var wasLoading = replayLoading;
                if (wasLoading) { ReleaseReplayPlayback(); replayLoading = false; SetPanelVisible(true); ShowTerminalScreen(3); }
                else if (replayActive) ExitReplay();
                if (wasLoading) AddSystemChat("replay-load-error", "Replay could not load: " + e.Message, "Nao foi possivel carregar o replay: " + e.Message, 30f);
            }
        }
        private void CaptureReplayCover()
        {
            // Copy the completed native color buffer. Calling Render() on the
            // gameplay camera and assigning targetTexture destroys its MRT binding.
            PostProcessV2_Handler handler;
            if (!MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out handler) || handler == null || handler.mainTex == null || !handler.mainTex.IsCreated()) return;
            if (!SystemInfo.supportsAsyncGPUReadback) return;
            var target = RenderTexture.GetTemporary(480, 270, 0, RenderTextureFormat.ARGB32);
            var path = Path.Combine(replayDirectory, "cover.png");
            try
            {
                Graphics.Blit(handler.mainTex, target);
                // ReadPixels stalls the CPU until the GPU finishes the frame; the
                // asynchronous readback completes a few frames later instead and
                // PNG encoding plus the file write happen on a pool thread.
                UnityEngine.Rendering.AsyncGPUReadback.Request(target, 0, TextureFormat.RGBA32, request =>
                {
                    try
                    {
                        if (request.hasError) return;
                        var pixels = request.GetData<byte>().ToArray();
                        System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                        {
                            try { File.WriteAllBytes(path, ImageConversion.EncodeArrayToPNG(pixels, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm, 480, 270)); }
                            catch (Exception error) { Logger.LogWarning("Replay cover: " + error.Message); }
                        });
                    }
                    catch (Exception error) { Logger.LogWarning("Replay cover: " + error.Message); }
                    finally { RenderTexture.ReleaseTemporary(target); }
                });
            }
            catch (Exception error) { RenderTexture.ReleaseTemporary(target); Logger.LogWarning("Replay cover: " + error.Message); }
        }
        private void OpenReplay(string directory)
        {
            if (network.IsRunning || network.IsConnected) { replayError = "Leave the online room before watching a replay."; return; }
            try
            {
                replaySpeed = 1f; replayKeepView = false;
                replaySegments.Clear(); replaySegments.AddRange(FindReplaySegments(directory));
                if (replaySegments.Count == 0) throw new InvalidDataException("This recording has no saved gameplay states. The old timestamps-only recording cannot be replayed; enable AUTO REPLAY and record a new match.");
                replaySegmentIndex = Math.Max(0, replaySegments.FindIndex(segment => string.Equals(Path.GetFullPath(segment.Directory), Path.GetFullPath(directory), StringComparison.OrdinalIgnoreCase))); replayPendingStart = 0; replayResumePaused = false; replayRequestedSeek = -1;
                LoadReplaySegment(replaySegments[replaySegmentIndex].Directory);
            }
            catch (Exception e) { replayError = e.Message; }
        }
        private void LoadReplaySegment(string directory)
        {
            if (network.IsRunning || network.IsConnected) { replayError = "Leave the online room before watching a replay."; return; }
            try
            {
                replayPlaybackDirectory = directory;
                replayInfo = ULTRAKILL.Bloodlink.Replays.ReplayJson.FromJson<ReplayInfo>(File.ReadAllText(Path.Combine(directory, "info.json")));
                ULTRAKILL.Bloodlink.Replays.ReplayFormat.Validate(replayInfo.format, replayInfo.protocol);
                if (replayInfo.format >= 9 && replayInfo.scene == null) throw new InvalidDataException("Recording has no scene address.");
                if (replayInfo.format >= 8 && !File.Exists(Path.Combine(directory, "frames.blr.ready")))
                    throw new InvalidDataException("This recording has not finished saving. Wait for completion and press REFRESH.");
                // Indexing a long recording touches the file once per sample: the
                // loading screen is already up while another thread does it.
                string file = Path.Combine(directory, "frames.blr"); int format = replayInfo.format;
                replayTimes.Clear();
                replayOpening = System.Threading.Tasks.Task.Run(() => new ULTRAKILL.Bloodlink.Replays.ReplayFileReader(file, format));
                EndCinemaCamera(); SetPanelVisible(false);
                replayPreviousScale = Time.timeScale;
                PrepareReplaySceneRequest();
            }
            catch (Exception e) { if (replayLoading || replayActive) ReleaseReplayPlayback(); else DisposeReplayData(); replayError = e.Message; SetPanelVisible(true); ShowTerminalScreen(3); Logger.LogWarning("Replay could not open: " + e.Message); }
        }
        private System.Threading.Tasks.Task<ULTRAKILL.Bloodlink.Replays.ReplayFileReader> replayOpening;
        // False while the file is still being indexed; a bad file throws here.
        private bool FinishReplayOpening()
        {
            if (replayOpening == null) return true;
            if (!replayOpening.IsCompleted) return false;
            var opened = replayOpening; replayOpening = null;
            replayReader = opened.GetAwaiter().GetResult();
            replayTimes.Clear(); replayTimes.AddRange(replayReader.Times);
            replayFrames = new ReplayPlaybackFrames(replayReader, replayInfo.format, SystemInfo.systemMemorySize);
            replayInfo.duration = replayTimes[replayTimes.Count - 1];
            if (replaySegments.Count > replaySegmentIndex) { replaySegments[replaySegmentIndex].Info.duration = replayInfo.duration; float start = 0; foreach (var segment in replaySegments) { segment.Start = start; start += segment.Info.duration; } }
            return true;
        }
        private void ReleaseReplayPlayback()
        {
            replayExitRequested = false;
            bool ownedWorld = replayActive || replayLoading;
            RestoreReplayWorld();
            ClearReplayPovHud(); ClearReplayLoops(); ClearReplayVisualResources(); ClearReplayEffects(); ReleaseReplayResourceLoads();
            replayAmbientParticles.Clear(); HideReplayNativeUi();
            if (replayTraceMaterial != null) { Destroy(replayTraceMaterial); replayTraceMaterial = null; }
            DetachReplayRenderProbe(); DetachReplayPortals(); RestoreReplayPortalTraveller();
            DisposeReplayData(); replayLoading = false; replayActive = false; replayLoadScene = null; CancelReplaySceneRequest(); ClearReplayObjectPlayback();
            if (ownedWorld) { Time.timeScale = replayPreviousScale > 0 ? replayPreviousScale : 1; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; RequestGameplayInputRestore(); }
            foreach (var actor in replayActors.Values) if (actor != null) Destroy(actor.gameObject);
            replayActors.Clear(); replayActorRenderers.Clear(); replayFollowingPlayers.Clear(); replayFollowingViews.Clear(); replayPlayerTemplate = null;
            // Only the dedicated output camera is replay-owned. The game's native
            // camera is restored by ReplayStateScope and must remain alive.
            var outputCamera = replayCamera;
            replayCamera = null;
            replayNativeCamera = null;
            if (outputCamera != null) Destroy(outputCamera.gameObject);
            replayTargets.Clear(); replayWorldSceneHandle = -1;
        }
        private void ExitReplay()
        {
            ReleaseReplayPlayback();
            SceneHelper.LoadSceneAsync("Main Menu");
        }
        private void DrawReplayControls()
        {
            // The native uGUI replay screens replace this IMGUI fallback.
            if (ReplayNativeUiReady) return;
            if (replayLoading) { DrawReplayLoading(); return; }
            if (!replayActive || (replayHideControls && !replayMouse)) return;
            GUI.skin.font = terminalFont != null ? terminalFont.sourceFontFile : GUI.skin.font;
            DrawBloodlinkStatusPanel();
            DrawNextLevelHud(true);
            if (replayPovIdentityCanvas == null && replayPov >= 0) { var pov = replayA.players.FirstOrDefault(p => p.PlayerId == (uint)replayPov); if (pov != null) GUI.Label(new Rect(24, 20, 600, 30), "POV // " + pov.PlayerName); }
            float panelHeight = replayMouse ? 260f : 92f;
            replayControlsArea = new Rect(20f, Screen.height - panelHeight - 16f, Screen.width - 40f, panelHeight);
            CaptureReplayPointerInput();
            GUILayout.BeginArea(replayControlsArea, GUI.skin.box);
            string mode = replayPov < 0 ? "FREE CAMERA ACTIVE" : "POV // " + (replayA.players.FirstOrDefault(p => p.PlayerId == (uint)replayPov)?.PlayerName ?? replayPov.ToString());
            GUILayout.Label("BLOODLINK // REPLAY // " + mode + " // " + replaySpeed + "x // ENTER/ESC: CONTROLS // TAB: NEXT POV");
            GUILayout.Label("LEVEL " + (replaySegmentIndex + 1) + " / " + Mathf.Max(1, replaySegments.Count) + " // " +
                (replayInfo.level ?? replayInfo.scene) + (replaySegmentIndex + 1 < replaySegments.Count ? "  >>  " + replaySegments[replaySegmentIndex + 1].Info.level : "  // SESSION END"));
            if (replayMouse)
            {
                ReplayTimeline(0f, ReplayTotalSeconds);
                if (replayA.players == null || replayA.players.Length <= 1)
                    GUILayout.Label("THIS RECORDING CONTAINS ONLY ONE PLAYER POV.");
                GUILayout.BeginHorizontal();
                if (ReplayControlButton(replayPaused ? "PLAY" : "PAUSE")) replayPaused = !replayPaused;
                foreach (float speed in new[] { .25f, .5f, 1f, 2f }) if (ReplayControlButton(speed + "x")) replaySpeed = speed;
                if (ReplayControlButton(replayPov < 0 ? "FREE CAMERA [ACTIVE]" : "FREE CAMERA")) SetReplayCameraMode(-1);
                if (ReplayControlButton("EXIT")) replayExitRequested = true;
                GUILayout.EndHorizontal();
                int columns = Mathf.Clamp((Screen.width - 60) / 300, 1, 4), povColumn = 0;
                GUILayout.BeginHorizontal();
                foreach (var player in replayA.players)
                {
                    if (povColumn == columns) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); povColumn = 0; }
                    povColumn++;
                    string label = "POV: " + ShortName(player.PlayerName ?? ("PLAYER " + player.PlayerId));
                    if (replayPov == unchecked((int)player.PlayerId)) label += " [ACTIVE]";
                    if (ReplayControlButton(label)) SetReplayCameraMode(unchecked((int)player.PlayerId));
                }
                GUILayout.EndHorizontal();
                if (replaySegments.Count > 1)
                {
                    GUILayout.BeginHorizontal();
                    bool previousEnabled = GUI.enabled;
                    GUI.enabled = previousEnabled && replaySegmentIndex > 0;
                    bool previous = ReplayControlButton("< PREVIOUS LEVEL");
                    GUI.enabled = previousEnabled && replaySegmentIndex + 1 < replaySegments.Count;
                    bool next = ReplayControlButton("NEXT LEVEL >");
                    GUI.enabled = previousEnabled;
                    GUILayout.EndHorizontal();
                    // Finish the IMGUI layout before releasing the current scene.
                    if (previous) replayRequestedSeek = replaySegments[replaySegmentIndex - 1].Start;
                    if (next) replayRequestedSeek = replaySegments[replaySegmentIndex + 1].Start;
                }
            }

            if (replayPov < 0 && replayCamera != null)
                GUILayout.Label("FREE CAMERA // WASD: MOVE // Q/E: HEIGHT // Z/X: ROLL // SHIFT: BOOST");
            GUILayout.Label(TimeSpan.FromSeconds(ReplayGlobalClock).ToString(@"mm\:ss") + " / " + TimeSpan.FromSeconds(ReplayTotalSeconds).ToString(@"mm\:ss")); GUILayout.EndArea();
        }
    }
}
