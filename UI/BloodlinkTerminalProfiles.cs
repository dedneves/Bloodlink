using System;
using System.Collections.Generic;
using System.Linq;
using Steamworks;
using TMPro;
using ULTRAKILL.Bloodlink.UI;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private readonly Dictionary<uint, ulong> terminalSteamIds = new Dictionary<uint, ulong>();
        private readonly Dictionary<ulong, Texture2D> terminalAvatars = new Dictionary<ulong, Texture2D>();
        private readonly HashSet<ulong> terminalAvatarRequests = new HashSet<ulong>();
        private readonly DamageRequestRateLimiter terminalProfileLimiter = new DamageRequestRateLimiter(4f, 0.5f);
        private readonly Dictionary<int, Sprite> terminalMapSprites = new Dictionary<int, Sprite>();
        private int[] terminalMissions = Array.Empty<int>();
        private readonly Dictionary<int, string> terminalMissionNames = new Dictionary<int, string>();
        private readonly Dictionary<int, string> terminalMissionNumbers = new Dictionary<int, string>();
        private readonly List<GameObject> terminalPlayerCards = new List<GameObject>();
        private readonly Dictionary<uint, TMP_Text> terminalLifeLabels = new Dictionary<uint, TMP_Text>();
        private readonly Dictionary<uint, VoiceMicIndicator> terminalVoiceIndicators = new Dictionary<uint, VoiceMicIndicator>();
        private RectTransform terminalRosterContent;
        private Image terminalMapImage;
        private string terminalRosterSignature = "", terminalProfileSignature = "";
        private float terminalNextProfiles;
        private int terminalProfileGeneration;

        private void CaptureTerminalMapSprites(bool updateSelection = true)
        {
            if (terminalMissions.Length == 0)
            {
                var located = availableMissions.Where(mission => SecretMissionCatalog.IsSecretMission(mission) ||
                    UnityEngine.AddressableAssets.Addressables.ResourceLocators.Any(locator =>
                    locator.Locate(SecretMissionCatalog.SceneName(mission), null, out var locations) && locations.Count > 0)).ToArray();
                terminalMissions = located.Length > 0 ? located : availableMissions;
                foreach (var mission in terminalMissions)
                {
                    terminalMissionNames[mission] = SecretMissionCatalog.NameLabel(mission);
                    terminalMissionNumbers[mission] = SecretMissionCatalog.NumberLabel(mission);
                }
                if (updateSelection && !terminalMissions.Contains(startMissionNumber)) startMissionNumber = terminalMissions[0];
            }
            foreach (var panel in Resources.FindObjectsOfTypeAll<LevelSelectPanel>())
            {
                if (panel == null || !panel.gameObject.scene.IsValid()) continue;
                var imageTransform = panel.transform.Find("Image");
                if (imageTransform == null) continue;
                var image = imageTransform.GetComponent<Image>();
                var sprite = panel.origSprite != null ? panel.origSprite : image != null ? image.sprite : null;
                var number = panel.levelNumber;
                if (number == 100 || number == 666) number += panel.levelNumberInLayer - 1;
                if (sprite != null && sprite != panel.lockedSprite && sprite != panel.unlockedSprite)
                    terminalMapSprites[number] = sprite;
            }
            // Secret level buttons are not LevelSelectPanel instances. Reuse the
            // authored per-layer SecretMissionPanel artwork so 0-S through 7-S
            // are selectable and readable in the host map card.
            foreach (var panel in Resources.FindObjectsOfTypeAll<SecretMissionPanel>())
            {
                if (panel == null) continue;
                var mission = SecretMissionCatalog.MissionForLayer(panel.missionNumber);
                if (mission < 0) continue;
                var image = panel.img != null ? panel.img : panel.GetComponent<Image>();
                var sprite = panel.origSprite != null ? panel.origSprite : image != null ? image.sprite : null;
                if (sprite != null) terminalMapSprites[mission] = sprite;
            }
            PreserveTerminalMapSprites();
        }

        private void PreserveTerminalMapSprites()
        {
            if (terminalBank == null) return;
            foreach (var pair in terminalMapSprites)
            {
                if (pair.Value == null) continue;
                var existing = terminalBank.transform.Find("Map asset " + pair.Key);
                var image = existing != null ? existing.GetComponent<Image>() :
                    NativeMenuKit.Rect("Map asset " + pair.Key, terminalBank.transform, 0, 0, 1, 1).gameObject.AddComponent<Image>();
                image.sprite = pair.Value;
            }
        }

        private void StepTerminalMission(int direction)
        {
            if (terminalMissions.Length == 0) return;
            var index = Array.IndexOf(terminalMissions, startMissionNumber);
            if (index < 0) index = 0;
            startMissionNumber = terminalMissions[(index + direction + terminalMissions.Length) % terminalMissions.Length];
        }

        private void UpdateTerminalProfiles()
        {
            if (Time.unscaledTime < terminalNextProfiles) return;
            terminalNextProfiles = Time.unscaledTime + 0.5f;
            if (!network.IsConnected)
            {
                terminalProfileSignature = "";
                if (terminalSteamIds.Count > 0)
                {
                    terminalProfileLimiter.Clear();
                    terminalSteamIds.Clear(); terminalProfileGeneration++;
                    foreach (var texture in terminalAvatars.Values) if (texture != null) Destroy(texture);
                    terminalAvatars.Clear(); terminalAvatarRequests.Clear();
                }
                return;
            }
            network.LobbyMapName = localPlayer == null ? SecretMissionCatalog.NumberLabel(startMissionNumber) : SceneHelper.CurrentScene;
            var id = SteamClient.IsValid ? (ulong)SteamClient.SteamId : 0;
            terminalSteamIds[network.LocalPlayerId] = id;
            var signature = network.LocalPlayerId + ":" + id + ":" + string.Join(",", network.Players.Keys.OrderBy(value => value));
            if (signature == terminalProfileSignature) return;
            terminalProfileSignature = signature;
            var payload = PlayerProfileCodec.Encode(network.LocalPlayerId, id);
            if (network.IsHost)
            {
                foreach (var profile in terminalSteamIds)
                    if (network.Players.ContainsKey(profile.Key)) network.BroadcastReliable(MessageType.PlayerProfile, PlayerProfileCodec.Encode(profile.Key, profile.Value));
            }
            else network.SendToHost(MessageType.PlayerProfile, payload);
        }

        private void ReceiveTerminalProfile(uint senderId, byte[] payload)
        {
            uint playerId; ulong steamId;
            PlayerProfileCodec.Decode(payload, out playerId, out steamId);
            if (network.IsHost)
            {
                if (playerId != senderId || !network.Players.ContainsKey(senderId) || steamId != network.SteamUserId(senderId)) return;
                if (!terminalProfileLimiter.TryAccept(senderId, Time.unscaledTime)) return;
                terminalSteamIds[playerId] = steamId;
                network.BroadcastReliable(MessageType.PlayerProfile, payload);
            }
            else if (senderId == 1 && terminalSteamIds.Count < 8) terminalSteamIds[playerId] = steamId;
            if (steamId != 0 && SteamClient.IsValid) SteamFriends.RequestUserInformation(steamId, false);
        }
        private byte[] CurrentTerminalSessionRules() => SessionRulesCodec.Encode(FriendlyFireEnabled, SessionDifficulty,
            CooperativeMode, network.PlayerLimit, network.IsPublic, startMissionNumber, network.LobbyName, (byte)SelectedGameMode);
        private void PublishTerminalSessionRules()
        {
            if (network.IsHost) network.BroadcastReliable(MessageType.SessionRules, CurrentTerminalSessionRules());
        }

        private void RefreshTerminalPlayerCards()
        {
            if (terminalRosterContent == null) return;
            var players = network.Players.Values.OrderBy(player => player.PlayerId).ToArray();
            foreach (var player in players)
                if (terminalLifeLabels.TryGetValue(player.PlayerId, out var life))
                {
                    NativeMenuKit.SetCaption(life, player.Health + " HP / " + (player.PlayerId == network.LocalPlayerId ? "VOCÊ" : "PLAYER " + player.PlayerId));
                }
            foreach (var pair in terminalVoiceIndicators)
            {
                var local = pair.Key == network.LocalPlayerId;
                pair.Value.Apply(local ? IsLocalVoiceSpeaking : IsVoicePlayerSpeaking(pair.Key),
                    local && !IsLocalVoiceEnabled);
            }
            var signature = string.Join("|", players.Select(player => player.PlayerId + ":" + player.PlayerName + ":" +
                (terminalSteamIds.TryGetValue(player.PlayerId, out var steamId) ? steamId : 0) + ":" +
                (steamId != 0 && SteamClient.IsValid ? new Friend(steamId).Name : ""))) + ":" + network.IsHost + ":" + terminalAvatars.Count;
            if (signature == terminalRosterSignature) return;
            terminalRosterSignature = signature;
            foreach (var card in terminalPlayerCards) if (card != null) { card.SetActive(false); Destroy(card); }
            terminalPlayerCards.Clear();
            terminalLifeLabels.Clear();
            terminalVoiceIndicators.Clear();
            var stride = network.IsHost ? 242 : 140;
            terminalRosterContent.sizeDelta = new Vector2(terminalRosterContent.sizeDelta.x, Mathf.Max(340, players.Length * stride));
            if (players.Length == 0)
            {
                terminalPlayerCards.Add(TerminalLabel(terminalRosterContent, "AGUARDANDO JOGADORES", 0, 0, 258, 80, 18).gameObject);
                return;
            }
            for (var i = 0; i < players.Length; i++)
            {
                var id = players[i].PlayerId; var playerTitle = players[i].PlayerName; var local = id == network.LocalPlayerId;
                var card = TerminalRect("Player " + id, terminalRosterContent, 0, i * stride, 258, stride - 8);
                terminalPlayerCards.Add(card.gameObject);
                terminalSteamIds.TryGetValue(id, out var steamId);
                var avatar = TerminalRect("Steam avatar", card, 0, 0, 48, 48).gameObject.AddComponent<RawImage>();
                avatar.uvRect = new Rect(0, 1, 1, -1); avatar.color = Color.white; avatar.raycastTarget = false;
                if (steamId != 0) LoadTerminalAvatar(steamId, avatar);
                if (avatar.texture == null) { avatar.color = new Color(0.25f, 0.25f, 0.25f); TerminalLabel(card, "V1", 8, 10, 40, 26, 20, false); }
                var steamName = steamId != 0 && SteamClient.IsValid ? new Friend(steamId).Name : null;
                if (!string.IsNullOrEmpty(steamName) && steamName != "[unknown]") playerTitle = steamName;
                TerminalLabel(card, playerTitle, 60, 0, 160, 46, 18, false);
                terminalVoiceIndicators[id] = TerminalMicIndicator(card, 226, 8);
                terminalLifeLabels[id] = TerminalLabel(card, players[i].Health + " HP / " + (local ? "VOCÊ" : "PLAYER " + id), 0, 56, 258, 26, 16);
                if (!local)
                {
                    var volume = GetVoicePlayerVolume(id);
                    var volumeLabel = TerminalLabel(card, "VOICE " + Mathf.RoundToInt(volume * 100) + "%", 0, 82, 258, 22, 15);
                    TerminalVolumeSlider(card, 0, 104, 258, 18, volume, value =>
                    {
                        SetVoicePlayerVolume(id, value);
                        NativeMenuKit.SetCaption(volumeLabel, "VOICE " + Mathf.RoundToInt(value * 100) + "%");
                    });
                }
                if (network.IsHost)
                {
                    var kick = TerminalButton(card, "EXPULSAR", 0, 134, 258, 36, () => ShowTerminalKickConfirmation(id, playerTitle));
                    kick.interactable = !local;
                    var profile = TerminalButton(card, "VER PERFIL STEAM", 0, 178, 258, 36, () => { if (SteamClient.IsValid && steamId != 0) SteamFriends.OpenUserOverlay(steamId, "steamid"); });
                    profile.interactable = steamId != 0 && SteamClient.IsValid;
                }
                TerminalLine(card, 0, stride - 10, 258, new Color(1, 1, 1, 0.35f));
            }
        }

        private VoiceMicIndicator TerminalMicIndicator(Transform parent, float x, float y)
        {
            var root = NativeMenuKit.Rect("Voice status", parent, x, y, 24, 24);
            var color = Color.white;
            var body = NativeMenuKit.Rect("Microphone capsule", root, 7, 1, 10, 13).gameObject.AddComponent<Image>();
            body.color = color; body.raycastTarget = false;
            var inset = NativeMenuKit.Rect("Capsule inset", body.transform, 2, 2, 6, 9).gameObject.AddComponent<Image>();
            inset.color = new Color(0.08f, 0.08f, 0.08f, 1f); inset.raycastTarget = false;
            var left = NativeMenuKit.Rect("Cradle left", root, 3, 9, 2, 6).gameObject.AddComponent<Image>();
            var right = NativeMenuKit.Rect("Cradle right", root, 19, 9, 2, 6).gameObject.AddComponent<Image>();
            var bottom = NativeMenuKit.Rect("Cradle bottom", root, 5, 15, 14, 2).gameObject.AddComponent<Image>();
            left.raycastTarget = right.raycastTarget = bottom.raycastTarget = false;
            var stem = NativeMenuKit.Rect("Microphone stem", root, 11, 14, 2, 5).gameObject.AddComponent<Image>();
            stem.color = color; stem.raycastTarget = false;
            var stand = NativeMenuKit.Rect("Microphone stand", root, 6, 19, 12, 2).gameObject.AddComponent<Image>();
            stand.color = color; stand.raycastTarget = false;
            var slash = NativeMenuKit.Rect("Microphone muted", root, 2, 11, 20, 2).gameObject.AddComponent<Image>();
            slash.color = new Color(0.9f, 0.3f, 0.3f, 1f); slash.raycastTarget = false;
            slash.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -45f);
            return new VoiceMicIndicator { Body = body, Stem = stem, Stand = stand, Slash = slash, Cradle = new[] { left, right, bottom } };
        }

        private Slider TerminalVolumeSlider(Transform parent, float x, float y, float width, float height,
            float value, UnityEngine.Events.UnityAction<float> changed)
        {
            var root = TerminalRect("Voice volume", parent, x, y, width, height);
            var background = TerminalRect("Background", root, 0, 0, width, height).gameObject.AddComponent<Image>();
            background.color = new Color(1f, 1f, 1f, 0.18f); background.raycastTarget = true;
            var fillArea = TerminalRect("Fill Area", root, 0, 0, width, height);
            fillArea.anchorMin = new Vector2(0f, 0.35f); fillArea.anchorMax = new Vector2(1f, 0.65f);
            fillArea.offsetMin = new Vector2(7f, 0f); fillArea.offsetMax = new Vector2(-7f, 0f);
            var fillRect = TerminalRect("Fill", fillArea, 0, 0, 0, 0);
            fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
            fillRect.offsetMin = Vector2.zero; fillRect.offsetMax = Vector2.zero;
            var fill = fillRect.gameObject.AddComponent<Image>();
            fill.color = new Color(0.35f, 0.9f, 0.55f, 1f); fill.raycastTarget = false;
            var handleArea = TerminalRect("Handle Slide Area", root, 0, 0, width, height);
            handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one;
            handleArea.offsetMin = new Vector2(7f, 0f); handleArea.offsetMax = new Vector2(-7f, 0f);
            var handle = TerminalRect("Handle", handleArea, 0, 0, 12, height).gameObject.AddComponent<Image>();
            handle.color = Color.white;
            var slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = (RectTransform)fill.transform;
            slider.handleRect = (RectTransform)handle.transform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f; slider.maxValue = 2f; slider.wholeNumbers = false;
            slider.value = Mathf.Clamp(value, 0f, 2f);
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            slider.onValueChanged.AddListener(changed);
            return slider;
        }

        private void ShowTerminalKickConfirmation(uint playerId, string name)
        {
            var modal = OpenTerminalModal("EXPULSAR JOGADOR?");
            TerminalLabel(modal, name, 24, 76, 472, 50, 22, false);
            TerminalButton(modal, "EXPULSAR", 24, 154, 228, 46, () => { network.KickPlayer(playerId); CloseTerminalModal(); });
            TerminalButton(modal, "CANCELAR", 268, 154, 228, 46, CloseTerminalModal);
        }

        private async void LoadTerminalAvatar(ulong steamId, RawImage target)
        {
            if (!SteamClient.IsValid || target == null) return;
            if (terminalAvatars.TryGetValue(steamId, out var cached)) { target.texture = cached; return; }
            if (!terminalAvatarRequests.Add(steamId)) return;
            var generation = terminalProfileGeneration;
            try
            {
                var image = await SteamFriends.GetMediumAvatarAsync(steamId);
                if (!image.HasValue || generation != terminalProfileGeneration || terminalCanvas == null) return;
                var texture = new Texture2D((int)image.Value.Width, (int)image.Value.Height, TextureFormat.RGBA32, false);
                texture.LoadRawTextureData(image.Value.Data); texture.Apply();
                terminalAvatars[steamId] = texture;
                if (target != null) target.texture = texture;
                terminalRosterSignature = "";
            }
            catch (Exception error) { Logger.LogDebug("Steam avatar unavailable: " + error.Message); }
            finally { terminalAvatarRequests.Remove(steamId); }
        }
    }
}

