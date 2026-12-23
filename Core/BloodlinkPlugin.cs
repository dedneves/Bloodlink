using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using Gravity;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    [DefaultExecutionOrder(10000)]
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed partial class BloodlinkPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "org.bloodlink.ultrakill.coop";
        private const string MultiplayerPanelStateKey = "bloodlink-multiplayer-panel";
        private const string LevelOverlayStateKey = "bloodlink-level-loading-overlay";
        public const string PluginName = "ULTRAKILL CO-OP: BLOODLINK";
        public const string PluginVersion = "0.156.0";
        public static BloodlinkPlugin Instance { get; private set; }
        internal void LogRemoteAnimatorDiagnostics(string message) { Logger.LogInfo(message); }
        internal void LogPresentationWarning(string message) { Logger.LogWarning(message); }
        private static readonly int[] availableMissions = BuildAvailableMissions();

        private readonly NetworkService network = new NetworkService();
        private readonly EnemySyncRegistry enemySync = new EnemySyncRegistry();
        private readonly EnemyProjectileSync enemyProjectileSync = new EnemyProjectileSync();
        private readonly EnemyExplosionSync enemyExplosionSync = new EnemyExplosionSync();
        private readonly DoorStateSync doorStateSync = new DoorStateSync();
        private readonly WorldObjectSync worldObjectSync = new WorldObjectSync();
        private readonly SceneObjectStateSync sceneObjectStateSync = new SceneObjectStateSync();
        internal ItemSync ItemSync { get; } = new ItemSync();
        private float nextManualResyncAt;
        private readonly WorldAudioSync worldAudioSync = new WorldAudioSync();
        private readonly WeaponPickupSync weaponPickupSync = new WeaponPickupSync();
        private readonly SpectatorController spectator = new SpectatorController();
        private sealed class ActiveTeamMarker
        {
            public uint OwnerPlayerId;
            public uint Sequence;
            public Vector3 Position;
            public byte Kind;
            public float ExpiresAt;
        }

        private sealed class PendingSecretBonus
        {
            public SecretBonusLocation Location;
            public float ExpiresAt;
        }

        private readonly Queue<byte[]> pendingDamage = new Queue<byte[]>();
        private readonly List<ActiveTeamMarker> activeTeamMarkers = new List<ActiveTeamMarker>();
        private readonly ReliableEventSequenceTracker teamMarkerSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter teamMarkerRateLimiter = new DamageRequestRateLimiter(2f, 1f);
        private readonly Dictionary<uint, RemotePlayerVisual> remoteViews = new Dictionary<uint, RemotePlayerVisual>();
        private readonly Dictionary<MessageType, float> nextRejectedMessageLogAt = new Dictionary<MessageType, float>();
        private readonly Dictionary<MessageType, int> suppressedRejectedMessageCounts = new Dictionary<MessageType, int>();
        private readonly Dictionary<uint, Queue<PlayerAnimationEvent>> pendingRemoteAnimations = new Dictionary<uint, Queue<PlayerAnimationEvent>>();
        private readonly HashSet<uint> presentRemotePlayers = new HashSet<uint>();
        private readonly List<uint> removedRemotePlayerIds = new List<uint>();
        private readonly WeaponFireRateLimiter fireRateLimiter = new WeaponFireRateLimiter(64f, 128f);
        // Beam segments and weapon explosions: presentation-only records that
        // share the WeaponFire channel. Separate budget so they never starve fire.
        private readonly WeaponFireRateLimiter weaponEffectRateLimiter = new WeaponFireRateLimiter(48f, 96f);
        private readonly WeaponFireRateLimiter localWeaponEffectRateLimiter = new WeaponFireRateLimiter(48f, 96f);
        private readonly WeaponFireRateLimiter animationRateLimiter = new WeaponFireRateLimiter(3f, 10f);
        private readonly WindowedEventSequenceTracker damageRequestSequences = new WindowedEventSequenceTracker();
        private readonly ReliableEventSequenceTracker playerVitalsRequestSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter damageRequestRateLimiter = new DamageRequestRateLimiter(512f, 2048f);
        private readonly DamageRequestRateLimiter resyncRequestRateLimiter = new DamageRequestRateLimiter(1f, 0.2f);
        private readonly DamageRequestRateLimiter playerVitalsRateLimiter = new DamageRequestRateLimiter(24f, 40f);
        private readonly ReliableEventSequenceTracker secretBonusSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter secretBonusRateLimiter = new DamageRequestRateLimiter(4f, 8f);
        private readonly ReliableEventSequenceTracker traversalClaimSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter traversalClaimRateLimiter = new DamageRequestRateLimiter(12f, 16f);
        private readonly List<SecretBonusLocation> collectedSecretBonuses = new List<SecretBonusLocation>();
        private readonly Dictionary<string, PendingSecretBonus> pendingSecretBonusRelays = new Dictionary<string, PendingSecretBonus>();
        private SecretBonusLocation pendingClientSecretBonus;
        private string pendingClientSecretBonusKey = "";
        private float pendingClientSecretBonusNextAt, pendingClientSecretBonusExpiresAt;
        private NewMovement localPlayer;
        private float nextLocalPlayerSearchAt;
        private Vector3 previousNetworkPlayerPosition;
        private float previousNetworkPlayerPositionAt;
        private bool hasPreviousNetworkPlayerPosition;
        private GunControl localGun;
        private string playerName = "Player";
        private string lobbyName = "Bloodlink Room";
        private string password = "";
        private string status = "Offline";
        private int maxPlayers = 4;
        private int startMissionNumber = 1;
        private bool isPublic = true;
        private bool showPanel;
        private bool panelCursorCaptured;
        private CursorLockMode previousCursorLockState;
        private bool previousCursorVisible;
        private bool panelStateCaptured;
        private bool previousPlayerInputLocked;
        private bool previousCameraLocked;
        private bool previousGameCursorLocked;
        private bool loadingOverlayInputActive;
        private bool overlayCursorCaptured;
        private CursorLockMode overlayPreviousCursorLockState;
        private bool overlayPreviousCursorVisible;
        private bool overlayStateCaptured;
        private bool overlayPreviousPlayerInputLocked;
        private bool overlayPreviousCameraLocked;
        private bool overlayPreviousGameCursorLocked;
        private Texture2D panelTexture;
        private Texture2D accentTexture;
        private Texture2D accentHoverTexture;
        private Texture2D scrimTexture;
        private GUIStyle panelStyle;
        private GUIStyle scrimStyle;
        private GUIStyle sectionStyle;
        private GUIStyle labelStyle;
        private GUIStyle loadingStatusStyle;
        private GUIStyle buttonStyle;
        private GUIStyle selectedTabStyle;
        private ConfigEntry<bool> performanceTracingConfig;
        private ConfigEntry<int> backgroundFrameLimitConfig;
        private ConfigEntry<bool> hideTeammateRoomsConfig;
        private ConfigEntry<string> primaryColorConfig;
        private ConfigEntry<string> secondaryColorConfig;
        private ConfigEntry<string> lightColorConfig;
        private ConfigEntry<int> glowIntensityConfig;
        private ConfigEntry<int> sessionDifficultyConfig;
        private ConfigEntry<int> cooperativeModeConfig;
        private ConfigEntry<bool> friendlyFireConfig;
        private bool remoteFriendlyFire;
        public bool FriendlyFireEnabled => network.IsHost ? friendlyFireConfig.Value : remoteFriendlyFire;
        private ConfigEntry<KeyCode> teamMarkerKeyConfig;
        private ConfigEntry<KeyCode> menuKeyConfig;
        private bool steamStartPending;
        private string primaryColorText;
        private string secondaryColorText;
        private string lightColorText;
        private uint localPrimaryColor = PlayerAppearanceColor.DefaultPrimary;
        private uint localSecondaryColor = PlayerAppearanceColor.DefaultSecondary;
        private uint localLightColor = PlayerAppearanceColor.DefaultLight;
        private byte localGlowIntensity = PlayerAppearanceColor.DefaultGlow;
        private float teamWipeTimer;
        private bool restartRequested;
        private float nextSyncDiagnosticsAt;
        private uint nextDamageRequestSequence;
        private uint nextPlayerVitalsRequestSequence;
        private uint nextTeamMarkerSequence;
        private uint nextSecretBonusSequence;
        private bool applyingAuthoritativeVitals;
        private PlayerLifecycleUpdate pendingLocalVitals;
        private bool pendingSceneVitalsReset;
        private Vector3 lastSafePlayerPosition;
        private Quaternion lastSafePlayerRotation = Quaternion.identity;
        private string lastSafeSceneName;
        private bool hasLastSafePlayerPosition;
        private float lastSafePlayerAt;
        private float fallRecoveryStartedAt = -1f;
        private float glitchEffectUntil;
        private uint glitchEffectSeed;
        private Vector3 pendingLocalPositionCorrection;
        private V1AppearancePreview appearancePreview;
        private byte previewWeaponSlot = 1;
        private byte previewWeaponVariation;
        private string lastSceneName;
        private float nextMainMenuAttachAttempt;
        private float nextSceneStateBroadcastAt;
        private float nextPlayerVisualTemplateSearchAt;
        private float nextRemoteVisualWarningAt;
        private float nextAutomaticResyncAt;
        private int automaticResyncsRemaining;
        private bool automaticWorldResyncStarted;
        private float clientHitFeedbackUntil;
        private PlayerAnimations playerVisualTemplate;
        private bool loggedUpdate;
        private bool loggedMenuProbe;
        private bool mainMenuVisible;
        private bool hasSavedRunInBackground;
        private bool previousRunInBackground;

        public bool IsHost { get { return network.IsHost; } }
        public bool IsConnected { get { return network.IsConnected; } }
        internal bool HasActivePlayerMovement { get { return localPlayer != null && localPlayer.rb != null; } }
        internal bool IsMultiplayerPanelOpen { get { return showPanel; } }
        internal bool WatchingSomebodyElse => spectator.IsActive || cinemaCamera != null || replayActive;
        internal bool IsUiInputLocked { get { return showPanel || loadingOverlayInputActive || chatTyping || cinemaCamera != null || replayActive || replayLoading; } }
        internal TMPro.TMP_FontAsset NativeHudTextFont => nativeInfoFont != null ? nativeInfoFont : terminalFont;
        internal Sprite NativePanelSprite => terminalTemplate != null ? terminalTemplate.GetComponent<UnityEngine.UI.Image>()?.sprite : null;
        internal float NativePanelSpriteScale => terminalTemplate != null ? terminalTemplate.GetComponent<UnityEngine.UI.Image>().pixelsPerUnitMultiplier : 1f;
        internal Font NativeHudFont => terminalFont != null ? terminalFont.sourceFontFile : null;
        public NetworkService Network { get { return network; } }
        public int SessionDifficulty { get; private set; } = 2;
        public int CooperativeMode { get; private set; }

        // BepInEx's default WriteUnityLog=false drops UnityEngine.Debug output, so the
        // mod's own Debug.LogWarning diagnostics (Fraud presentation, mechanisms,
        // scene state) and exceptions thrown through mod code never reached
        // LogOutput.log. Forward only those, rate-limited per message.
        private readonly Dictionary<string, float> forwardedUnityLogs = new Dictionary<string, float>(StringComparer.Ordinal);
        private bool forwardingUnityLog;
        private void ForwardUnityLog(string condition, string stackTrace, LogType type)
        {
            if (forwardingUnityLog || type == LogType.Log || string.IsNullOrEmpty(condition)) return;
            bool ours = condition.StartsWith("Bloodlink", StringComparison.Ordinal) ||
                (stackTrace != null && stackTrace.IndexOf("ULTRAKILL.Bloodlink", StringComparison.Ordinal) >= 0);
            if (!ours) return;
            var key = condition.Length > 160 ? condition.Substring(0, 160) : condition;
            float now = Time.unscaledTime;
            if (forwardedUnityLogs.TryGetValue(key, out var until) && now < until) return;
            if (forwardedUnityLogs.Count > 512) forwardedUnityLogs.Clear();
            forwardedUnityLogs[key] = now + 5f;
            forwardingUnityLog = true;
            try
            {
                if (type == LogType.Warning) Logger.LogWarning("[Unity] " + condition);
                else Logger.LogError("[Unity " + type + "] " + condition + (string.IsNullOrEmpty(stackTrace) ? "" : "\n" + stackTrace));
            }
            finally { forwardingUnityLog = false; }
        }

        private void Awake()
        {
            DontDestroyOnLoad(transform.root.gameObject);
            Logger.LogInfo("Bloodlink startup: Awake entered.");
            Instance = this;
            Application.logMessageReceived += ForwardUnityLog;
            performanceTracingConfig = Config.Bind("Diagnostics", "PerformanceTracing", true, "Report bounded mod stage timings and frame spikes every five seconds while connected; no GPU measurement.");
            backgroundFrameLimitConfig = Config.Bind("Performance", "BackgroundFrameLimit", 60, "Frame rate of the game window while another window is in front, during a co-op session. 0 leaves it unlimited.");
            hideTeammateRoomsConfig = Config.Bind("Performance", "HideRoomsLoadedForTeammates", true, "Do not draw rooms the level already closed for you while a teammate is still inside them.");
            primaryColorConfig = Config.Bind("Appearance", "PrimaryColor", "#CC2F3D", "Main V1 armor color in #RRGGBB form.");
            secondaryColorConfig = Config.Bind("Appearance", "SecondaryColor", "#30343B", "Secondary V1 armor color in #RRGGBB form.");
            lightColorConfig = Config.Bind("Appearance", "LightColor", "#75D9FF", "V1 light/detail color in #RRGGBB form.");
            glowIntensityConfig = Config.Bind("Appearance", "GlowIntensity", 96, "V1 emission strength from 0 to 255.");
            // Awake can run while Unity's InputSystem is still initializing. Do not
            // force MonoSingleton<PrefsManager> creation from the plugin bootstrap.
            sessionDifficultyConfig = Config.Bind("Multiplayer", "SessionDifficulty", 2,
                "Difficulty selected by the host for every level in the co-op session (0-4).");
            SessionDifficulty = Mathf.Clamp(sessionDifficultyConfig.Value, 0, 4);
            cooperativeModeConfig = Config.Bind("Multiplayer", "CooperativeMode", 0,
                "Enemy durability profile: 0 Classic, 1 Balanced, 2 Chaos.");
            CooperativeMode = Mathf.Clamp(cooperativeModeConfig.Value, 0, 2);
            InitializeModPreferences();
            InitializeSteamPreferences();
            InitializeVoice();
            friendlyFireConfig = Config.Bind("Multiplayer", "FriendlyFire", false, "Allow teammates to damage one another. Controlled by the host.");
            terminalMovementSpeedConfig = Config.Bind("Multiplayer", "PlayerSpeedMultiplier", 1f, "Host-controlled player movement multiplier, from 0.5 to 1.5.");
            teamMarkerKeyConfig = Config.Bind("Multiplayer", "TeamMarkerKey", KeyCode.G,
                "Key used to place a temporary marker for connected teammates.");
            menuKeyConfig = Config.Bind("Multiplayer", "MenuKey", KeyCode.F7,
                "Key used to open and close the Bloodlink multiplayer panel.");
            primaryColorText = primaryColorConfig.Value;
            secondaryColorText = secondaryColorConfig.Value;
            lightColorText = lightColorConfig.Value;
            if (!TerminalInputRules.IsRgb(primaryColorText)) primaryColorText = primaryColorConfig.Value = "#CC2F3D";
            if (!TerminalInputRules.IsRgb(secondaryColorText)) secondaryColorText = secondaryColorConfig.Value = "#30343B";
            if (!TerminalInputRules.IsRgb(lightColorText)) lightColorText = lightColorConfig.Value = "#75D9FF";
            UpdateAppearanceConfig();
            Logger.LogInfo("Bloodlink startup: configuration initialized. Menu key: " + menuKeyConfig.Value + ".");
            network.StatusChanged += OnNetworkStatus;
            network.PlayerJoined += OnPlayerJoined;
            network.PlayerLeft += OnPlayerLeft;
            network.PlayerLifecycleChanged += OnPlayerLifecycleChanged;
            network.LocalPositionReconciled += OnLocalPositionReconciled;
            network.MessageReceived += OnMeasuredNetworkMessage;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            var initialScene = SceneManager.GetActiveScene();
            if (initialScene.IsValid() && initialScene.isLoaded)
            {
                lastSceneName = initialScene.name;
                SceneObjectIdentity.PrimeScene(initialScene);
                sceneObjectStateSync.PrimeScene();
                weaponPickupSync.CaptureScene();
            }
            Logger.LogInfo("Bloodlink startup: applying Harmony patches.");
            new HarmonyLib.Harmony(PluginGuid).PatchAll();
            Logger.LogInfo("Bloodlink startup: Harmony patches applied.");
            Logger.LogInfo("Bloodlink replication registry: " + ReplicationManifest.Summary());
            Logger.LogInfo($"{PluginName} {PluginVersion} loaded. Multiplayer bootstrap initialized.");
        }

        internal readonly NativeMechanismCoordinator NativeMechanisms = new NativeMechanismCoordinator();

        internal void AcknowledgeNativeObject(GameObject target) => sceneObjectStateSync.ObserveAuthoritativeLifecycle(target);
        internal void AcknowledgeNativeMechanism(UltrakillEvent events)
        {
            if(events==null)return;
            if(events.toActivateObjects!=null)foreach(var target in events.toActivateObjects)AcknowledgeNativeObject(target);
            if(events.toDisActivateObjects!=null)foreach(var target in events.toDisActivateObjects)AcknowledgeNativeObject(target);
        }

        private void FixedUpdate()
        {
            PerformanceTrace.FixedStep();
            NativeMechanisms.FixedUpdate(network, Time.fixedDeltaTime);
            ItemSync.FixedUpdate(network, Time.fixedDeltaTime);
            enemyExplosionSync.FixedUpdate(network);
        }

        private void Update()
        {
            if (replayActive || replayLoading) return;
            PerformanceTrace.Configure(network.IsConnected && performanceTracingConfig != null && performanceTracingConfig.Value);
            PerformanceTrace.Frame(Time.unscaledDeltaTime);
            if (PerformanceTrace.Enabled) EngineLoopTrace.Install(message => Logger.LogWarning(message));
            BackgroundFrameLimit.Update(network.IsConnected, !string.IsNullOrEmpty(SceneHelper.PendingScene), backgroundFrameLimitConfig.Value);
            FrameSpiral.Update(network.IsConnected, !string.IsNullOrEmpty(SceneHelper.PendingScene));
            RoomView.Enabled = hideTeammateRoomsConfig.Value;
            UpdateCinemaShortcuts();
            using (PerformanceTrace.Measure(PerformanceStage.Voice)) UpdateVoice();
            UpdateChat();
            UpdateSlashCheats();
            UpdateSteam();
            UpdateTerminalProfiles();
            UpdateNativeTerminal();
            if (!loggedUpdate)
            {
                loggedUpdate = true;
                Logger.LogInfo("Update active. Scene: '" + SceneManager.GetActiveScene().name + "'.");
            }
            // FindObjectOfType walks the whole scene. While the player or gun does not
            // exist (loading, menus, cutscenes) look again at most four times a second.
            if ((localPlayer == null || localGun == null) && Time.unscaledTime >= nextLocalPlayerSearchAt)
            {
                nextLocalPlayerSearchAt = Time.unscaledTime + .25f;
                if (localPlayer == null) localPlayer = FindObjectOfType<NewMovement>();
                if (localGun == null) localGun = FindObjectOfType<GunControl>();
            }
            UpdateTerminalMovementRule();
            UpdateChessGameMode();
            MuseumChessSession.Update(this);
            EncounterRecovery.ObserveBoss(this);
            UpdateFallRecovery();
            if (localPlayer != null)
            {
                if (network.IsHost) network.MaximumPlayerHealth = GetLocalPlayerHealthCap();
                if (pendingSceneVitalsReset && network.IsHost && network.IsConnected)
                {
                    if (localPlayer.dead)
                    {
                        localPlayer.Respawn();
                        if (localPlayer.rb != null) localPlayer.rb.velocity = Vector3.zero;
                    }
                    foreach (var player in network.Players.Values)
                    {
                        if (player == null) continue;
                        var wasDead = (player.MovementFlags & 4) != 0;
                        var restoredHealth = player.PlayerId == network.LocalPlayerId
                            ? (ushort)Mathf.Clamp(localPlayer.hp, 0, 200)
                            : wasDead ? network.MaximumPlayerHealth : player.Health;
                        network.SetAuthoritativePlayerVitals(player.PlayerId, restoredHealth, false);
                    }
                    network.ReviveReservedSeats(false);
                    pendingSceneVitalsReset = false;
                }
                UpdateAppearanceConfig();
                network.SetLocalAppearance(localPrimaryColor, localSecondaryColor, localLightColor, localGlowIntensity);
                var playerPosition = localPlayer.transform.position;
                var playerRotation = localPlayer.transform.rotation;
                var velocity = localPlayer.rb != null ? localPlayer.rb.velocity : Vector3.zero;
                bool platformer = PlatformerSync.TryDescribe(out var bodyPosition, out var bodyRotation, out var bodyVelocity, out var bodyFlags);
                if (platformer) { playerPosition = bodyPosition; playerRotation = bodyRotation; velocity = bodyVelocity; }
                var positionSampleTime = Time.unscaledTime;
                if (hasPreviousNetworkPlayerPosition)
                {
                    var elapsed = positionSampleTime - previousNetworkPlayerPositionAt;
                    var displacement = playerPosition - previousNetworkPlayerPosition;
                    if (elapsed > 0.001f && displacement.sqrMagnitude > 0.0009f &&
                        displacement.sqrMagnitude <= NetworkService.MaximumPlayerMovementSpeed * NetworkService.MaximumPlayerMovementSpeed * elapsed * elapsed)
                    {
                        var measuredVelocity = displacement / elapsed;
                        // ULTRAKILL can report vertical Rigidbody velocity while its
                        // custom controller moves the player horizontally. Select and
                        // blend planar components independently so gravity cannot mask
                        // walking/running motion on the remote V1 animator.
                        var rigidbodyPlanar = Vector3.ProjectOnPlane(velocity, Vector3.up);
                        var observedPlanar = Vector3.ProjectOnPlane(measuredVelocity, Vector3.up);
                        var planarVelocity = rigidbodyPlanar.sqrMagnitude < 0.25f
                            ? observedPlanar
                            : Vector3.Lerp(rigidbodyPlanar, observedPlanar, 0.65f);
                        velocity = planarVelocity + Vector3.up * velocity.y;
                    }
                }
                previousNetworkPlayerPosition = playerPosition;
                previousNetworkPlayerPositionAt = positionSampleTime;
                hasPreviousNetworkPlayerPosition = true;
                byte movementFlags = 0;
                if (localPlayer.boost) movementFlags |= 1;
                if (localPlayer.sliding) movementFlags |= 2;
                if (localPlayer.dead) movementFlags |= 4;
                if (localPlayer.gc != null && localPlayer.gc.onGround) movementFlags |= 8;
                if (localPlayer.gameObject.layer == 15) movementFlags |= PlayerMovementFlags.Untouchable;
                if (platformer) movementFlags = bodyFlags;
                var slot = platformer ? (byte)0 : localGun != null ? WeaponInventoryPolicy.ToNetworkSlot(localGun.currentSlotIndex) : (byte)1;
                var variation = NativeWeapon.CurrentVariation(localGun);
                var viewRotation = platformer ? bodyRotation : localPlayer.cc != null && localPlayer.cc.cam != null ? localPlayer.cc.cam.transform.rotation : localPlayer.transform.rotation;
                DescribeHeldWeapon();
                // The first-person viewmodel animator is not the V1 body locomotion
                // animator. Do not force its idle state onto remote body controllers.
                using (PerformanceTrace.Measure(PerformanceStage.Transport)) network.Update(Time.unscaledDeltaTime, playerPosition, playerRotation, velocity, movementFlags, slot, variation, localPlayer.hp, viewRotation, heldWeaponName, heldWeaponMask, true, 0, 0f, heldWeaponAlternate);
            }
            else
            {
                UpdateAppearanceConfig();
                network.SetLocalAppearance(localPrimaryColor, localSecondaryColor, localLightColor, localGlowIntensity);
                using (PerformanceTrace.Measure(PerformanceStage.Transport)) network.Update(Time.unscaledDeltaTime, Vector3.zero, Quaternion.identity, Vector3.zero, 0, 1, 0, 100,
                    Quaternion.identity, string.Empty, 0, false);
            }
            UpdatePartyRestart();
            CompleteDeferredCoopInput();
            if (partyRestartInProgress)
            {
                SetLoadingOverlayInputState(true);
                EnforceMultiplayerPanelInputStatePatch.Apply(GameStateManager.Instance);
                UpdateNativeReadiness();
                return;
            }
            ApplyLocalPositionCorrection();
            SceneLoadPatch.Update();
            LevelExitCoordinator.Update(this);
            if (frameSteps == null) frameSteps = BuildFrameSteps();
            for (int i = 0; i < frameSteps.Length; i++) frameSteps[i].Run(reportFrameStep);
            if (loadingOverlayInputActive && Input.GetKeyDown(KeyCode.Escape)) ExitReadinessScreen();
            if (Input.GetKeyDown(menuKeyConfig.Value)) ToggleMenuPanel();
            if (showPanel || loadingOverlayInputActive)
            {
                EnforceMultiplayerPanelInputStatePatch.Apply(GameStateManager.Instance);
            }
            EnsureMainMenuButton();
        }

        // Name, variant and carried weapons of the local player. Read again when
        // the weapon in hand changes and once a second for pickups, not per frame.
        private GameObject heldWeapon;
        private string heldWeaponName = string.Empty;
        private bool heldWeaponAlternate;
        private ulong heldWeaponMask;
        private float nextWeaponMask;
        private void DescribeHeldWeapon()
        {
            var weapon = localGun != null ? localGun.currentWeapon : null;
            if (!network.IsRunning) { heldWeapon = null; return; }
            if (weapon != heldWeapon || weapon == null)
            {
                heldWeapon = weapon; nextWeaponMask = 0f;
                heldWeaponName = weapon != null ? weapon.name : string.Empty;
                heldWeaponAlternate = weapon != null && weapon.TryGetComponent<WeaponIdentifier>(out var identity) && identity.alternateVersion;
            }
            if (Time.unscaledTime < nextWeaponMask) return;
            nextWeaponMask = Time.unscaledTime + .5f;
            heldWeaponMask = NativeWeapon.InventoryMask(localGun);
        }

        private FrameStep[] frameSteps;
        private Action<string> reportFrameStep;
        // Order matters: discovery first, then authority (arenas, enemies), then the
        // world, then what reacts to it.
        private FrameStep[] BuildFrameSteps()
        {
            reportFrameStep = message => Logger.LogError(message);
            FrameStep Step(string name, PerformanceStage stage, Action run) => new FrameStep(name, stage, run);
            return new[]
            {
                Step("scene index", PerformanceStage.SceneIndex, () => { if (network.IsConnected && network.Players.Count > 1) SceneIndex.Tick(); }),
                Step("asset catalog", PerformanceStage.World, () => { if (network.IsConnected) AssetCatalog.Tick(); }),
                Step("waves", PerformanceStage.Arenas, () => WaveIntegrityVerifier.Update(this)),
                Step("arenas", PerformanceStage.Arenas, ArenaIntegrityMonitor.Update),
                Step("resync", PerformanceStage.World, UpdateAutomaticWorldResync),
                Step("readiness", PerformanceStage.Hud, () => { SetLoadingOverlayInputState(SceneLoadPatch.ShowReadinessUi); UpdateNativeReadiness(); }),
                Step("remote players", PerformanceStage.RemotePlayers, SyncRemotePlayers),
                Step("enemies", PerformanceStage.Enemies, () => enemySync.Update(network, Time.unscaledDeltaTime)),
                Step("enemy melee", PerformanceStage.Enemies, () => EnemyMeleeSync.Update(network)),
                Step("diagnostics", PerformanceStage.World, ReportSyncDiagnostics),
                Step("enemy projectiles", PerformanceStage.Projectiles, () => enemyProjectileSync.Update(network, Time.unscaledDeltaTime)),
                Step("enemy explosions", PerformanceStage.Projectiles, () => enemyExplosionSync.Update(network)),
                Step("attack effects", PerformanceStage.Projectiles, FraudAttackSync.Update),
                Step("player projectiles", PerformanceStage.Projectiles, PlayerProjectileSync.Update),
                Step("sprayed projectiles", PerformanceStage.Projectiles, SprayProjectileSync.Update),
                Step("enemy nails", PerformanceStage.Projectiles, EnemyNailSync.Update),
                Step("fire", PerformanceStage.Projectiles, FireSync.Update),
                Step("minigames", PerformanceStage.World, MinigameSync.Update),
                Step("splashes", PerformanceStage.World, PlayerSplashes.Update),
                Step("doors", PerformanceStage.Doors, () => doorStateSync.Update(network, Time.unscaledDeltaTime)),
                Step("breakables", PerformanceStage.WorldObjects, () => worldObjectSync.Update(network, Time.unscaledDeltaTime)),
                Step("scene objects", PerformanceStage.SceneObjects, () => sceneObjectStateSync.Update(network)),
                Step("out of world", PerformanceStage.World, OutOfWorldGuard.Update),
                Step("items", PerformanceStage.Items, () => ItemSync.Update(network)),
                Step("progression", PerformanceStage.World, LevelProgressionCoordinator.Update),
                Step("mechanisms", PerformanceStage.Mechanisms, () => NativeMechanisms.Update(network)),
                Step("fraud TV", PerformanceStage.World, FraudTvPassage.Update),
                Step("trams", PerformanceStage.World, TramSync.Update),
                Step("puzzles", PerformanceStage.World, SharedPuzzleSync.Update),
                Step("blood fillers", PerformanceStage.World, BloodFillerSync.Update),
                Step("coin mechanisms", PerformanceStage.World, CoinMechanismSync.Update),
                Step("prime attacks", PerformanceStage.World, PrimeAttackEffectSync.Update),
                Step("shockwaves", PerformanceStage.World, PhysicalShockwaveSync.Update),
                Step("world mechanisms", PerformanceStage.World, WorldMechanismSync.Update),
                Step("rooms", PerformanceStage.World, RoomStreaming.Update),
                Step("checkpoints", PerformanceStage.World, CheckpointCoordinator.Update),
                Step("weapon pickups", PerformanceStage.World, () => weaponPickupSync.Update(network)),
                Step("cyber grind", PerformanceStage.World, () => CyberGrindSync.Update(network)),
                Step("V2 chase exit", PerformanceStage.World, V2ChaseExitRelay.Update),
                Step("secret bonuses", PerformanceStage.World, () => { RetrySecretBonusPickups(); RetryClientSecretBonusRequest(); }),
                Step("secret missions", PerformanceStage.World, () => SecretMissionSync.Update(this)),
                Step("damage queue", PerformanceStage.World, FlushPendingDamage),
                Step("vitals queue", PerformanceStage.World, () => FlushLocalVitals(false)),
                Step("spectator", PerformanceStage.World, () => { spectator.Update(localPlayer, network); if (spectator.ConsumeRespawnRequest()) RequestSpectatorRespawn(); }),
                Step("vitals", PerformanceStage.World, ApplyPendingLocalVitals),
                Step("team markers", PerformanceStage.World, UpdateTeamMarkers),
                Step("party wipe", PerformanceStage.World, UpdateTeamWipe),
                Step("join snapshots", PerformanceStage.Transport, PumpWorldResyncs),
                Step("scene state", PerformanceStage.World, BroadcastAuthoritativeSceneState)
            };
        }

        private void ApplyPendingLocalVitals()
        {
            if (network.IsHost || !network.IsConnected || pendingLocalVitals == null || localPlayer == null) return;
            var pending = pendingLocalVitals;
            pendingLocalVitals = null;
            ApplyAuthoritativePlayerVitals(pending);
        }

        private void ReportSyncDiagnostics()
        {
            if (!network.IsConnected || Time.unscaledTime < nextSyncDiagnosticsAt) return;
            nextSyncDiagnosticsAt = Time.unscaledTime + 5f;
            var load = PerformanceTrace.Enabled ? SceneLoadReport.Describe(PerformanceTrace.FixedStepMilliseconds) : null;
            var performance = PerformanceTrace.TakeReport();
            // SceneScan = native FindObjectsByType passes (nested in the stage that
            // asked); SceneIndex replaces them once a level has been walked once.
            if (performance.Length > 0) Logger.LogInfo(performance + " deferredScans=" + SceneQuery.TakeDeferredScans());
            if (load != null) Logger.LogInfo(load);
            Logger.LogInfo(enemySync.GetDiagnostics() + " " + worldObjectSync.Diagnostics + " " + sceneObjectStateSync.Diagnostics + " " + RoomStreaming.Diagnostics + " " + ItemSync.Diagnostics + " " + EnemyMeleeSync.Diagnostics + ", " + ArenaIntegrityMonitor.Diagnostics + ", outgoingHits=" + pendingDamage.Count + ", " + DamageRequestAuthority.TakeDiagnostics() + ", " + ReplicationManifest.Summary());
        }

        private void ToggleMenuPanel()
        {
            SetPanelVisible(!showPanel);
            Logger.LogInfo(showPanel ? "Bloodlink panel opened." : "Bloodlink panel closed.");
        }

        private void SetPanelVisible(bool visible)
        {
            bool closing=showPanel&&!visible;
            if (!visible) voiceRebinding = chatRebinding = false;
            if(closing)bloodlinkEscapeConsumedFrame=Time.frameCount;
            if(visible&&chatTyping){CloseChatInput();chatDraft="";}
            if (visible && !showPanel)
            {
                previousCursorLockState = loadingOverlayInputActive && overlayCursorCaptured ? overlayPreviousCursorLockState : Cursor.lockState;
                previousCursorVisible = loadingOverlayInputActive && overlayCursorCaptured ? overlayPreviousCursorVisible : Cursor.visible;
                panelCursorCaptured = true;
                var currentStateManager = GameStateManager.Instance;
                if (currentStateManager != null)
                {
                    previousPlayerInputLocked = loadingOverlayInputActive && overlayStateCaptured ? overlayPreviousPlayerInputLocked : currentStateManager.PlayerInputLocked;
                    previousCameraLocked = loadingOverlayInputActive && overlayStateCaptured ? overlayPreviousCameraLocked : currentStateManager.CameraLocked;
                    previousGameCursorLocked = loadingOverlayInputActive && overlayStateCaptured ? overlayPreviousGameCursorLocked : currentStateManager.CursorLocked;
                    panelStateCaptured = true;
                }
            }
            showPanel = visible;
            SetNativeTerminalVisible(visible);
            var gameStateManager = GameStateManager.Instance;
            // Bloodlink input ownership is expressed by the getter patches and
            // action maps. Never register a native pause/lock state for this panel.
            if (!visible && gameStateManager != null && gameStateManager.IsStateActive(MultiplayerPanelStateKey))
                gameStateManager.PopState(MultiplayerPanelStateKey);
            if (visible)
            {
                EnforceMultiplayerPanelInputStatePatch.Apply(gameStateManager);
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else if (panelCursorCaptured)
            {
                if (panelStateCaptured && gameStateManager != null)
                    EnforceMultiplayerPanelInputStatePatch.Restore(gameStateManager, previousPlayerInputLocked,
                        previousCameraLocked, previousGameCursorLocked);
                Cursor.lockState = loadingOverlayInputActive ? CursorLockMode.None : previousCursorLockState;
                Cursor.visible = loadingOverlayInputActive || previousCursorVisible;
                panelCursorCaptured = false;
                panelStateCaptured = false;
            }
            if(closing)RequestGameplayInputRestore();
        }

        private void SetLoadingOverlayInputState(bool active)
        {
            if (active == loadingOverlayInputActive)
            {
                if (active) EnforceMultiplayerPanelInputStatePatch.Apply(GameStateManager.Instance);
                return;
            }
            var manager = GameStateManager.Instance;
            if (active)
            {
                overlayPreviousCursorLockState = showPanel && panelCursorCaptured ? previousCursorLockState : Cursor.lockState;
                overlayPreviousCursorVisible = showPanel && panelCursorCaptured ? previousCursorVisible : Cursor.visible;
                overlayCursorCaptured = true;
                if (manager != null)
                {
                    overlayPreviousPlayerInputLocked = showPanel && panelStateCaptured ? previousPlayerInputLocked : manager.PlayerInputLocked;
                    overlayPreviousCameraLocked = showPanel && panelStateCaptured ? previousCameraLocked : manager.CameraLocked;
                    overlayPreviousGameCursorLocked = showPanel && panelStateCaptured ? previousGameCursorLocked : manager.CursorLocked;
                    overlayStateCaptured = true;
                }
                loadingOverlayInputActive = true;
                EnforceMultiplayerPanelInputStatePatch.Apply(manager);
                return;
            }

            loadingOverlayInputActive = false;
            bloodlinkEscapeConsumedFrame=Time.frameCount;
            RequestGameplayInputRestore();
            if (manager != null && manager.IsStateActive(LevelOverlayStateKey)) manager.PopState(LevelOverlayStateKey);
            if (overlayStateCaptured && manager != null)
                EnforceMultiplayerPanelInputStatePatch.Restore(manager, overlayPreviousPlayerInputLocked,
                    overlayPreviousCameraLocked, overlayPreviousGameCursorLocked);
            if (overlayCursorCaptured)
            {
                if (showPanel)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
                else
                {
                    Cursor.lockState = overlayPreviousCursorLockState;
                    Cursor.visible = overlayPreviousCursorVisible;
                }
            }
            overlayCursorCaptured = false;
            overlayStateCaptured = false;
        }

        private void EnsureMainMenuButton()
        {
            if (Time.unscaledTime < nextMainMenuAttachAttempt) return;
            nextMainMenuAttachAttempt = Time.unscaledTime + 0.5f;
            var sceneName = SceneManager.GetActiveScene().name;
            var options = MonoSingleton<OptionsManager>.Instance;
            var optionsMenu = options != null && options.mainMenu;
            if (!optionsMenu && sceneName.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) < 0 &&
                !string.Equals(sceneName, "Bootstrap", StringComparison.OrdinalIgnoreCase))
            {
                mainMenuVisible = false;
                return;
            }
            var menu = FindObjectOfType<MainMenuAgony>();
            mainMenuVisible = menu != null || optionsMenu ||
                string.Equals(sceneName, "Main Menu", StringComparison.OrdinalIgnoreCase);
            if (!loggedMenuProbe)
            {
                loggedMenuProbe = true;
                Logger.LogInfo("Menu probe: scene='" + sceneName + "', MainMenuAgony=" + (menu != null) +
                    ", options.mainMenu=" + optionsMenu + ".");
            }
            if (!mainMenuVisible || menu == null) return;
            if (menu.GetComponent<MainMenuMultiplayerButton>() != null) return;
            menu.gameObject.AddComponent<MainMenuMultiplayerButton>();
        }

        private void LateUpdate()
        {
            if (replayActive || replayLoading) { UpdateReplay(); UpdateNativeInfoHud(); UpdateOverlayHud(); HideChat(); return; }
            RepairGameplayInputAfterMenu();
            spectator.LateUpdate(localPlayer, network);
            enemySync.LateUpdatePresentation(network);
            SpawnedSoundSync.Flush();
            using (PerformanceTrace.Measure(PerformanceStage.Replay)) UpdateReplay();
            TickCinemaCamera();
            using (PerformanceTrace.Measure(PerformanceStage.Hud)) { UpdateNativeInfoHud(); UpdateOverlayHud(); UpdateChatHud(); }
            PerformanceTrace.FrameEnds();
        }

        internal bool TryGetSpectatorPose(uint playerId, out Vector3 position)
        {
            RemotePlayerVisual visual;
            if (remoteViews.TryGetValue(playerId, out visual) && visual != null) { position = visual.transform.position; return true; }
            PlayerSnapshot snapshot;
            position = network.Players.TryGetValue(playerId, out snapshot) ? snapshot.Position : Vector3.zero;
            return snapshot != null;
        }

        private void OnLocalPositionReconciled(PlayerSnapshot authoritative, Vector3 correction)
        {
            if (network.IsHost || authoritative == null || !network.SceneSnapshotSyncReady || PlatformerSync.Active) return;
            // A portal/scripted teleport just moved the local player. Snapshots
            // captured before the traversal still describe the old room; do not
            // pull the player back through the doorway while the claim catches up.
            if (NativeTraversalAuthority.LocalTraversalActive) { pendingLocalPositionCorrection = Vector3.zero; return; }
            if (!PlayerPositionCorrectionPolicy.ShouldCorrect(correction.sqrMagnitude)) return;
            var accumulated = correction;
            var maximumSquared = NetworkService.MaximumLocalPositionCorrection * NetworkService.MaximumLocalPositionCorrection;
            if (float.IsNaN(accumulated.sqrMagnitude) || float.IsInfinity(accumulated.sqrMagnitude) ||
                accumulated.sqrMagnitude > maximumSquared)
            {
                pendingLocalPositionCorrection = Vector3.zero;
                return;
            }
            pendingLocalPositionCorrection = accumulated;
        }

        internal void SetSceneSnapshotSyncReady(bool ready)
        {
            pendingLocalPositionCorrection = Vector3.zero;
            network.SetSceneSnapshotSyncReady(ready);
        }

        private void ApplyLocalPositionCorrection()
        {
            if (network.IsHost || localPlayer == null) return;
            if (!network.SceneSnapshotSyncReady)
            {
                pendingLocalPositionCorrection = Vector3.zero;
                return;
            }
            if (pendingLocalPositionCorrection.sqrMagnitude < 0.0001f) return;
            var correction = pendingLocalPositionCorrection;
            var maxCorrection = NetworkService.MaximumLocalPositionCorrection;
            if (float.IsNaN(correction.sqrMagnitude) || float.IsInfinity(correction.sqrMagnitude) ||
                correction.sqrMagnitude > maxCorrection * maxCorrection)
            {
                pendingLocalPositionCorrection = Vector3.zero;
                return;
            }
            correction = Vector3.ClampMagnitude(correction, PlayerPositionCorrectionPolicy.MaximumStep(Time.unscaledDeltaTime));
            pendingLocalPositionCorrection -= correction;
            if (localPlayer.rb != null) localPlayer.rb.position += correction;
            else localPlayer.transform.position += correction;
            network.RecordAppliedPositionCorrection(correction);
        }

        private void UpdateTeamWipe()
        {
            if (!network.IsHost || !network.IsConnected || localPlayer == null || !localPlayer.dead || partyRestartInProgress || partyReloadFromStart)
            { teamWipeTimer = 0f; return; }
            int alive = network.Players.Values.Count(player => player == null || (player.Health > 0 && (player.MovementFlags & 4) == 0));
            bool fresh = network.Players.Keys.All(id => id == network.LocalPlayerId || network.HasFreshPlayerSnapshot(id, 3f));
            if (!CoopDeathPolicy.CanTeamWipe(SelectedGameMode, network.Players.Count, alive, fresh,
                SceneLoadPatch.IsTransitionInProgress || !network.SceneSnapshotSyncReady || !string.IsNullOrEmpty(SceneHelper.PendingScene) || LevelExitCoordinator.IsExiting))
            { teamWipeTimer = 0f; return; }
            teamWipeTimer += Time.unscaledDeltaTime;
            if (teamWipeTimer >= 1f && !restartRequested && !string.IsNullOrEmpty(SceneHelper.CurrentScene))
            { restartRequested = true; try { BeginNormalPartyRestart(); } catch (Exception error) { FailPartyRestart(error.Message); } }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single && network.IsConnected) AssetCatalog.BeginLevel();
            if (mode == LoadSceneMode.Single)
            {
                CyberGrindSync.Reset(); EndCinemaCamera();
                cheatNoclip.Clear(); cheatFly.Clear(); localNoclipCheat = localFlyCheat = false;
                if (cheatGod.Count > 0) MarkSlashCheated();
                ResetSharedWorld();
            }
            SceneObjectIdentity.PrimeScene(scene);
            weaponPickupSync.CaptureScene();
            if (mode == LoadSceneMode.Single)
                SceneLoadPatch.OnSceneLoaded(SceneHelper.CurrentScene ?? scene.name);
            SessionDifficultyOverride.ApplyToLoadedPlayers();
            pendingLocalVitals = null;
            if (scene.name == "DontDestroyOnLoad" || (scene.name == lastSceneName && mode != LoadSceneMode.Single)) return;
            if (mode != LoadSceneMode.Single) return;
            MuseumChessSession.Reset();
            EncounterRecovery.Reset();
            LevelExitCoordinator.Reset();
            WaveIntegrityVerifier.Reset();
            SceneChangeAuthority.Reset();
            automaticWorldResyncStarted = false;
            automaticResyncsRemaining = 0;
            ClearNextDestination();
            hasLastSafePlayerPosition = false;
            lastSafeSceneName = null;
            fallRecoveryStartedAt = -1f;
            if (network.IsConnected) TriggerGlitchEffect(0.28f);
            worldObjectSync.Reset();
            sceneObjectStateSync.OnSceneChanged();
            ItemSync.Reset();
            NativeMechanisms.Reset();
            LevelProgressionCoordinator.OnSceneChanged();
            pendingSceneVitalsReset = network.IsHost && network.IsConnected;
            lastSceneName = scene.name;
            hasPreviousNetworkPlayerPosition = false;
            previousNetworkPlayerPositionAt = 0f;
            if (network.IsHost && network.IsConnected)
                status = "Hosting " + scene.name + ". Waiting for players.";
            CheckpointCoordinator.OnSceneLoaded(SceneHelper.CurrentScene ?? scene.name);
            teamWipeTimer = 0f;
            restartRequested = false;
            enemySync.ResetForLevel();
            EnemyMeleeSync.Reset();
            enemyProjectileSync.Reset();
            doorStateSync.ResetForScene();
            collectedSecretBonuses.Clear();
            pendingSecretBonusRelays.Clear();
            pendingClientSecretBonus = null; pendingClientSecretBonusKey = "";
            SecretMissionSync.Reset();
            playerVisualTemplate = null;
            nextPlayerVisualTemplateSearchAt = 0f;
            ClearRemotePlayers();
            Logger.LogInfo("Level state cleared after loading " + scene.name + " (" + mode + ").");
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (showPanel && scene.handle == terminalMenuSceneHandle) SetPanelVisible(false);
            if (!network.IsConnected || scene.name == "DontDestroyOnLoad") return;
            TriggerGlitchEffect(0.28f);
            // Keep the last valid room anchor through unload callbacks. A streamed
            // room can disappear while the player is still in the same level;
            // OnSceneLoaded resets this anchor for an actual Single level change.
        }

        private void UpdateFallRecovery()
        {
            if (HasSlashTraversal(network.LocalPlayerId) || PlatformerSync.Active) { fallRecoveryStartedAt = -1f; return; }
            if (!network.IsConnected || localPlayer == null || !EncounterRecoveryPolicy.CanRecover(!localPlayer.dead,
                localPlayer.levelOver, LevelExitCoordinator.IsExiting, SceneLoadPatch.IsTransitionInProgress,
                network.SceneSnapshotSyncReady) || !string.IsNullOrEmpty(SceneHelper.PendingScene))
            {
                fallRecoveryStartedAt = -1f;
                return;
            }

            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || scene.name == "Main Menu" || scene.name == "DontDestroyOnLoad") return;
            var position = localPlayer.transform.position;
            if (!IsFinite(position)) return;
            if (!string.Equals(lastSafeSceneName, scene.name, StringComparison.Ordinal))
            {
                hasLastSafePlayerPosition = false;
                lastSafeSceneName = scene.name;
                fallRecoveryStartedAt = -1f;
            }

            if (NativeTraversalAuthority.LocalTraversalActive || NativeTraversalAuthority.ApproachingExit(position) ||
                EncounterRecovery.IsScriptedV2Traversal())
            { fallRecoveryStartedAt = -1f; return; }
            var outsideEncounter = EncounterRecovery.IsOutsideEncounter;
            if (outsideEncounter)
            {
                if (fallRecoveryStartedAt < 0f) fallRecoveryStartedAt = Time.unscaledTime;
                if (Time.unscaledTime - fallRecoveryStartedAt < 0.75f) return;
                Vector3 arenaSpawn;
                if (EncounterRecovery.TryGetSpawn(this, out arenaSpawn))
                {
                    EncounterRecovery.NoteLocalRecovery(this);
                    RecoverLocalPlayer(arenaSpawn, localPlayer.transform.rotation, "left the active encounter");
                    return;
                }
            }
            var grounded = localPlayer.gc != null && localPlayer.gc.onGround;
            if (grounded)
            {
                if (!outsideEncounter)
                {
                    lastSafePlayerPosition = position;
                    lastSafePlayerRotation = localPlayer.transform.rotation;
                    lastSafePlayerAt = Time.unscaledTime;
                    hasLastSafePlayerPosition = true;
                }
                fallRecoveryStartedAt = -1f;
                return;
            }
            if (!hasLastSafePlayerPosition) return;

            var displacement = position - lastSafePlayerPosition;
            var belowSafeRoom = position.y < lastSafePlayerPosition.y - 24f;
            var outOfBoundsLaunch = displacement.sqrMagnitude > 150f * 150f;
            if (!belowSafeRoom && !outOfBoundsLaunch)
            {
                fallRecoveryStartedAt = -1f;
                return;
            }

            // Long drops and launch pads are normal level traversal. Recover only
            // when no playable floor remains below, rather than from distance alone.
            foreach (var hit in Physics.RaycastAll(position + Vector3.up * 0.2f, Vector3.down, 250f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (IsRecoveryFloor(hit)) { fallRecoveryStartedAt = -1f; return; }

            if (fallRecoveryStartedAt < 0f) fallRecoveryStartedAt = Time.unscaledTime;
            var fallingFast = localPlayer.rb == null || localPlayer.rb.velocity.y < -3f;
            if (!outOfBoundsLaunch && (!fallingFast || Time.unscaledTime - fallRecoveryStartedAt < 0.18f)) return;
            // A long whiplash/dash or a Fraud portal hop over a void is >150 m with
            // no floor for a moment. Recovering on the first such frame pulled the
            // player back mid-traversal; require the void to persist.
            if (outOfBoundsLaunch && !belowSafeRoom && Time.unscaledTime - fallRecoveryStartedAt < 0.75f) return;

            var destination = lastSafePlayerPosition;
            var rotation = lastSafePlayerRotation;
            Vector3 encounterSpawn;
            if (outsideEncounter && EncounterRecovery.TryGetSpawn(this, out encounterSpawn)) destination = encounterSpawn;
            if (!outsideEncounter && Time.unscaledTime - lastSafePlayerAt > 45f)
            {
                var checkpoint = CheckpointCoordinator.GetCurrentCheckpoint(SceneHelper.CurrentScene);
                if (checkpoint != null)
                {
                    destination = checkpoint.transform.position + Vector3.up * 1.25f;
                    rotation = checkpoint.transform.rotation;
                }
            }
            RecoverLocalPlayer(destination, rotation, "fell outside the active room");
        }

        private static bool IsFinite(Vector3 position)
        {
            return !float.IsNaN(position.x) && !float.IsInfinity(position.x) &&
                !float.IsNaN(position.y) && !float.IsInfinity(position.y) &&
                !float.IsNaN(position.z) && !float.IsInfinity(position.z);
        }

        private void RecoverLocalPlayer(Vector3 position, Quaternion rotation, string reason)
        {
            if (localPlayer == null || !IsFinite(position)) return;
            Vector3 standing;
            if (!TryFindStandingPosition(position, out standing) && !EncounterRecovery.TryGetSpawn(this, out standing))
            {
                var found = false;
                foreach (var teammate in network.Players.Values)
                {
                    if (teammate.PlayerId == network.LocalPlayerId || (teammate.MovementFlags & 4) != 0 ||
                        !network.HasFreshPlayerSnapshot(teammate.PlayerId, 2f)) continue;
                    if (TryFindStandingPosition(teammate.Position + Vector3.right * 2f, out standing)) { found = true; break; }
                }
                if (!found) return;
            }
            position = standing;
            if (network.IsHost) network.AllowPlayerReposition(network.LocalPlayerId);
            network.ResetLocalPrediction();
            if (localPlayer.rb != null)
            {
                localPlayer.rb.velocity = Vector3.zero;
                localPlayer.rb.angularVelocity = Vector3.zero;
                localPlayer.rb.position = position;
                localPlayer.rb.rotation = rotation;
                localPlayer.rb.WakeUp();
            }
            localPlayer.transform.SetPositionAndRotation(position, rotation);
            previousNetworkPlayerPosition = position;
            previousNetworkPlayerPositionAt = Time.unscaledTime;
            hasPreviousNetworkPlayerPosition = true;
            pendingLocalPositionCorrection = Vector3.zero;
            lastSafePlayerPosition = position;
            lastSafePlayerRotation = rotation;
            lastSafePlayerAt = Time.unscaledTime;
            hasLastSafePlayerPosition = true;
            lastSafeSceneName = SceneManager.GetActiveScene().name;
            fallRecoveryStartedAt = -1f;
            TriggerGlitchEffect(0.24f);
            Logger.LogInfo("Recovered local player to the last safe room position: " + reason + ".");
        }

        private void TriggerGlitchEffect(float duration)
        {
            glitchEffectUntil = Mathf.Max(glitchEffectUntil, Time.unscaledTime + Mathf.Clamp(duration, 0.05f, 0.8f));
            unchecked { glitchEffectSeed = glitchEffectSeed * 1664525u + 1013904223u; }
        }

        internal void RelocateLocalPlayerIntoArena(ActivateArena arena)
        {
            if (!network.IsConnected || arena == null) return;
            EncounterRecovery.Capture(arena, this);
            EncounterRecovery.VerifyLocalPlayer(this);
        }

        internal void RecoverToEncounterPosition(Vector3 destination)
        {
            if (localPlayer == null || localPlayer.dead || localPlayer.levelOver || LevelExitCoordinator.IsExiting ||
                !network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress) return;
            if (!TryFindStandingPosition(destination, out var verified)) return;
            AddSystemChat("encounter-recovery", "Teleporting to a safe position inside the active room.", "Teleportando para um ponto seguro dentro da sala ativa.");
            RecoverLocalPlayer(verified, Quaternion.Euler(0f, localPlayer.transform.eulerAngles.y, 0f), "outside a locked encounter");
        }

        internal void NotifyNativeTraversal()
        {
            PrepareLevelExitPosition();
            hasLastSafePlayerPosition = false;
            fallRecoveryStartedAt = -1f;
            if (network.IsHost) network.AllowPlayerReposition(network.LocalPlayerId);
        }

        internal void PrepareLevelExitPosition()
        {
            pendingLocalPositionCorrection = Vector3.zero;
            hasPreviousNetworkPlayerPosition = false;
            network.ResetLocalPrediction();
        }

        private static bool IsRecoveryFloor(RaycastHit hit)
        {
            return hit.collider != null && hit.normal.y >= 0.55f &&
                hit.collider.GetComponentInParent<NewMovement>() == null &&
                hit.collider.GetComponentInParent<EnemyIdentifier>() == null &&
                hit.collider.GetComponentInParent<RemotePlayerVisual>() == null &&
                hit.collider.GetComponentInParent<Door>() == null;
        }

        internal bool TryFindStandingPosition(Vector3 near, out Vector3 destination)
        {
            destination = near;
            if (localPlayer == null || !IsFinite(near)) return false;
            var capsule = localPlayer.GetComponent<CapsuleCollider>();
            var height = capsule != null ? Mathf.Max(1f, capsule.height * Mathf.Abs(capsule.transform.lossyScale.y)) : 2.5f;
            var radius = capsule != null ? Mathf.Clamp(capsule.radius * Mathf.Abs(capsule.transform.lossyScale.x), 0.15f, 0.8f) : 0.4f;
            height = Mathf.Max(height, radius * 2f);
            var hits = Physics.RaycastAll(near + Vector3.up * 0.3f, Vector3.down, 8f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                if (!IsRecoveryFloor(hit) || hit.point.y > near.y - height * 0.25f) continue;
                var center = hit.point + Vector3.up * (height * 0.5f + 0.08f);
                var extent = Mathf.Max(0f, height * 0.5f - radius);
                var blocked = false;
                foreach (var obstacle in Physics.OverlapCapsule(center - Vector3.up * extent, center + Vector3.up * extent,
                    radius * 0.9f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (obstacle == null || obstacle.GetComponentInParent<NewMovement>() == localPlayer ||
                        obstacle.GetComponentInParent<EnemyIdentifier>() != null || obstacle.GetComponentInParent<RemotePlayerVisual>() != null) continue;
                    blocked = true; break;
                }
                if (blocked) continue;
                var offset = capsule != null ? capsule.transform.TransformVector(capsule.center) : Vector3.zero;
                destination = center - offset;
                return true;
            }
            return false;
        }

        private readonly Dictionary<uint, RemotePlayerTargetProxy> remoteEnemyTargets = new Dictionary<uint, RemotePlayerTargetProxy>();
        private void SyncRemoteEnemyTargets()
        {
            if (!network.IsHost) return;
            foreach (var state in network.Players.Values)
            {
                if (state == null || state.PlayerId == network.LocalPlayerId) continue;
                if (!remoteEnemyTargets.TryGetValue(state.PlayerId, out var proxy) || proxy == null)
                {
                    var target = new GameObject("Bloodlink Enemy Target " + state.PlayerId);
                    proxy = target.AddComponent<RemotePlayerTargetProxy>();
                    remoteEnemyTargets[state.PlayerId] = proxy;
                }
                proxy.SetState(state, network.HasFreshPlayerSnapshot(state.PlayerId, .75f));
            }
            removedRemotePlayerIds.Clear();
            foreach (var pair in remoteEnemyTargets)
                if (!network.Players.ContainsKey(pair.Key)) removedRemotePlayerIds.Add(pair.Key);
            foreach (var id in removedRemotePlayerIds)
            {
                var proxy = remoteEnemyTargets[id];
                if (proxy != null) { proxy.gameObject.SetActive(false); Destroy(proxy.gameObject); }
                remoteEnemyTargets.Remove(id);
            }
        }
        private void SyncRemotePlayers()
        {
            if (localPlayer == null || !network.IsConnected || network.Players.Count <= 1)
            {
                if (remoteViews.Count != 0 || pendingRemoteAnimations.Count != 0 || remoteEnemyTargets.Count != 0) ClearRemotePlayers();
                return;
            }
            SyncRemoteEnemyTargets();
            bool needsTemplate = false;
            foreach (var player in network.Players.Values)
                if (player != null && player.PlayerId != network.LocalPlayerId &&
                    (!remoteViews.TryGetValue(player.PlayerId, out var view) || view == null)) { needsTemplate = true; break; }
            PlayerAnimations template = null;
            if (needsTemplate)
            {
                if (playerVisualTemplate == null && Time.unscaledTime >= nextPlayerVisualTemplateSearchAt)
                {
                    playerVisualTemplate = FindObjectOfType<PlayerAnimations>();
                    nextPlayerVisualTemplateSearchAt = Time.unscaledTime + .5f;
                }
                if (playerVisualTemplate != null)
                {
                    if (IsUsablePlayerVisualTemplate(playerVisualTemplate)) template = playerVisualTemplate;
                    else { playerVisualTemplate = null; nextPlayerVisualTemplateSearchAt = Time.unscaledTime + .5f; }
                }
            }
            presentRemotePlayers.Clear();
            foreach (var state in network.Players.Values)
            {
                if (state == null) continue;
                if (state.PlayerId == network.LocalPlayerId) continue;
                presentRemotePlayers.Add(state.PlayerId);
                RemotePlayerVisual visual;
                if (remoteViews.TryGetValue(state.PlayerId, out visual) && visual == null)
                {
                    remoteViews.Remove(state.PlayerId);
                    visual = null;
                }
                if (visual == null)
                {
                    if (template == null) continue;
                    try
                    {
                        visual = RemotePlayerVisual.Create(template, localPlayer.transform, state.PlayerId, state.PlayerName);
                        if (visual == null || !visual.HasRenderableModel)
                        {
                            if (visual != null) Destroy(visual.gameObject);
                            visual = null;
                            playerVisualTemplate = null;
                            nextPlayerVisualTemplateSearchAt = Time.unscaledTime + 0.5f;
                            continue;
                        }
                        remoteViews.Add(state.PlayerId, visual);
                    }
                    catch (Exception ex)
                    {
                        var partial = GameObject.Find("Bloodlink Remote Player " + state.PlayerId);
                        if (partial != null) Destroy(partial);
                        playerVisualTemplate = null;
                        nextPlayerVisualTemplateSearchAt = Time.unscaledTime + 0.5f;
                        if (Time.unscaledTime >= nextRemoteVisualWarningAt)
                        {
                            nextRemoteVisualWarningAt = Time.unscaledTime + 5f;
                            Logger.LogWarning("Remote V1 visual creation will retry after the model finishes loading: " + ex);
                        }
                        continue;
                    }
                }
                try { visual.Push(state); }
                catch (Exception ex)
                {
                    Destroy(visual.gameObject);
                    remoteViews.Remove(state.PlayerId);
                    playerVisualTemplate = null;
                    nextPlayerVisualTemplateSearchAt = Time.unscaledTime + 0.5f;
                    if (Time.unscaledTime >= nextRemoteVisualWarningAt)
                    {
                        nextRemoteVisualWarningAt = Time.unscaledTime + 5f;
                        Logger.LogWarning("Remote V1 visual update will retry after the model finishes loading: " + ex);
                    }
                    continue;
                }
                Queue<PlayerAnimationEvent> queuedAnimations;
                if (pendingRemoteAnimations.TryGetValue(state.PlayerId, out queuedAnimations))
                {
                    while (queuedAnimations.Count > 0) visual.PlayPlayerAnimation(queuedAnimations.Dequeue());
                    pendingRemoteAnimations.Remove(state.PlayerId);
                }
            }
            removedRemotePlayerIds.Clear();
            foreach (var pair in remoteViews)
                if (!presentRemotePlayers.Contains(pair.Key)) removedRemotePlayerIds.Add(pair.Key);
            foreach (var id in removedRemotePlayerIds)
            {
                if (remoteViews[id] != null) Destroy(remoteViews[id].gameObject);
                remoteViews.Remove(id);
            }
        }

        private void ClearRemotePlayers()
        {
            foreach (var view in remoteViews.Values)
                if (view != null) Destroy(view.gameObject);
            remoteViews.Clear();
            foreach (var proxy in remoteEnemyTargets.Values)
                if (proxy != null) { proxy.gameObject.SetActive(false); Destroy(proxy.gameObject); }
            remoteEnemyTargets.Clear();
            pendingRemoteAnimations.Clear();
        }

        private static bool IsUsablePlayerVisualTemplate(PlayerAnimations template)
        {
            if (template == null || !template.gameObject.activeInHierarchy) return false;
            var renderers = template.GetComponentsInChildren<Renderer>(true);
            var hasGeometry = false;
            for (var i = 0; i < renderers.Length && !hasGeometry; i++)
            {
                if (renderers[i] == null) continue;
                var skinned = renderers[i] as SkinnedMeshRenderer;
                if (skinned != null) hasGeometry = skinned.sharedMesh != null;
                else
                {
                    var filter = renderers[i].GetComponent<MeshFilter>();
                    hasGeometry = filter != null && filter.sharedMesh != null;
                }
            }
            return hasGeometry && template.GetComponentsInChildren<Animator>(true).Length > 0;
        }

        internal void BeginAutomaticWorldResync()
        {
            if (network.IsHost || !network.IsConnected || automaticWorldResyncStarted) return;
            automaticWorldResyncStarted = true;
            automaticResyncsRemaining = 3;
            nextAutomaticResyncAt = Time.unscaledTime + 0.75f;
        }

        // A client respawn restores the checkpoint's room copies: scripted state the
        // host changed after that checkpoint (4-4's broken wall after the V2 escape,
        // opened doors, fired activators) reverts locally and the host has nothing
        // new to send. Ask for the full world state once the rooms have settled.
        // Each full resync makes the host serialize the whole world in one frame
        // (150-280 ms Transport spikes on the host in 8-1, where room resets that were
        // not this client's respawn triggered nine requests). Only this client's own
        // respawn reverts its rooms to the checkpoint copy; ask once, after it.
        private float lastLocalRespawnAt = -100f;
        private void ScheduleCheckpointWorldResyncAfterRespawn()
        {
            // The native checkpoint restore may run before or after this point.
            automaticResyncsRemaining = Math.Max(automaticResyncsRemaining, 1);
            nextAutomaticResyncAt = Math.Max(nextAutomaticResyncAt, Time.unscaledTime + 2f);
        }
        internal void ScheduleCheckpointWorldResync()
        {
            if (network.IsHost || !network.IsConnected) return;
            if (Time.unscaledTime - lastLocalRespawnAt > 5f) return;
            automaticResyncsRemaining = Math.Max(automaticResyncsRemaining, 1);
            nextAutomaticResyncAt = Math.Max(nextAutomaticResyncAt, Time.unscaledTime + 1.5f);
        }

        private void UpdateAutomaticWorldResync()
        {
            if (automaticResyncsRemaining <= 0 || network.IsHost || !network.IsConnected ||
                !network.SceneSnapshotSyncReady || Time.unscaledTime < nextAutomaticResyncAt) return;
            if (network.SendToHost(MessageType.ResyncRequest, Array.Empty<byte>()))
            {
                automaticResyncsRemaining--;
                nextAutomaticResyncAt = Time.unscaledTime + 5.25f;
                Logger.LogInfo("Requested an automatic world-state refresh after joining the level (" +
                    automaticResyncsRemaining + " follow-up requests remain).");
            }
            else nextAutomaticResyncAt = Time.unscaledTime + 1f;
        }

        // Only while the native parts are missing (before the main menu has loaded once).
        private void DrawFallbackGui()
        {
            CaptureOverlaySkin();
            if (replayActive || replayLoading) { DrawReplayControls(); return; }
            if (showPanel || SceneLoadPatch.ShowReadinessUi)
            {
                var current = Event.current;
                if (current != null && current.type == EventType.KeyDown && current.keyCode == KeyCode.Escape)
                {
                    current.Use();
                    if (SceneLoadPatch.ShowReadinessUi) ExitReadinessScreen(); else SetPanelVisible(false);
                    return;
                }
                if (NativeTerminalReady) return;
                if (SceneLoadPatch.ShowReadinessUi) DrawLevelLoadingOverlay();
                else GUI.Label(new Rect(Screen.width * 0.5f - 240f, Screen.height * 0.5f - 25f, 480f, 50f), Localize("CARREGANDO CONTROLES NATIVOS DO ULTRAKILL...  [ESC] FECHAR"));
                ConsumePanelInputEvent();
                return;
            }
            if (network.IsRunning) DrawBloodlinkStatusPanel();
        }

        private static void ConsumePanelInputEvent()
        {
            var current = Event.current;
            if (current == null) return;
            switch (current.type)
            {
                case EventType.MouseDown:
                case EventType.MouseUp:
                case EventType.MouseDrag:
                case EventType.MouseMove:
                case EventType.ScrollWheel:
                case EventType.ContextClick:
                case EventType.KeyDown:
                case EventType.KeyUp:
                case EventType.ValidateCommand:
                case EventType.ExecuteCommand:
                    current.Use();
                    break;
            }
        }

        private void UpdateTeamMarkers()
        {
            for (var i = activeTeamMarkers.Count - 1; i >= 0; i--)
                if (Time.unscaledTime >= activeTeamMarkers[i].ExpiresAt) activeTeamMarkers.RemoveAt(i);
            if (!network.IsConnected || showPanel || localPlayer == null || localPlayer.dead ||
                teamMarkerKeyConfig == null || !Input.GetKeyDown(teamMarkerKeyConfig.Value)) return;

            var camera = LocalView;
            if (camera == null) return;
            unchecked { nextTeamMarkerSequence++; }
            if (nextTeamMarkerSequence == 0) nextTeamMarkerSequence = 1;
            var origin = camera.transform.position;
            var direction = camera.transform.forward;
            var kind = (byte)0;
            Vector3 point;
            RaycastHit hit;
            if (Physics.Raycast(origin, direction, out hit, 250f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                point = hit.point;
                if (hit.collider.GetComponentInParent<EnemyIdentifier>() != null) kind = 1;
            }
            else
            {
                point = origin + direction * 60f;
            }
            var payload = TeamMarkerCodec.EncodeRequest(nextTeamMarkerSequence, point, kind);
            if (network.IsHost) HandleTeamMarkerRequest(network.LocalPlayerId, payload);
            else network.SendToHost(MessageType.TeamMarker, payload);
        }

        private void BroadcastAuthoritativeSceneState()
        {
            if (!network.IsHost || !network.IsConnected || network.Players.Count <= 1 ||
                !network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress ||
                Time.unscaledTime < nextSceneStateBroadcastAt) return;
            var sceneName = SceneHelper.CurrentScene;
            var active = SceneManager.GetActiveScene();
            if (!LevelSceneReadinessPolicy.IsFullyLoaded(sceneName, SceneHelper.CurrentScene,
                SceneHelper.PendingScene, active.IsValid(), active.isLoaded)) return;
            nextSceneStateBroadcastAt = Time.unscaledTime + 3f;
            network.BroadcastReliable(MessageType.JoinSessionState,
                JoinSessionStateCodec.Encode(sceneName, (byte)SessionDifficulty));
        }

        private void HandleTeamMarkerRequest(uint senderId, byte[] payload)
        {
            if (!network.IsHost || senderId == 0 ||
                (senderId != network.LocalPlayerId && !network.HasFreshPlayerSnapshot(senderId, 0.5f))) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || player == null || (player.MovementFlags & 4) != 0) return;
            var request = TeamMarkerCodec.DecodeRequest(payload);
            if (!teamMarkerRateLimiter.TryAccept(senderId, Time.unscaledTime) ||
                !teamMarkerSequences.TryAccept(senderId, request.Sequence)) return;
            if ((request.Position - player.Position).sqrMagnitude > 250f * 250f) return;

            var relay = TeamMarkerCodec.EncodeRelay(senderId, request.Sequence, request.Position, request.Kind);
            AddTeamMarker(new TeamMarker { OwnerPlayerId = senderId, Sequence = request.Sequence,
                Position = request.Position, Kind = request.Kind });
            network.BroadcastReliable(MessageType.TeamMarker, relay);
        }

        private void ReceiveTeamMarker(byte[] payload)
        {
            var marker = TeamMarkerCodec.DecodeRelay(payload);
            if (!network.Players.ContainsKey(marker.OwnerPlayerId)) return;
            AddTeamMarker(marker);
        }

        private void AddTeamMarker(TeamMarker marker)
        {
            if (marker == null) return;
            activeTeamMarkers.RemoveAll(item => item.OwnerPlayerId == marker.OwnerPlayerId && item.Sequence == marker.Sequence);
            activeTeamMarkers.Add(new ActiveTeamMarker
            {
                OwnerPlayerId = marker.OwnerPlayerId,
                Sequence = marker.Sequence,
                Position = marker.Position,
                Kind = marker.Kind,
                ExpiresAt = Time.unscaledTime + 8f
            });
        }

        private void DrawLevelLoadingOverlay()
        {
            EnsureMenuStyles();
            var previousMatrix = GUI.matrix;
            var scale = GetUiScale();
            GUI.matrix = previousMatrix * Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            try
            {
                var screenWidth = Screen.width / scale;
                var screenHeight = Screen.height / scale;
                var cardWidth = Mathf.Min(620f, screenWidth - 32f);
                var cardHeight = Mathf.Min(376f, screenHeight - 16f);
                var card = new Rect((screenWidth - cardWidth) * 0.5f, (screenHeight - cardHeight) * 0.5f,
                    cardWidth, cardHeight);

                GUI.Box(new Rect(0f, 0f, screenWidth, screenHeight), GUIContent.none, scrimStyle);
                GUI.Box(card, GUIContent.none, panelStyle);
                GUILayout.BeginArea(new Rect(card.x + 24f, card.y + 20f, card.width - 48f, card.height - 40f));
                GUILayout.Label(Localize("BLOODLINK  //  LEVEL SYNCHRONIZATION"), sectionStyle);
                GUILayout.Space(10f);
                GUILayout.Label(Localize(SceneLoadPatch.LoadingStatus), loadingStatusStyle, GUILayout.ExpandHeight(true));
                GUILayout.FlexibleSpace();
                if (SceneLoadPatch.CanManuallyReady && GUILayout.Button(Localize("I'M READY - START WHEN EVERYONE IS READY"), selectedTabStyle, GUILayout.Height(44f)))
                    SceneLoadPatch.MarkLocalReady();
                else if (SceneLoadPatch.IsLocallyReady)
                    GUILayout.Label(Localize(SceneLoadPatch.LocalReadyStatus), sectionStyle);
                if (SceneLoadPatch.CanCancelHostTransition && GUILayout.Button(Localize(SceneLoadPatch.IsJoinOnlyBarrier ? "CANCEL JOIN SYNC" : "CANCEL LEVEL CHANGE"), buttonStyle, GUILayout.Height(36f)))
                    SceneLoadPatch.CancelHostTransitionByUser();
                if (GUILayout.Button(Localize("OPEN SESSION MENU"), buttonStyle, GUILayout.Height(40f)))
                {
                    SetPanelVisible(true);
                    if (NativeTerminalReady) ShowTerminalScreen(0);
                }
                if (GUILayout.Button(Localize("DISCONNECT AND CLOSE READY SCREEN"), buttonStyle, GUILayout.Height(40f)))
                    ExitReadinessScreen();
                GUILayout.EndArea();
            }
            finally
            {
                GUI.matrix = previousMatrix;
            }
        }

        private static string Localize(string value) => BloodlinkLocalization.Text(value);

        private static void DrawHudRect(Rect rect, Color color)
        {
            if (rect.width <= 0f || rect.height <= 0f) return;
            var old = GUI.color; GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }

        private void RequestWorldResync()
        {
            if (!network.IsConnected || Time.unscaledTime < nextManualResyncAt) return;
            nextManualResyncAt = Time.unscaledTime + 3f;
            ClearRemotePlayers();
            if (network.IsHost)
            {
                foreach (var player in network.Players.Values)
                    if (player.PlayerId != network.LocalPlayerId) SendInitialEnemySnapshot(player.PlayerId);
            }
            else network.SendToHost(MessageType.ResyncRequest, Array.Empty<byte>());
            Logger.LogInfo("Manual world resynchronization requested. " + worldObjectSync.Diagnostics + " " + ItemSync.Diagnostics);
        }

        // Everything that describes one attempt at one level. A new level, a party
        // restart and the end of a session all start from the same clean state.
        private void ResetSharedWorld()
        {
            NativeTraversalAuthority.Reset(); PlatformerSync.Reset(); DoorPresence.Reset(); V2ChaseExitRelay.Reset(); WorldInputSync.Reset(); RoomStreaming.Reset();
            TramSync.Reset(); PhysicalShockwaveSync.Reset(); SharedPuzzleSync.Reset(); BloodFillerSync.Reset();
            CoinMechanismSync.Reset(); WorldMechanismSync.Reset(); SharedHookEvents.Reset(); SecretBonusReplicationPatch.Reset();
            PrimeAttackEffectSync.Reset(); FraudAttackSync.Reset(); enemyExplosionSync.Reset();
            PlayerProjectileSync.Reset(); SprayProjectileSync.Reset(); EnemyNailSync.Reset(); FireSync.Reset(); MinigameSync.Reset(); PlayerSplashes.Reset(); PlayerWeaponResources.Reset();
            activeTeamMarkers.Clear(); ReleaseSpearedBody();
        }

        private void DisconnectSession()
        {
            ResetPartyRestart();
            spectator.PrepareForRespawn();
            EndCinemaCamera(); StopReplayRecording();
            ResetSlashCheats();
            ResetVoice();
            pendingHostScreenAfterJoin = false;
            RoomStreaming.RestoreOwnRooms();
            ResetSharedWorld();
            CancelReconnect();
            steamOperationGeneration++;
            steamSearchGeneration++;
            steamLobbies?.Close();
            RestoreTerminalMovementRule();
            terminalRemoteSpeed = 1f;
            EnemyMeleeSync.Reset();
            MuseumChessSession.Reset();
            EncounterRecovery.Reset();
            LevelExitCoordinator.Reset();
            WaveIntegrityVerifier.Reset();
            worldObjectSync.Reset();
            sceneObjectStateSync.Reset();
            ItemSync.Reset();
            NativeMechanisms.Reset();
            SecretMissionSync.Reset();
            SceneChangeAuthority.Reset();
            ClearNextDestination();
            SceneLoadPatch.ResetSession();
            enemyProjectileSync.Reset();
            enemyExplosionSync.Reset();
            doorStateSync.Reset();
            weaponPickupSync.Reset();
            activeTeamMarkers.Clear();
            teamMarkerSequences.Clear();
            teamMarkerRateLimiter.Clear();
            fireRateLimiter.Clear(); weaponEffectRateLimiter.Clear(); localWeaponEffectRateLimiter.Clear();
            animationRateLimiter.Clear();
            damageRequestSequences.Clear();
            damageRequestRateLimiter.Clear();
            resyncRequestRateLimiter.Clear();
            playerVitalsRequestSequences.Clear();
            playerVitalsRateLimiter.Clear();
            traversalClaimSequences.Clear();
            traversalClaimRateLimiter.Clear();
            ResetVitalsSession();
            pendingDamage.Clear();
            ResetSecretBonusSession();
            pendingLocalVitals = null;
            pendingSceneVitalsReset = false;
            teamWipeTimer = 0f;
            restartRequested = false;
            ClearRemotePlayers();
            network.Stop();
            SceneLoadPatch.ReleaseOverlayAfterDisconnect(this);
            SetLoadingOverlayInputState(false);
            RestoreBackgroundExecution();
            status = "Offline";
            Logger.LogInfo("Bloodlink session stopped.");
        }

        private void ExitReadinessScreen()
        {
            DisconnectSession();
            SetPanelVisible(false);
            Logger.LogInfo("Session disconnected and level readiness overlay closed.");
        }

        internal void DisconnectAfterTransitionFailure(string message)
        {
            DisconnectSession();
            status = message;
        }

        private static int[] BuildAvailableMissions()
        {
            var missions = new List<int>(48);
            for (var mission = 1; mission <= 35; mission++) missions.Add(mission);
            missions.AddRange(SecretMissionCatalog.Missions);
            for (var mission = 100; mission <= 109; mission++) missions.Add(mission);
            missions.Add(666);
            missions.Add(667);
            missions.Add(668);
            missions.Add(SecretMissionCatalog.Sandbox);
            missions.Add(SecretMissionCatalog.CyberGrind);
            missions.RemoveAll(mission => string.IsNullOrEmpty(SecretMissionCatalog.SceneName(mission)));
            return missions.ToArray();
        }

        private void LoadSelectedStartLevel()
        {
            if (SceneLoadPatch.IsTransitionInProgress)
            {
                status = "A level transition is already in progress.";
                return;
            }
            var sceneName = SelectedGameMode == 1 ? "CreditsMuseum2" : SecretMissionCatalog.SceneName(startMissionNumber);
            if (string.IsNullOrEmpty(sceneName))
            {
                status = "Selected mission is not available in this game build.";
                return;
            }
            if (!network.IsHost || !network.IsConnected) return;
            try
            {
                SessionDifficulty = Mathf.Clamp(sessionDifficultyConfig.Value, 0, 4);
                SessionDifficultyOverride.Apply(SessionDifficulty);
                CooperativeMode = Mathf.Clamp(cooperativeModeConfig.Value, 0, 2);
                SceneHelper.LoadSceneAsync(sceneName);
                PublishTerminalSessionRules();
                status = "Host is loading " + SecretMissionCatalog.NumberLabel(startMissionNumber) + ".";
            }
            catch (Exception ex)
            {
                status = "Could not load selected level: " + ex.Message;
                Logger.LogError(status);
            }
        }

        private void EnableBackgroundExecution()
        {
            if (!hasSavedRunInBackground)
            {
                previousRunInBackground = Application.runInBackground;
                hasSavedRunInBackground = true;
            }
            Application.runInBackground = true;
        }

        private void RestoreBackgroundExecution()
        {
            BackgroundFrameLimit.Restore(); FrameSpiral.Restore();
            if (!hasSavedRunInBackground) return;
            Application.runInBackground = previousRunInBackground;
            hasSavedRunInBackground = false;
        }

        private void ApplyAppearancePreset(string primary, string secondary, string light, int glow)
        {
            primaryColorText = primaryColorConfig.Value = primary;
            secondaryColorText = secondaryColorConfig.Value = secondary;
            lightColorText = lightColorConfig.Value = light;
            glowIntensityConfig.Value = glow;
            UpdateAppearanceConfig();
        }

        private string parsedPrimaryColor, parsedSecondaryColor, parsedLightColor;
        private int parsedGlowIntensity = -1;
        private void UpdateAppearanceConfig()
        {
            // RGB dragging previews a draft. Do not save a config file or send
            // draft appearance through the normal Update path on every frame.
            if (primaryColorConfig == null || appearancePaletteEditing) return;
            if (TerminalInputRules.IsRgb(primaryColorText) && primaryColorText != primaryColorConfig.Value) primaryColorConfig.Value = primaryColorText;
            if (TerminalInputRules.IsRgb(secondaryColorText) && secondaryColorText != secondaryColorConfig.Value) secondaryColorConfig.Value = secondaryColorText;
            if (TerminalInputRules.IsRgb(lightColorText) && lightColorText != lightColorConfig.Value) lightColorConfig.Value = lightColorText;
            // Runs every frame; parsing is only for a palette that changed.
            if (ReferenceEquals(parsedPrimaryColor, primaryColorConfig.Value) && ReferenceEquals(parsedSecondaryColor, secondaryColorConfig.Value) &&
                ReferenceEquals(parsedLightColor, lightColorConfig.Value) && parsedGlowIntensity == glowIntensityConfig.Value) return;
            parsedPrimaryColor = primaryColorConfig.Value; parsedSecondaryColor = secondaryColorConfig.Value; parsedLightColor = lightColorConfig.Value;
            parsedGlowIntensity = glowIntensityConfig.Value = Mathf.Clamp(glowIntensityConfig.Value, 0, 255);
            localPrimaryColor = ParseAppearanceColor(primaryColorConfig.Value, PlayerAppearanceColor.DefaultPrimary);
            localSecondaryColor = ParseAppearanceColor(secondaryColorConfig.Value, PlayerAppearanceColor.DefaultSecondary);
            localLightColor = ParseAppearanceColor(lightColorConfig.Value, PlayerAppearanceColor.DefaultLight);
            localGlowIntensity = (byte)glowIntensityConfig.Value;
        }

        private uint ParseAppearanceColor(string html, uint fallback)
        {
            Color color;
            return ColorUtility.TryParseHtmlString(html, out color) ? PlayerAppearanceColor.Pack(color) : fallback;
        }

        private void EnsureMenuStyles()
        {
            if (panelStyle != null) return;
            panelTexture = MakeMenuTexture(new Color(0.20f, 0.20f, 0.21f, 0.78f));
            accentTexture = MakeMenuTexture(new Color(0.34f, 0.025f, 0.04f, 1f));
            accentHoverTexture = MakeMenuTexture(Color.white);
            scrimTexture = MakeMenuTexture(new Color(0.015f, 0.01f, 0.015f, 0.72f));
            panelStyle = new GUIStyle(GUI.skin.box) { normal = { background = panelTexture }, border = new RectOffset(2, 2, 2, 2) };
            scrimStyle = new GUIStyle(GUI.skin.box) { normal = { background = scrimTexture }, border = new RectOffset(0, 0, 0, 0) };
            sectionStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, normal = { textColor = new Color(1f, 0.25f, 0.3f) } };
            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true, normal = { textColor = Color.white } };
            loadingStatusStyle = new GUIStyle(labelStyle)
            {
                fontSize = 17,
                wordWrap = true,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Color.white }
            };
            buttonStyle = MakeButtonStyle(accentTexture, accentHoverTexture);
            selectedTabStyle = MakeButtonStyle(accentHoverTexture, accentHoverTexture);
            selectedTabStyle.normal.textColor = Color.black;
        }

        private static float GetUiScale()
        {
            var widthScale = Screen.width / 1280f;
            var heightScale = Screen.height / 720f;
            return Mathf.Clamp(Mathf.Min(widthScale, heightScale), 0.65f, 1f);
        }

        private static GUIStyle MakeButtonStyle(Texture2D normal, Texture2D hover)
        {
            return new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                alignment = TextAnchor.MiddleCenter,
                normal = { background = normal, textColor = Color.white },
                hover = { background = hover, textColor = Color.black },
                active = { background = hover, textColor = Color.black }
            };
        }

        private static Texture2D MakeMenuTexture(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.filterMode = FilterMode.Point;
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

private bool previouslyConnected;
        private void OnNetworkStatus(string message)
        {
            status = message;
            var disconnectedSession = previouslyConnected && !network.IsConnected;
            if (!previouslyConnected && network.IsConnected && !network.IsHost && localPlayer != null && localPlayer.dead)
                reviveHoldUntil = Time.unscaledTime + 3f;
            previouslyConnected = network.IsConnected;
            if (disconnectedSession)
            {
                CyberGrindSync.Reset();
                // IDs/revisions belong to one session, even when the next lobby
                // uses this same already-loaded scene. Do not retain tombstones
                // or frame numbers that reject a new host's low sequence values.
                enemySync.ResetForLevel();
                damageRequestSequences.Clear(); pendingDamage.Clear();
                SceneLoadPatch.ResetSession();
                RoomStreaming.RestoreOwnRooms();
                ResetSharedWorld();
            }
            if (!network.IsHost && !network.IsConnected) SessionDifficultyOverride.Clear();
            if (!network.IsConnected)
            {
                remoteFriendlyFire = false;
                automaticWorldResyncStarted = false;
                automaticResyncsRemaining = 0;
                pendingLocalVitals = null;
                pendingSceneVitalsReset = false;
                pendingClientSecretBonus = null; pendingClientSecretBonusKey = "";
                SecretMissionSync.Reset();
                enemyProjectileSync.Reset();
                enemyExplosionSync.Reset();
                doorStateSync.Reset();
                weaponPickupSync.Reset();
            }
            Logger.LogInfo(message);
        }

        private void OnPlayerJoined(PlayerSnapshot player)
        {
            AddSystemChat("join:" + player.PlayerId, player.PlayerName + " joined the room.", player.PlayerName + " entrou na sala.");
            if (network.IsHost) network.SendToPlayer(player.PlayerId, MessageType.PlayerMovementRule, PlayerMovementRuleCodec.Encode(TerminalPlayerSpeed));
            if (network.IsHost) network.SendToPlayer(player.PlayerId, MessageType.SessionRules, CurrentTerminalSessionRules());
            Logger.LogInfo($"Player joined: #{player.PlayerId} {player.PlayerName}");
            if (partyRestartInProgress || partyReloadFromStart) return;
            if (network.IsHost && !SceneLoadPatch.SendPrepareToJoiningPlayer(player.PlayerId) &&
                !string.IsNullOrEmpty(SceneHelper.CurrentScene))
                network.SendToPlayer(player.PlayerId, MessageType.JoinSessionState,
                    JoinSessionStateCodec.Encode(SceneHelper.CurrentScene, (byte)SessionDifficulty));
        }

        private void SendJoinSection(string section, Action send)
        {
            try { send(); }
            catch (Exception error) { Logger.LogWarning("Join snapshot section " + section + " failed; allowing scene START and subsequent resync: " + error); }
        }
        internal void SendInitialEnemySnapshot(uint playerId)
        {
            foreach (var section in JoinSections(playerId)) SendJoinSection(section.Key, section.Value);
        }

        private IEnumerable<KeyValuePair<string, Action>> JoinSections(uint playerId)
        {
            // First: a returning player who is revived stands up at this checkpoint.
            yield return new KeyValuePair<string, Action>("checkpoint", () => SendCurrentCheckpointToPlayer(playerId, SceneHelper.CurrentScene));
            yield return new KeyValuePair<string, Action>("rooms", () => RoomStreaming.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("chess", () => MuseumChessSession.SendCurrent(this, playerId));
            yield return new KeyValuePair<string, Action>("encounter", () => EncounterRecovery.SendCurrent(this, playerId));
            yield return new KeyValuePair<string, Action>("enemies", () => enemySync.SendFullSnapshotToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("fraud attack presentation", () => FraudAttackSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("player projectiles", () => PlayerProjectileSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("gasoline", () => FireSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("minigames", () => MinigameSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("projectiles", () => enemyProjectileSync.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("doors", () => doorStateSync.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("breakables", () => worldObjectSync.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("scene objects", () => sceneObjectStateSync.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("items", () => ItemSync.SendCurrent(network, playerId));
            yield return new KeyValuePair<string, Action>("campaign rewards", () => weaponPickupSync.SendAvailable(network, playerId));
            yield return new KeyValuePair<string, Action>("Cyber Grind arena", () => CyberGrindSync.SendCurrent(network, playerId));
            yield return new KeyValuePair<string, Action>("progression", () => LevelProgressionCoordinator.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("mechanisms", () => NativeMechanisms.SendCurrent(network, playerId));
            yield return new KeyValuePair<string, Action>("trams", () => TramSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("puzzles", () => SharedPuzzleSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("blood fillers", () => BloodFillerSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("coin mechanisms", () => CoinMechanismSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("world mechanism internals", () => WorldMechanismSync.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("secret missions", () => SecretMissionSync.SendCurrentToPlayer(network, playerId));
            yield return new KeyValuePair<string, Action>("v2 chase exit", () => V2ChaseExitRelay.SendCurrent(playerId));
            yield return new KeyValuePair<string, Action>("level exit", () => LevelExitCoordinator.SendCurrent(playerId, this));
            yield return new KeyValuePair<string, Action>("secret bonuses", () =>
            {
                if (network.IsHost)
                    foreach (var bonus in collectedSecretBonuses)
                        network.SendToPlayer(playerId, MessageType.BonusPickup, BonusPickupCodec.EncodeRelay(bonus));
            });
        }

        // A client resync request used to serialize the whole world in one host
        // frame (150-280 ms spikes). Send it one section per frame instead.
        private readonly Queue<KeyValuePair<uint, IEnumerator<KeyValuePair<string, Action>>>> pendingResyncs =
            new Queue<KeyValuePair<uint, IEnumerator<KeyValuePair<string, Action>>>>();
        private void QueueWorldResync(uint playerId)
        {
            foreach (var queued in pendingResyncs) if (queued.Key == playerId) return;
            pendingResyncs.Enqueue(new KeyValuePair<uint, IEnumerator<KeyValuePair<string, Action>>>(playerId, JoinSections(playerId).GetEnumerator()));
        }
        private readonly JoinBaselineQueue joinBaselines = new JoinBaselineQueue();
        internal void QueueInitialSnapshot(uint playerId, Func<bool> wanted, Action finished) => joinBaselines.Add(playerId, JoinSections(playerId), wanted, finished);
        private void PumpJoinBaselines()
        {
            if (joinBaselines.Count == 0) return;
            if (!network.IsHost || !network.IsConnected) { joinBaselines.Clear(); return; }
            joinBaselines.Pump(network.Players.ContainsKey, SendJoinSection, FrameWorkBudget.Start(3, 1));
        }
        private void PumpWorldResyncs()
        {
            PumpJoinBaselines();
            if (pendingResyncs.Count == 0) return;
            if (!network.IsHost || !network.IsConnected) { pendingResyncs.Clear(); return; }
            var current = pendingResyncs.Peek();
            if (!network.Players.ContainsKey(current.Key) || !current.Value.MoveNext()) { pendingResyncs.Dequeue(); return; }
            SendJoinSection(current.Value.Current.Key, current.Value.Current.Value);
        }

        internal void ApplyInitialEnemySnapshot()
        {
            enemySync.ApplyJoinSnapshot();
        }

        internal void ForgetAppliedRoomState(List<string> roomPaths)
        { if (!network.IsHost) sceneObjectStateSync.ForgetApplied(roomPaths); }

        internal void InvalidateNativeRoomDiscovery()
        {
            SceneIndex.MarkStale();
            enemySync.InvalidateSceneCandidates();
            sceneObjectStateSync.InvalidateDiscovery();
            NativeMechanisms.InvalidateDiscovery();
            weaponPickupSync.InvalidateDiscovery();
            RoomStreaming.InvalidateDiscovery();
            WorldMechanismSync.InvalidateDiscovery();
        }

        internal void SendCurrentCheckpointToPlayer(uint playerId, string sceneName)
        {
            string path;
            if (!network.IsHost || !CheckpointCoordinator.TryGetCurrentCheckpoint(sceneName, out path)) return;
            network.SendToPlayer(playerId, MessageType.CheckpointEvent,
                CheckpointEventCodec.Encode(CheckpointEventKind.Commit, path, CheckpointCoordinator.FindByStablePath(path)?.transform.position));
        }

        internal bool RequestSecretBonusPickup(Bonus bonus)
        {
            if (network.IsHost || !network.IsConnected || bonus == null || bonus.ghost || bonus.superCharge || bonus.secretNumber < 0) return false;
            string sceneName;
            string objectPath;
            byte componentIndex;
            if (!SceneObjectIdentity.TryBuild(bonus, out sceneName, out objectPath, out componentIndex)) return false;
            var location = new SecretBonusLocation(sceneName, objectPath, componentIndex, bonus.secretNumber);
            pendingClientSecretBonus = location;
            pendingClientSecretBonusKey = SecretBonusKey(location);
            pendingClientSecretBonusNextAt = Time.unscaledTime + 1f;
            pendingClientSecretBonusExpiresAt = Time.unscaledTime + 12f;
            return SendSecretBonusRequest(location);
        }
        private bool SendSecretBonusRequest(SecretBonusLocation location)
        {
            nextSecretBonusSequence++;
            if (nextSecretBonusSequence == 0) nextSecretBonusSequence = 1;
            return network.SendToHost(MessageType.BonusPickupRequest, BonusPickupCodec.EncodeRequest(nextSecretBonusSequence, location));
        }
        private void RetryClientSecretBonusRequest()
        {
            if (network.IsHost || network.IsConnected == false || pendingClientSecretBonus == null) return;
            if (Time.unscaledTime >= pendingClientSecretBonusExpiresAt ||
                !SceneObjectIdentity.IsCurrentScene(pendingClientSecretBonus.SceneName))
            { pendingClientSecretBonus = null; pendingClientSecretBonusKey = ""; return; }
            if (Time.unscaledTime < pendingClientSecretBonusNextAt) return;
            pendingClientSecretBonusNextAt = Time.unscaledTime + 1f;
            SendSecretBonusRequest(pendingClientSecretBonus);
        }

        internal void NotifyHostSecretBonusPickedUp(SecretBonusLocation location)
        {
            if (!network.IsHost || !network.IsConnected || location == null) return;
            if (!SceneObjectIdentity.IsCurrentScene(location.SceneName)) return;
            RecordCollectedSecretBonus(location);
            network.BroadcastReliable(MessageType.BonusPickup, BonusPickupCodec.EncodeRelay(location));
        }

        private void HandleSecretBonusPickupRequest(uint senderId, byte[] payload)
        {
            if (!network.IsHost || !network.IsConnected) return;
            var request = BonusPickupCodec.DecodeRequest(payload);
            var location = request.Location;
            if (!SceneObjectIdentity.IsCurrentScene(location.SceneName)) return;
            if (!network.HasFreshPlayerSnapshot(senderId, 1f)) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || player == null || (player.MovementFlags & 4) != 0) return;
            if (!secretBonusRateLimiter.TryAccept(senderId, Time.unscaledTime)) return;
            if (!secretBonusSequences.TryAccept(senderId, request.Sequence)) return;
            var bonus = SceneObjectIdentity.Resolve<Bonus>(location.SceneName, location.ObjectPath, location.ComponentIndex);
            // StatsManager assigns secretNumber by FindObjectsOfType order at
            // runtime. The stable hierarchy path is the cross-client identity;
            // comparing the dynamic number can reject a valid soul orb on a
            // client whose object enumeration order differs.
            if (bonus == null || bonus.ghost || bonus.superCharge || bonus.secretNumber < 0) return;
            if (SecretBonusReplicationPatch.IsActivated(bonus)) return;
            if ((bonus.transform.position - player.Position).sqrMagnitude > 900f) return;
            var playerCollider = GetLocalPlayerCollider();
            if (playerCollider == null) return;
            if (!SecretBonusReplicationPatch.ApplyRemotePickup(bonus, playerCollider)) return;
            RecordCollectedSecretBonus(location);
            network.BroadcastReliable(MessageType.BonusPickup, BonusPickupCodec.EncodeRelay(location));
        }

        private void ReceiveSecretBonusPickup(byte[] payload)
        {
            var location = BonusPickupCodec.DecodeRelay(payload);
            if (!SceneObjectIdentity.IsCurrentScene(location.SceneName)) return;
            var key = SecretBonusKey(location);
            if (pendingClientSecretBonus != null && pendingClientSecretBonusKey == key)
            { pendingClientSecretBonus = null; pendingClientSecretBonusKey = ""; }
            if (!TryApplySecretBonusPickup(location))
                pendingSecretBonusRelays[key] = new PendingSecretBonus { Location = location, ExpiresAt = Time.unscaledTime + 15f };
            else
                pendingSecretBonusRelays.Remove(key);
        }

        private bool TryApplySecretBonusPickup(SecretBonusLocation location)
        {
            if (localPlayer == null || localPlayer.dead) return false;
            var bonus = SceneObjectIdentity.Resolve<Bonus>(location.SceneName, location.ObjectPath, location.ComponentIndex);
            if (bonus == null) return false;
            if (bonus.ghost || bonus.superCharge || bonus.secretNumber < 0) return true;
            if (SecretBonusReplicationPatch.IsActivated(bonus)) return true;
            var playerCollider = GetLocalPlayerCollider();
            if (playerCollider == null) return false;
            return SecretBonusReplicationPatch.ApplyRemotePickup(bonus, playerCollider);
        }

        private void RetrySecretBonusPickups()
        {
            if (pendingSecretBonusRelays.Count == 0) return;
            var keys = new List<string>(pendingSecretBonusRelays.Keys);
            var now = Time.unscaledTime;
            foreach (var key in keys)
            {
                PendingSecretBonus pending;
                if (!pendingSecretBonusRelays.TryGetValue(key, out pending)) continue;
                if (pending.ExpiresAt <= now || !SceneObjectIdentity.IsCurrentScene(pending.Location.SceneName) || TryApplySecretBonusPickup(pending.Location))
                    pendingSecretBonusRelays.Remove(key);
            }
        }

        private static string SecretBonusKey(SecretBonusLocation location)
        {
            // StatsManager numbering can differ between clients, so pending
            // relay matching uses only the stable scene identity.
            return location.SceneName + ":" + location.ObjectPath + ":" + location.ComponentIndex;
        }

        private static Collider GetLocalPlayerCollider()
        {
            var plugin = Instance;
            var player = plugin != null && plugin.localPlayer != null ? plugin.localPlayer : FindObjectOfType<NewMovement>();
            if (player == null) return null;
            if (player.playerCollider != null) return player.playerCollider;
            return player.GetComponent<Collider>();
        }

        private void RecordCollectedSecretBonus(SecretBonusLocation location)
        {
            foreach (var existing in collectedSecretBonuses)
            {
                if (existing.ComponentIndex == location.ComponentIndex &&
                    string.Equals(existing.SceneName, location.SceneName, StringComparison.Ordinal) &&
                    string.Equals(existing.ObjectPath, location.ObjectPath, StringComparison.Ordinal) &&
                    existing.SecretNumber == location.SecretNumber) return;
            }
            collectedSecretBonuses.Add(location);
        }

        private void ResetSecretBonusSession()
        {
            MuseumChessSession.Reset();
            EncounterRecovery.Reset();
            LevelExitCoordinator.Reset();
            WaveIntegrityVerifier.Reset();
            ItemSync.Reset();
            NativeMechanisms.Reset();
            worldObjectSync.Reset();
            sceneObjectStateSync.Reset();
            worldAudioSync.Reset(); SpawnedSoundSync.Reset();
            secretBonusSequences.Clear();
            secretBonusRateLimiter.Clear();
            collectedSecretBonuses.Clear();
            pendingSecretBonusRelays.Clear();
            pendingClientSecretBonus = null; pendingClientSecretBonusKey = "";
            SecretMissionSync.Reset();
            nextSecretBonusSequence = 0;
        }

        private void OnPlayerLeft(uint id)
        {
            cheatGod.Remove(id); cheatNoclip.Remove(id); cheatFly.Remove(id); cheatRate.Remove(id);
            ForgetVoice(id); replaySharedViews.Remove(id);
            WorldInputSync.Forget(id);
            SharedHookEvents.Forget(id);
            RoomStreaming.Forget(id);
            AddSystemChat("leave:" + id, "A player left the room.", "Um player saiu da sala.");
            terminalSteamIds.Remove(id);
            EnemyMeleeSync.ForgetPlayer(id);
            resyncRequestRateLimiter.Remove(id);
            sceneObjectStateSync.OnPlayerLeft(id);
            ItemSync.ForgetPlayer(network, id);
            pendingRemoteAnimations.Remove(id);
            SceneLoadPatch.OnPlayerLeft(id);
            LevelProgressionCoordinator.ForgetPlayer(id);
            NativeMechanisms.Forget(id);
            activeTeamMarkers.RemoveAll(marker => marker.OwnerPlayerId == id);
            teamMarkerRateLimiter.Remove(id);
            teamMarkerSequences.Remove(id);
            fireRateLimiter.Remove(id); weaponEffectRateLimiter.Remove(id);
            animationRateLimiter.Remove(id);
            PlayerProjectileSync.RemovePlayer(id); SprayProjectileSync.RemovePlayer(id); FireSync.RemovePlayer(id); MinigameSync.RemovePlayer(id);
            worldAudioSync.RemovePlayer(id);
            damageRequestSequences.Remove(id);
            playerVitalsRequestSequences.Remove(id);
            PlayerVitalsRequestAuthority.ForgetPlayer(id);
            playerRewards.Forget(id);
            damageRequestRateLimiter.Remove(id);
            playerVitalsRateLimiter.Remove(id);
            secretBonusSequences.Remove(id);
            secretBonusRateLimiter.Remove(id);
            traversalClaimSequences.Remove(id);
            traversalClaimRateLimiter.Remove(id);
            SecretMissionSync.Forget(id);
            SceneChangeAuthority.Forget(id);
            doorStateSync.RemovePlayer(id);
            enemyProjectileSync.RemovePlayer(id);
            weaponPickupSync.RemovePlayer(id);
            Logger.LogInfo($"Player left: #{id}");
        }

        private void OnMeasuredNetworkMessage(uint senderId, MessageType type, byte[] payload)
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try { OnNetworkMessage(senderId, type, payload); }
            finally { PerformanceTrace.NoteMessage(type, System.Diagnostics.Stopwatch.GetTimestamp() - started); }
        }

        private void OnNetworkMessage(uint senderId, MessageType type, byte[] payload)
        {
            try
            {
                if (type == MessageType.PartyRestart) { ReceivePartyRestart(senderId, payload); return; }
                if (type == MessageType.RestartRequest) { ReceiveMenuRestart(senderId, payload); return; }
                if (partyRestartInProgress && !WorldEpochPolicy.IsSessionControl(type)) return;
                if (type == MessageType.MechanismRequest) NativeMechanisms.ReceiveRequest(senderId,payload,network);
                else if (type == MessageType.MechanismState) NativeMechanisms.Receive(senderId,payload,network);
                else if (type == MessageType.PlayerMovementRule && !network.IsHost && senderId == 1)
                {
                    terminalRemoteSpeed = PlayerMovementRuleCodec.Decode(payload);
                    UpdateTerminalMovementRule();
                }
                else if (type == MessageType.PlayerProfile)
                    ReceiveTerminalProfile(senderId, payload);
                else if (type == MessageType.Kicked && !network.IsHost && senderId == 1)
                {
                    DisconnectSession();
                    status = "The host removed you from the room.";
                }
                else if (type == MessageType.PlayerBlood)
                    ReceivePlayerBlood(senderId, payload);
                else if (type == MessageType.ChessArrival)
                    ReceiveChessArrival(senderId, payload);
                else if (type == MessageType.ChessSession)
                    MuseumChessSession.Receive(senderId, payload, this);
                else if (type == MessageType.LevelExit)
                    LevelExitCoordinator.Receive(senderId, payload, this);
                else if (type == MessageType.TramState)
                    TramSync.Receive(senderId, payload);
                else if (type == MessageType.TramCommand)
                    TramSync.ReceiveCommand(senderId, payload);
                else if (type == MessageType.WorldMechanismState)
                    WorldMechanismSync.Receive(senderId, payload);
                else if (type == MessageType.NativeEventRelay)
                    NativeEventRelay.Receive(senderId, payload);
                else if (type == MessageType.HookEventRequest)
                    SharedHookEvents.Receive(senderId, payload);
                else if (type == MessageType.PlayerStatus && !network.IsHost && senderId == 1)
                    ReceivePlayerStatus(payload);
                else if (type == MessageType.PlayerProjectile)
                    PlayerProjectileSync.Receive(senderId, payload);
                else if (type == MessageType.Fire)
                    FireSync.Receive(senderId, payload);
                else if (type == MessageType.Minigame)
                    MinigameSync.Receive(senderId, payload);
                else if (type == MessageType.SprayProjectile)
                    SprayProjectileSync.Receive(senderId, payload);
                else if (type == MessageType.FraudAttackState)
                    FraudAttackSync.Receive(senderId, payload);
                else if(type==MessageType.WaveParryRequest&&network.IsHost)
                    FraudAttackSync.HandleWaveParry(senderId,payload);
                else if (type == MessageType.TraversalClaim && network.IsHost)
                    HandleTraversalClaim(senderId, payload);
                else if (type == MessageType.PrimeAttackEffect)
                    PrimeAttackEffectSync.Receive(senderId, payload);
                else if (type == MessageType.PhysicalShockwave)
                    PhysicalShockwaveSync.Receive(senderId, payload);
                else if (type == MessageType.PuzzleRequest)
                    SharedPuzzleSync.Receive(senderId, payload, true);
                else if (type == MessageType.PuzzleState)
                    SharedPuzzleSync.Receive(senderId, payload, false);
                else if (type == MessageType.BloodFillerState)
                    BloodFillerSync.Receive(senderId, payload);
                else if (type == MessageType.CoinMechanismRequest)
                    CoinMechanismSync.Receive(senderId, payload, true);
                else if (type == MessageType.CoinMechanismCommit)
                    CoinMechanismSync.Receive(senderId, payload, false);
                else if (type == MessageType.ManualRecoveryRequest && network.IsHost)
                    EncounterRecovery.ReceiveManualRequest(senderId, payload, this);
                else if (type == MessageType.EncounterRecovery && !network.IsHost && senderId == 1)
                    EncounterRecovery.Receive(payload, this);
                else if (type == MessageType.V2ChaseExit)
                    V2ChaseExitRelay.Receive(senderId, payload);
                else if (type == MessageType.ChatMessage)
                    ReceiveNetworkChat(senderId, payload);
                else if (type == MessageType.DamageRequest && network.IsHost)
                    DamageRequestAuthority.Apply(senderId, payload, network, enemySync, damageRequestSequences, damageRequestRateLimiter);
                else if (type == MessageType.EnemySnapshot && !network.IsHost && senderId == 1)
                    enemySync.ReceiveSnapshotBatch(payload);
                else if (type == MessageType.EnemyDamageState && !network.IsHost && senderId == 1)
                    enemySync.ReceiveDamageState(payload);
                else if (type == MessageType.EnemyDespawn && !network.IsHost && senderId == 1)
                    enemySync.ReceiveDespawn(payload);
                else if (type == MessageType.EnemyProjectileSnapshot && !network.IsHost && senderId == 1)
                    enemyProjectileSync.ReceiveBatch(payload);
                else if (type == MessageType.EnemyProjectileParryRequest && network.IsHost)
                {
                    byte[] parryResult;
                    if (enemyProjectileSync.TryAuthorizeParry(senderId, payload, network, out parryResult))
                    {
                        ConfirmPredictedParry(senderId);
                        network.BroadcastReliable(MessageType.EnemyProjectileParryResult, parryResult);
                    }
                }
                else if (type == MessageType.EnemyProjectileParryResult && !network.IsHost && senderId == 1)
                    enemyProjectileSync.ReceiveParryResult(payload);
                else if (type == MessageType.EnemyExplosion && !network.IsHost && senderId == 1)
                    enemyExplosionSync.Receive(network, payload);
                else if (type == MessageType.DoorState && !network.IsHost && senderId == 1)
                    doorStateSync.ReceiveState(payload);
                else if (type == MessageType.DoorRequest && network.IsHost)
                    HandleDoorOpenRequest(senderId, payload);
                else if (type == MessageType.WorldMutationRequest && network.IsHost)
                    worldObjectSync.HandleRequest(senderId, payload, network);
                else if (type == MessageType.WorldMutation && !network.IsHost && senderId == 1)
                    worldObjectSync.Apply(payload, network);
                else if (type == MessageType.SceneObjectRequest && network.IsHost)
                    sceneObjectStateSync.HandleRequest(senderId, payload, network);
                else if (type == MessageType.SceneObjectState && !network.IsHost && senderId == 1)
                    sceneObjectStateSync.Receive(payload, network);
                else if ((type == MessageType.WorldInputRequest && network.IsHost) || (type == MessageType.WorldInputCommit && !network.IsHost && senderId == 1)) WorldInputSync.Receive(senderId, payload, network);
                else if (type == MessageType.RoomStreamRequest && network.IsHost) RoomStreaming.ReceiveRequest(senderId, payload);
                else if (type == MessageType.RoomStreamState && !network.IsHost && senderId == 1) RoomStreaming.ReceiveState(payload);
                else if (type == MessageType.ReplayCamera) ReceiveReplayView(senderId, payload);
                else if (type == MessageType.NextDestination && !network.IsHost && senderId == 1) ReceiveNextDestination(payload);
                else if (type == MessageType.SceneChangeRequest && network.IsHost) SceneChangeAuthority.ReceiveRequest(senderId, payload, network);
                else if (type == MessageType.ArenaReleased && !network.IsHost && senderId == 1) ReceiveArenaReleased(payload);
                else if (type == MessageType.CheatRequest) ReceiveSlash(senderId, payload, false);
                else if (type == MessageType.CheatReply) ReceiveSlash(senderId, payload, true);
                else if (type == MessageType.Voice) ReceiveVoice(senderId, payload);
                else if (type == MessageType.PropForceRequest && network.IsHost)
                    sceneObjectStateSync.ReceiveForce(senderId, payload, network);
                else if (type == MessageType.EnemyVisualState && !network.IsHost && senderId == 1)
                    enemySync.ReceiveVisualState(payload);
                else if (type == MessageType.ItemRequest && network.IsHost)
                    ItemSync.ReceiveRequest(senderId, payload, network);
                else if (type == MessageType.ItemState && !network.IsHost && senderId == 1)
                    ItemSync.Receive(payload, network);
                else if (type == MessageType.ResyncRequest && network.IsHost && payload.Length == 0 && network.Players.ContainsKey(senderId) && resyncRequestRateLimiter.TryAccept(senderId, Time.unscaledTime))
                    QueueWorldResync(senderId);
                else if (type == MessageType.WorldAudio && network.IsHost)
                    worldAudioSync.TryRelay(senderId, payload, network, Time.unscaledTime);
                else if (type == MessageType.WorldAudio && !network.IsHost && senderId == 1)
                    worldAudioSync.PlayRemote(payload, network.LocalPlayerId);
                else if (type == MessageType.WeaponPickupRequest && network.IsHost)
                {
                    byte[] grant;
                    if (weaponPickupSync.TryAuthorizeRequest(senderId, payload, network, out grant))
                        network.SendToPlayer(senderId, MessageType.WeaponPickupGrant, grant);
                }
                else if (type == MessageType.WeaponPickupGrant && !network.IsHost && senderId == 1)
                    weaponPickupSync.ReceiveGrant(payload);
                else if (type == MessageType.WeaponPickupAvailability && !network.IsHost && senderId == 1)
                    weaponPickupSync.ReceiveAvailable(payload, network);
                else if (type == MessageType.CyberGrindState && !network.IsHost && senderId == 1)
                    CyberGrindSync.Receive(payload);
                else if (type == MessageType.LevelTransition && !network.IsHost)
                    SceneLoadPatch.ReceiveHostTransition(senderId, payload);
                else if (type == MessageType.LevelTransition && network.IsHost)
                    SceneLoadPatch.ReceiveClientReady(senderId, payload);
                else if (type == MessageType.JoinSessionState && !network.IsHost && senderId == 1)
                {
                    var joinState = JoinSessionStateCodec.DecodeState(payload);
                    SceneLoadPatch.ReceiveJoinSessionState(joinState.SceneName, joinState.Difficulty);
                }
                else if (type == MessageType.SessionRules && !network.IsHost && senderId == 1)
                {
                    var rules = SessionRulesCodec.Decode(payload);
                    remoteFriendlyFire = rules.FriendlyFire;
                    SessionDifficulty = rules.Difficulty;
                    CooperativeMode = rules.CooperativeMode;
                    maxPlayers = rules.PlayerLimit; isPublic = rules.IsPublic;
                    lobbyName = rules.RoomName; startMissionNumber = rules.Mission; remoteGameMode = rules.GameMode;
                }
                else if (type == MessageType.EnemyPresence && !network.IsHost && senderId == 1 && network.SceneSnapshotSyncReady)
                    enemySync.ReceivePresence(payload);
                else if (type == MessageType.CheckpointEvent && network.IsHost)
                    HandleCheckpointRequest(senderId, payload);
                else if (type == MessageType.LevelProgression)
                    LevelProgressionCoordinator.Receive(senderId, payload);
                else if (type == MessageType.CheckpointEvent && !network.IsHost && senderId == 1)
                {
                    var checkpointEvent = CheckpointEventCodec.Decode(payload);
                    if (checkpointEvent.Kind == CheckpointEventKind.Commit)
                        CheckpointCoordinator.ApplyCommit(checkpointEvent);
                }
                else if (type == MessageType.WeaponFire && network.IsHost)
                    HandleWeaponFire(senderId, payload);
                else if (type == MessageType.WeaponFire && !network.IsHost && senderId == 1)
                {
                    var record = WeaponFireCodec.DecodeRelayRecord(payload);
                    if (record.OwnerPlayerId != network.LocalPlayerId) PlayRemoteWeaponEffect(record);
                }
                else if (type == MessageType.PlayerAnimation && network.IsHost)
                    HandlePlayerAnimation(senderId, payload);
                else if (type == MessageType.PlayerAnimation && !network.IsHost && senderId == 1)
                {
                    var animation = PlayerAnimationCodec.DecodeRelay(payload);
                    if (animation.OwnerPlayerId != network.LocalPlayerId) PlayRemotePlayerAnimation(animation.OwnerPlayerId, animation);
                }
                else if (type == MessageType.PlayerVitalsRequest && network.IsHost)
                    HandlePlayerVitalsRequest(senderId, payload);
                else if (type == MessageType.TeamMarker && network.IsHost)
                    HandleTeamMarkerRequest(senderId, payload);
                else if (type == MessageType.TeamMarker && !network.IsHost && senderId == 1)
                    ReceiveTeamMarker(payload);
                else if (type == MessageType.BonusPickupRequest && network.IsHost)
                    HandleSecretBonusPickupRequest(senderId, payload);
                else if (type == MessageType.BonusPickup && !network.IsHost && senderId == 1)
                    ReceiveSecretBonusPickup(payload);
                else if (type == MessageType.SecretMissionRequest && network.IsHost)
                    SecretMissionSync.ReceiveRequest(senderId, payload, network);
                else if (type == MessageType.SecretMissionUnlock && !network.IsHost && senderId == 1)
                    SecretMissionSync.ReceiveUnlock(senderId, payload, network);
            }
            catch (Exception ex)
            {
                int suppressed;
                suppressedRejectedMessageCounts.TryGetValue(type, out suppressed);
                suppressedRejectedMessageCounts[type] = suppressed + 1;
                float nextLogAt;
                if (!nextRejectedMessageLogAt.TryGetValue(type, out nextLogAt) || Time.unscaledTime >= nextLogAt)
                {
                    nextRejectedMessageLogAt[type] = Time.unscaledTime + 5f;
                    Logger.LogWarning("Rejected multiplayer message " + type + ": " + ex.Message +
                        (suppressed > 0 ? " (" + suppressed + " similar packets suppressed in the last 5s)" : string.Empty));
                    suppressedRejectedMessageCounts[type] = 0;
                }
            }
        }

        public void NotifyLocalWeaponFire(byte fireKind) { NotifyLocalWeaponFire(fireKind, 0, false, Vector3.zero); }

        public void NotifyLocalWeaponFire(byte fireKind, byte detail, bool hasPoint, Vector3 point)
        {
            if (!network.IsConnected || localPlayer == null || localPlayer.dead) return;
            var aimRotation = localPlayer.cc != null && localPlayer.cc.cam != null
                ? localPlayer.cc.cam.transform.rotation
                : localPlayer.transform.rotation;
            var gun = MonoSingleton<GunControl>.Instance;
            if (gun == null || gun.currentWeapon == null) return;
            var slot = WeaponInventoryPolicy.ToNetworkSlot(gun.currentSlotIndex);
            var variation = NativeWeapon.CurrentVariation(gun);
            if (!WeaponFireCodec.IsValidWeaponFire(slot, fireKind)) return;
            var identifier = gun.currentWeapon.GetComponent<WeaponIdentifier>();
            var alternate = identifier != null && identifier.alternateVersion;
            var fire = new WeaponFireEvent { WeaponSlot = slot, WeaponVariation = variation, FireKind = fireKind, AimRotation = aimRotation,
                WeaponAlternate = alternate, Detail = (byte)Mathf.Min(detail, WeaponFireCodec.MaximumDetail), HasPoint = hasPoint, Point = hasPoint ? point : Vector3.zero };
            RecordReplayFire(network.LocalPlayerId, fire);
            if (network.IsHost && network.Players.Count <= 1) return;
            byte[] payload;
            try { payload = WeaponFireCodec.Encode(fire); }
            catch (ArgumentException) { return; }
            if (network.IsHost)
            {
                ApplyFriendlyFire(network.LocalPlayerId, fire);
                network.BroadcastUnreliable(MessageType.WeaponFire, WeaponFireCodec.EncodeRelay(network.LocalPlayerId, fire));
            }
            else
            {
                network.SendToHost(MessageType.WeaponFire, payload);
            }
        }

        internal void NotifyLocalWeaponBeam(WeaponBeamEvent beam)
        {
            SendLocalWeaponEffect(new WeaponEffectRecord { Kind = WeaponEffectKind.Beam, Beam = beam }, false);
        }

        internal void NotifyLocalWeaponExplosion(WeaponExplosionEvent explosion)
        {
            SendLocalWeaponEffect(new WeaponEffectRecord { Kind = WeaponEffectKind.Explosion, Explosion = explosion }, true);
        }

        private void SendLocalWeaponEffect(WeaponEffectRecord record, bool reliable)
        {
            if (!network.IsConnected || localPlayer == null || localPlayer.dead) return;
            if (network.IsHost && network.Players.Count <= 1) return;
            if (!localWeaponEffectRateLimiter.TryAccept(network.LocalPlayerId, Time.unscaledTime)) return;
            try
            {
                if (network.IsHost)
                {
                    var relay = WeaponFireCodec.EncodeRelay(network.LocalPlayerId, record);
                    if (reliable) network.BroadcastReliable(MessageType.WeaponFire, relay);
                    else network.BroadcastUnreliable(MessageType.WeaponFire, relay);
                }
                else
                {
                    var payload = record.Kind == WeaponEffectKind.Beam ? WeaponFireCodec.EncodeBeam(record.Beam) : WeaponFireCodec.EncodeExplosion(record.Explosion);
                    if (reliable) network.SendToHost(MessageType.WeaponFire, payload);
                    else network.SendUnreliableToHost(MessageType.WeaponFire, payload);
                }
            }
            catch (ArgumentException) { }
        }

        internal void NotifyLocalWorldAudio(AudioSource source, AudioClip clip, float volumeScale, bool oneShot = false)
        {
            RecordReplayAudio(source, clip, volumeScale, int.MaxValue, oneShot);
            if (!network.IsConnected || network.IsHost && network.Players.Count <= 1 || WorldAudioSync.IsApplyingRemote || ClientsReplayThisSound) return;
            if (source != null && source.GetComponent<Voice.VoiceAudioMarker>() != null) return;
            RelayWorldAudio(source, clip, volumeScale, Time.frameCount);
        }
        // Each machine runs this native code itself; relaying its sound would double it.
        internal bool ClientsReplayThisSound => EnemySyncRegistry.IsReplayingAuthoritativeDamage || DamageRequestAuthority.IsCapturingNativeDamage ||
            ItemSync.IsApplyingScenario || WorldObjectSync.IsApplyingRemote || WorldObjectSync.IsRunningNativeMutation;
        internal bool RecordsReplaySounds => replayWriter != null && !replayActive;
        internal void PublishSpawnedSound(AudioSource source, int frame, bool relay)
        {
            RecordReplayAudio(source, source.clip, 1f, frame);
            if (relay && network.IsHost && network.Players.Count > 1) RelayWorldAudio(source, source.clip, 1f, frame);
        }
        private void RelayWorldAudio(AudioSource source, AudioClip clip, float volumeScale, int frame)
        {
            byte[] payload;
            if (!worldAudioSync.ShouldSendLocal(source, clip, volumeScale, out payload, network.LocalPlayerId, frame)) return;
            if (network.IsHost) network.BroadcastUnreliable(MessageType.WorldAudio, payload);
            else network.SendUnreliableToHost(MessageType.WorldAudio, payload);
        }

        public void NotifyLocalPlayerAnimation(PlayerAnimationAction action, float speed)
        {
            if (!network.IsConnected || localPlayer == null || localPlayer.dead) return;
            RecordReplayAnimation(network.LocalPlayerId, new PlayerAnimationEvent { Action=action, Speed=speed });
            if (network.IsHost && network.Players.Count <= 1) return;
            var payload = PlayerAnimationCodec.Encode(action, speed);
            var reliable = PlayerAnimationCodec.RequiresReliableDelivery(action) || (action == PlayerAnimationAction.Punch);
            if (network.IsHost)
            {
                if (action == PlayerAnimationAction.Punch)
                    ApplyFriendlyFire(network.LocalPlayerId, new WeaponFireEvent { WeaponSlot = 0, AimRotation =
                        localPlayer.cc != null && localPlayer.cc.cam != null ? localPlayer.cc.cam.transform.rotation : localPlayer.transform.rotation });
                var relayPayload = PlayerAnimationCodec.EncodeRelay(network.LocalPlayerId, action, speed);
                if (reliable) network.BroadcastReliable(MessageType.PlayerAnimation, relayPayload);
                else network.BroadcastUnreliable(MessageType.PlayerAnimation, relayPayload);
            }
            else
            {
                if (reliable) network.SendToHost(MessageType.PlayerAnimation, payload);
                else network.SendUnreliableToHost(MessageType.PlayerAnimation, payload);
            }
        }

        public void NotifyLocalParry(NewMovement movement)
        {
            // A guest's parry resolved on this machine is announced by the guest.
            if (movement != null && movement == localPlayer && !RemoteStrike.Active)
                NotifyLocalPlayerAnimation(PlayerAnimationAction.Parry, 1f);
        }

        internal GameObject CreateRemoteProjectile(uint owner, PlayerProjectileState state)
        {
            return remoteViews.TryGetValue(owner, out var visual) && visual != null ? visual.CreateProjectile(state) : null;
        }
        internal bool TryGetRemoteMuzzle(uint owner, out Vector3 muzzle)
        {
            muzzle = Vector3.zero;
            return remoteViews.TryGetValue(owner, out var visual) && visual != null && visual.TryGetMuzzle(out muzzle);
        }
        internal void PlayRemoteSpray(uint owner, SprayProjectile launch, Vector3 gravity)
        {
            if (launch.Kind == SprayProjectileKind.EnemyNail) RemotePlayerVisual.PlayEnemyNail(EnemyNailSync.Prefab(launch.Variation == 1), launch, gravity);
            else if (remoteViews.TryGetValue(owner, out var visual) && visual != null) visual.PlaySpray(launch, gravity);
        }

        internal DoorStateSync DoorStateSync { get { return doorStateSync; } }

        internal WorldMutation CaptureBreakableMutation(Breakable target, float strength)
        {
            return worldObjectSync.CaptureBreakable(target, strength);
        }

        internal WorldMutation CaptureGlassMutation(Glass target)
        {
            return worldObjectSync.CaptureGlass(target);
        }

        internal void CommitCapturedWorldMutation(WorldMutation mutation)
        {
            worldObjectSync.CommitHostMutation(mutation, network);
        }

        internal SceneObjectState CaptureSceneObjectState(GameObject target, SceneObjectOperation operation, bool active, float delay = 0f)
        {
            return sceneObjectStateSync.Capture(target, operation, active, delay);
        }

        internal SceneObjectState CaptureSceneObjectComponent(Component target, float delay = 0f)
        {
            return sceneObjectStateSync.CaptureComponent(target, delay);
        }

        internal bool RoutePropForce(Rigidbody body, Vector3 value, Vector3 point, ForceMode mode, PropForceAction action)
        { return sceneObjectStateSync.RouteForce(body, value, point, mode, action, network); }

        internal void CommitSceneObjectState(SceneObjectState state)
        {
            sceneObjectStateSync.CommitLocal(state, network);
        }

        internal bool ShouldActivateWeaponPickup(WeaponPickUp pickup)
        {
            return weaponPickupSync.ShouldActivate(network, pickup);
        }

        internal bool ShouldActivateAlternatePickup(AltPickUp pickup)
        {
            return weaponPickupSync.ShouldActivate(network, pickup);
        }

        internal void RequestDoorOpen(Door door, bool enemy, bool skull)
        {
            doorStateSync.RequestOpen(network, door, enemy, skull);
        }

        internal void BroadcastDoorMutation(Door door, DoorMutation mutation, bool enemy = false, bool skull = false, bool force = false)
        {
            doorStateSync.BroadcastMutation(network, door, mutation, enemy, skull, force);
        }

        private void HandleDoorOpenRequest(uint senderId, byte[] payload)
        {
            Door door;
            bool enemy;
            bool skull;
            if (doorStateSync.TryGetOpenRequest(senderId, payload, network, out door, out enemy, out skull))
                RoomStreaming.OpenForPlayer(door, senderId, enemy, skull);
        }

        public bool RequestEnemyProjectileParry(Projectile projectile) =>
            network.IsConnected && !network.IsHost && enemyProjectileSync.RequestParry(projectile, network);

        public void NotifyEnemyExplosion(Explosion explosion)
        {
            enemyExplosionSync.Broadcast(network, explosion);
        }

        public void ScaleEnemyDamageForCoop(ref float multiplier)
        {
            if (!network.IsHost || !network.IsConnected || CooperativeMode <= 0) return;
            var playerCount = Mathf.Clamp(network.Players.Count, 1, 4);
            var perExtraPlayer = CooperativeMode == 1 ? 0.35f : 0.65f;
            var enemyDurability = 1f + perExtraPlayer * (playerCount - 1);
            multiplier /= enemyDurability;
        }

        private void HandleTraversalClaim(uint senderId, byte[] payload)
        {
            if (senderId == 0 || !network.Players.TryGetValue(senderId, out var player) || player == null ||
                player.Health == 0 || (player.MovementFlags & 4) != 0 || !network.HasFreshPlayerSnapshot(senderId, 1.5f)) return;
            TraversalClaim claim;
            try { claim = TraversalClaimCodec.Decode(payload); }
            catch (System.IO.InvalidDataException) { return; }
            if (!traversalClaimRateLimiter.TryAccept(senderId, Time.unscaledTime) ||
                !traversalClaimSequences.TryAccept(senderId, claim.Sequence)) return;
            var before = new Vector3(claim.BeforeX, claim.BeforeY, claim.BeforeZ);
            var after = new Vector3(claim.AfterX, claim.AfterY, claim.AfterZ);
            var near = (player.Position - before).sqrMagnitude <= 15f * 15f ||
                       (player.Position - after).sqrMagnitude <= 15f * 15f;
            if (!near || !NativeTraversalAuthority.ValidateTraversalClaim(claim, player)) return;
            var rotation = new Quaternion(claim.AfterQx, claim.AfterQy, claim.AfterQz, claim.AfterQw);
            network.ApplyAuthorizedTraversal(senderId, after, rotation, new Vector3(claim.VelocityX, claim.VelocityY, claim.VelocityZ));
        }

        // Where this player really is and looks from, whichever body they play.
        internal Vector3 LocalPosition => PlatformerSync.Active ? PlatformerSync.Position : localPlayer.transform.position;
        internal Camera LocalView
        {
            get
            {
                var outside = PlatformerSync.View;
                return outside != null ? outside : localPlayer != null && localPlayer.cc != null ? localPlayer.cc.cam : Camera.main;
            }
        }
        internal bool RespawnPlatformer()
        {
            if (!PlatformerSync.Respawn()) return false;
            if (!network.IsHost && localPlayer != null) SendLocalVitalsRequest(PlayerVitalsAction.Heal, FullHealRequest, false);
            return true;
        }

        private void RequestSpectatorRespawn()
        {
            if (localPlayer == null || !localPlayer.dead || !network.IsConnected || !CoopDeathPolicy.AllowsManualRespawn(SelectedGameMode) || partyRestartInProgress || partyReloadFromStart) return;
            if (!network.IsHost)
            {
                if (SendLocalVitalsRequest(PlayerVitalsAction.Respawn, 1, false))
                    status = "Respawn requested from host.";
                return;
            }

            localPlayer.Respawn();
            localPlayer.hp = network.MaximumPlayerHealth;
            if (localPlayer.rb != null) localPlayer.rb.velocity = Vector3.zero;
            network.SetAuthoritativePlayerVitals(network.LocalPlayerId, network.MaximumPlayerHealth, false);
            Logger.LogInfo("Host respawned from spectator mode.");
        }

        internal bool InterceptNativeCheckpointRespawn()
        {
            if (!network.IsConnected || localPlayer == null || partyNativeReset) return false;
            if (IsNormalCoop || partyRestartInProgress) return true;
            if (localPlayer.dead) RequestSpectatorRespawn();
            else if (!LevelExitCoordinator.IsExiting && !SceneLoadPatch.IsTransitionInProgress)
            {
                if (!network.IsHost) { EncounterRecovery.RequestManual(this); return true; }
                if (EncounterRecovery.TryGetSpawn(this, out var encounter)) RecoverToEncounterPosition(encounter);
                else
                {
                    var checkpoint = CheckpointCoordinator.GetCurrentCheckpoint(SceneHelper.CurrentScene);
                    if (checkpoint != null) RecoverLocalPlayer(checkpoint.transform.position + Vector3.up * 1.25f,
                        checkpoint.transform.rotation, "checkpoint recovery");
                    else if (hasLastSafePlayerPosition) RecoverLocalPlayer(lastSafePlayerPosition, lastSafePlayerRotation, "manual recovery");
                }
            }
            return true;
        }

        internal bool InterceptDeathRestart()
        {
            if (partyNativeReset) return false;
            if (network.IsConnected && (IsNormalCoop || partyRestartInProgress)) return true;
            if (!network.IsConnected || localPlayer == null || !localPlayer.dead) return false;
            RequestSpectatorRespawn();
            return true;
        }

        internal bool PrepareCoopRespawn(NewMovement movement)
        {
            if (!network.IsConnected || movement != localPlayer) return true;
            if (partyNativeReset) { spectator.PrepareForRespawn(); return true; }
            if (IsNormalCoop && movement.dead && !applyingAuthoritativeVitals && !checkpointReviveAuthorized && !pendingSceneVitalsReset) return false;
            if (!network.IsHost && !applyingAuthoritativeVitals && movement.dead)
            {
                SendLocalVitalsRequest(PlayerVitalsAction.Respawn, 1, false);
                return false;
            }
            spectator.PrepareForRespawn();
            return true;
        }

        internal void FinishCoopRespawn(NewMovement movement)
        {
            if (!network.IsConnected || movement != localPlayer || movement.dead || partyNativeReset) return;
            var checkpoint = CheckpointCoordinator.GetCurrentCheckpoint(SceneHelper.CurrentScene);
            var destination = hasLastSafePlayerPosition ? lastSafePlayerPosition : movement.transform.position;
            var yaw = hasLastSafePlayerPosition ? lastSafePlayerRotation.eulerAngles.y : movement.transform.eulerAngles.y;
            if (checkpoint != null)
            {
                destination = checkpoint.transform.position + checkpoint.transform.up * 1.25f;
                yaw = checkpoint.transform.eulerAngles.y + checkpoint.additionalSpawnRotation;
                if (checkpoint.toActivate != null) checkpoint.toActivate.SetActive(true);
            }
            Vector3 encounterSpawn;
            if (!IsNormalCoop && EncounterRecovery.TryGetSpawn(this, out encounterSpawn)) destination = encounterSpawn;
            movement.enabled = true;
            movement.activated = true;
            if (movement.transform.parent != null && movement.GetComponentInParent<GoreZone>() != null)
                movement.transform.SetParent(null, true);
            movement.rb.isKinematic = false;
            movement.rb.constraints = RigidbodyConstraints.FreezeRotation;
            movement.rb.angularVelocity = Vector3.zero;
            movement.rb.velocity = Vector3.zero;
            movement.rb.SetCustomGravityMode(false);
            var gravity = checkpoint != null && checkpoint.gravity.sqrMagnitude > 0.001f ? checkpoint.gravity : Physics.gravity;
            if (checkpoint != null && gravity.sqrMagnitude > 0.001f)
            {
                movement.rb.SetCustomGravity(gravity);
                movement.rb.SetCustomGravityMode(true);
            }
            movement.cc.enabled = true;
            movement.cc.activated = true;
            movement.cc.gravityRotation = gravity.sqrMagnitude > 0.001f
                ? Quaternion.FromToRotation(Vector3.down, gravity.normalized) : Quaternion.identity;
            movement.cc.gravityVec = gravity.sqrMagnitude > 0.001f ? gravity.normalized : Vector3.down;
            movement.cc.rotationOffset = Quaternion.identity;
            movement.cc.transitionRotationZ = movement.cc.transitionRotationZSmooth = 0f;
            movement.cc.tiltRotationZ = movement.cc.tiltRotationZSmooth = 0f;
            movement.cc.ResetCamera(yaw);
            movement.cc.ApplyRotations();
            movement.cc.StopShake();
            movement.cc.ResetToDefaultPos();
            if (movement.cc.cam != null) movement.cc.cam.useOcclusionCulling = true;
            lastLocalRespawnAt = Time.unscaledTime;
            if (!network.IsHost) ScheduleCheckpointWorldResyncAfterRespawn();
            RecoverLocalPlayer(destination, movement.cc.gravityRotation * Quaternion.Euler(0f, yaw, 0f), "co-op respawn");
            teamWipeTimer = 0f;
            restartRequested = false;
            if (network.IsHost) OnLocalPlayerVitalsChanged(movement);
            RestoreCoopGameplayCursor();
        }

        private void HandlePlayerAnimation(uint senderId, byte[] payload)
        {
            if (!network.HasFreshPlayerSnapshot(senderId, 0.5f)) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || (player.MovementFlags & 4) != 0) return;
            if (!animationRateLimiter.TryAccept(senderId, Time.unscaledTime)) return;
            var animation = PlayerAnimationCodec.Decode(payload);
            if (animation.Action == PlayerAnimationAction.Punch) RemoteSpearLatch.NotePunch(senderId);
            if (animation.Action == PlayerAnimationAction.Punch)
                ApplyFriendlyFire(senderId, new WeaponFireEvent { WeaponSlot = 0, AimRotation = player.ViewRotation });
            PlayRemotePlayerAnimation(senderId, animation);
            var relayPayload = PlayerAnimationCodec.EncodeRelay(senderId, animation);
            if (PlayerAnimationCodec.RequiresReliableDelivery(animation.Action))
                network.BroadcastReliable(MessageType.PlayerAnimation, relayPayload);
            else
                network.BroadcastUnreliable(MessageType.PlayerAnimation, relayPayload);
        }

        private void PlayRemotePlayerAnimation(uint playerId, PlayerAnimationEvent animation)
        {
            RemotePlayerVisual visual;
            if (remoteViews.TryGetValue(playerId, out visual) && visual != null)
            {
                RecordReplayAnimation(playerId, animation);
                visual.PlayPlayerAnimation(animation);
                return;
            }
            Queue<PlayerAnimationEvent> queued;
            if (!pendingRemoteAnimations.TryGetValue(playerId, out queued))
            {
                queued = new Queue<PlayerAnimationEvent>(4);
                pendingRemoteAnimations[playerId] = queued;
            }
            while (queued.Count >= 8) queued.Dequeue();
            queued.Enqueue(animation);
        }

        private void HandleWeaponFire(uint senderId, byte[] payload)
        {
            if (!network.HasFreshPlayerSnapshot(senderId, 0.5f)) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || (player.MovementFlags & 4) != 0) return;
            var record = WeaponFireCodec.DecodeRecord(payload);
            record.OwnerPlayerId = senderId;
            if (record.Kind == WeaponEffectKind.Fire)
            {
                var fire = record.Fire;
                fire.OwnerPlayerId = senderId;
                if (!WeaponInventoryPolicy.IsUnlocked(player.WeaponInventoryMask, fire.WeaponSlot, fire.WeaponVariation)) return;
                if (!WeaponFireCodec.IsPlausibleAimRotation(fire.AimRotation, player.ViewRotation)) return;
                if (!WeaponFireCodec.IsFirePointNearShooter(fire, player.Position)) return;
                if (!fireRateLimiter.TryAccept(senderId, Time.unscaledTime)) return;
                PlayRemoteWeaponFire(senderId, fire);
                ApplyFriendlyFire(senderId, fire);
                network.BroadcastUnreliable(MessageType.WeaponFire, WeaponFireCodec.EncodeRelay(senderId, fire));
                return;
            }
            if (record.Kind == WeaponEffectKind.Beam)
            {
                record.Beam.OwnerPlayerId = senderId;
                if (!WeaponInventoryPolicy.IsUnlocked(player.WeaponInventoryMask, record.Beam.WeaponSlot, record.Beam.WeaponVariation) ||
                    !WeaponFireCodec.IsBeamNearShooter(record.Beam, player.Position)) return;
            }
            else
            {
                record.Explosion.OwnerPlayerId = senderId;
                if (!WeaponFireCodec.IsExplosionNearShooter(record.Explosion, player.Position)) return;
            }
            if (!weaponEffectRateLimiter.TryAccept(senderId, Time.unscaledTime)) return;
            PlayRemoteWeaponEffect(record);
            var relay = WeaponFireCodec.EncodeRelay(senderId, record);
            if (record.Kind == WeaponEffectKind.Explosion) network.BroadcastReliable(MessageType.WeaponFire, relay);
            else network.BroadcastUnreliable(MessageType.WeaponFire, relay);
        }

        private void PlayRemoteWeaponEffect(WeaponEffectRecord record)
        {
            if (record == null) return;
            if (record.Kind == WeaponEffectKind.Fire) { PlayRemoteWeaponFire(record.OwnerPlayerId, record.Fire); return; }
            RemotePlayerVisual visual;
            if (!remoteViews.TryGetValue(record.OwnerPlayerId, out visual) || visual == null) return;
            if (record.Kind == WeaponEffectKind.Beam) visual.PlayWeaponBeam(record.Beam);
            else if (record.Kind == WeaponEffectKind.Explosion) visual.PlayWeaponExplosion(record.Explosion);
        }

        private void PlayRemoteWeaponFire(uint playerId, WeaponFireEvent fire)
        {
            RemotePlayerVisual visual;
            RecordReplayFire(playerId, fire);
            if (remoteViews.TryGetValue(playerId, out visual) && visual != null)
                visual.PlayWeaponFire(fire.WeaponSlot, fire.WeaponVariation, fire.FireKind, fire.AimRotation, fire.WeaponAlternate,
                    fire.Detail, fire.HasPoint, fire.Point);
        }

        private void ApplyFriendlyFire(uint shooterId, WeaponFireEvent fire)
        {
            if (!network.IsHost || !network.SceneSnapshotSyncReady) return;
            PlayerSnapshot shooter;
            if (!network.Players.TryGetValue(shooterId, out shooter) || (shooter.MovementFlags & 4) != 0) return;
            var origin = shooterId == network.LocalPlayerId && localPlayer != null && localPlayer.cc != null && localPlayer.cc.cam != null
                ? localPlayer.cc.cam.transform.position : shooter.Position + Vector3.up * 0.65f;
            var direction = fire.AimRotation * Vector3.forward;
            PlayerSnapshot victim = null; var closest = FriendlyFirePolicy.Range(fire.WeaponSlot);
            foreach (var candidate in network.Players.Values)
            {
                if (candidate.PlayerId == shooterId || candidate.Health == 0 || (candidate.MovementFlags & 4) != 0 ||
                    (candidate.PlayerId != network.LocalPlayerId && !network.HasFreshPlayerSnapshot(candidate.PlayerId, 1f))) continue;
                float distance;
                if (FriendlyFirePolicy.Intersects(origin, direction, candidate.Position, closest, fire.WeaponSlot == 2 ? 1.1f : 0.55f, out distance))
                { victim = candidate; closest = distance; }
            }
            if (victim == null) return;
            foreach (var obstacle in Physics.RaycastAll(origin, direction, closest, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (obstacle.collider.GetComponentInParent<NewMovement>() != null || obstacle.collider.GetComponentInParent<RemotePlayerVisual>() != null) continue;
                return;
            }
            PublishPlayerBlood(victim.PlayerId, origin + direction * closest, direction);
            if (!FriendlyFireEnabled) return;
            var damage = FriendlyFirePolicy.Damage(fire.WeaponSlot, fire.FireKind);
            if (victim.PlayerId == network.LocalPlayerId && localPlayer != null)
                localPlayer.GetHurt(damage, false, 0f, false, false, 0f, true);
            else GuestCombat.Hurt(network, victim, damage, PlayerVitalsCause.Versus);
        }

        internal EnemyDamageCapture CaptureHostEnemyDamage(EnemyIdentifier enemy, GameObject target, Vector3 force, Vector3 hitPoint,
            float multiplier, bool explode, float critical, GameObject source, bool ignoreScale, bool fromExplosion)
        {
            if (!network.IsConnected || !network.IsHost || network.Players.Count <= 1) return null;
            PlayerSnapshot shooter;
            network.Players.TryGetValue(network.LocalPlayerId, out shooter);
            try { return DamageRequestAuthority.Capture(enemy, enemySync, shooter, target, force, hitPoint, multiplier, explode, critical, source, ignoreScale, fromExplosion); }
            catch (Exception error) { Logger.LogWarning("Native host hit capture failed: " + error.Message); return null; }
        }

        internal void TrackEnemyProjectile(Projectile projectile, bool active)
        {
            if (network.IsConnected && network.IsHost) enemyProjectileSync.Track(projectile, active);
        }

        internal void NotifyHostEnemyDeath(EnemyIdentifier enemy)
        {
            if (!network.IsHost || !network.IsConnected || network.Players.Count <= 1 || enemy == null) return;
            // DeliverDamage publishes its completed hit (including fatal gore).
            // An earlier bare death would turn the replica into a corpse before
            // that hit can reach its original limb.
            if (DamageRequestAuthority.IsCapturingNativeDamage) return;
            try
            {
                var id = enemySync.EnsureNetworkId(enemy);
                enemySync.BroadcastNativeDamage(network, id, EnemyIdentityKey.For(enemy.transform), (int)enemy.enemyType,
                    enemy.transform.position, enemy.transform.rotation, 0f, true, 0f, null);
            }
            catch (Exception error) { Logger.LogWarning("Enemy death replication will retry on the host scan: " + error.Message); }
        }

        internal void PublishHostEnemyDamage(EnemyDamageCapture capture)
        {
            try { DamageRequestAuthority.Publish(capture, network, enemySync); }
            catch (Exception error) { Logger.LogWarning("Native hit replication failed: " + error.Message); }
        }

        internal uint GetEnemyNetworkId(EnemyIdentifier enemy) => enemySync.EnsureNetworkId(enemy);
        internal EnemyIdentifier FindNetworkEnemy(uint id) => enemySync.Find(id);
        internal uint FindEnemyNetworkId(EnemyIdentifier enemy) => network.IsHost ? enemySync.EnsureNetworkId(enemy) : enemySync.TryGetNetworkId(enemy, out var id) ? id : 0;

        public bool TryRelayEnemyDamage(EnemyIdentifier enemy, GameObject target, Vector3 force, Vector3 hitPoint,
            float multiplier, bool tryForExplode, float critMultiplier, GameObject sourceWeapon,
            bool ignoreTotalDamageTakenMultiplier, bool fromExplosion)
        {
            if (enemy == null || enemy.dead || !enemy.gameObject.activeInHierarchy || !network.IsConnected ||
                enemy.gameObject.scene != SceneManager.GetActiveScene()) return false;
            uint id;
            enemySync.TryGetNetworkId(enemy, out id);
            unchecked { if (++nextDamageRequestSequence == 0) nextDamageRequestSequence = 1; }
            PlayerSnapshot shooter;
            if (!network.Players.TryGetValue(network.LocalPlayerId, out shooter) || shooter == null)
                shooter = new PlayerSnapshot { PlayerId = network.LocalPlayerId, Position = localPlayer != null ? localPlayer.transform.position : Vector3.zero,
                    ViewRotation = localPlayer != null && localPlayer.cc != null && localPlayer.cc.cam != null ? localPlayer.cc.cam.transform.rotation : Quaternion.identity,
                    WeaponName = localGun != null && localGun.currentWeapon != null ? localGun.currentWeapon.name : "Unarmed" };
            var origin = localPlayer != null && localPlayer.cc != null && localPlayer.cc.cam != null ? localPlayer.cc.cam.transform.position : shooter.Position;
            var payload = DamageRequestCodec.Encode(nextDamageRequestSequence, id, enemy, target, shooter, origin, force, hitPoint,
                multiplier, tryForExplode, critMultiplier, sourceWeapon, ignoreTotalDamageTakenMultiplier, fromExplosion);
            if (!network.SendToHost(MessageType.DamageRequest, payload) && pendingDamage.Count < 512) pendingDamage.Enqueue(payload);
            clientHitFeedbackUntil = Time.unscaledTime + 0.09f;
            return true;
        }

        private void FlushPendingDamage()
        {
            if (!network.IsConnected) { pendingDamage.Clear(); return; }
            var count = pendingDamage.Count;
            for (var i = 0; i < count; i++)
            {
                var payload = pendingDamage.Dequeue();
                if (!network.SendToHost(MessageType.DamageRequest, payload)) { pendingDamage.Enqueue(payload); break; }
            }
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= ForwardUnityLog;
            ClearNativeInfoHud(); DestroyOverlayHud();
            EndCinemaCamera(); StopReplayRecording(); ReleaseReplayPlayback();
            ResetSlashCheats();
            ResetVoice();
            microphoneMonitor.Dispose();
            voiceCapture.Dispose(); voiceDecoded.Dispose();
            NativeMechanisms.Reset();
            if (showPanel) SetPanelVisible(false);
            RestoreTerminalMovementRule();
            DestroyNativeTerminal();
            var gameStateManager = GameStateManager.Instance;
            if (gameStateManager != null && gameStateManager.IsStateActive(MultiplayerPanelStateKey))
                gameStateManager.PopState(MultiplayerPanelStateKey);
            if (gameStateManager != null && gameStateManager.IsStateActive(LevelOverlayStateKey))
                gameStateManager.PopState(LevelOverlayStateKey);
            new HarmonyLib.Harmony(PluginGuid).UnpatchSelf();
            SessionDifficultyOverride.Clear();
            enemyProjectileSync.Reset();
            doorStateSync.Reset();
            weaponPickupSync.Reset();
            if (appearancePreview != null) appearancePreview.Dispose();
            appearancePreview = null;
            if (Instance == this) Instance = null;
            network.StatusChanged -= OnNetworkStatus;
            network.PlayerJoined -= OnPlayerJoined;
            network.PlayerLeft -= OnPlayerLeft;
            network.PlayerLifecycleChanged -= OnPlayerLifecycleChanged;
            network.LocalPositionReconciled -= OnLocalPositionReconciled;
            network.MessageReceived -= OnMeasuredNetworkMessage;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            network.Dispose();
            RemoteStrike.Shutdown();
            DisposeSteam();
            RestoreBackgroundExecution();
            fireRateLimiter.Clear(); weaponEffectRateLimiter.Clear(); localWeaponEffectRateLimiter.Clear();
            damageRequestSequences.Clear();
            playerVitalsRequestSequences.Clear();
            traversalClaimSequences.Clear();
            traversalClaimRateLimiter.Clear();
            ResetVitalsSession();
            damageRequestRateLimiter.Clear();
            resyncRequestRateLimiter.Clear();
            playerVitalsRateLimiter.Clear();
            ResetSecretBonusSession();
            ClearRemotePlayers();
            if (panelTexture != null) Destroy(panelTexture);
            if (accentTexture != null) Destroy(accentTexture);
            if (accentHoverTexture != null) Destroy(accentHoverTexture);
            if (scrimTexture != null) Destroy(scrimTexture);
        }

        [HarmonyLib.HarmonyPatch(typeof(OptionsManager), "Update")]
        private static class RouteBloodlinkPauseKeyPatch
        {
            private static bool Prefix(OptionsManager __instance)
            {
                var plugin=Instance;
                return plugin==null||UI.NativePauseRoutingPolicy.AllowNativeUpdate(__instance.mainMenu,
                    plugin.showPanel||plugin.loadingOverlayInputActive||plugin.chatTyping,
                    plugin.bloodlinkEscapeConsumedFrame,Time.frameCount);
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.UnPause))]
        private static class UnpauseMenuInputPatch
        {
            private static void Postfix(OptionsManager __instance)
            {
                var plugin=Instance;if(plugin==null||__instance.mainMenu||__instance.paused)return;
                plugin.nativeResumeSource=__instance;plugin.nativeResumeRequested=true;plugin.RequestGameplayInputRestore();
            }
        }

        private static class EnforceMultiplayerPanelInputStatePatch
        {
            private static bool playerActionsCaptured;
            private static bool savedUi, savedMovement, savedFist, savedWeapon, savedHud;

            internal static void Apply(GameStateManager manager)
            {
                InputManager inputManager = null;
                if (MonoSingleton<InputManager>.TryGetInstance(out inputManager) && inputManager.InputSource != null)
                {
                    if (!playerActionsCaptured)
                    {
                        var previous = inputManager.InputSource.Actions;
                        savedUi = previous.UI.enabled; savedMovement = previous.Movement.enabled;
                        savedFist = previous.Fist.enabled; savedWeapon = previous.Weapon.enabled; savedHud = previous.HUD.enabled;
                        playerActionsCaptured = true;
                    }
                    var actions = inputManager.InputSource.Actions;
                    actions.Movement.Disable();actions.Fist.Disable();actions.Weapon.Disable();actions.HUD.Disable();
                    // Escape is in the UI map. Keep it alive so native pause can
                    // always resume after Bloodlink relinquishes the key.
                    actions.UI.Enable();
                }
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }

            internal static void Restore(GameStateManager manager, bool playerLocked, bool cameraLocked, bool cursorLocked)
            {
                var plugin = Instance;
                if (plugin != null && (plugin.showPanel || plugin.loadingOverlayInputActive || plugin.chatTyping))
                {
                    Apply(manager);
                    return;
                }
                InputManager inputManager = null;
                if (playerActionsCaptured && MonoSingleton<InputManager>.TryGetInstance(out inputManager) && inputManager.InputSource != null)
                {
                    var actions = inputManager.InputSource.Actions;
                    if (savedUi) actions.UI.Enable(); else actions.UI.Disable();
                    if (savedMovement) actions.Movement.Enable(); else actions.Movement.Disable();
                    if (savedFist) actions.Fist.Enable(); else actions.Fist.Disable();
                    if (savedWeapon) actions.Weapon.Enable(); else actions.Weapon.Disable();
                    if (savedHud) actions.HUD.Enable(); else actions.HUD.Disable();
                }
                playerActionsCaptured = false;
            }

            private static bool ArePlayerActionsEnabled(InputActions actions)
            {
                return actions.UI.enabled || actions.Movement.enabled || actions.Fist.enabled ||
                    actions.Weapon.enabled || actions.HUD.enabled;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(GameStateManager), "get_PlayerInputLocked")]
        private static class MultiplayerPanelPlayerInputGetterPatch
        {
            private static void Postfix(ref bool __result)
            {
                var plugin = Instance;
                if (plugin != null && plugin.IsUiInputLocked) __result = true;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(GameStateManager), "get_CameraLocked")]
        private static class MultiplayerPanelCameraInputGetterPatch
        {
            private static void Postfix(ref bool __result)
            {
                var plugin = Instance;
                if (plugin != null && plugin.IsUiInputLocked) __result = true;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(GameStateManager), "get_CursorLocked")]
        private static class MultiplayerPanelCursorGetterPatch
        {
            private static void Postfix(ref bool __result)
            {
                var plugin = Instance;
                if (plugin != null && plugin.replayActive) __result = !plugin.replayMouse;
                else if (plugin != null && (plugin.IsUiInputLocked || (plugin.IsConnected && plugin.localPlayer != null && plugin.localPlayer.dead && plugin.spectator.ShowHud))) __result = false;
            }
        }

        [HarmonyLib.HarmonyPatch(typeof(EventSystem), "Update")]
        private static class BlockUnderlyingGameUiWhileBloodlinkOpenPatch
        {
            private static bool Prefix()
            {
                var plugin = Instance;
                return plugin == null || !plugin.IsUiInputLocked;
            }
        }

        public void OpenMultiplayerPanel()
        {
            SetPanelVisible(true);
        }

        public void LogRejectedClientTransition(string sceneName)
        {
            Logger.LogWarning("Ignored local level transition while connected as a client; the host controls campaign progression (" + sceneName + ").");
        }

        public void LogLevelTransition(string message)
        {
            Logger.LogInfo(message);
        }

        internal void LogIsolatedPreferences(string path)
        {
            Logger.LogWarning("Another ULTRAKILL process holds the shared Preferences/Prefs.json file. This instance is using an isolated preferences profile at '" + path + "'.");
        }

        internal void SetLevelTransitionStatus(string message)
        {
            status = message;
        }

        public void LogMainMenuInjected()
        {
            Logger.LogInfo("Native BLOODLINK button installed in the MUSEUM row using the PLAY sprite and font.");
        }

        public void LogMainMenuButtonSearch(int loadedButtons, bool foundStart, bool foundMuseum, string menuName)
        {
            Logger.LogInfo("Main menu button search: menu='" + menuName + "', loaded UI buttons=" + loadedButtons +
                ", START=" + foundStart + ", MUSEUM=" + foundMuseum + ".");
        }

        public void RequestCheckpoint(CheckPoint checkpoint)
        {
            if (checkpoint != null) CheckpointCoordinator.Request(checkpoint);
        }

        public void BroadcastCheckpointCommit(CheckPoint checkpoint)
        {
            var path = CheckpointCoordinator.GetStablePath(checkpoint);
            if (!string.IsNullOrEmpty(path))
            {
                CheckpointCoordinator.RecordCommit(path, SceneHelper.CurrentScene);
                network.BroadcastReliable(MessageType.CheckpointEvent, CheckpointEventCodec.Encode(CheckpointEventKind.Commit, path, checkpoint.transform.position));
                ReviveNormalCheckpointParty();
            }
        }

        private void HandleCheckpointRequest(uint senderId, byte[] payload)
        {
            if (!network.Players.ContainsKey(senderId) || !network.HasFreshPlayerSnapshot(senderId, 2f) ||
                !network.SceneSnapshotSyncReady || !string.IsNullOrEmpty(SceneHelper.PendingScene)) return;
            var checkpointEvent = CheckpointEventCodec.Decode(payload);
            if (checkpointEvent.Kind != CheckpointEventKind.Request) return;
            PlayerSnapshot player;
            if (!network.Players.TryGetValue(senderId, out player) || (player.MovementFlags & 4) != 0) return;
            var checkpoint = CheckpointCoordinator.Resolve(checkpointEvent.Path, checkpointEvent.HasPosition ? (Vector3?)checkpointEvent.Position : null);
            if (checkpoint == null || !checkpoint.gameObject.scene.isLoaded ||
                checkpoint.gameObject.scene != SceneManager.GetActiveScene() ||
                (player.Position - checkpoint.transform.position).sqrMagnitude > 225f) return;
            if (CheckpointActivationPatch.MustStillRun(checkpoint)) CheckpointActivationPatch.Rearm(checkpoint);
            if (checkpoint.activated)
            {
                network.SendToPlayer(senderId, MessageType.CheckpointEvent,
                    CheckpointEventCodec.Encode(CheckpointEventKind.Commit, CheckpointCoordinator.GetStablePath(checkpoint), checkpoint.transform.position));
                return;
            }
            checkpoint.ActivateCheckPoint();
        }
    }
}










