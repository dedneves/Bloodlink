using System;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using TMPro;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ULTRAKILL.Bloodlink.Core
{
    // The BLOODLINK terminal: a home card with HOST, JOIN, OPTIONS and REPLAYS, and
    // one wide panel for each of them, all cut from the main menu's own button.
    public sealed partial class BloodlinkPlugin
    {
        private GameObject terminalBank, terminalCanvas, terminalPage, terminalModal, terminalMainMenu;
        private Button terminalTemplate;
        private TMP_FontAsset terminalFont;
        private TMP_Text terminalStatus, terminalHeader, terminalMission, terminalPreviewStatus, terminalModalError;
        private RawImage terminalPreview;
        private Image terminalPanelImage;
        private RectTransform terminalPanel, terminalRoomList, terminalScroll;
        private readonly List<Action> terminalBindings = new List<Action>();
        private readonly List<GameObject> terminalRooms = new List<GameObject>();
        private readonly TerminalFlow terminalFlow = new TerminalFlow();
        private int terminalScreen => (int)terminalFlow.Page;
        private int terminalMenuSceneHandle = -1;
        private bool terminalMenuWasActive, terminalModalFocused;
        private string terminalSearch = "", terminalRoomSignature = "";
        private float terminalNextRefresh, terminalIgnoreCancelUntil, terminalLastRoomSearch = -60f, terminalOpacity = .5f;
        private CanvasGroup terminalPageGroup;
        private GameObject terminalPreviousSelection, terminalLastSelection;
        private BepInEx.Configuration.ConfigEntry<float> terminalOpacityConfig, terminalFontScaleConfig;
        private bool NativeTerminalReady => terminalCanvas != null && terminalTemplate != null;
        private float TerminalFontScale => Mathf.Clamp(terminalFontScaleConfig.Value, .85f, 1.25f);

        internal void RegisterNativeTerminalTemplate(Button source, GameObject mainMenu)
        {
            terminalMainMenu = mainMenu;
            terminalMenuSceneHandle = mainMenu.scene.handle;
            if (Steamworks.SteamClient.IsValid && playerName == "Player") playerName = Steamworks.SteamClient.Name;
            CaptureTerminalMapSprites();
            if (terminalTemplate != null) return;
            terminalBank = new GameObject("Bloodlink native menu templates", typeof(RectTransform));
            terminalBank.SetActive(false);
            DontDestroyOnLoad(terminalBank);
            PreserveTerminalMapSprites();
            var copy = NativeMenuButtonFactory.Clone(source, terminalBank.transform, "Native MUSEUM template", "MUSEUM", null);
            terminalTemplate = copy.GetComponent<Button>();
            terminalFont = copy.GetComponentInChildren<TMP_Text>(true).font;
            terminalOpacityConfig = Config.Bind("Interface", "PanelOpacity", 0.5f, "Terminal panel opacity from 0.5 to 1.");
            if (Mathf.Approximately(terminalOpacityConfig.Value, 0.84f) || Mathf.Approximately(terminalOpacityConfig.Value, 0.68f)) terminalOpacityConfig.Value = 0.5f;
            terminalFontScaleConfig = Config.Bind("Interface", "FontScale", 1f, "Terminal font size multiplier from 0.85 to 1.25.");
            if (float.IsNaN(terminalOpacityConfig.Value) || float.IsInfinity(terminalOpacityConfig.Value)) terminalOpacityConfig.Value = 0.5f;
            if (float.IsNaN(terminalFontScaleConfig.Value) || float.IsInfinity(terminalFontScaleConfig.Value)) terminalFontScaleConfig.Value = 1f;
            terminalOpacity = Mathf.Clamp(terminalOpacityConfig.Value, 0.5f, 1f);
            BuildTerminalCanvas();
            if (showPanel) SetNativeTerminalVisible(true);
            Logger.LogInfo("Native terminal templates captured: complete MUSEUM button, sliced sprite and TMP font.");
        }

        private void BuildTerminalCanvas()
        {
            terminalCanvas = new GameObject("Bloodlink SmileOS Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            terminalCanvas.SetActive(false);
            DontDestroyOnLoad(terminalCanvas);
            var canvas = terminalCanvas.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 30000;
            var scaler = terminalCanvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            BuildTerminalInput();
            var dimmer = TerminalRect("Input shield", terminalCanvas.transform, 0, 0, 0, 0);
            dimmer.anchorMin = Vector2.zero; dimmer.anchorMax = Vector2.one;
            dimmer.offsetMin = Vector2.zero; dimmer.offsetMax = Vector2.zero;
            dimmer.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.25f);
            terminalPanel = TerminalRect("Terminal", terminalCanvas.transform, 0, 0, 1180, 650);
            terminalPanel.anchorMin = terminalPanel.anchorMax = new Vector2(0.5f, 0.5f);
            terminalPanel.pivot = new Vector2(0.5f, 0.5f);
            terminalPanel.anchoredPosition = Vector2.zero;
            terminalPanelImage = terminalPanel.gameObject.AddComponent<Image>();
            terminalPanelImage.color = new Color(0, 0, 0, terminalOpacity);
            TerminalBorder(terminalPanel);
            terminalHeader = TerminalLabel(terminalPanel, "BLOODLINK  //  SMILEOS 2.0", 24, 18, 850, 35, 26);
            terminalHeader.enableAutoSizing = true; terminalHeader.fontSizeMin = 14; terminalHeader.enableWordWrapping = false;
            terminalStatus = TerminalLabel(terminalPanel, "OFFLINE", 24, 614, 1132, 26, 16);
        }

        private void SetNativeTerminalVisible(bool visible)
        {
            if (!NativeTerminalReady) return;
            if (visible && !SceneLoadPatch.IsGameLoading && !terminalFlow.IsOpen)
            {
                if (!terminalCanvas.activeSelf) CaptureTerminalInput();
                terminalMenuWasActive = terminalMainMenu != null && terminalMainMenu.activeSelf;
                if (terminalMenuWasActive) terminalMainMenu.SetActive(false);
                terminalCanvas.SetActive(true);
                terminalPanel.gameObject.SetActive(true);
                if (terminalReadinessRoot != null) terminalReadinessRoot.SetActive(false);
                terminalFlow.Open();
                EnsureTerminalInput();
                ShowTerminalScreen(-1);
            }
            else if (!visible && terminalFlow.IsOpen)
            {
                terminalPanel.gameObject.SetActive(false);
                CloseTerminalModal();
                ClearTerminalPage(false);
                terminalFlow.Close();
                if (terminalMenuWasActive && terminalMainMenu != null) terminalMainMenu.SetActive(true);
                terminalMenuWasActive = false;
            }
            UpdateNativeReadiness();
        }

        private void UpdateNativeTerminal()
        {
            if (!showPanel || SceneLoadPatch.IsGameLoading || !NativeTerminalReady || !terminalCanvas.activeSelf) return;
            EnsureTerminalInput();
            // The key being bound is not a command to the terminal.
            if (voiceRebinding || chatRebinding) terminalIgnoreCancelUntil = Time.unscaledTime + .2f;
            if (terminalInputModule.ConsumeCancel() && Time.unscaledTime >= terminalIgnoreCancelUntil)
            {
                // Over a level sync this returns to the sync window, not out of the room.
                if (terminalModal != null) CloseTerminalModal(); else SetPanelVisible(false);
                return;
            }
            KeepTerminalSelectionVisible();
            if (Time.unscaledTime >= terminalNextRefresh)
            {
                terminalNextRefresh = Time.unscaledTime + .2f;
                RefreshTerminalStatus();
                // A binding may replace the page it belongs to, so walk by index.
                for (int i = 0; i < terminalBindings.Count; i++) terminalBindings[i]();
            }
            if (terminalFlow.Page == TerminalPage.Options) UpdateTerminalPreview();
            else if (terminalFlow.Page == TerminalPage.Replays) PumpReplayLibrary();
        }

        private void RefreshTerminalStatus() => NativeMenuKit.SetCaption(terminalStatus,
            (network.IsConnected ? "ONLINE" : Reconnecting ? "RECONNECTING" : network.IsRunning ? "CONNECTING" : "OFFLINE") + "  //  " + status);

        // The mouse scrolls the list itself; keys and controllers move the selection.
        private void KeepTerminalSelectionVisible()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            if (selected == terminalLastSelection) return;
            terminalLastSelection = selected;
            var scroll = selected != null && terminalInputModule.NavigatedByKeys ? selected.GetComponentInParent<ScrollRect>() : null;
            if (scroll == null || selected == scroll.gameObject) return;
            var target = selected.transform;
            while (target.parent != scroll.content) { target = target.parent; if (target == null) return; }
            var rect = (RectTransform)target;
            float top = -rect.anchoredPosition.y, bottom = top + rect.sizeDelta.y, view = scroll.viewport.rect.height, offset = scroll.content.anchoredPosition.y;
            if (top < offset) offset = top - 4f; else if (bottom > offset + view) offset = bottom - view + 4f; else return;
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, Mathf.Clamp(offset, 0f, Mathf.Max(0f, scroll.content.sizeDelta.y - view)));
        }

        private void ClearTerminalPage(bool keepPreview)
        {
            voiceRebinding = chatRebinding = false;
            if (!keepPreview && appearancePreview != null) { appearancePreview.Dispose(); appearancePreview = null; }
            RestoreInvalidColors();
            terminalBindings.Clear(); terminalRooms.Clear(); terminalRoomSignature = "";
            terminalPreview = null; terminalPreviewStatus = null; terminalPreviewRetry = null;
            terminalMission = null; terminalMapImage = null; terminalRoomList = terminalScroll = null;
            terminalRosterContent = null; terminalRosterSignature = ""; terminalPlayerCards.Clear();
            terminalLifeLabels.Clear(); terminalVoiceIndicators.Clear();
            replayRows.Clear(); replayRowsRoot = null;
            if (terminalPage != null) { terminalPage.SetActive(false); Destroy(terminalPage); terminalPage = null; }
        }
        // A half-typed colour is not kept when its field goes away.
        private void RestoreInvalidColors()
        {
            if (!TerminalInputRules.IsRgb(primaryColorText)) primaryColorText = primaryColorConfig.Value;
            if (!TerminalInputRules.IsRgb(secondaryColorText)) secondaryColorText = secondaryColorConfig.Value;
            if (!TerminalInputRules.IsRgb(lightColorText)) lightColorText = lightColorConfig.Value;
        }

        private void ShowTerminalScreen(int screen)
        {
            if (!NativeTerminalReady) return;
            CloseTerminalModal();
            // Showing the open page again (another text size) stays where the list was.
            var place = terminalPage != null && terminalScroll != null && screen == terminalScreen ? terminalScroll.anchoredPosition : Vector2.zero;
            if (!terminalFlow.Navigate(screen)) return;
            ClearTerminalPage(screen == 2);
            var bounds = screen < 0 ? TerminalLayout.Home : TerminalLayout.Full;
            terminalPanel.sizeDelta = new Vector2(bounds.Width, bounds.Height);
            var headerRect = (RectTransform)terminalHeader.transform;
            headerRect.sizeDelta = new Vector2(bounds.Width - 48, 35);
            terminalHeader.fontSizeMax = (screen < 0 ? 20 : 26) * TerminalFontScale;
            var statusRect = (RectTransform)terminalStatus.transform;
            statusRect.sizeDelta = new Vector2(bounds.Width - 48, 26);
            statusRect.anchoredPosition = new Vector2(24, -(bounds.Height - 36));
            terminalPage = TerminalRect("Page", terminalPanel, 0, 62, bounds.Width, bounds.Height - 110).gameObject;
            terminalPageGroup = terminalPage.AddComponent<CanvasGroup>();
            RefreshTerminalStatus();
            if (screen < 0) { BuildTerminalHome(); return; }
            TerminalButton(terminalPage.transform, "HOST", 20, 0, 220, 42, () => ShowTerminalScreen(0));
            TerminalButton(terminalPage.transform, "JOIN", 250, 0, 220, 42, () => ShowTerminalScreen(1));
            TerminalButton(terminalPage.transform, "OPTIONS", 480, 0, 220, 42, () => ShowTerminalScreen(2));
            TerminalButton(terminalPage.transform, "VOLTAR", 710, 0, 220, 42, () => ShowTerminalScreen(-1));
            TerminalButton(terminalPage.transform, "FECHAR", 940, 0, 220, 42, () => SetPanelVisible(false));
            if (screen == 0) BuildTerminalHost();
            else if (screen == 1) BuildTerminalJoin();
            else if (screen == 3) BuildTerminalReplays();
            else BuildTerminalOptions();
            if (terminalScroll != null) terminalScroll.anchoredPosition = place;
        }

        private void BuildTerminalHome()
        {
            var card = TerminalCard(terminalPage.transform, "B L O O D L I N K", 20, 0, 420, 450);
            TerminalButton(card, "HOST", 28, 80, 364, 60, () => ShowTerminalScreen(0));
            TerminalButton(card, "JOIN", 28, 150, 364, 60, () => ShowTerminalScreen(1));
            TerminalButton(card, "OPTIONS", 28, 220, 364, 60, () => ShowTerminalScreen(2));
            TerminalButton(card, "REPLAYS", 28, 290, 364, 60, () => ShowTerminalScreen(3));
            TerminalButton(card, "FECHAR", 28, 360, 364, 48, () => SetPanelVisible(false));
#if BLOODLINK_LOCAL_TEST
            var local = TerminalCard(terminalPage.transform, "LOCAL TEST", TerminalLayout.LocalTest);
            TerminalButton(local, "LOCAL HOST", 28, 80, 344, 60, () => StartLocalTestSession(true));
            TerminalButton(local, "LOCAL JOIN", 28, 150, 344, 60, () => StartLocalTestSession(false));
            TerminalLabel(local, "127.0.0.1  //  THIS COMPUTER ONLY", 28, 218, 344, 28, 14);
#endif
        }

        private bool TerminalRoomClosed() => !steamStartPending && !steamSearchPending && !network.IsRunning;
        private bool TerminalHostRules() => !network.IsRunning || network.IsHost;

        private void BuildTerminalHost()
        {
            var map = TerminalCard(terminalPage.transform, "M A P A", TerminalLayout.Map);
            var imageBounds = TerminalLayout.MapImage;
            terminalMapImage = TerminalRect("Native level preview", map, imageBounds.X, imageBounds.Y, imageBounds.Width, imageBounds.Height).gameObject.AddComponent<Image>();
            terminalMapImage.preserveAspect = true; terminalMapImage.raycastTarget = false;
            var nameBounds = TerminalLayout.MapName;
            terminalMission = TerminalLabel(map, "", nameBounds.X, nameBounds.Y, nameBounds.Width, nameBounds.Height, 21);
            BindTerminal(RefreshTerminalMission);
            var previous = TerminalButton(map, "<", 18, TerminalLayout.MapArrows.Y, 116, 40, () => { StepTerminalMission(-1); PublishTerminalSessionRules(); RefreshTerminalMission(); });
            var next = TerminalButton(map, ">", 146, TerminalLayout.MapArrows.Y, 116, 40, () => { StepTerminalMission(1); PublishTerminalSessionRules(); RefreshTerminalMission(); });
            var launch = TerminalButton(map, "HOST", 18, 334, 244, 46, () =>
            {
                if (!network.IsRunning) StartSteamHost();
                else if (network.IsHost && network.IsConnected) { SetPanelVisible(false); LoadSelectedStartLevel(); }
                terminalNextRefresh = 0f;
            });
            var ready = TerminalButton(map, "PRONTO", 18, 390, 244, 32, () =>
            {
                if (!SceneLoadPatch.CanManuallyReady) return;
                SceneLoadPatch.MarkLocalReady(); SetPanelVisible(false);
            });
            var leave = TerminalButton(map, "FECHAR SALA", 18, 430, 244, 32, () => { DisconnectSession(); terminalNextRefresh = 0f; });
            BindTerminal(() =>
            {
                previous.interactable = next.interactable = TerminalHostRules() && SelectedGameMode != 1;
                SetTerminalButtonText(launch, network.IsHost ? "START" : steamStartPending || steamSearchPending ? "PLEASE WAIT..." : network.IsConnected ? "WAITING FOR HOST" : "HOST");
                launch.interactable = !steamStartPending && !steamSearchPending && TerminalHostRules();
                ready.interactable = SceneLoadPatch.CanManuallyReady;
                SetTerminalButtonText(ready, SceneLoadPatch.IsLocallyReady ? "VOCÊ ESTÁ PRONTO" : "PRONTO");
                leave.interactable = network.IsRunning || Reconnecting;
                SetTerminalButtonText(leave, network.IsHost ? "FECHAR SALA" : "SAIR DA SALA");
            });

            var settings = TerminalCard(terminalPage.transform, "C O N F I G U R A Ç Õ E S", TerminalLayout.Settings);
            var content = terminalScroll = TerminalScroll(settings, 12, 52, 496, 404, 752);
            TerminalChoice(content, "DESTINATION", 0, () => SelectedGameMode == 1 ? "MUSEUM / CHESS" :
                SecretMissionCatalog.IsActivity(startMissionNumber) ? SecretMissionCatalog.NumberLabel(startMissionNumber) : "CAMPAIGN",
                new[] { "CAMPAIGN", "SANDBOX", "CYBER GRIND" }, choice =>
                {
                    if (!TerminalHostRules()) return;
                    if (SelectedGameMode == 1) gameModeConfig.Value = 0;
                    if (choice == 1) startMissionNumber = SecretMissionCatalog.Sandbox;
                    else if (choice == 2) startMissionNumber = SecretMissionCatalog.CyberGrind;
                    else if (SecretMissionCatalog.IsActivity(startMissionNumber)) startMissionNumber = 1;
                    PublishTerminalSessionRules();
                }, TerminalHostRules);
            TerminalFieldRow(content, "SEU NOME", 52, () => playerName, 24, value => playerName = value, false, TerminalRoomClosed);
            TerminalFieldRow(content, "NOME DA SALA", 104, () => lobbyName, 40, value => lobbyName = value, false, TerminalRoomClosed);
            TerminalSetting(content, "VISIBILIDADE", 156, () => isPublic ? "PÚBLICA" : "PRIVADA", () => isPublic = !isPublic, TerminalRoomClosed);
            TerminalFieldRow(content, "PASSWORD", 208, () => password, 32, value => password = value, true, TerminalRoomClosed);
            TerminalChoice(content, "GAME MODE", 260, () => SelectedGameMode == 1 ? "CHESS" : SelectedGameMode == 2 ? "CHAOS" : "NORMAL",
                new[] { "NORMAL", "CHESS", "CHAOS" }, choice =>
                {
                    if (!TerminalHostRules()) return;
                    gameModeConfig.Value = choice; PublishTerminalSessionRules();
                }, TerminalHostRules);
            TerminalChoice(content, "PLAYERS", 312, () => maxPlayers + " / 4",
                new[] { "2 PLAYERS", "3 PLAYERS", "4 PLAYERS" }, choice => maxPlayers = choice + 2, TerminalRoomClosed);
            TerminalSetting(content, "FOGO AMIGO", 364, () => (network.IsConnected ? FriendlyFireEnabled : friendlyFireConfig.Value) ? "ATIVADO" : "DESATIVADO", () =>
            {
                if (!TerminalHostRules()) return;
                friendlyFireConfig.Value = !friendlyFireConfig.Value; PublishTerminalSessionRules();
            }, TerminalHostRules);
            TerminalChoice(content, "DIFICULDADE", 416, () => ((GameDifficulty)Mathf.Clamp(network.IsConnected && !network.IsHost ? SessionDifficulty : sessionDifficultyConfig.Value, 0, 4)).GetDifficultyName(),
                Enumerable.Range(0, 5).Select(level => ((GameDifficulty)level).GetDifficultyName()).ToArray(), choice => sessionDifficultyConfig.Value = choice, TerminalHostRules);
            TerminalChoice(content, "PERFIL CO-OP", 468, () => new[] { "CLASSIC", "BALANCED", "CHAOS" }[Mathf.Clamp(network.IsConnected && !network.IsHost ? CooperativeMode : cooperativeModeConfig.Value, 0, 2)],
                new[] { "CLASSIC", "BALANCED", "CHAOS" }, choice => cooperativeModeConfig.Value = choice, TerminalHostRules);
            TerminalSetting(content, "ROOM CODE", 520, () => string.IsNullOrEmpty(CurrentOnlineRoomId) ? BloodlinkLocalization.Text("NO CODE") : CurrentOnlineRoomId, CopyRoomCode, () => !string.IsNullOrEmpty(CurrentOnlineRoomId), false);
            TerminalChoice(content, "VELOCIDADE", 578, () => Mathf.RoundToInt(TerminalPlayerSpeed * 100) + "%",
                new[] { "50%", "75%", "100%", "125%", "150%" }, choice => SetTerminalPlayerSpeed(0.5f + choice * 0.25f), TerminalHostRules);
            TerminalButton(content, "RESSINCRONIZAR MUNDO", 0, 642, 474, 42, RequestWorldResync);
            TerminalSetting(content, "STEAM FRIENDS", 698, () => "INVITE", () => { if (ulong.TryParse(CurrentOnlineRoomId, out var lobby)) SteamFriends.OpenGameInviteOverlay(lobby); },
                () => SteamClient.IsValid && !string.IsNullOrEmpty(CurrentOnlineRoomId));
            var players = TerminalCard(terminalPage.transform, "P L A Y E R S", TerminalLayout.Players);
            terminalRosterContent = TerminalScroll(players, 12, 58, 284, 340, 650);
            BindTerminal(RefreshTerminalPlayerCards);
            var copy = TerminalButton(players, "COPIAR CÓDIGO", 16, 406, 276, 42, CopyRoomCode);
            BindTerminal(() => copy.interactable = !string.IsNullOrEmpty(CurrentOnlineRoomId));
        }
        private void CopyRoomCode() { GUIUtility.systemCopyBuffer = CurrentOnlineRoomId; status = "Room code copied."; }
        private void RefreshTerminalMission()
        {
            Sprite sprite = null;
            if (SelectedGameMode == 1) NativeMenuKit.SetCaption(terminalMission, "MUSEUM / CHESS");
            else
            {
                terminalMissionNumbers.TryGetValue(startMissionNumber, out var number);
                terminalMissionNames.TryGetValue(startMissionNumber, out var name);
                NativeMenuKit.SetCaption(terminalMission, (number ?? "?") + ": " + (name ?? "MAP NOT AVAILABLE IN THIS INSTALLATION"));
                terminalMapSprites.TryGetValue(startMissionNumber, out sprite);
            }
            if (terminalMapImage.sprite != sprite) terminalMapImage.sprite = sprite;
            terminalMapImage.color = sprite != null ? Color.white : Color.clear;
        }

        private void BuildTerminalJoin()
        {
            var card = TerminalCard(terminalPage.transform, "STEAM ROOMS", 20, 58, 1140, 470);
            card.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.1f, 0.75f);
            TerminalInput(card, "Pesquisar...", terminalSearch, 18, 58, 520, 42, 40, value => { terminalSearch = value; terminalRoomSignature = ""; terminalNextRefresh = 0f; });
            var refresh = TerminalButton(card, "ATUALIZAR", 554, 58, 210, 42, () => { if (TerminalRoomClosed()) RefreshRoomBrowser(); });
            TerminalButton(card, "JOIN VIA CODE", 780, 58, 340, 42, ShowRoomCodeJoinModal);
            TerminalLabel(card, "SALA / MAPA                              PLAYERS               PING", 18, 120, 1100, 28, 16);
            terminalRoomList = terminalScroll = TerminalScroll(card, 18, 158, 1100, 294, 294);
            if (TerminalRoomClosed() && Time.unscaledTime - terminalLastRoomSearch > 8f) RefreshRoomBrowser();
            BindTerminal(() => { refresh.interactable = TerminalRoomClosed(); RefreshTerminalRooms(); });
        }

        private void RefreshTerminalRooms()
        {
            if (terminalRoomList == null) return;
            var rooms = steamRooms.Where(room => string.IsNullOrEmpty(terminalSearch) ||
                (room.Name ?? "").IndexOf(terminalSearch, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (room.HostName ?? "").IndexOf(terminalSearch, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            var signature = steamSearchPending + ":" + steamStartPending + ":" + network.IsRunning + ":" + terminalSearch + ":" +
                string.Join("|", rooms.Select(room => room.SteamLobbyId + room.Name + room.PlayerCount + room.RequiresPassword + room.MapName));
            if (signature == terminalRoomSignature) return;
            terminalRoomSignature = signature;
            foreach (var item in terminalRooms) if (item != null) { item.SetActive(false); Destroy(item); }
            terminalRooms.Clear();
            terminalRoomList.sizeDelta = new Vector2(terminalRoomList.sizeDelta.x, Mathf.Max(294, rooms.Length * 62));
            if (rooms.Length == 0) terminalRooms.Add(TerminalLabel(terminalRoomList, steamSearchPending ? "Searching Steam rooms..." : "NENHUMA SALA ENCONTRADA", 0, 12, 1048, 42, 20).gameObject);
            for (var i = 0; i < rooms.Length; i++)
            {
                var room = rooms[i];
                var button = TerminalButton(terminalRoomList, "", 0, i * 62, 1068, 52, () =>
                {
                    if (!TerminalRoomClosed()) return;
                    if (room.RequiresPassword) ShowPasswordModal(room); else { password = ""; JoinSteamRoom(room); }
                });
                button.interactable = TerminalRoomClosed();
                TerminalLabel(button.transform, room.Name + (room.RequiresPassword ? BloodlinkLocalization.Text(" [PASSWORD]") : ""), 18, 3, 710, 27, 21, false);
                TerminalLabel(button.transform, room.MapName + "  /  " + room.HostName, 18, 29, 710, 20, 15, false);
                TerminalLabel(button.transform, room.PlayerCount + "/" + room.MaxPlayers, 760, 12, 100, 30, 22);
                var ping = TerminalLabel(button.transform, room.PingMilliseconds >= 0 ? room.PingMilliseconds + " MS" : "P2P", 900, 12, 146, 30, 22);
                ping.alignment = TextAlignmentOptions.MidlineRight;
                terminalRooms.Add(button.gameObject);
            }
        }

        private void BuildTerminalOptions()
        {
            var previewCard = TerminalCard(terminalPage.transform, "V 1   /   P R E V I E W", 20, 58, 570, 470);
            terminalPreview = TerminalRect("V1 render", previewCard, 115, 56, 340, 340).gameObject.AddComponent<RawImage>();
            terminalPreview.raycastTarget = true;
            if (appearancePreview != null && appearancePreview.IsAvailable) terminalPreview.texture = appearancePreview.Texture;
            else terminalPreview.color = new Color(.05f, .05f, .05f, .6f);
            var interaction = terminalPreview.gameObject.AddComponent<TerminalPreviewDrag>();
            interaction.Rotate = amount => appearancePreview?.Rotate(amount);
            interaction.Zoom = amount => appearancePreview?.Zoom(amount);
            terminalPreviewStatus = TerminalLabel(previewCard, "LOADING V1...", 20, 398, 530, 26, 16);
            terminalPreviewRetry = TerminalButton(previewCard, "CARREGAR NOVAMENTE", 155, 190, 260, 46, RetryTerminalPreview);
            terminalPreviewRetry.gameObject.SetActive(terminalPreviewError != null);
            TerminalButton(previewCard, "-", 20, 430, 74, 30, () => appearancePreview?.Zoom(0.3f));
            TerminalButton(previewCard, "+", 102, 430, 74, 30, () => appearancePreview?.Zoom(-0.3f));
            TerminalButton(previewCard, "RESTAURAR", 184, 430, 174, 30, () => appearancePreview?.ResetView());
            var rotate = TerminalButton(previewCard, "ROTATION ON", 366, 430, 184, 30,
                () => { if (appearancePreview != null) appearancePreview.AutoRotate = !appearancePreview.AutoRotate; terminalNextRefresh = 0f; });
            BindTerminal(() => SetTerminalButtonText(rotate, appearancePreview == null || appearancePreview.AutoRotate ? "ROTATION ON" : "ROTATION OFF"));

            EnsureChatConfig();
            var settings = TerminalCard(terminalPage.transform, "O P T I O N S", 606, 58, 554, 470);
            var content = terminalScroll = TerminalScroll(settings, 12, 54, 530, 402, 1710);
            TerminalColorRow(content, "ARMADURA", 0, () => primaryColorText, value => primaryColorText = value, () => primaryColorConfig.Value);
            TerminalColorRow(content, "DETALHES", 52, () => secondaryColorText, value => secondaryColorText = value, () => secondaryColorConfig.Value);
            TerminalColorRow(content, "LUZES", 104, () => lightColorText, value => lightColorText = value, () => lightColorConfig.Value);
            TerminalSetting(content, "BRILHO", 156, () => glowIntensityConfig.Value.ToString(), () => glowIntensityConfig.Value = (glowIntensityConfig.Value + 32) % 256);
            TerminalSetting(content, "OPACIDADE", 208, () => Mathf.RoundToInt(terminalOpacity * 100) + "%", () => { terminalOpacity = terminalOpacity >= 0.95f ? 0.5f : Mathf.Min(1f, terminalOpacity + 0.1f); terminalOpacityConfig.Value = terminalOpacity; terminalPanelImage.color = new Color(0, 0, 0, terminalOpacity); });
            TerminalSetting(content, "ARMA", 260, () => new[] { "", "REVOLVER", "SHOTGUN", "NAILGUN", "RAILCANNON", "ROCKET" }[previewWeaponSlot], () => previewWeaponSlot = (byte)(previewWeaponSlot % 5 + 1));
            TerminalSetting(content, "VARIANTE", 312, () => (previewWeaponVariation + 1).ToString(), () => previewWeaponVariation = (byte)((previewWeaponVariation + 1) % 3));
            TerminalButton(content, "BLOOD", 0, 370, 150, 42, () => ApplyAppearancePreset("#CC2F3D", "#30343B", "#75D9FF", 96));
            TerminalButton(content, "CERULEAN", 164, 370, 150, 42, () => ApplyAppearancePreset("#236B9B", "#152D43", "#54D9FF", 180));
            TerminalButton(content, "GOLD", 328, 370, 150, 42, () => ApplyAppearancePreset("#C99A32", "#46351E", "#FFF0A6", 150));
            TerminalButton(content, "RESTAURAR VISTA", 0, 428, 478, 42, () => appearancePreview?.ResetView());
            TerminalButton(content, "SOCO", 0, 484, 230, 42, () => appearancePreview?.PlayAction(PlayerAnimationAction.Punch));
            TerminalButton(content, "MOEDA", 246, 484, 232, 42, () => appearancePreview?.PlayAction(PlayerAnimationAction.CoinToss));
            TerminalButton(content, "RESSINCRONIZAR MUNDO", 0, 540, 478, 42, RequestWorldResync);
            TerminalButton(content, "RESPAWN / CHECKPOINT", 0, 596, 478, 42, () => RequestSpectatorRespawn());
            var versus = TerminalButton(content, "XADREZ: VS PLAYER", 0, 652, 478, 42, () => { if (MuseumChessSession.Available) MuseumChessSession.RequestStart(); });
            var bot = TerminalButton(content, "XADREZ: VS BOT", 0, 708, 478, 42, () => { if (MuseumChessSession.Available) MuseumChessSession.StartBotGame(); });
            BindTerminal(() => versus.interactable = bot.interactable = MuseumChessSession.Available);
            TerminalSetting(content, "PROMOÇÃO", 764, () => new[] { "", "ROOK", "KNIGHT", "BISHOP", "QUEEN" }[MuseumChessSession.Promotion], () => MuseumChessSession.Promotion = (byte)(MuseumChessSession.Promotion % 4 + 1));
            var info = TerminalLabel(content, "", 0, 822, 478, 110, 16);
            BindTerminal(() => NativeMenuKit.SetCaption(info, "PING: " + network.PingMilliseconds + " MS\n" + network.Players.Count + " PLAYERS\n" + status));
            TerminalSetting(content, "TAMANHO TEXTO", 950, () => Mathf.RoundToInt(terminalFontScaleConfig.Value * 100) + "%", () =>
            {
                terminalFontScaleConfig.Value = terminalFontScaleConfig.Value >= 1.24f ? 0.85f : terminalFontScaleConfig.Value + 0.1f;
                ShowTerminalScreen(2);
            });
            TerminalButton(content, "PALETA DE CORES", 0, 1016, 478, 42, BuildInteractiveAppearancePalette);
            TerminalChoice(content, "LANGUAGE", 1074, () => BloodlinkLocalization.Portuguese ? "PORTUGUÊS" : "ENGLISH",
                new[] { "ENGLISH", "PORTUGUÊS" }, choice => SetModLanguage(choice == 1 ? "pt-BR" : "en"));
            TerminalSetting(content, "CHAT KEY", 1130, () => chatRebinding ? "PRESS A KEY..." : chatKeyConfig.Value.ToString(), () => BeginTerminalKeyBinding(ref chatRebinding, ref voiceRebinding));
            TerminalSetting(content, "VOICE CHAT", 1182, () => voiceEnabled.Value ? "ON" : "OFF", () => voiceEnabled.Value = !voiceEnabled.Value);
            TerminalSetting(content, "OPEN MICROPHONE", 1238, () => voiceOpenMicrophone.Value ? "ON" : "OFF", () => voiceOpenMicrophone.Value = !voiceOpenMicrophone.Value);
            TerminalSetting(content, "PUSH TO TALK KEY", 1294, () => voiceRebinding ? "PRESS A KEY..." : voiceKey.Value.ToString(), () => BeginTerminalKeyBinding(ref voiceRebinding, ref chatRebinding), () => !voiceOpenMicrophone.Value);
            TerminalSetting(content, "VOICE VOLUME", 1350, () => Mathf.RoundToInt(voiceVolume.Value * 100) + "%", () => voiceVolume.Value = voiceVolume.Value >= 1.99f ? .25f : Mathf.Min(2f, voiceVolume.Value + .25f));
            TerminalSetting(content, "PROXIMITY VOICE", 1406, () => voiceProximity.Value ? "ON" : "OFF", () => voiceProximity.Value = !voiceProximity.Value);
            TerminalSetting(content, "MICROPHONE", 1462, () => VoiceMicrophoneLabel, () => ShowVoiceMicrophones(0));
            TerminalSetting(content, "VOICE OUTPUT", 1518, () => VoiceOutputLabel, () => ShowVoiceOutputDevices(0));
            var micStatus = TerminalLabel(content, "", 0, 1574, 478, 64, 16);
            BindTerminal(() =>
            {
                var level = "  //  " + Mathf.RoundToInt(VoiceInputLevel * 100) + "%";
                NativeMenuKit.SetCaption(micStatus, voiceFault ? "VOICE INPUT ERROR: " + voiceFaultMessage :
                    !string.IsNullOrEmpty(voiceMonitorError) ? "MICROPHONE TEST ERROR: " + voiceMonitorError :
                    voiceMonitorActive ? BloodlinkLocalization.Text("TESTING // SPEAK NOW") + level : !voiceEnabled.Value ? "VOICE CHAT OFF" :
                    !network.IsConnected ? "VOICE STANDBY // HOST OR JOIN A ROOM TO TALK" :
                    voiceSpeaking ? BloodlinkLocalization.Text("TRANSMITTING") + level : voiceOpenMicrophone.Value ? BloodlinkLocalization.Text("OPEN MICROPHONE PAUSED") + level :
                    BloodlinkLocalization.Text("HOLD THIS KEY TO SPEAK:") + " " + voiceKey.Value);
            });
            TerminalSetting(content, "HUD MOTION", 1646, () => Mathf.RoundToInt(hudMotionConfig.Value * 100) + "%", () => hudMotionConfig.Value = hudMotionConfig.Value >= .99f ? 0f : Mathf.Min(1f, hudMotionConfig.Value + .25f));
        }

        // The key is read by the chat and voice updates, which also see modifier keys.
        private static void BeginTerminalKeyBinding(ref bool rebinding, ref bool other)
        {
            other = false; rebinding = true;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }

        private void ShowPasswordModal(DiscoveredLobby room)
        {
            // An invitation arrives on the home card, which has no dialogs.
            if (terminalFlow.Page == TerminalPage.Home) { terminalLastRoomSearch = Time.unscaledTime; ShowTerminalScreen(1); }
            if (!terminalFlow.IsOpen) return;
            var modal = OpenTerminalModal("INSIRA A SENHA");
            var entered = "";
            TerminalInput(modal, "SENHA", "", 24, 82, 472, 46, 32, value => entered = value, true);
            TerminalButton(modal, "CONFIRMAR", 24, 154, 228, 46, () =>
            {
                if (string.IsNullOrEmpty(entered)) { TerminalModalError("Enter the room password."); return; }
                if (!CanJoinTerminal()) return;
                password = entered; CloseTerminalModal(); JoinSteamRoom(room);
            });
            TerminalButton(modal, "CANCEL", 268, 154, 228, 46, CloseTerminalModal);
        }
        private void ShowRoomCodeJoinModal()
        {
            var modal = OpenTerminalModal("ROOM CODE", 370);
            var roomId = ""; var enteredPassword = "";
            TerminalInput(modal, "ROOM CODE", "", 24, 76, 472, 44, 128, value => roomId = value);
            TerminalInput(modal, "PASSWORD", "", 24, 140, 472, 44, 32, value => enteredPassword = value, true);
            TerminalLabel(modal, "STEAM ROOM CODE", 24, 190, 472, 24, 16);
            TerminalButton(modal, "JOIN", 24, 220, 228, 46, () =>
            {
                var code = roomId.Trim();
                if (!ulong.TryParse(code, out var parsed) || parsed == 0) { TerminalModalError("Enter a numeric Steam room code."); return; }
                if (!CanJoinTerminal()) return;
                password = enteredPassword; CloseTerminalModal(); JoinSteamRoom(new DiscoveredLobby { SteamLobbyId = code });
            });
            TerminalButton(modal, "CANCEL", 268, 220, 228, 46, CloseTerminalModal);
        }
        private void ShowSteamConnectionFailure(string message)
        {
            SetPanelVisible(true);
            ShowTerminalScreen(1);
            if (!terminalFlow.IsOpen) return;
            var modal = OpenTerminalModal("CONNECTION FAILED", 290);
            TerminalLabel(modal, message ?? "Could not connect to the host.", 24, 78, 472, 112, 18);
            TerminalButton(modal, "BACK", 24, 210, 472, 46, CloseTerminalModal);
        }
        private bool CanJoinTerminal()
        {
            if (TerminalRoomClosed()) return true;
            TerminalModalError(steamSearchPending ? "Wait for the room search to finish." : "Leave the current session before joining another room.");
            return false;
        }
        private void TerminalModalError(string message)
        {
            status = message;
            if (terminalModalError != null) NativeMenuKit.SetCaption(terminalModalError, message);
        }

        private RectTransform OpenTerminalModal(string title, float height = 240)
        {
            CloseTerminalModal();
            if (!terminalFlow.OpenModal()) throw new InvalidOperationException("A terminal modal requires an open page.");
            terminalPreviousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            terminalModalFocused = false;
            if (terminalPageGroup != null) { terminalPageGroup.interactable = false; terminalPageGroup.blocksRaycasts = false; }
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            var shield = TerminalRect("Modal input shield", terminalPanel, 0, 0, 1180, 650);
            shield.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.82f);
            terminalModal = shield.gameObject;
            var card = TerminalCard(shield, title, 330, (650 - height) / 2, 520, height);
            terminalModalError = TerminalLabel(card, "", 24, height - 28, 472, 24, 14);
            terminalModalError.color = new Color(1f, 0.45f, 0.45f);
            return card;
        }
        private void CloseTerminalModal()
        {
            CancelAppearancePalette();
            if (terminalModal != null) { terminalModal.SetActive(false); Destroy(terminalModal); terminalModal = null; }
            terminalModalError = null;
            terminalFlow.CloseModal();
            if (terminalPageGroup != null) { terminalPageGroup.interactable = true; terminalPageGroup.blocksRaycasts = true; }
            if (terminalPreviousSelection != null && terminalPreviousSelection.activeInHierarchy && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(terminalPreviousSelection);
            terminalPreviousSelection = null;
        }

        private static RectTransform TerminalRect(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
            return rect;
        }
        private RectTransform TerminalCard(Transform parent, string title, float x, float y, float width, float height)
        {
            var rect = TerminalRect(title, parent, x, y, width, height);
            rect.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            TerminalBorder(rect);
            TerminalLabel(rect, title, 16, 12, width - 32, 32, 20);
            TerminalLine(rect, 16, 46, width - 32, new Color(1, 1, 1, 0.7f));
            return rect;
        }
        private RectTransform TerminalCard(Transform parent, string title, TerminalBounds bounds) =>
            TerminalCard(parent, title, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        private void TerminalBorder(RectTransform parent)
        {
            var rect = TerminalRect("Native sliced border", parent, 0, 0, 0, 0);
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero; rect.offsetMax = Vector2.zero;
            var image = rect.gameObject.AddComponent<Image>();
            var source = terminalTemplate.GetComponent<Image>();
            image.sprite = source.sprite; image.type = Image.Type.Sliced;
            image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
            image.fillCenter = false; image.color = Color.white; image.raycastTarget = false;
        }
        private static void TerminalLine(Transform parent, float x, float y, float width, Color color, float height = 1)
        {
            var line = TerminalRect("Divider", parent, x, y, width, height).gameObject.AddComponent<Image>();
            line.color = color; line.raycastTarget = false;
        }
        private TMP_Text TerminalLabel(Transform parent, string value, float x, float y, float width, float height, float size, bool translate = true)
        {
            var text = TerminalRect("Label", parent, x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            text.font = terminalFont; text.fontSize = size * TerminalFontScale; text.text = value; text.color = Color.white;
            text.richText = false; text.raycastTarget = false; text.alignment = TextAlignmentOptions.TopLeft;
            text.enableWordWrapping = true;
            text.overflowMode = TextOverflowModes.Ellipsis;
            if (translate) text.gameObject.AddComponent<BloodlinkLocalizedLabel>();
            return text;
        }
        private Button TerminalButton(Transform parent, string label, float x, float y, float width, float height, UnityEngine.Events.UnityAction clicked)
        {
            var clone = NativeMenuButtonFactory.Clone(terminalTemplate, terminalBank.transform, label, label, clicked);
            var rect = (RectTransform)clone.transform;
            rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = new Vector2(0, 1); rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height); rect.localScale = Vector3.one;
            foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text.GetComponent<BloodlinkLocalizedLabel>() == null) text.gameObject.AddComponent<BloodlinkLocalizedLabel>();
                text.text = label; text.enableAutoSizing = true; text.fontSizeMin = 14; text.fontSizeMax = 26 * TerminalFontScale;
                text.enableWordWrapping = false; text.margin = new Vector4(10, 0, 10, 0);
                text.overflowMode = TextOverflowModes.Ellipsis;
            }
            var effect = clone.GetComponent<HudOpenEffect>();
            if (effect != null) { effect.originalDimensions = effect.targetDimensions = Vector2.one; effect.gotValues = true; effect.skip = false; effect.reverse = false; effect.dontUseScale = false; effect.originalSpeed = effect.speed = 30; effect.enabled = true; }
            clone.SetActive(true);
            var button = clone.GetComponent<Button>();
            button.navigation = Navigation.defaultNavigation;
            // Use the cloned native image for both the black fill and the white
            // outline, so the same transition fades them together on hover.
            var image = clone.GetComponent<Image>();
            if (image != null)
            {
                image.color = Color.white;
                button.targetGraphic = image;
                button.transition = Selectable.Transition.ColorTint;
                var colors = button.colors;
                colors.normalColor = colors.selectedColor = Color.white;
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
                colors.disabledColor = new Color(0.7f, 0.7f, 0.7f, 0.35f);
                colors.colorMultiplier = 1f;
                colors.fadeDuration = 0.12f;
                button.colors = colors;
                // Image alpha is independent of Selectable's renderer tint. This
                // keeps hover opacity correct even after the button is selected.
                clone.AddComponent<NativeButtonOpacity>().Initialize(image, button, terminalTemplate.colors);
            }
            return button;
        }
        private static void SetTerminalButtonText(Button button, string text) => NativeMenuKit.SetCaption(button, text);
        // `enabled` greys out what somebody else decides: the host's rules, or the
        // name and password of a room that is already open.
        private Button TerminalSetting(Transform parent, string name, float y, Func<string> value, Action change, Func<bool> enabled = null, bool translate = true)
        {
            TerminalLabel(parent, name, 0, y + 8, 175, 34, 17);
            var button = TerminalButton(parent, value(), 184, y, 290, 42, () => { change(); terminalNextRefresh = 0f; });
            if (!translate) foreach (var label in button.GetComponentsInChildren<BloodlinkLocalizedLabel>(true)) DestroyImmediate(label);
            BindTerminal(() => { SetTerminalButtonText(button, value()); if (enabled != null) button.interactable = enabled(); });
            TerminalLine(parent, 0, y + 49, 474, new Color(1, 1, 1, 0.3f));
            return button;
        }
        private void TerminalChoice(Transform parent, string name, float y, Func<string> value, string[] choices, Action<int> selected, Func<bool> enabled = null)
        {
            TerminalSetting(parent, name, y, () => value() + "  v", () =>
            {
                var modal = OpenTerminalModal(name, 128 + choices.Length * 48);
                for (var index = 0; index < choices.Length; index++)
                {
                    var choice = index;
                    var button = TerminalButton(modal, choices[index], 24, 64 + index * 48, 472, 40,
                        () => { CloseTerminalModal(); selected(choice); terminalNextRefresh = 0f; });
                    if (index == 0 && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(button.gameObject);
                }
                TerminalButton(modal, "CANCEL", 24, 76 + choices.Length * 48, 472, 40, CloseTerminalModal);
            }, enabled);
        }
        private void BindTerminal(Action refresh)
        {
            terminalBindings.Add(refresh);
            refresh();
        }
        private TMP_InputField TerminalFieldRow(Transform parent, string name, float y, Func<string> read, int limit, Action<string> changed, bool secret = false, Func<bool> enabled = null)
        {
            TerminalLabel(parent, name, 0, y + 8, 175, 34, 17);
            var field = TerminalInput(parent, name, read(), 184, y, 290, 42, limit, changed, secret);
            BindTerminal(() =>
            {
                if (enabled != null) field.interactable = enabled();
                var value = read() ?? "";
                if (!field.isFocused && field.text != value) field.SetTextWithoutNotify(value);
            });
            TerminalLine(parent, 0, y + 49, 474, new Color(1, 1, 1, 0.3f));
            return field;
        }
        private void TerminalColorRow(Transform parent, string name, float y, Func<string> read, Action<string> changed, Func<string> saved)
        {
            var field = TerminalFieldRow(parent, name, y, read, 7, changed);
            field.onEndEdit.AddListener(edited =>
            {
                if (TerminalInputRules.IsRgb(edited)) return;
                changed(saved()); field.SetTextWithoutNotify(saved());
                status = "Cor inválida. Use #RRGGBB; a última cor válida foi restaurada.";
            });
        }
        private TMP_InputField TerminalInput(Transform parent, string hint, string value, float x, float y, float width, float height, int limit, Action<string> changed, bool secret = false)
        {
            var rect = TerminalRect("Input " + hint, parent, x, y, width, height);
            rect.gameObject.SetActive(false);
            var image = rect.gameObject.AddComponent<Image>();
            var original = terminalTemplate.GetComponent<Image>();
            image.sprite = original.sprite; image.type = original.type; image.pixelsPerUnitMultiplier = original.pixelsPerUnitMultiplier;
            image.color = Color.white;
            var field = rect.gameObject.AddComponent<TMP_InputField>();
            var viewport = TerminalRect("Text viewport", rect, 12, 4, width - 24, height - 8);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = (TextMeshProUGUI)TerminalLabel(viewport, "", 0, 0, width - 24, height - 8, 20);
            text.alignment = TextAlignmentOptions.MidlineLeft; text.enableWordWrapping = false;
            var placeholder = TerminalLabel(viewport, hint, 0, 0, width - 24, height - 8, 18);
            placeholder.alignment = TextAlignmentOptions.MidlineLeft; placeholder.color = new Color(1, 1, 1, 0.45f);
            var inputLocalization = text.GetComponent<BloodlinkLocalizedLabel>();
            if (inputLocalization != null) DestroyImmediate(inputLocalization);
            field.textViewport = viewport; field.textComponent = text; field.placeholder = placeholder;
            field.targetGraphic = image; field.characterLimit = limit; field.contentType = secret ? TMP_InputField.ContentType.Password : TMP_InputField.ContentType.Standard;
            field.text = value ?? ""; field.onValueChanged.AddListener(textValue => changed(textValue));
            rect.gameObject.SetActive(true);
            if (terminalModal != null && rect.IsChildOf(terminalModal.transform) && !terminalModalFocused)
            {
                terminalModalFocused = true;
                field.Select(); field.ActivateInputField();
            }
            return field;
        }
        private RectTransform TerminalScroll(Transform parent, float x, float y, float width, float height, float contentHeight)
        {
            var viewport = TerminalRect("Scroll viewport", parent, x, y, width, height);
            viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.15f);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            var content = TerminalRect("Content", viewport, 0, 0, width, contentHeight);
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false; scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 28;
            return content;
        }
        private void DestroyNativeTerminal()
        {
            RestoreTerminalInput();
            terminalProfileGeneration++;
            if (appearancePreview != null) { appearancePreview.Dispose(); appearancePreview = null; }
            if (terminalPreviewAsset.IsValid()) Addressables.Release(terminalPreviewAsset);
            foreach (var avatar in terminalAvatars.Values) if (avatar != null) Destroy(avatar);
            terminalBindings.Clear();
            ReleaseReplayCovers();
            if (terminalCanvas != null) Destroy(terminalCanvas);
            if (terminalBank != null) Destroy(terminalBank);
        }
    }
}
