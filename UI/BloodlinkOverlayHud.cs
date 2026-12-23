using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    // Tracking bars of the scene-change glitch, one mesh instead of twenty IMGUI draws.
    internal sealed class BloodlinkGlitchGraphic : MaskableGraphic
    {
        internal float Remaining, Seed;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); if (Remaining <= 0f) return;
            var area = rectTransform.rect;
            Quad(mesh, area.xMin, area.yMin, area.width, area.height, new Color(.02f, .04f, .08f, .16f * Remaining));
            for (int i = 0; i < 9; i++)
            {
                float phase = Time.unscaledTime * (31f + i * 7f) + Seed + i * 43.7f;
                float y = area.yMin + Mathf.Repeat(Mathf.Sin(phase) * .5f + .5f + i * .137f, 1f) * area.height, shift = Mathf.Sin(phase * 1.7f) * 24f;
                var tint = i % 2 == 0 ? new Color(.3f, .92f, 1f, .25f * Remaining) : new Color(1f, .18f, .28f, .2f * Remaining);
                Quad(mesh, area.xMin + shift, y, area.width * .42f, 1f + Mathf.Repeat(phase * 3.1f, 5f), tint);
                Quad(mesh, area.xMin + area.width * .56f - shift, y - 2f, area.width * .38f, 1f, tint);
            }
        }
        private static void Quad(VertexHelper mesh, float x, float y, float width, float height, Color tint)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x, y), tint, Vector2.zero); mesh.AddVert(new Vector3(x, y + height), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x + width, y + height), tint, Vector2.zero); mesh.AddVert(new Vector3(x + width, y), tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2); mesh.AddTriangle(first + 2, first + 3, first);
        }
    }

    // Immediate-mode drawing costs several passes per frame even when it draws
    // nothing, so it only lives while the native parts are missing.
    internal sealed class BloodlinkFallbackGui : MonoBehaviour
    {
        internal Action Draw;
        private void OnGUI() { Draw?.Invoke(); }
    }

    // Where a tag goes when its target is behind the camera or outside the view.
    internal static class ScreenEdgePolicy
    {
        // Projection in pixels from the bottom left. Returns true when the target itself is on screen.
        internal static bool Place(float x, float y, float depth, float width, float height, float marginX, float marginY, out float placedX, out float placedY)
        {
            float centerX = width * .5f, centerY = height * .5f;
            if (depth < 0f) { x = width - x; y = height - y; }
            placedX = x; placedY = y;
            if (depth > 0f && x >= 16f && x <= width - 16f && y >= 16f && y <= height - 16f) return true;
            float dx = x - centerX, dy = y - centerY, length = (float)Math.Sqrt(dx * dx + dy * dy);
            if (length < .03f || float.IsNaN(length) || float.IsInfinity(length)) { dx = 0f; dy = -1f; length = 1f; }
            dx /= length; dy /= length;
            float reachX = Math.Max(20f, centerX - marginX) / Math.Max(.001f, Math.Abs(dx)), reachY = Math.Max(20f, centerY - marginY) / Math.Max(.001f, Math.Abs(dy));
            float reach = Math.Min(reachX, reachY);
            placedX = centerX + dx * reach; placedY = centerY + dy * reach;
            return false;
        }
    }
}

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        // The look of the first BLOODLINK notices (the engine's own box, button and
        // font), kept as canvas parts: a text is rebuilt when it changes and not
        // several times every frame.
        private sealed class OverlayTag
        {
            internal RectTransform Rect; internal Text Label;
            internal int Distance = int.MinValue, Health = int.MinValue; internal string Owner; internal bool Language;
        }
        private GameObject overlayRoot;
        private RectTransform overlayRect, overlayMenu, overlayStatus, overlaySpectator, overlayPrevious, overlayNext, overlayRespawn, overlayHit;
        private Text overlayVersion, overlayStatusTitle, overlayStatusLine, overlayNote, spectatorTitle, spectatorName, spectatorHealth, spectatorHint, spectatorKeys;
        private BloodlinkGlitchGraphic overlayGlitch;
        private BloodlinkFallbackGui fallbackGui;
        private readonly List<OverlayTag> overlayTags = new List<OverlayTag>();
        private int overlayTagCursor;
        private float nextOverlayText;
        private Font overlayPlainFont;
        private Sprite overlayBox, overlayButton;
        private Color overlayPlainText;
        private static string SpectatorText(string english, string portuguese) => BloodlinkLocalization.Portuguese ? portuguese : english;

        // The engine only hands its skin out while it draws immediate-mode GUI.
        private void CaptureOverlaySkin()
        {
            if (overlayPlainFont != null) return;
            var skin = GUI.skin;
            overlayBox = OverlaySprite(skin.box); overlayButton = OverlaySprite(skin.button); overlayPlainText = skin.label.normal.textColor;
            overlayPlainFont = skin.font != null ? skin.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        private static Sprite OverlaySprite(GUIStyle style)
        {
            var texture = style.normal.background; if (texture == null) return null;
            var border = style.border;
            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(border.left, border.bottom, border.right, border.top));
        }

        private void UpdateOverlayHud()
        {
            if (fallbackGui == null) { fallbackGui = gameObject.AddComponent<BloodlinkFallbackGui>(); fallbackGui.Draw = DrawFallbackGui; fallbackGui.useGUILayout = true; }
            bool ready = EnsureOverlayHud();
            bool fallback = !ready || (showPanel || SceneLoadPatch.ShowReadinessUi) && !NativeTerminalReady || (replayActive || replayLoading) && !ReplayNativeUiReady;
            if (fallbackGui.enabled != fallback) fallbackGui.enabled = fallback;
            if (!ready) return;

            bool replay = replayActive || replayLoading, hidden = ULTRAKILL.Cheats.HideUI.Active;
            float glitch = Mathf.Clamp01((glitchEffectUntil - Time.unscaledTime) / .28f);
            ShowPart(overlayGlitch, glitch > 0f);
            if (glitch > 0f) { overlayGlitch.Remaining = glitch; overlayGlitch.Seed = (glitchEffectSeed % 997u) * .01f; overlayGlitch.SetVerticesDirty(); }

            bool open = !replay && !hidden && !showPanel && !SceneLoadPatch.ShowReadinessUi;
            bool playing = open && !loadingOverlayInputActive && localPlayer != null && cinemaCamera == null;
            overlayTagCursor = 0;
            if (playing && network.IsConnected) { PlaceTeammateTags(); PlaceTeamMarkerTags(); }
            for (int i = overlayTagCursor; i < overlayTags.Count; i++) ShowPart(overlayTags[i].Rect, false);

            ShowPart(overlayHit, playing && network.IsConnected && !network.IsHost && Time.unscaledTime < clientHitFeedbackUntil && !localPlayer.dead);

            bool spectating = playing && network.IsConnected && spectator.ShowHud && localPlayer.dead;
            if (overlaySpectator.gameObject.activeSelf != spectating) { ShowPart(overlaySpectator, spectating); nextOverlayText = 0f; }

            if (Time.unscaledTime < nextOverlayText) return;
            nextOverlayText = Time.unscaledTime + .1f;
            if (spectating) RefreshSpectatorCard();
            bool menu = mainMenuVisible && open, strip = open && network.IsRunning && nativeInfoCanvas == null;
            ShowPart(overlayMenu, menu);
            if (menu) SetText(overlayVersion, Localize("BLOODLINK v" + PluginVersion + "  //  " + menuKeyConfig.Value + " MENU"));
            ShowPart(overlayStatus, strip);
            if (strip)
            {
                overlayStatus.anchoredPosition = new Vector2(12f, menu ? -48f : -12f);
                SetText(overlayStatusTitle, StatusTitle()); SetText(overlayStatusLine, StatusLine());
            }
            string note = replay || hidden || showPanel ? null : cinemaCamera != null ? cinemaHideControls ? null : ReplayUiWord(
                    "BLOODLINK CINEMA // F6/ESC: RETURN // WASD + Q/E // Z/X: ROLL // WHEEL: FOV // SHIFT: FAST // F10: HIDE",
                    "BLOODLINK CINEMA // F6/ESC: VOLTAR // WASD + Q/E // Z/X: INCLINAR // RODA: ZOOM // SHIFT: RÁPIDO // F10: ESCONDER") :
                replayWriter != null ? ReplayUiWord("BLOODLINK // RECORDING REPLAY // F8: STOP", "BLOODLINK // GRAVANDO REPLAY // F8: PARAR") : null;
            ShowPart(overlayNote, note != null);
            if (note != null) { SetText(overlayNote, note); overlayNote.rectTransform.anchoredPosition = new Vector2(20f, -OverlayNoteTop(menu, strip)); }
        }

        // The corner belongs to the menu strips and the teammate cards first.
        private float OverlayNoteTop(bool menu, bool strip)
        {
            if (menu || strip) return (menu ? 48f : 12f) + (strip ? 60f : 0f);
            if (nativeFriends.Count == 0 || nativeInfoCanvas == null || !nativeInfoCanvas.gameObject.activeInHierarchy) return 23f;
            NativeHudGeometry.TeammateBox(1920f, 1080f, nativeFriends.Count - 1, nativeFriends.Count, out _, out var bottom, out _, out _);
            return 1080f - bottom + 8f;
        }
        private static void ShowPart(Component part, bool visible) { if (part.gameObject.activeSelf != visible) part.gameObject.SetActive(visible); }
        private static void SetText(Text label, string value) { if (label.text != value) label.text = value; }

        private bool EnsureOverlayHud()
        {
            if (overlayRoot != null) return true;
            if (overlayPlainFont == null || terminalFont == null) return false;
            overlayRoot = new GameObject("Bloodlink overlay HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            DontDestroyOnLoad(overlayRoot);
            var canvas = overlayRoot.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 95;
            var scaler = overlayRoot.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080); scaler.matchWidthOrHeight = .5f;
            overlayRect = (RectTransform)overlayRoot.transform;
            var pixel = terminalFont.sourceFontFile != null ? terminalFont.sourceFontFile : overlayPlainFont;

            var glitch = new GameObject("Glitch", typeof(RectTransform)); glitch.transform.SetParent(overlayRect, false);
            overlayGlitch = glitch.AddComponent<BloodlinkGlitchGraphic>(); overlayGlitch.raycastTarget = false;
            NativeMenuKit.Stretch((RectTransform)glitch.transform); glitch.SetActive(false);

            overlayMenu = OverlayPanel("Menu", overlayRect, 12f, 12f, 540f, 30f, new Color(.2f, .2f, .21f, .78f));
            overlayVersion = OverlayText("Version", overlayMenu, 10f, 8f, 520f, 20f, 13, Color.white, overlayPlainFont);
            overlayStatus = OverlayPanel("Status", overlayRect, 12f, 48f, 430f, 52f, new Color(.18f, .18f, .19f, .76f));
            OverlayPanel("Edge", overlayStatus, 0f, 0f, 3f, 52f, new Color(.9f, .12f, .16f, .92f));
            overlayStatusTitle = OverlayText("Title", overlayStatus, 13f, 8f, 410f, 20f, 15, Color.white, pixel); overlayStatusTitle.fontStyle = FontStyle.Bold;
            overlayStatusLine = OverlayText("Line", overlayStatus, 13f, 30f, 410f, 17f, 11, new Color(.82f, .84f, .86f), pixel);
            overlayNote = OverlayText("Notice", overlayRect, 20f, 23f, 1000f, 26f, 13, overlayPlainText, overlayPlainFont);

            overlayHit = NativeMenuKit.Rect("Hit", overlayRect, 0f, 0f, 18f, 18f);
            overlayHit.anchorMin = overlayHit.anchorMax = overlayHit.pivot = new Vector2(.5f, .5f); overlayHit.anchoredPosition = Vector2.zero;
            for (int i = 0; i < 4; i++) OverlayPanel("Corner", overlayHit, (i & 1) * 15f, (i >> 1) * 15f, 3f, 3f, new Color(1f, .25f, .2f, .85f));

            BuildSpectatorCard(pixel);
            foreach (var part in new Component[] { overlayMenu, overlayStatus, overlayNote, overlayHit, overlaySpectator }) ShowPart(part, false);
            return true;
        }

        private static RectTransform OverlayPanel(string name, Transform parent, float x, float y, float width, float height, Color color)
        {
            var rect = NativeMenuKit.Rect(name, parent, x, y, width, height);
            var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false;
            return rect;
        }
        // The engine's own box or button; a plain dark plate if its skin had none.
        private static RectTransform OverlaySkinned(string name, Transform parent, float x, float y, float width, float height, Sprite sprite)
        {
            var rect = OverlayPanel(name, parent, x, y, width, height, sprite != null ? Color.white : new Color(0f, 0f, 0f, .5f));
            var image = rect.GetComponent<Image>(); image.sprite = sprite; image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            return rect;
        }
        private static Text OverlayText(string name, Transform parent, float x, float y, float width, float height, int size, Color color, Font font,
            TextAnchor alignment = TextAnchor.UpperLeft, bool wrap = false)
        {
            var label = NativeMenuKit.Rect(name, parent, x, y, width, height).gameObject.AddComponent<Text>();
            label.font = font; label.fontSize = size; label.color = color; label.alignment = alignment; label.raycastTarget = false; label.supportRichText = false;
            label.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow; label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        // ---------------------------------------------------------- SPECTATOR

        private void BuildSpectatorCard(Font font)
        {
            var title = new Color(.65f, .85f, .9f); var hint = new Color(.85f, .85f, .85f);
            overlaySpectator = OverlayPanel("Spectator", overlayRect, 0f, 0f, 680f, 134f, new Color(.025f, .025f, .03f, .86f));
            overlaySpectator.anchorMin = overlaySpectator.anchorMax = overlaySpectator.pivot = new Vector2(.5f, 0f); overlaySpectator.anchoredPosition = new Vector2(0f, 16f);
            OverlayPanel("Edge", overlaySpectator, 0f, 0f, 680f, 1f, new Color(.8f, .9f, .95f, .75f));
            spectatorTitle = OverlayText("Mode", overlaySpectator, 14f, 11f, 652f, 20f, 15, title, font);
            spectatorName = OverlayText("Teammate", overlaySpectator, 14f, 37f, 556f, 30f, 23, Color.white, font);
            spectatorHealth = OverlayText("Health", overlaySpectator, 576f, 39f, 90f, 24f, 15, title, font);
            spectatorHint = OverlayText("Hint", overlaySpectator, 14f, 71f, 652f, 38f, 13, hint, font, TextAnchor.UpperLeft, true);
            spectatorKeys = OverlayText("Keys", overlaySpectator, 14f, 103f, 472f, 22f, 13, hint, font);
            overlayPrevious = SpectatorButton("Previous", 14f, 136f, font); overlayNext = SpectatorButton("Next", 158f, 136f, font); overlayRespawn = SpectatorButton("Respawn", 502f, 164f, font);
        }
        private RectTransform SpectatorButton(string name, float x, float width, Font font)
        {
            var rect = OverlaySkinned(name, overlaySpectator, x, 100f, width, 26f, overlayButton);
            OverlayText("Caption", rect, 0f, 0f, width, 26f, 14, overlayPlainText, font, TextAnchor.MiddleCenter);
            return rect;
        }
        private void RefreshSpectatorCard()
        {
            bool normal = SelectedGameMode == 0, following = spectator.IsActive, several = spectator.LivingTeammates > 1;
            float height = normal ? 134f : 160f, row = height - 34f;
            if (overlaySpectator.sizeDelta.y != height)
            {
                overlaySpectator.sizeDelta = new Vector2(680f, height);
                foreach (var button in new[] { overlayPrevious, overlayNext, overlayRespawn }) button.anchoredPosition = new Vector2(button.anchoredPosition.x, -row);
                spectatorKeys.rectTransform.anchoredPosition = new Vector2(14f, -row - 3f);
            }
            SetText(spectatorTitle, normal ? SpectatorText("NORMAL // SPECTATOR", "NORMAL // ESPECTADOR") : SpectatorText("SPECTATOR // FREE RESPAWN", "ESPECTADOR // RESPAWN LIVRE"));
            SetText(spectatorName, following ? spectator.FollowedPlayerName ?? "" : SpectatorText("WAITING FOR THE PARTY", "AGUARDANDO O GRUPO"));
            SetText(spectatorHealth, following ? Mathf.RoundToInt(spectator.FollowedPlayerHealth) + " HP" : "");
            SetText(spectatorHint, normal ? SpectatorText("A teammate's next checkpoint revives you. A party wipe restarts the checkpoint.", "O próximo checkpoint de um amigo revive você. Se todos morrerem, o checkpoint reinicia.") :
                SpectatorText("Keep spectating, or press R to respawn at any time.", "Continue assistindo ou aperte R para reviver quando quiser."));
            ShowPart(overlayPrevious, several); ShowPart(overlayNext, several); ShowPart(overlayRespawn, !normal); ShowPart(spectatorKeys, !several);
            SetText(overlayPrevious.GetComponentInChildren<Text>(true), SpectatorText("[ PREVIOUS", "[ ANTERIOR"));
            SetText(overlayNext.GetComponentInChildren<Text>(true), SpectatorText("NEXT ]", "PRÓXIMO ]"));
            SetText(overlayRespawn.GetComponentInChildren<Text>(true), SpectatorText("RESPAWN [R]", "REVIVER [R]"));
            SetText(spectatorKeys, following ? SpectatorText("[ / ] SWITCH TEAMMATE", "[ / ] TROCAR COMPANHEIRO") : SpectatorText("WAITING FOR A LIVING TEAMMATE", "AGUARDANDO UM COMPANHEIRO VIVO"));
        }

        // -------------------------------------------------------------- TAGS

        private OverlayTag NextOverlayTag()
        {
            if (overlayTagCursor == overlayTags.Count)
            {
                var rect = OverlaySkinned("Tag", overlayRect, 0f, 0f, 176f, 28f, overlayBox);
                rect.anchorMin = rect.anchorMax = Vector2.zero; rect.pivot = new Vector2(.5f, .5f);
                var label = OverlayText("Text", rect, 0f, 0f, 0f, 0f, 13, overlayPlainText, overlayPlainFont, TextAnchor.UpperCenter);
                NativeMenuKit.Stretch(label.rectTransform, 4f);
                overlayTags.Add(new OverlayTag { Rect = rect, Label = label });
            }
            var tag = overlayTags[overlayTagCursor++];
            ShowPart(tag.Rect, true);
            return tag;
        }
        // A teammate has a health; a marker passes -1 (place) or -2 (enemy).
        private void SetOverlayTag(OverlayTag tag, float x, float y, string owner, int distance, int health)
        {
            float scale = OverlayScale; bool marker = health < 0; var size = marker ? new Vector2(184f, 40f) : new Vector2(176f, 28f);
            var area = overlayRect.rect.size; var half = size * .5f + new Vector2(4f, 4f);
            tag.Rect.anchoredPosition = new Vector2(Mathf.Clamp(x / scale, half.x, Mathf.Max(half.x, area.x - half.x)), Mathf.Clamp(y / scale, half.y, Mathf.Max(half.y, area.y - half.y)));
            if (tag.Owner == owner && tag.Distance == distance && tag.Health == health && tag.Language == BloodlinkLocalization.Portuguese) return;
            tag.Owner = owner; tag.Distance = distance; tag.Health = health; tag.Language = BloodlinkLocalization.Portuguese;
            if (tag.Rect.sizeDelta != size) tag.Rect.sizeDelta = size;
            tag.Label.text = !marker ? owner + "  " + health + " HP  " + distance + " m" :
                "!\n" + owner + (health == -2 ? SpectatorText("  ENEMY  ", "  INIMIGO  ") : SpectatorText("  LOCATION  ", "  LOCAL  ")) + distance + " m";
        }
        private float OverlayScale => overlayRect.localScale.x > .0001f ? overlayRect.localScale.x : 1f;
        private void PlaceTeammateTags()
        {
            var camera = LocalView; if (camera == null || localPlayer.dead) return;
            float scale = OverlayScale;
            foreach (var player in network.Players.Values)
            {
                if (player == null || player.PlayerId == network.LocalPlayerId || (player.MovementFlags & 4) != 0 || !network.HasFreshPlayerSnapshot(player.PlayerId, .75f)) continue;
                var at = camera.WorldToScreenPoint(player.Position + Vector3.up * 1.5f);
                // On screen the name above the player already shows who it is.
                if (ScreenEdgePolicy.Place(at.x, at.y, at.z, Screen.width, Screen.height, 96f * scale, 28f * scale, out var x, out var y)) continue;
                SetOverlayTag(NextOverlayTag(), x, y, ShortName(player.PlayerName ?? "PLAYER"), Mathf.RoundToInt(Vector3.Distance(LocalPosition, player.Position)), Math.Max(0, (int)player.Health));
            }
        }
        private void PlaceTeamMarkerTags()
        {
            if (activeTeamMarkers.Count == 0) return;
            var camera = LocalView; if (camera == null) return;
            float scale = OverlayScale;
            foreach (var marker in activeTeamMarkers)
            {
                var at = camera.WorldToScreenPoint(marker.Position);
                ScreenEdgePolicy.Place(at.x, at.y, at.z, Screen.width, Screen.height, 92f * scale, 24f * scale, out var x, out var y);
                var name = network.Players.TryGetValue(marker.OwnerPlayerId, out var owner) && owner != null ? owner.PlayerName : "PLAYER";
                SetOverlayTag(NextOverlayTag(), x, y, ShortName(name ?? "PLAYER"), Mathf.RoundToInt(Vector3.Distance(LocalPosition, marker.Position)), marker.Kind == 1 ? -2 : -1);
            }
        }

        private void DestroyOverlayHud()
        {
            if (overlayRoot != null) Destroy(overlayRoot);
            if (overlayBox != null) Destroy(overlayBox); if (overlayButton != null) Destroy(overlayButton);
            overlayRoot = null; overlayBox = overlayButton = null; overlayPlainFont = null; overlayTags.Clear(); overlayTagCursor = 0;
            if (fallbackGui != null) Destroy(fallbackGui); fallbackGui = null;
        }
    }
}
