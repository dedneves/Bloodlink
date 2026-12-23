using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplayFriendCard
        {
            internal uint PlayerId;
            internal GameObject Root;
            internal RawImage Avatar;
            internal TMP_Text Name;
            internal TMP_Text Health;
            internal TMP_Text Weapon;
            internal Slider Bar;
        }

        private Canvas replayFriendHudCanvas;
        private readonly List<ReplayFriendCard> replayFriendCards = new List<ReplayFriendCard>();
        private HealthBar replayFriendHealthTemplate;
        private TMP_FontAsset replayFriendFont;
        private float replayNextFriendHud;
        private int replayFriendHudSignature = int.MinValue;

        private void BuildReplayFriendHud()
        {
            ClearReplayFriendHud();
            replayFriendHealthTemplate = FindObjectOfType<HealthBar>();
            if (replayFriendHealthTemplate != null && replayFriendHealthTemplate.hpText != null)
                replayFriendFont = replayFriendHealthTemplate.hpText.font;
            else if (terminalFont != null) replayFriendFont = terminalFont;
            var root = new GameObject("Replay friend HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            replayFriendHudCanvas = root.GetComponent<Canvas>();
            replayFriendHudCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            replayFriendHudCanvas.sortingOrder = 195;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = .5f;
            var rect = (RectTransform)root.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(1f, 1f);
            rect.anchoredPosition = new Vector2(-16f, -92f);
            rect.sizeDelta = new Vector2(320f, 500f);
            UpdateReplayFriendHud(true);
        }

        private void UpdateReplayFriendHud(bool force = false)
        {
            if (replayFriendHudCanvas == null || replayA == null) return;
            // The native 3D information HUD already draws one card per other
            // player during playback; this overlay is only its fallback, never
            // a second copy of the same cards.
            bool show = !replayHideControls && nativeInfoCanvas == null;
            if (replayFriendHudCanvas.gameObject.activeSelf != show) replayFriendHudCanvas.gameObject.SetActive(show);
            if (!show) return;
            if (!force && Time.unscaledTime < replayNextFriendHud) return;
            replayNextFriendHud = Time.unscaledTime + .1f;
            var players = (replayA.players ?? Array.Empty<PlayerSnapshot>())
                .Where(p => p != null && (replayPov < 0 || p.PlayerId != (uint)replayPov))
                .OrderBy(p => p.PlayerId).ToArray();
            var signature = players.Length;
            foreach (var player in players) signature = unchecked(signature * 397 ^ (int)player.PlayerId);
            if (force || signature != replayFriendHudSignature || replayFriendCards.Count != players.Length)
            {
                replayFriendHudSignature = signature;
                RebuildReplayFriendCards(players);
            }
            for (var i = 0; i < replayFriendCards.Count && i < players.Length; i++)
            {
                var card = replayFriendCards[i];
                var player = players[i];
                var dead = player.Health == 0 || (player.MovementFlags & 4) != 0;
                if (card.Name != null) card.Name.text = ShortName(player.PlayerName);
                var max = Mathf.Max(1f, card.Bar != null ? card.Bar.maxValue : 100f);
                if (card.Bar != null) card.Bar.SetValueWithoutNotify(dead ? 0f : Mathf.Clamp(player.Health, 0f, max));
                if (card.Health != null)
                {
                    card.Health.text = dead ? (ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese ? "ELIMINADO" : "ELIMINATED") : player.Health + " HP";
                    card.Health.color = dead ? new Color(.72f, .72f, .72f) : Color.white;
                }
                if (card.Weapon != null) card.Weapon.text = dead ? "" : WeaponDisplayName(player);
                if (card.Avatar != null)
                {
                    if (!TryGetReplaySteamId(player.PlayerId, out var steamId)) steamId = 0;
                    if (steamId != 0) LoadReplayAvatar(steamId, card.Avatar);
                    else { card.Avatar.texture = null; card.Avatar.color = new Color(.3f, .3f, .3f); }
                }
            }
        }

        private void RebuildReplayFriendCards(PlayerSnapshot[] players)
        {
            foreach (var card in replayFriendCards) if (card.Root != null) Destroy(card.Root);
            replayFriendCards.Clear();
            for (var index = 0; index < players.Length; index++)
            {
                var player = players[index];
                var root = new GameObject("Friend " + player.PlayerId, typeof(RectTransform), typeof(Image));
                root.transform.SetParent(replayFriendHudCanvas.transform, false);
                var rect = (RectTransform)root.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
                rect.pivot = new Vector2(0f, 1f);
                rect.anchoredPosition = new Vector2(0f, -index * 62f);
                rect.sizeDelta = new Vector2(300f, 52f);
                var panel = root.GetComponent<Image>();
                panel.color = new Color(.18f, .18f, .19f, .74f);
                panel.raycastTarget = false;
                var border = new GameObject("Native health frame", typeof(RectTransform), typeof(Image));
                border.transform.SetParent(root.transform, false);
                var borderRect = (RectTransform)border.transform;
                borderRect.anchorMin = new Vector2(0f, 0f); borderRect.anchorMax = new Vector2(1f, 1f);
                borderRect.offsetMin = new Vector2(2f, 2f); borderRect.offsetMax = new Vector2(-2f, -2f);
                var borderImage = border.GetComponent<Image>();
                borderImage.color = new Color(1f, 1f, 1f, .16f);
                borderImage.raycastTarget = false;

                var avatarObject = new GameObject("Steam avatar", typeof(RectTransform), typeof(RawImage));
                avatarObject.transform.SetParent(root.transform, false);
                var avatarRect = (RectTransform)avatarObject.transform;
                avatarRect.anchorMin = avatarRect.anchorMax = new Vector2(0f, 1f);
                avatarRect.pivot = new Vector2(0f, 1f);
                avatarRect.anchoredPosition = new Vector2(6f, -4f);
                avatarRect.sizeDelta = new Vector2(42f, 42f);
                var avatar = avatarObject.GetComponent<RawImage>();
                avatar.uvRect = new Rect(0f, 1f, 1f, -1f);
                avatar.color = new Color(.3f, .3f, .3f);
                avatar.raycastTarget = false;

                var name = CreateReplayLabel(root.transform, ShortName(player.PlayerName), 56f, -3f, 184f, 20f, 15f, replayFriendFont);
                name.enableWordWrapping = false;
                var hp = CreateReplayLabel(root.transform, player.Health + " HP", 56f, -22f, 110f, 18f, 13f, replayFriendFont);
                var weapon = CreateReplayLabel(root.transform, "", 164f, -22f, 130f, 18f, 11f, replayFriendFont);
                weapon.alignment = TextAlignmentOptions.TopRight;

                var bar = CloneReplayHealthBar(root.transform);
                if (bar != null)
                {
                    var barRect = (RectTransform)bar.transform;
                    barRect.anchorMin = barRect.anchorMax = new Vector2(0f, 1f);
                    barRect.pivot = new Vector2(0f, 1f);
                    barRect.anchoredPosition = new Vector2(56f, -42f);
                    barRect.sizeDelta = new Vector2(238f, 8f);
                    bar.interactable = false;
                    bar.minValue = 0f;
                    bar.maxValue = 200f;
                }
                replayFriendCards.Add(new ReplayFriendCard { PlayerId = player.PlayerId, Root = root, Avatar = avatar,
                    Name = name, Health = hp, Weapon = weapon, Bar = bar });
            }
        }

        private Slider CloneReplayHealthBar(Transform parent)
        {
            if (replayFriendHealthTemplate == null) return null;
            var source = replayFriendHealthTemplate.hpSliders != null
                ? replayFriendHealthTemplate.hpSliders.FirstOrDefault(s => s != null) : null;
            if (source == null) return null;
            var clone = Instantiate(source.gameObject, parent, false);
            clone.name = "Native health slider";
            clone.SetActive(true);
            var slider = clone.GetComponent<Slider>();
            if (slider == null) { Destroy(clone); return null; }
            foreach (var graphic in clone.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            foreach (var behaviour in clone.GetComponentsInChildren<Behaviour>(true))
                if (behaviour != slider && !(behaviour is Graphic) && !(behaviour is CanvasScaler) &&
                    !(behaviour is LayoutGroup) && !(behaviour is ContentSizeFitter)) behaviour.enabled = false;
            return slider;
        }

        private static string ShortName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "PLAYER";
            return name.Length <= 20 ? name : name.Substring(0, 19) + "...";
        }

        private void ClearReplayFriendHud()
        {
            foreach (var card in replayFriendCards) if (card.Root != null) Destroy(card.Root);
            replayFriendCards.Clear();
            if (replayFriendHudCanvas != null) Destroy(replayFriendHudCanvas.gameObject);
            replayFriendHudCanvas = null;
            replayFriendHealthTemplate = null;
            replayFriendFont = null;
            replayFriendHudSignature = int.MinValue;
            replayNextFriendHud = 0f;
        }
    }
}


