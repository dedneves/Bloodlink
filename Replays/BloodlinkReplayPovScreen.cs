using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    // The flat part of the player's screen: crosshair, power-up, boss bars,
    // messages, subtitles, hurt/parry/water colours, results. Copies of the
    // game's own widgets on a canvas of their own, since the game's canvas also
    // holds its menus; every value comes from the recording's clock.
    public sealed partial class BloodlinkPlugin
    {
        private sealed class ReplayBossBar
        {
            internal string Id; internal GameObject Root; internal TMP_Text Name; internal TMP_Text[] Texts; internal Slider[] Health, After; internal Color[] Colors;
            internal BossHealthBarTemplate Native; internal Slider Secondary; internal Transform Filler; internal Vector3 FillerRest;
            internal float Target, Shown, Trail, Wait, Shake, Intro; internal bool Seen;
        }
        private sealed class ReplayPanelView { internal string Name; internal GameObject Root; internal bool Shown; internal ReplayStateTrack Visible; internal readonly List<ReplayPanelNode> Nodes = new List<ReplayPanelNode>(); }
        private sealed class ReplaySubtitleLine { internal int Index; internal GameObject Root; internal CanvasGroup Group; }

        private Canvas replayScreenCanvas;
        private RectTransform replayScreenHud;
        private Image replayScreenHurt, replayScreenParry, replayScreenWater, replayScreenVignette, replayScreenMeter;
        private float replayScreenHurtStrength = 1f;
        private GameObject replayScreenCrosshair, replayScreenMessage;
        private Image replayScreenMessageBox; private TMP_Text replayScreenMessageText;
        private RectTransform replayScreenBosses, replayScreenSubtitles;
        private BossBarManager replayBossSource; private SubtitleController replaySubtitleSource;
        private readonly List<ReplayBossBar> replayBossBars = new List<ReplayBossBar>();
        private readonly List<ReplaySubtitleLine> replaySubtitleLines = new List<ReplaySubtitleLine>();
        private readonly List<ReplayPanelView> replayPanelViews = new List<ReplayPanelView>();
        private ReplayStateTrack replayParryTrack, replayWaterTrack, replayPowerTrack, replayMessageTrack, replayBossTrack, replaySubtitleTrack, replaySkyTrack;
        private float[] replaySubtitleEnds; private string[] replaySubtitleTexts; private bool[] replaySubtitleForced;
        private int replayBossIndex = -2, replayMessageIndex = -2, replayPowerIndex = -2, replayWaterIndex = -2, replaySkyIndex = -2;
        private bool replayParryEnabled = true, replaySubtitlesEnabled;

        private void BuildReplayPovScreen()
        {
            ClearReplayPovScreen();
            var states = replayFrames.States;
            replayParryTrack = states.Find("parry"); replayWaterTrack = states.Find("water"); replayPowerTrack = states.Find("power"); replayMessageTrack = states.Find("msg");
            replayBossTrack = states.Find("boss"); replaySubtitleTrack = states.Find("sub");
            replaySkyTrack = states.Find("sky");
            var root = new GameObject("Replay POV screen", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            root.transform.SetParent(transform, false);
            replayScreenCanvas = root.GetComponent<Canvas>(); replayScreenCanvas.renderMode = RenderMode.ScreenSpaceOverlay; replayScreenCanvas.sortingOrder = 150;
            var crosshair = ReplaySceneComponents<Crosshair>().FirstOrDefault();
            var bosses = ReplaySceneComponents<BossBarManager>().FirstOrDefault();
            var anchor = crosshair != null ? (Component)crosshair : bosses;
            var native = anchor != null ? anchor.GetComponentInParent<Canvas>(true) : null; if (native != null) native = native.rootCanvas;
            CopyReplayScaler(native != null ? native.GetComponent<CanvasScaler>() : null, root.GetComponent<CanvasScaler>());
            // Colours first: they lie under the widgets, as in the game.
            var hurt = localPlayer != null ? localPlayer.hurtScreen : null;
            replayScreenWater = AddReplayScreenImage("Water", root.transform, null);
            replayScreenHurt = AddReplayScreenImage("Hurt", root.transform, hurt != null ? hurt.sprite : null);
            replayScreenHurtStrength = hurt != null && hurt.sprite != null ? 1f : .5f;
            replayScreenParry = AddReplayScreenImage("Parry", root.transform, null);
            var layer = new GameObject("Widgets", typeof(RectTransform)); layer.transform.SetParent(root.transform, false); replayScreenHud = StretchReplayRect(layer);
            PrefsManager prefs; bool known = MonoSingleton<PrefsManager>.TryGetInstance(out prefs) && prefs != null;
            replayParryEnabled = !known || prefs.GetBool("parryFlash"); replaySubtitlesEnabled = known && prefs.GetBool("subtitlesEnabled");
            if (native == null) return;
            ReplayScreenPart("crosshair", () => BuildReplayCrosshair(crosshair, native.transform));
            ReplayScreenPart("boss bars", () => BuildReplayBossBars(bosses, native.transform));
            ReplayScreenPart("messages", () => BuildReplayMessageBox(native.transform));
            ReplayScreenPart("subtitles", () => BuildReplaySubtitles(native.transform));
            ReplayScreenPart("results", () => { var rank = ReplaySceneComponents<FinalRank>().FirstOrDefault(); if (rank != null) BuildReplayPanel("rank", ReplayResultsRoot(rank)); });
            ReplayScreenPart("wave counter", () => { var grid = ReplaySceneComponents<EndlessGrid>().FirstOrDefault(); if (grid != null) BuildReplayPanel("wave", ReplayWaveRoot(grid)); });
            replayScreenCanvas.gameObject.SetActive(false);
        }
        // Each widget is optional: one missing in this scene costs only itself.
        private void ReplayScreenPart(string name, Action build)
        { try { build(); } catch (Exception error) { Logger.LogWarning("Replay screen (" + name + "): " + error.Message); } }

        private static void CopyReplayScaler(CanvasScaler from, CanvasScaler to)
        {
            if (from == null)
            { to.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; to.referenceResolution = new Vector2(1920f, 1080f); to.matchWidthOrHeight = .5f; return; }
            to.uiScaleMode = from.uiScaleMode; to.referenceResolution = from.referenceResolution; to.screenMatchMode = from.screenMatchMode; to.matchWidthOrHeight = from.matchWidthOrHeight;
            to.scaleFactor = from.scaleFactor; to.referencePixelsPerUnit = from.referencePixelsPerUnit; to.physicalUnit = from.physicalUnit; to.fallbackScreenDPI = from.fallbackScreenDPI; to.defaultSpriteDPI = from.defaultSpriteDPI;
        }
        private static RectTransform StretchReplayRect(GameObject item)
        { var rect = (RectTransform)item.transform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one; rect.offsetMin = rect.offsetMax = Vector2.zero; rect.localScale = Vector3.one; return rect; }
        private static Image AddReplayScreenImage(string name, Transform parent, Sprite sprite)
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(Image)); item.transform.SetParent(parent, false); StretchReplayRect(item);
            var image = item.GetComponent<Image>(); image.sprite = sprite; image.raycastTarget = false; image.enabled = false; return image;
        }
        private static void ShowReplayColor(Image image, Color color)
        {
            if (image == null) return;
            bool visible = color.a > .004f;
            if (image.enabled != visible) image.enabled = visible;
            if (visible && image.color != color) image.color = color;
        }

        // Empty rectangles standing where the widget's own parents stand.
        private RectTransform MirrorReplayRects(Transform widget, Transform canvas)
        {
            var chain = new List<RectTransform>();
            for (var parent = widget.parent; parent != null && parent != canvas; parent = parent.parent) if (parent is RectTransform rect) chain.Add(rect);
            var into = replayScreenHud;
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var item = new GameObject(chain[i].name, typeof(RectTransform)); var rect = (RectTransform)item.transform; rect.SetParent(into, false);
                CopyReplayRect(chain[i], rect); into = rect;
            }
            return into;
        }
        private static void CopyReplayRect(RectTransform from, RectTransform to)
        {
            to.anchorMin = from.anchorMin; to.anchorMax = from.anchorMax; to.pivot = from.pivot; to.sizeDelta = from.sizeDelta; to.anchoredPosition3D = from.anchoredPosition3D;
            to.localRotation = from.localRotation; to.localScale = from.localScale;
        }
        private GameObject CopyReplayWidget(GameObject source, Transform parent, Action<GameObject> beforeStrip = null)
        {
            var guard = new GameObject("Replay widget construction", typeof(RectTransform)); guard.SetActive(false);
            try
            {
                var copy = Instantiate(source, guard.transform, false);
                beforeStrip?.Invoke(copy);
                StripReplayWidget(copy);
                copy.transform.SetParent(parent, false);
                if (source.transform is RectTransform from && copy.transform is RectTransform to && from.parent != null) CopyReplayRect(from, to);
                return copy;
            }
            finally { Destroy(guard); }
        }
        private static void StripReplayWidget(GameObject copy)
        {
            foreach (var script in copy.GetComponentsInChildren<MonoBehaviour>(true)) if (script != null && script.GetType().Assembly == typeof(NewMovement).Assembly) DestroyImmediate(script);
            foreach (var audio in copy.GetComponentsInChildren<AudioSource>(true)) { audio.playOnAwake = false; audio.enabled = false; }
            foreach (var animator in copy.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            foreach (var graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            foreach (var slider in copy.GetComponentsInChildren<Slider>(true)) slider.interactable = false;
        }

        private void BuildReplayCrosshair(Crosshair source, Transform canvas)
        {
            if (source == null) return;
            Image meter = null;
            replayScreenCrosshair = CopyReplayWidget(source.gameObject, MirrorReplayRects(source.transform, canvas), copy => { var native = copy.GetComponentInChildren<PowerUpMeter>(true); if (native != null) meter = native.GetComponent<Image>(); });
            replayScreenCrosshair.SetActive(true);
            replayScreenMeter = meter; if (meter != null) { meter.enabled = true; meter.fillAmount = 0f; }
            var power = ReplaySceneComponents<PowerUpMeter>().FirstOrDefault();
            if (power == null || power.vignette == null) return;
            replayScreenVignette = AddReplayScreenImage("Power-up", replayScreenCanvas.transform, power.vignette.sprite);
            replayScreenVignette.transform.SetSiblingIndex(replayScreenHud.GetSiblingIndex());
        }

        // ------------------------------------------------------------ boss bars

        private void BuildReplayBossBars(BossBarManager source, Transform canvas)
        {
            if (source == null || replayBossTrack == null || source.template == null || source.containerRect == null) return;
            replayBossSource = source;
            replayScreenBosses = (RectTransform)CopyReplayWidget(source.containerRect.gameObject, MirrorReplayRects(source.containerRect, canvas)).transform;
            for (int i = replayScreenBosses.childCount - 1; i >= 0; i--) DestroyImmediate(replayScreenBosses.GetChild(i).gameObject);
            replayScreenBosses.gameObject.SetActive(true);
        }
        private ReplayBossBar CreateReplayBossBar(string id, string name, float[] layers)
        {
            var guard = new GameObject("Replay widget construction", typeof(RectTransform)); guard.SetActive(false);
            try
            {
                var native = Instantiate(replayBossSource.template, guard.transform, false); native.enabled = false; native.gameObject.SetActive(true);
                var bar = new ReplayBossBar { Id = id, Root = native.gameObject, Name = native.bossNameText, Native = native, Health = new Slider[layers.Length], After = new Slider[layers.Length], Colors = new Color[layers.Length] };
                bar.Name.text = name;
                float low = 0f;
                for (int i = 0; i < layers.Length; i++)
                {
                    float high = Mathf.Max(low + .001f, layers[i]);
                    var colors = replayBossSource.layers[Mathf.Min(i, replayBossSource.layers.Length - 1)];
                    bar.After[i] = AddReplayBossSlider(native.sliderTemplate, low, high, i == 0, colors.afterImageColor);
                    bar.Health[i] = AddReplayBossSlider(native.sliderTemplate, low, high, false, colors.color);
                    bar.Colors[i] = colors.color; low = high;
                }
                bar.Texts = native.GetComponentsInChildren<TMP_Text>(true);
                bar.Filler = native.sliderTemplate.filler != null ? native.sliderTemplate.filler.transform : null; if (bar.Filler != null) bar.FillerRest = bar.Filler.localPosition;
                foreach (var audio in bar.Root.GetComponentsInChildren<AudioSource>(true)) audio.enabled = false;
                bar.Root.transform.SetParent(replayScreenBosses, false);
                return bar;
            }
            finally { Destroy(guard); }
        }
        private static Slider AddReplayBossSlider(BossHealthSliderTemplate template, float low, float high, bool background, Color color)
        {
            var copy = Instantiate(template, template.transform.parent); var slider = copy.slider;
            slider.minValue = low; slider.maxValue = high; copy.gameObject.SetActive(true); copy.background.SetActive(background); copy.fill.color = color; slider.SetValueWithoutNotify(low);
            return slider;
        }

        private void UpdateReplayBossBars(float elapsed)
        {
            if (replayScreenBosses == null) return;
            int index = replayBossTrack.IndexAt(replayClock);
            if (index != replayBossIndex)
            {
                replayBossIndex = index;
                foreach (var bar in replayBossBars) bar.Seen = false;
                bool changed = false;
                string value = index < 0 ? "" : replayBossTrack.Values[index];
                if (value.Length != 0)
                    foreach (var record in value.Split(ReplayStateText.Record))
                    {
                        var fields = record.Split(ReplayStateText.Field);
                        if (fields.Length < 6) continue;
                        bool secondary = fields[4].Length != 0; int first = secondary ? 6 : 5;
                        int count = fields.Length - first; if (count <= 0 || count > 32) continue;
                        var bar = replayBossBars.FirstOrDefault(item => item.Id == fields[0] && item.Health.Length == count);
                        float health = ReplayStateText.Number(fields[3]);
                        if (bar == null)
                        {
                            var layers = new float[count]; for (int i = 0; i < count; i++) layers[i] = ReplayStateText.Number(fields[first + i]);
                            bar = CreateReplayBossBar(fields[0], fields[1], layers); replayBossBars.Add(bar); changed = true;
                            // The game fills a new bar up; a seek lands on the bar as it is.
                            bar.Shown = bar.Trail = replayDiscontinuity ? health : 0f; bar.Intro = replayDiscontinuity ? 0f : 1f;
                        }
                        bar.Seen = true;
                        if (bar.Name.text != fields[1]) foreach (var text in bar.Texts) text.text = fields[1];
                        if (health < bar.Target && bar.Intro <= 0f) { bar.Shake = Mathf.Min(10f, 5f * (bar.Target - health)); bar.Wait = .15f; }
                        bar.Target = health;
                        bool blessed = fields[2] == "1";
                        for (int i = 0; i < bar.Health.Length; i++)
                        { var color = blessed ? new Color(.25f, .75f, 1f) : bar.Colors[i]; if (bar.Health[i].targetGraphic != null) bar.Health[i].targetGraphic.color = color; }
                        if (secondary)
                        {
                            if (bar.Secondary == null)
                            {
                                var copy = Instantiate(bar.Native.thinSliderTemplate, bar.Native.thinSliderTemplate.transform.parent);
                                bar.Secondary = copy.slider; copy.gameObject.SetActive(true); changed = true;
                            }
                            bar.Secondary.SetValueWithoutNotify(ReplayStateText.Number(fields[4]));
                            if (bar.Secondary.targetGraphic != null && ReplayStateText.Color(fields[5], out var r, out var g, out var b, out var a)) bar.Secondary.targetGraphic.color = new Color(r, g, b, a);
                        }
                        else if (bar.Secondary != null) { DestroyImmediate(bar.Secondary.gameObject); bar.Secondary = null; changed = true; }
                    }
                for (int i = replayBossBars.Count - 1; i >= 0; i--)
                    if (!replayBossBars[i].Seen) { if (replayBossBars[i].Root != null) DestroyImmediate(replayBossBars[i].Root); replayBossBars.RemoveAt(i); changed = true; }
                if (changed)
                {
                    float stretch = replayBossBars.Count > 2 ? replayBossSource.baseOverflowedSize - (replayBossBars.Count - 2) * replayBossSource.overflowShrinkFactor : 1f;
                    stretch = Mathf.Max(replayBossSource.minimumSize, stretch);
                    replayScreenBosses.localScale = new Vector3(1f, stretch, 1f);
                    foreach (var bar in replayBossBars) foreach (var text in bar.Texts) text.transform.localScale = new Vector3(stretch, 1f, 1f);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(replayScreenBosses);
                }
            }
            foreach (var bar in replayBossBars)
            {
                if (replayDiscontinuity) { bar.Shown = bar.Trail = bar.Target; bar.Intro = bar.Wait = bar.Shake = 0f; }
                else if (bar.Intro > 0f)
                {
                    bar.Shown = Mathf.MoveTowards(bar.Shown, bar.Target, Mathf.Max((bar.Target - bar.Shown) * elapsed * 3f, 0f)); bar.Trail = bar.Shown;
                    if (bar.Target - bar.Shown <= Mathf.Max(.01f, bar.Target * .002f)) { bar.Shown = bar.Trail = bar.Target; bar.Intro = 0f; }
                }
                else
                {
                    bar.Shown = bar.Target;
                    if (bar.Trail < bar.Shown) bar.Trail = bar.Shown;
                    else if (bar.Wait > 0f) bar.Wait -= elapsed;
                    else bar.Trail = Mathf.MoveTowards(bar.Trail, bar.Shown, elapsed * (Mathf.Abs(bar.Trail - bar.Shown) * 5f + .5f));
                }
                for (int i = 0; i < bar.Health.Length; i++)
                {
                    SetReplaySlider(bar.Health[i], bar.Shown); SetReplaySlider(bar.After[i], bar.Trail);
                }
                if (bar.Filler == null) continue;
                bar.Shake = Mathf.MoveTowards(bar.Shake, 0f, elapsed * 10f);
                var place = bar.Shake <= 0f ? bar.FillerRest : elapsed <= 0f ? bar.Filler.localPosition : bar.FillerRest + new Vector3(UnityEngine.Random.Range(-bar.Shake, bar.Shake), UnityEngine.Random.Range(-bar.Shake, bar.Shake), 0f);
                if (bar.Filler.localPosition != place) bar.Filler.localPosition = place;
            }
        }
        private static void SetReplaySlider(Slider slider, float value)
        { value = Mathf.Clamp(value, slider.minValue, slider.maxValue); if (slider.value != value) slider.SetValueWithoutNotify(value); }

        // ------------------------------------------------------------ messages and subtitles

        private void BuildReplayMessageBox(Transform canvas)
        {
            var source = ReplaySceneComponents<HudMessageReceiver>().FirstOrDefault();
            if (source == null || replayMessageTrack == null) return;
            replayScreenMessage = CopyReplayWidget(source.gameObject, MirrorReplayRects(source.transform, canvas));
            // The box may be caught half open.
            var effect = source.GetComponent<HudOpenEffect>();
            if (effect != null && effect.gotValues && !effect.dontUseScale && effect.originalDimensions.x > .05f && effect.originalDimensions.y > .05f)
                replayScreenMessage.transform.localScale = new Vector3(effect.originalDimensions.x, effect.originalDimensions.y, 1f);
            replayScreenMessageBox = replayScreenMessage.GetComponent<Image>(); if (replayScreenMessageBox != null) replayScreenMessageBox.enabled = true;
            replayScreenMessageText = replayScreenMessage.GetComponentInChildren<TMP_Text>(true);
            if (replayScreenMessageText != null) { replayScreenMessageText.enabled = true; replayScreenMessageText.gameObject.SetActive(true); }
            replayScreenMessage.SetActive(false);
        }
        private void UpdateReplayMessage(bool own)
        {
            if (replayScreenMessage == null) return;
            int index = own ? replayMessageTrack.IndexAt(replayClock) : -1;
            string value = index < 0 ? "" : replayMessageTrack.Values[index];
            bool visible = value.Length != 0;
            if (replayScreenMessage.activeSelf != visible) replayScreenMessage.SetActive(visible);
            if (!visible) { replayMessageIndex = index; return; }
            if (index != replayMessageIndex) { replayMessageIndex = index; if (replayScreenMessageText != null) replayScreenMessageText.text = value; }
            // ScrollingText: a letter every five milliseconds.
            int letters = Mathf.FloorToInt(Mathf.Max(0f, replayClock - replayMessageTrack.Times[index]) * 200f);
            letters = letters >= value.Length ? 99999 : letters;
            if (replayScreenMessageText != null && replayScreenMessageText.maxVisibleCharacters != letters) replayScreenMessageText.maxVisibleCharacters = letters;
        }

        private void BuildReplaySubtitles(Transform canvas)
        {
            var source = ReplaySceneComponents<SubtitleController>().FirstOrDefault();
            if (source == null || replaySubtitleTrack == null || source.container == null || source.subtitleLine == null) return;
            replaySubtitleSource = source;
            replayScreenSubtitles = (RectTransform)CopyReplayWidget(source.container.gameObject, MirrorReplayRects(source.container, canvas)).transform;
            for (int i = replayScreenSubtitles.childCount - 1; i >= 0; i--) DestroyImmediate(replayScreenSubtitles.GetChild(i).gameObject);
            replayScreenSubtitles.gameObject.SetActive(true);
            int count = replaySubtitleTrack.Values.Length; replaySubtitleTexts = new string[count]; replaySubtitleForced = new bool[count];
            for (int i = 0; i < count; i++)
            {
                string value = replaySubtitleTrack.Values[i]; int split = value.IndexOf(ReplayStateText.Field);
                replaySubtitleForced[i] = split == 1 && value[0] == '1'; replaySubtitleTexts[i] = split < 0 ? value : value.Substring(split + 1);
            }
            replaySubtitleEnds = ReplaySubtitles.Ends(replaySubtitleTrack.Times, replaySubtitleTexts);
        }
        private void UpdateReplaySubtitles()
        {
            if (replayScreenSubtitles == null) return;
            for (int i = replaySubtitleLines.Count - 1; i >= 0; i--)
            {
                var line = replaySubtitleLines[i]; float alpha = ReplaySubtitles.Alpha(replayClock, replaySubtitleTrack.Times[line.Index], replaySubtitleEnds[line.Index]);
                if (alpha > 0f || replayClock >= replaySubtitleTrack.Times[line.Index] && replayClock <= replaySubtitleEnds[line.Index]) { if (line.Group != null) line.Group.alpha = alpha; continue; }
                if (line.Root != null) Destroy(line.Root);
                replaySubtitleLines.RemoveAt(i);
            }
            for (int index = replaySubtitleTrack.IndexAt(replayClock); index >= 0 && replayClock - replaySubtitleTrack.Times[index] < 60f; index--)
            {
                if (!replaySubtitlesEnabled && !replaySubtitleForced[index]) continue;
                // A jump into the last quarter second finds the line fading, not gone.
                float alpha = ReplaySubtitles.Alpha(replayClock, replaySubtitleTrack.Times[index], replaySubtitleEnds[index]);
                if (alpha <= 0f && replayClock > replaySubtitleEnds[index]) continue;
                bool shown = false; foreach (var line in replaySubtitleLines) if (line.Index == index) { shown = true; break; }
                if (shown) continue;
                float padding = replaySubtitleSource.subtitleLine.paddingHorizontal;
                TMP_Text text = null; string caption = replaySubtitleTexts[index];
                var root = CopyReplayWidget(replaySubtitleSource.subtitleLine.gameObject, replayScreenSubtitles, copy => text = copy.GetComponentInChildren<TMP_Text>(true));
                root.SetActive(true);
                if (text != null)
                {
                    text.text = caption;
                    float width = LayoutUtility.GetPreferredSize(text.rectTransform, 0);
                    text.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
                    ((RectTransform)root.transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width + padding * 2f);
                }
                var group = root.GetComponent<CanvasGroup>(); if (group != null) group.alpha = alpha;
                // The newest line is the last child.
                int place = 0; foreach (var line in replaySubtitleLines) if (line.Index < index) place++;
                root.transform.SetSiblingIndex(place);
                replaySubtitleLines.Add(new ReplaySubtitleLine { Index = index, Root = root, Group = group });
            }
        }

        // ------------------------------------------------------------ mirrored panels

        private void BuildReplayPanel(string name, Transform source)
        {
            var visible = replayFrames.States.Find("panel/" + name);
            if (source == null || visible == null || visible.Values.All(value => value.Length == 0)) return;
            var canvas = source.GetComponentInParent<Canvas>(true); GameObject root;
            if (canvas != null && canvas.rootCanvas.renderMode == RenderMode.WorldSpace)
            {
                root = source.gameObject;
                RememberNativeReplayHud(root); PrepareNativeReplayHud(root);
                foreach (var audio in root.GetComponentsInChildren<AudioSource>(true)) { audio.Stop(); audio.enabled = false; }
                foreach (var animator in root.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
                foreach (var item in root.GetComponentsInChildren<Canvas>(true)) SetReplayEnabled(item, true);
            }
            else root = CopyReplayWidget(source.gameObject, MirrorReplayRects(source, canvas != null ? canvas.rootCanvas.transform : null));
            var view = new ReplayPanelView { Name = name, Root = root, Visible = visible };
            ReplayPanelNodes(root.transform, "panel/" + name + "/0", view.Nodes);
            view.Nodes.RemoveAll(node => (node.Track = replayFrames.States.Find(node.Key)) == null);
            root.SetActive(false);
            replayPanelViews.Add(view);
        }
        private void UpdateReplayPanels(bool own)
        {
            foreach (var view in replayPanelViews)
            {
                if (view.Root == null) continue;
                bool visible = own && !replayHideControls && !string.IsNullOrEmpty(view.Visible.At(replayClock, out _));
                if (!visible) { if (view.Root.activeSelf) view.Root.SetActive(false); view.Shown = false; continue; }
                foreach (var node in view.Nodes)
                {
                    int index = node.Track.IndexAt(replayClock);
                    if (index < 0 || view.Shown && index == node.Index) continue;
                    node.Index = index; ApplyReplayPanelNode(node, node.Track.Values[index]);
                }
                view.Shown = true;
                if (!view.Root.activeSelf) view.Root.SetActive(true);
            }
        }
        private static void ApplyReplayPanelNode(ReplayPanelNode node, string value)
        {
            var fields = value.Split(ReplayStateText.Field);
            if (node.T == null || fields.Length < 10 || fields[0].Length != 2) return;
            bool active = fields[0][0] == '1', enabled = fields[0][1] == '1';
            if (node.G.activeSelf != active) node.G.SetActive(active);
            node.T.localPosition = new Vector3(ReplayStateText.Number(fields[4]), ReplayStateText.Number(fields[5]), ReplayStateText.Number(fields[6]));
            node.T.localScale = new Vector3(ReplayStateText.Number(fields[7], 1f), ReplayStateText.Number(fields[8], 1f), ReplayStateText.Number(fields[9], 1f));
            bool tinted = ReplayStateText.Color(fields[2], out var r, out var g, out var b, out var a); var color = new Color(r, g, b, a);
            if (node.Text != null) { if (node.Text.text != fields[1]) node.Text.text = fields[1]; node.Text.enabled = enabled; if (tinted) node.Text.color = color; }
            else if (node.Legacy != null) { if (node.Legacy.text != fields[1]) node.Legacy.text = fields[1]; node.Legacy.enabled = enabled; if (tinted) node.Legacy.color = color; }
            else if (node.Image != null) { node.Image.enabled = enabled; node.Image.fillAmount = ReplayStateText.Number(fields[3]); if (tinted) node.Image.color = color; }
        }

        // ------------------------------------------------------------ every frame

        private void UpdateReplayPovScreen(PlayerSnapshot player)
        {
            if (replayScreenCanvas == null) return;
            bool own = player != null && player.PlayerId == replayInfo.recordedBy, visible = player != null;
            UpdateReplayPanels(own);
            if (replayScreenCanvas.gameObject.activeSelf != visible) { replayScreenCanvas.gameObject.SetActive(visible); if (visible) replayBossIndex = -2; }
            if (!visible) return;
            if (replayScreenHud.gameObject.activeSelf == replayHideControls) replayScreenHud.gameObject.SetActive(!replayHideControls);
            float elapsed = replayLastEventClock < 0f || replayDiscontinuity ? 0f : Mathf.Max(0f, replayClock - replayLastEventClock);
            var hurtColor = localPlayer != null && localPlayer.hurtColor.maxColorComponent > .01f ? localPlayer.hurtColor : Color.red;
            hurtColor.a = replayFrames.Hurts.TryGetValue(player.PlayerId, out var hurts) ? hurts.At(replayClock) * replayScreenHurtStrength : 0f;
            ShowReplayColor(replayScreenHurt, hurtColor);
            bool parry = false;
            if (own && replayParryEnabled && replayParryTrack != null) { int index = replayParryTrack.IndexAt(replayClock); parry = index >= 0 && ReplayParryFlash.Shows(replayParryTrack.Values[index], replayClock - replayParryTrack.Times[index]); }
            ShowReplayColor(replayScreenParry, new Color(1f, 1f, 1f, parry ? 1f : 0f));
            UpdateReplayScreenColors(own);
            bool alive = player.Health > 0 && (player.MovementFlags & 4) == 0;
            if (replayScreenCrosshair != null && replayScreenCrosshair.activeSelf != alive) replayScreenCrosshair.SetActive(alive);
            if (replayHideControls) return;
            UpdateReplayBossBars(elapsed); UpdateReplayMessage(own); UpdateReplaySubtitles();
        }
        private void UpdateReplayScreenColors(bool own)
        {
            int water = own && replayWaterTrack != null ? replayWaterTrack.IndexAt(replayClock) : -1;
            if (water != replayWaterIndex)
            {
                replayWaterIndex = water;
                ShowReplayColor(replayScreenWater, water >= 0 && ReplayStateText.Color(replayWaterTrack.Values[water], out var r, out var g, out var b, out var a) ? new Color(r, g, b, a) : Color.clear);
            }
            int power = own && replayPowerTrack != null ? replayPowerTrack.IndexAt(replayClock) : -1;
            if (power == replayPowerIndex) return;
            replayPowerIndex = power;
            var fields = power >= 0 ? replayPowerTrack.Values[power].Split(ReplayStateText.Field) : null;
            bool charged = fields != null && fields.Length == 2;
            if (replayScreenMeter != null) replayScreenMeter.fillAmount = charged ? Mathf.Clamp01(ReplayStateText.Number(fields[0]) / 100f) : 0f;
            ShowReplayColor(replayScreenVignette, charged && ReplayStateText.Color(fields[1], out var pr, out var pg, out var pb, out _) ? new Color(pr, pg, pb, .7f) : Color.clear);
        }

        // Fog range, sky and background, whatever camera looks at them.
        private void UpdateReplaySky()
        {
            if (replaySkyTrack == null || replayCamera == null) return;
            int index = replaySkyTrack.IndexAt(replayClock);
            if (index < 0 || index == replaySkyIndex) return;
            replaySkyIndex = index;
            var fields = replaySkyTrack.Values[index].Split(ReplayStateText.Field);
            if (fields.Length < 6 || !int.TryParse(fields[0], out var mode) || !int.TryParse(fields[4], out var clear)) return;
            RenderSettings.fogMode = (FogMode)mode; RenderSettings.fogStartDistance = ReplayStateText.Number(fields[1]); RenderSettings.fogEndDistance = ReplayStateText.Number(fields[2], 300f);
            if (fields[3].Length != 0 && (RenderSettings.skybox == null || RenderSettings.skybox.name != fields[3])) { var sky = ReplayMaterial(fields[3]); if (sky != null) RenderSettings.skybox = sky; }
            replayCamera.clearFlags = clear == (int)CameraClearFlags.Skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            if (ReplayStateText.Color(fields[5], out var r, out var g, out var b, out var a)) replayCamera.backgroundColor = new Color(r, g, b, a);
        }

        private void ClearReplayPovScreen()
        {
            if (replayScreenCanvas != null) Destroy(replayScreenCanvas.gameObject);
            replayScreenCanvas = null; replayScreenHud = null; replayScreenHurt = replayScreenParry = replayScreenWater = replayScreenVignette = replayScreenMeter = null;
            replayScreenCrosshair = replayScreenMessage = null; replayScreenMessageBox = null; replayScreenMessageText = null; replayScreenBosses = replayScreenSubtitles = null;
            replayBossSource = null; replaySubtitleSource = null; replayBossBars.Clear(); replaySubtitleLines.Clear(); replayPanelViews.Clear();
            replayParryTrack = replayWaterTrack = replayPowerTrack = replayMessageTrack = replayBossTrack = replaySubtitleTrack = replaySkyTrack = null;
            replaySubtitleEnds = null; replaySubtitleTexts = null; replaySubtitleForced = null;
            replayBossIndex = replayMessageIndex = replayPowerIndex = replayWaterIndex = replaySkyIndex = -2; replaySand = null;
        }
    }
}
