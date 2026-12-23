using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
using ULTRAKILL.Bloodlink.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    // Replay loading screen and playback controls, built from the native
    // templates the terminal captured in the main menu (MUSEUM button, its
    // sliced sprite and TMP font): black panels with the stock sliced frame,
    // red/white/grey palette, uppercase spaced titles. uGUI only (no IMGUI).
    public sealed partial class BloodlinkPlugin
    {
        private static readonly Color ReplayUiRed = new Color(.9f, .12f, .16f, 1f);
        private static readonly Color ReplayUiGrey = new Color(.66f, .66f, .68f, 1f);
        private sealed class ReplayUiToggle { internal Button Button; internal TMP_Text Label; internal string Text; internal bool Active; }

        private GameObject replayUiRoot, replayUiBank, replayLoadScreen, replayUiHeader, replayUiBar, replayUiCompact;
        private EventSystem replayUiEvents;
        private NativeTerminalPointerModule replayUiPointer;
        private readonly List<EventSystem> replayUiPausedEvents = new List<EventSystem>();
        private bool replayUiFailed;
        // Loading screen.
        private Image replayLoadFill;
        private TMP_Text replayLoadPercent, replayLoadStageText, replayLoadLevel, replayLoadChapter, replayLoadDetail;
        private RawImage replayLoadCover;
        private Texture2D replayLoadCoverTexture;
        private string replayLoadCoverPath;
        private float replayLoadShown;
        // Playback.
        private TMP_Text replayUiLevel, replayUiMode, replayUiChapter, replayUiNow, replayUiTotal, replayUiHint, replayUiCompactTime, replayUiNotice;
        private RectTransform replayUiTrack, replayUiFill, replayUiHandle, replayUiCompactFill, replayUiMarkers, replayUiPovRow;
        private ReplayTimelineScrubber replayUiScrubber;
        private ReplayUiToggle replayUiPlay, replayUiFree, replayUiPrevious, replayUiNext;
        private readonly List<ReplayUiToggle> replayUiSpeeds = new List<ReplayUiToggle>();
        private readonly List<ReplayUiToggle> replayUiPovs = new List<ReplayUiToggle>();
        private readonly List<uint> replayUiPovIds = new List<uint>();
        private float replayUiPendingSeek = -1f, replayUiNextScrub, replayUiNextLabels;
        private int replayUiLabelState;
        private bool replayUiCommitSeek;
        private int replayUiMarkerSegments = -1;
        private string replayUiLastLevel, replayUiLastMode, replayUiLastChapter, replayUiLastNow, replayUiLastTotal, replayUiLastHint, replayUiLastCompact;
        private static readonly float[] ReplayUiSpeedValues = { .25f, .5f, 1f, 2f };

        private bool ReplayNativeUiReady => replayUiRoot != null && !replayUiFailed;
        private bool replayUiPortuguese;
        private RectTransform replayUiDeaths; private object replayUiDeathSource;
        private static string ReplayUiWord(string english, string portuguese) => BloodlinkLocalization.Portuguese ? portuguese : english;

        // ------------------------------------------------------------- build

        private bool EnsureReplayNativeUi()
        {
            // Labels are written when the screen is built: rebuild on a language change.
            if (replayUiRoot != null && replayUiPortuguese != BloodlinkLocalization.Portuguese) DestroyReplayNativeUi();
            if (replayUiRoot != null) return true;
            replayUiPortuguese = BloodlinkLocalization.Portuguese;
            if (replayUiFailed || terminalTemplate == null || terminalFont == null) return false;
            try
            {
                replayUiBank = new GameObject("Bloodlink replay UI templates", typeof(RectTransform));
                replayUiBank.SetActive(false); replayUiBank.transform.SetParent(transform, false);
                replayUiRoot = new GameObject("Bloodlink Replay UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                replayUiRoot.transform.SetParent(transform, false);
                var canvas = replayUiRoot.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 31000;
                var scaler = replayUiRoot.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; scaler.matchWidthOrHeight = 1f;
                var input = new GameObject("Bloodlink replay UI EventSystem");
                input.SetActive(false); input.transform.SetParent(replayUiRoot.transform, false);
                replayUiEvents = input.AddComponent<EventSystem>(); replayUiEvents.sendNavigationEvents = false;
                replayUiPointer = input.AddComponent<NativeTerminalPointerModule>();
                input.SetActive(true); replayUiEvents.enabled = false; replayUiPointer.enabled = false;
                BuildReplayLoadScreen();
                BuildReplayPlaybackUi();
                replayUiRoot.SetActive(false);
                return true;
            }
            catch (Exception error)
            {
                // The IMGUI controls remain as the fallback.
                Logger.LogWarning("Replay native UI unavailable: " + error.Message);
                replayUiFailed = true; DestroyReplayNativeUi();
                return false;
            }
        }

        private RectTransform ReplayUiRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false); rect.anchorMin = anchorMin; rect.anchorMax = anchorMax; rect.pivot = pivot;
            rect.anchoredPosition = position; rect.sizeDelta = size;
            return rect;
        }

        private static void ReplayUiStretch(RectTransform rect, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        { rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = new Vector2(left, bottom); rect.offsetMax = new Vector2(-right, -top); }

        private Image ReplayUiFill(Transform parent, string name, Color color)
        {
            var rect = ReplayUiRect(name, parent, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero); ReplayUiStretch(rect);
            var image = rect.gameObject.AddComponent<Image>(); image.color = color; image.raycastTarget = false; return image;
        }

        // Black panel with the stock sliced frame (same as the terminal cards).
        private RectTransform ReplayUiPanel(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 size, float alpha = .72f)
        {
            var rect = ReplayUiRect(name, parent, anchorMin, anchorMax, pivot, position, size);
            var background = rect.gameObject.AddComponent<Image>(); background.color = new Color(0f, 0f, 0f, alpha); background.raycastTarget = true;
            var frame = ReplayUiRect("Native sliced border", rect, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero); ReplayUiStretch(frame);
            var image = frame.gameObject.AddComponent<Image>(); var source = terminalTemplate.GetComponent<Image>();
            if (source != null) { image.sprite = source.sprite; image.type = Image.Type.Sliced; image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier; }
            image.fillCenter = false; image.color = Color.white; image.raycastTarget = false;
            return rect;
        }

        private TMP_Text ReplayUiText(Transform parent, string name, string value, float size, Color color, TextAlignmentOptions alignment, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 position, Vector2 dimensions, float spacing = 0f)
        {
            var rect = ReplayUiRect(name, parent, anchorMin, anchorMax, pivot, position, dimensions);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            text.font = terminalFont; text.fontSize = size; text.color = color; text.text = value; text.alignment = alignment;
            text.richText = false; text.raycastTarget = false; text.enableWordWrapping = false; text.overflowMode = TextOverflowModes.Ellipsis; text.characterSpacing = spacing;
            return text;
        }

        private ReplayUiToggle ReplayUiButton(Transform parent, string label, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size, UnityEngine.Events.UnityAction clicked)
        {
            var clone = NativeMenuButtonFactory.Clone(terminalTemplate, replayUiBank.transform, "Replay " + label, label, clicked);
            var rect = (RectTransform)clone.transform;
            rect.SetParent(parent, false); rect.anchorMin = rect.anchorMax = anchor; rect.pivot = pivot;
            rect.anchoredPosition = position; rect.sizeDelta = size; rect.localScale = Vector3.one;
            TMP_Text first = null;
            foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                foreach (var localized in text.GetComponents<BloodlinkLocalizedLabel>()) Destroy(localized);
                text.text = label; text.enableAutoSizing = true; text.fontSizeMin = 12; text.fontSizeMax = 22;
                text.enableWordWrapping = false; text.margin = new Vector4(8, 0, 8, 0); text.alignment = TextAlignmentOptions.Center;
                if (first == null) first = text;
            }
            clone.SetActive(true);
            return new ReplayUiToggle { Button = clone.GetComponent<Button>(), Label = first, Text = label };
        }

        private static void SetReplayUiToggle(ReplayUiToggle toggle, string text, bool active, bool interactable = true)
        {
            if (toggle == null || toggle.Label == null) return;
            if (toggle.Text != text) { toggle.Text = text; toggle.Label.text = text; }
            if (toggle.Active != active) { toggle.Active = active; toggle.Label.color = active ? ReplayUiRed : Color.white; }
            if (toggle.Button != null && toggle.Button.interactable != interactable) toggle.Button.interactable = interactable;
        }

        private void BuildReplayLoadScreen()
        {
            replayLoadScreen = ReplayUiRect("Replay loading screen", replayUiRoot.transform, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero).gameObject;
            ReplayUiStretch((RectTransform)replayLoadScreen.transform);
            var shade = replayLoadScreen.AddComponent<Image>(); shade.color = new Color(0f, 0f, 0f, .96f); shade.raycastTarget = true;
            var panel = ReplayUiPanel("Loading panel", replayLoadScreen.transform, new Vector2(.5f, .5f), new Vector2(.5f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(1180f, 420f), .8f);
            ReplayUiText(panel, "Title", "R E P L A Y", 22f, ReplayUiRed, TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -26f), new Vector2(400f, 30f));
            replayLoadChapter = ReplayUiText(panel, "Chapter", "", 18f, ReplayUiGrey, TextAlignmentOptions.TopRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-32f, -28f), new Vector2(600f, 28f), 2f);
            var divider = ReplayUiRect("Divider", panel, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -64f), new Vector2(-64f, 1f));
            divider.gameObject.AddComponent<Image>().color = new Color(1f, 1f, 1f, .7f);
            var coverFrame = ReplayUiPanel("Cover", panel, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -88f), new Vector2(384f, 216f), 1f);
            replayLoadCover = ReplayUiRect("Cover image", coverFrame, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero).gameObject.AddComponent<RawImage>();
            ReplayUiStretch((RectTransform)replayLoadCover.transform, 4f, 4f, 4f, 4f); replayLoadCover.raycastTarget = false; replayLoadCover.color = new Color(.12f, .12f, .12f, 1f);
            replayLoadLevel = ReplayUiText(panel, "Level", "", 54f, Color.white, TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(448f, -86f), new Vector2(700f, 70f));
            replayLoadDetail = ReplayUiText(panel, "Detail", "", 18f, ReplayUiGrey, TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(450f, -162f), new Vector2(700f, 80f));
            replayLoadDetail.enableWordWrapping = true;
            replayLoadStageText = ReplayUiText(panel, "Stage", "", 20f, Color.white, TextAlignmentOptions.BottomLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(450f, -250f), new Vector2(560f, 50f), 3f);
            replayLoadPercent = ReplayUiText(panel, "Percent", "0%", 64f, Color.white, TextAlignmentOptions.BottomRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-32f, -222f), new Vector2(260f, 80f));
            var track = ReplayUiPanel("Progress", panel, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(32f, -322f), new Vector2(1116f, 26f), .9f);
            var fillRect = ReplayUiRect("Fill", track, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero); ReplayUiStretch(fillRect, 4f, 4f, 4f, 4f);
            replayLoadFill = fillRect.gameObject.AddComponent<Image>(); replayLoadFill.color = ReplayUiRed; replayLoadFill.raycastTarget = false;
            replayLoadFill.type = Image.Type.Filled; replayLoadFill.fillMethod = Image.FillMethod.Horizontal; replayLoadFill.fillOrigin = 0;
            replayLoadFill.sprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(.5f, .5f)); replayLoadFill.fillAmount = 0f;
            ReplayUiText(panel, "Hint", ReplayUiWord("ESC  //  CANCEL REPLAY", "ESC  //  CANCELAR REPLAY"), 16f, ReplayUiGrey, TextAlignmentOptions.BottomLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(32f, 24f), new Vector2(560f, 24f), 2f);
            ReplayUiButton(panel, ReplayUiWord("CANCEL", "CANCELAR"), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-32f, 18f), new Vector2(220f, 44f), CancelReplayLoad);
        }

        private void BuildReplayPlaybackUi()
        {
            // Title strip, top centre (the corners belong to the teammate cards
            // and the POV card).
            var header = ReplayUiPanel("Replay header", replayUiRoot.transform, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -18f), new Vector2(620f, 92f), .62f);
            replayUiHeader = header.gameObject; header.GetComponent<Image>().raycastTarget = false;
            ReplayUiText(header, "Title", "R E P L A Y", 14f, ReplayUiRed, TextAlignmentOptions.Top, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -8f), new Vector2(560f, 18f));
            replayUiLevel = ReplayUiText(header, "Level", "", 30f, Color.white, TextAlignmentOptions.Top, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -26f), new Vector2(580f, 36f));
            replayUiMode = ReplayUiText(header, "Mode", "", 15f, ReplayUiGrey, TextAlignmentOptions.Top, new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -64f), new Vector2(580f, 20f), 2f);

            // Expanded control bar (ENTER / ESC toggles it).
            var bar = ReplayUiPanel("Replay controls", replayUiRoot.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(.5f, 0f), new Vector2(0f, 18f), new Vector2(-48f, 208f), .78f);
            replayUiBar = bar.gameObject;
            replayUiChapter = ReplayUiText(bar, "Chapter", "", 15f, ReplayUiGrey, TextAlignmentOptions.TopLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(-40f, 20f), 2f);
            replayUiNow = ReplayUiText(bar, "Now", "00:00", 20f, Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -34f), new Vector2(96f, 30f));
            replayUiTotal = ReplayUiText(bar, "Total", "00:00", 20f, ReplayUiGrey, TextAlignmentOptions.MidlineRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -34f), new Vector2(96f, 30f));
            replayUiTrack = ReplayUiRect("Timeline", bar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(.5f, 1f), new Vector2(0f, -36f), new Vector2(-260f, 26f));
            var hit = replayUiTrack.gameObject.AddComponent<Image>(); hit.color = new Color(0f, 0f, 0f, 0f); hit.raycastTarget = true;
            replayUiScrubber = replayUiTrack.gameObject.AddComponent<ReplayTimelineScrubber>();
            replayUiScrubber.Seek = (normalized, commit) => { replayUiPendingSeek = normalized * Mathf.Max(0f, ReplayTotalSeconds); replayUiCommitSeek = commit; };
            var groove = ReplayUiRect("Groove", replayUiTrack, new Vector2(0f, .5f), new Vector2(1f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(0f, 8f));
            var grooveImage = groove.gameObject.AddComponent<Image>(); grooveImage.color = new Color(1f, 1f, 1f, .18f); grooveImage.raycastTarget = false;
            replayUiFill = ReplayUiRect("Played", replayUiTrack, new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(0f, .5f), Vector2.zero, new Vector2(0f, 8f));
            var fillImage = replayUiFill.gameObject.AddComponent<Image>(); fillImage.color = ReplayUiRed; fillImage.raycastTarget = false;
            replayUiMarkers = ReplayUiRect("Level markers", replayUiTrack, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero); ReplayUiStretch(replayUiMarkers);
            replayUiDeaths = ReplayUiRect("Death markers", replayUiTrack, Vector2.zero, Vector2.one, new Vector2(.5f, .5f), Vector2.zero, Vector2.zero); ReplayUiStretch(replayUiDeaths);
            replayUiHandle = ReplayUiRect("Handle", replayUiTrack, new Vector2(0f, .5f), new Vector2(0f, .5f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(10f, 26f));
            var handleImage = replayUiHandle.gameObject.AddComponent<Image>(); handleImage.color = Color.white; handleImage.raycastTarget = false;

            float x = 20f, y = -80f, h = 42f;
            replayUiPlay = ReplayUiButton(bar, ReplayUiWord("PAUSE", "PAUSAR"), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(150f, h), () => replayPaused = !replayPaused); x += 162f;
            foreach (var speed in ReplayUiSpeedValues)
            {
                float value = speed;
                replayUiSpeeds.Add(ReplayUiButton(bar, FormatReplaySpeed(speed), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(92f, h), () => replaySpeed = value));
                x += 100f;
            }
            x += 16f;
            replayUiFree = ReplayUiButton(bar, ReplayUiWord("FREE CAMERA", "CÂMERA LIVRE"), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, y), new Vector2(210f, h), () => SetReplayCameraMode(-1));
            ReplayUiButton(bar, ReplayUiWord("EXIT", "SAIR"), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, y), new Vector2(150f, h), () => replayExitRequested = true);
            replayUiNext = ReplayUiButton(bar, ReplayUiWord("NEXT LEVEL >", "PRÓXIMA FASE >"), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-182f, y), new Vector2(210f, h), () => { if (replaySegmentIndex + 1 < replaySegments.Count) replayRequestedSeek = replaySegments[replaySegmentIndex + 1].Start; });
            replayUiPrevious = ReplayUiButton(bar, ReplayUiWord("< PREVIOUS", "< ANTERIOR"), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-404f, y), new Vector2(210f, h), () => { if (replaySegmentIndex > 0) replayRequestedSeek = replaySegments[replaySegmentIndex - 1].Start; });
            replayUiPovRow = ReplayUiRect("POV row", bar, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -132f), new Vector2(-40f, h));
            replayUiNotice = ReplayUiText(bar, "Notice", "", 15f, ReplayUiGrey, TextAlignmentOptions.MidlineLeft, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(20f, -132f), new Vector2(-40f, h), 2f);
            replayUiHint = ReplayUiText(bar, "Hint", "", 14f, ReplayUiGrey, TextAlignmentOptions.BottomLeft, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(20f, 8f), new Vector2(-40f, 18f), 1.5f);

            // Watching (cursor locked): a hairline timeline and the clock.
            var compact = ReplayUiRect("Replay compact", replayUiRoot.transform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(.5f, 0f), Vector2.zero, new Vector2(0f, 36f));
            replayUiCompact = compact.gameObject;
            var line = ReplayUiRect("Line", compact, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(.5f, 0f), Vector2.zero, new Vector2(0f, 4f));
            var lineImage = line.gameObject.AddComponent<Image>(); lineImage.color = new Color(0f, 0f, 0f, .55f); lineImage.raycastTarget = false;
            replayUiCompactFill = ReplayUiRect("Played", line, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, .5f), Vector2.zero, Vector2.zero);
            var compactFill = replayUiCompactFill.gameObject.AddComponent<Image>(); compactFill.color = ReplayUiRed; compactFill.raycastTarget = false;
            replayUiCompactTime = ReplayUiText(compact, "Clock", "", 16f, Color.white, TextAlignmentOptions.BottomRight, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-24f, 10f), new Vector2(900f, 22f), 2f);
        }

        private static string FormatReplaySpeed(float speed) => (speed < 1f ? speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : speed.ToString("0", System.Globalization.CultureInfo.InvariantCulture)) + "x";
        private static string FormatReplayClock(float seconds) => TimeSpan.FromSeconds(Mathf.Max(0f, seconds)).ToString(seconds >= 3600f ? @"h\:mm\:ss" : @"mm\:ss");

        // ------------------------------------------------------------- update

        // LateUpdate, after the replay tick. Returns false when the IMGUI
        // fallback must draw instead.
        private void UpdateReplayNativeUi()
        {
            if (!replayLoading && !replayActive) { HideReplayNativeUi(); return; }
            if (!EnsureReplayNativeUi()) return;
            try
            {
                if (!replayUiRoot.activeSelf) replayUiRoot.SetActive(true);
                bool loading = replayLoading;
                if (replayLoadScreen.activeSelf != loading) replayLoadScreen.SetActive(loading);
                bool visible = !loading && replayActive && !replayHideControls;
                if (replayUiHeader.activeSelf != visible) replayUiHeader.SetActive(visible);
                if (replayUiBar.activeSelf != (visible && replayMouse)) replayUiBar.SetActive(visible && replayMouse);
                if (replayUiCompact.activeSelf != (visible && !replayMouse)) replayUiCompact.SetActive(visible && !replayMouse);
                if (loading) UpdateReplayLoadScreen(); else if (visible) UpdateReplayPlaybackUi();
                PumpReplayUiInput(loading || (visible && replayMouse));
            }
            catch (Exception error)
            {
                Logger.LogWarning("Replay native UI disabled: " + error.Message);
                replayUiFailed = true; DestroyReplayNativeUi();
            }
        }

        private void PumpReplayUiInput(bool wanted)
        {
            if (!wanted)
            {
                if (replayUiEvents != null && replayUiEvents.enabled) ReleaseReplayUiInput();
                return;
            }
            if (EventSystem.current != replayUiEvents)
            {
                foreach (var system in FindObjectsOfType<EventSystem>())
                    if (system != null && system != replayUiEvents && system.enabled) { system.enabled = false; replayUiPausedEvents.Add(system); }
                EventSystem.current = replayUiEvents;
            }
            replayUiEvents.enabled = true; replayUiPointer.enabled = true;
            // No keyboard submit: ENTER/SPACE belong to the replay shortcuts.
            replayUiEvents.SetSelectedGameObject(null);
            replayUiPointer.Pump();
        }

        private void ReleaseReplayUiInput()
        {
            if (replayUiEvents != null) { replayUiEvents.SetSelectedGameObject(null); replayUiEvents.enabled = false; }
            if (replayUiPointer != null) replayUiPointer.enabled = false;
            foreach (var system in replayUiPausedEvents) if (system != null) system.enabled = true;
            replayUiPausedEvents.Clear();
        }

        // Real progress: decoding the recording (prefetch thread), the native
        // Addressables scene load, the camera/scene binding and the recorded
        // enemy prefabs. ReplayLoadProgress.Weighted maps them onto 0..1.
        private float ReplayLoadFraction()
        {
            float data = replayFrames != null ? replayFrames.PreparationProgress : 0f;
            float scene = ReplaySceneLoadProgressPatch.Progress;
            float resources = 1f;
            if (replayResourceLoads.Count > 0)
            {
                float sum = 0f; foreach (var handle in replayResourceLoads) sum += handle.IsValid() ? (handle.IsDone ? 1f : handle.PercentComplete) : 1f;
                resources = sum / replayResourceLoads.Count;
            }
            return ReplayLoadProgress.Weighted((int)replayLoadStage, data, scene, resources);
        }

        private void UpdateReplayLoadScreen()
        {
            if (ReplayEscapePressed()) { CancelReplayLoad(); return; }
            float target = ReplayLoadFraction();
            replayLoadShown = Mathf.Max(replayLoadShown, Mathf.MoveTowards(replayLoadShown, target, Time.unscaledDeltaTime * 1.5f));
            if (target < replayLoadShown - .25f) replayLoadShown = target; // a new segment started
            replayLoadFill.fillAmount = replayLoadShown;
            replayLoadPercent.text = Mathf.FloorToInt(replayLoadShown * 100f) + "%";
            replayLoadStageText.text = ReplayLoadProgress.StageLabel((int)replayLoadStage, BloodlinkLocalization.Portuguese);
            var level = (replayInfo?.level ?? replayLoadScene ?? "").ToUpperInvariant();
            if (replayLoadLevel.text != level) replayLoadLevel.text = level;
            replayLoadChapter.text = replaySegments.Count > 1 ? ReplayUiWord("LEVEL ", "FASE ") + (replaySegmentIndex + 1) + " / " + replaySegments.Count : "";
            if (replayInfo != null)
            {
                var players = string.Join(", ", (replayInfo.players ?? Array.Empty<string>()).Select(ShortName));
                var detail = (players.Length > 0 ? ReplayUiWord("PLAYERS  //  ", "JOGADORES  //  ") + players.ToUpperInvariant() + "\n" : "") + ReplayUiWord("DURATION  //  ", "DURAÇÃO  //  ") + FormatReplayClock(replayInfo.duration) +
                    (string.IsNullOrEmpty(replayInfo.build) ? "" : "   //   BUILD " + replayInfo.build);
                if (replayLoadDetail.text != detail) replayLoadDetail.text = detail;
            }
            LoadReplayCover();
        }

        private static bool ReplayEscapePressed() => UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.escapeKey.wasPressedThisFrame;

        private void LoadReplayCover()
        {
            var path = replayPlaybackDirectory != null ? Path.Combine(replayPlaybackDirectory, "cover.png") : null;
            if (path == replayLoadCoverPath) return;
            replayLoadCoverPath = path;
            if (replayLoadCoverTexture != null) { Destroy(replayLoadCoverTexture); replayLoadCoverTexture = null; }
            replayLoadCover.texture = null; replayLoadCover.color = new Color(.12f, .12f, .12f, 1f);
            try
            {
                if (path == null || !File.Exists(path) || new FileInfo(path).Length > 8 * 1024 * 1024) return;
                replayLoadCoverTexture = new Texture2D(2, 2);
                if (replayLoadCoverTexture.LoadImage(File.ReadAllBytes(path))) { replayLoadCover.texture = replayLoadCoverTexture; replayLoadCover.color = Color.white; }
            }
            catch (Exception error) { Logger.LogWarning("Replay cover: " + error.Message); }
        }

        private void CancelReplayLoad()
        {
            if (!replayLoading) return;
            ReleaseReplayPlayback(); SetPanelVisible(true); ShowTerminalScreen(3);
        }

        private void UpdateReplayPlaybackUi()
        {
            float total = Mathf.Max(.01f, ReplayTotalSeconds);
            if (replayUiPendingSeek >= 0f && replayUiScrubber != null && !replayUiScrubber.Dragging)
            {
                // Hiding the controls in the middle of a drag gives the drag up.
                if (replayUiCommitSeek) replayRequestedSeek = Mathf.Clamp(replayUiPendingSeek, 0f, total);
                replayUiPendingSeek = -1f; replayUiCommitSeek = false;
            }
            else if (replayUiPendingSeek >= 0f && Time.unscaledTime >= replayUiNextScrub && replaySegments.Count > replaySegmentIndex)
            {
                // Live scrub inside the loaded level (a few world rebuilds per
                // second); crossing into another level loads it on release.
                var segment = replaySegments[replaySegmentIndex];
                if (replayUiPendingSeek >= segment.Start && replayUiPendingSeek <= segment.Start + segment.Info.duration)
                { replayRequestedSeek = replayUiPendingSeek; replayUiNextScrub = Time.unscaledTime + .12f; }
            }
            float shown = replayUiScrubber != null && replayUiScrubber.Dragging && replayUiPendingSeek >= 0f ? replayUiPendingSeek : ReplayGlobalClock;
            float fraction = Mathf.Clamp01(shown / total);
            if (replayUiBar.activeSelf)
            {
                float width = replayUiTrack.rect.width;
                replayUiFill.sizeDelta = new Vector2(width * fraction, 8f);
                replayUiHandle.anchoredPosition = new Vector2(width * fraction, 0f);
            }
            else { replayUiCompactFill.anchorMax = new Vector2(fraction, 1f); replayUiCompactFill.sizeDelta = Vector2.zero; }
            // The bar moves every frame; its texts are rebuilt a few times a
            // second and at once when something they name changes.
            int labels = unchecked((((replayPov * 397) ^ replaySpeed.GetHashCode()) * 397 ^ replaySegmentIndex) * 4 + (replayPaused ? 1 : 0) + (replayUiBar.activeSelf ? 2 : 0));
            if (labels == replayUiLabelState && Time.unscaledTime < replayUiNextLabels) return;
            replayUiLabelState = labels; replayUiNextLabels = Time.unscaledTime + .1f;
            var player = replayPov >= 0 ? ReplayPlayerOf(replayA, (uint)replayPov) : null;
            SetReplayUiText(replayUiLevel, ref replayUiLastLevel, (replayInfo.level ?? replayInfo.scene ?? "").ToUpperInvariant());
            string mode = (player != null ? "POV  //  " + (player.PlayerName ?? ReplayUiWord("PLAYER ", "JOGADOR ") + player.PlayerId).ToUpperInvariant() : ReplayUiWord("FREE CAMERA", "CÂMERA LIVRE")) +
                "   //   " + FormatReplaySpeed(replaySpeed) + (replayPaused ? ReplayUiWord("   //   PAUSED", "   //   PAUSADO") : "");
            SetReplayUiText(replayUiMode, ref replayUiLastMode, mode);
            if (replayUiBar.activeSelf)
            {
                SetReplayUiText(replayUiNow, ref replayUiLastNow, FormatReplayClock(shown));
                SetReplayUiText(replayUiTotal, ref replayUiLastTotal, FormatReplayClock(total));
                string chapter = ReplayUiWord("LEVEL ", "FASE ") + (replaySegmentIndex + 1) + " / " + Mathf.Max(1, replaySegments.Count) + "   //   " + (replayInfo.level ?? replayInfo.scene ?? "").ToUpperInvariant() +
                    (replaySegmentIndex + 1 < replaySegments.Count ? "   >>   " + (replaySegments[replaySegmentIndex + 1].Info.level ?? "").ToUpperInvariant() : ReplayUiWord("   //   SESSION END", "   //   FIM DA SESSÃO"));
                SetReplayUiText(replayUiChapter, ref replayUiLastChapter, chapter);
                SetReplayUiText(replayUiHint, ref replayUiLastHint, replayPov < 0
                    ? ReplayUiWord("WASD  MOVE   //   Q / E  HEIGHT   //   Z / X  ROLL   //   SHIFT  FAST   //   CTRL  SLOW   //   WHEEL  ZOOM   //   < / >  5 SECONDS   //   ENTER  HIDE CONTROLS   //   F10  HIDE UI",
                        "WASD  MOVER   //   Q / E  ALTURA   //   Z / X  INCLINAR   //   SHIFT  RÁPIDO   //   CTRL  LENTO   //   RODA  ZOOM   //   < / >  5 SEGUNDOS   //   ENTER  ESCONDER CONTROLES   //   F10  ESCONDER TELA")
                    : ReplayUiWord("ENTER / ESC  CONTROLS   //   SPACE  PAUSE   //   < / >  5 SECONDS   //   TAB  NEXT POV   //   F  FREE CAMERA   //   F10  HIDE UI",
                        "ENTER / ESC  CONTROLES   //   ESPAÇO  PAUSAR   //   < / >  5 SEGUNDOS   //   TAB  PRÓXIMO POV   //   F  CÂMERA LIVRE   //   F10  ESCONDER TELA"));
                SetReplayUiToggle(replayUiPlay, replayPaused ? ReplayUiWord("PLAY", "CONTINUAR") : ReplayUiWord("PAUSE", "PAUSAR"), replayPaused);
                for (int i = 0; i < replayUiSpeeds.Count; i++) SetReplayUiToggle(replayUiSpeeds[i], FormatReplaySpeed(ReplayUiSpeedValues[i]), Mathf.Approximately(replaySpeed, ReplayUiSpeedValues[i]));
                SetReplayUiToggle(replayUiFree, ReplayUiWord("FREE CAMERA", "CÂMERA LIVRE"), replayPov < 0);
                bool multi = replaySegments.Count > 1;
                if (replayUiPrevious.Button.gameObject.activeSelf != multi) { replayUiPrevious.Button.gameObject.SetActive(multi); replayUiNext.Button.gameObject.SetActive(multi); }
                SetReplayUiToggle(replayUiPrevious, ReplayUiWord("< PREVIOUS", "< ANTERIOR"), false, replaySegmentIndex > 0);
                SetReplayUiToggle(replayUiNext, ReplayUiWord("NEXT LEVEL >", "PRÓXIMA FASE >"), false, replaySegmentIndex + 1 < replaySegments.Count);
                RefreshReplayUiPovs();
                RefreshReplayUiMarkers();
                RefreshReplayUiDeaths();
            }
            else
            {
                SetReplayUiText(replayUiCompactTime, ref replayUiLastCompact, FormatReplayClock(shown) + "  /  " + FormatReplayClock(total) + ReplayUiWord("      ENTER  //  CONTROLS", "      ENTER  //  CONTROLES"));
            }
        }

        private static void SetReplayUiText(TMP_Text text, ref string last, string value)
        {
            if (text == null || last == value) return;
            last = value; text.text = value;
        }

        private void RefreshReplayUiPovs()
        {
            var players = replayA?.players ?? Array.Empty<PlayerSnapshot>();
            bool changed = players.Length != replayUiPovIds.Count;
            for (int i = 0; !changed && i < players.Length; i++) changed = players[i] == null || players[i].PlayerId != replayUiPovIds[i];
            if (changed)
            {
                foreach (var toggle in replayUiPovs) if (toggle.Button != null) Destroy(toggle.Button.gameObject);
                replayUiPovs.Clear(); replayUiPovIds.Clear();
                float x = 0f;
                foreach (var player in players)
                {
                    if (player == null) continue;
                    uint id = player.PlayerId;
                    replayUiPovIds.Add(id);
                    replayUiPovs.Add(ReplayUiButton(replayUiPovRow, "POV  " + ShortName(player.PlayerName ?? ReplayUiWord("PLAYER ", "JOGADOR ") + id).ToUpperInvariant(), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(x, 0f), new Vector2(260f, 42f), () => SetReplayCameraMode(unchecked((int)id))));
                    x += 272f;
                }
            }
            for (int i = 0; i < replayUiPovs.Count && i < replayUiPovIds.Count; i++)
                SetReplayUiToggle(replayUiPovs[i], replayUiPovs[i].Text, replayPov == unchecked((int)replayUiPovIds[i]));
            string notice = players.Length <= 1 ? ReplayUiWord("THIS RECORDING CONTAINS ONLY ONE PLAYER POV.", "ESTA GRAVAÇÃO TEM APENAS UM JOGADOR.") : "";
            float offset = 272f * replayUiPovs.Count;
            replayUiNotice.rectTransform.anchoredPosition = new Vector2(20f + offset, -132f);
            if (replayUiNotice.text != notice) replayUiNotice.text = notice;
        }

        // Red ticks under the timeline: where somebody died in the loaded level.
        private void RefreshReplayUiDeaths()
        {
            var deaths = replayFrames?.Deaths;
            if (ReferenceEquals(replayUiDeathSource, deaths) || replayUiDeaths == null) return;
            replayUiDeathSource = deaths;
            for (int i = replayUiDeaths.childCount - 1; i >= 0; i--) Destroy(replayUiDeaths.GetChild(i).gameObject);
            if (deaths == null) return;
            float total = Mathf.Max(.01f, ReplayTotalSeconds), start = replaySegmentIndex < replaySegments.Count ? replaySegments[replaySegmentIndex].Start : 0f;
            for (int i = 0; i < deaths.Length && i < 64; i++)
            {
                float at = Mathf.Clamp01((start + deaths[i]) / total);
                var marker = ReplayUiRect("Death", replayUiDeaths, new Vector2(at, .5f), new Vector2(at, .5f), new Vector2(.5f, .5f), new Vector2(0f, -11f), new Vector2(7f, 7f));
                marker.localRotation = Quaternion.Euler(0f, 0f, 45f);
                var image = marker.gameObject.AddComponent<Image>(); image.color = ReplayUiRed; image.raycastTarget = false;
            }
        }

        private void RefreshReplayUiMarkers()
        {
            // Count and timing: another recording may have as many levels.
            int timing = replaySegments.Count;
            foreach (var segment in replaySegments) timing = unchecked(timing * 397 ^ Mathf.RoundToInt(segment.Start * 10f) ^ Mathf.RoundToInt(segment.Info.duration * 10f));
            if (replayUiMarkerSegments == timing) return;
            replayUiMarkerSegments = timing; replayUiDeathSource = this;
            for (int i = replayUiMarkers.childCount - 1; i >= 0; i--) Destroy(replayUiMarkers.GetChild(i).gameObject);
            float total = Mathf.Max(.01f, ReplayTotalSeconds);
            for (int i = 1; i < replaySegments.Count; i++)
            {
                float at = Mathf.Clamp01(replaySegments[i].Start / total);
                var marker = ReplayUiRect("Level " + (i + 1), replayUiMarkers, new Vector2(at, 0f), new Vector2(at, 1f), new Vector2(.5f, .5f), Vector2.zero, new Vector2(2f, 0f));
                var image = marker.gameObject.AddComponent<Image>(); image.color = new Color(1f, 1f, 1f, .8f); image.raycastTarget = false;
            }
        }

        private void HideReplayNativeUi()
        {
            if (replayUiRoot == null) return;
            ReleaseReplayUiInput();
            if (replayUiRoot.activeSelf) replayUiRoot.SetActive(false);
            replayLoadShown = 0f; replayUiPendingSeek = -1f;
        }

        private void DestroyReplayNativeUi()
        {
            ReleaseReplayUiInput();
            if (replayLoadCoverTexture != null) { Destroy(replayLoadCoverTexture); replayLoadCoverTexture = null; }
            if (replayUiRoot != null) Destroy(replayUiRoot);
            if (replayUiBank != null) Destroy(replayUiBank);
            replayUiRoot = replayUiBank = replayLoadScreen = replayUiHeader = replayUiBar = replayUiCompact = null;
            replayUiEvents = null; replayUiPointer = null; replayUiSpeeds.Clear(); replayUiPovs.Clear(); replayUiPovIds.Clear();
            replayUiMarkerSegments = -1; replayLoadCoverPath = null; replayUiDeaths = null; replayUiDeathSource = null;
            replayUiLastLevel = replayUiLastMode = replayUiLastChapter = replayUiLastNow = replayUiLastTotal = replayUiLastHint = replayUiLastCompact = null;
        }
    }
}
