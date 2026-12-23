using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private sealed class NativeFriendView
        {
            internal uint Id; internal int Slot; internal RectTransform Card; internal Image Background; internal Graphic[] Graphics;
            internal TMP_Text Name; internal HealthBar Binding;
            internal RectTransform HealthRect; internal float SourceWidth, SourceHeight; internal Vector3 SourceScale;
            internal Rect FitArea; internal int FitCount; internal Vector3 FitCamera; internal Quaternion FitRotation = new Quaternion(0f, 0f, 0f, 0f);
            internal string LastPlayerName = "\u0000"; internal bool LastDead; internal int LastHealth = int.MinValue;
            internal float Shown = -1f, Trail = -1f, Target; internal int Text = int.MinValue; internal bool Settled;
        }
        // The gameplay panels are a true world-space Canvas under the game's own
        // HUD camera ("HUD Camera" child of the main camera). They inherit the
        // native FOV, aspect compensation (hudCam.localScale.x), camera shake,
        // zoom behaviour and post-processing instead of a flat ScreenSpaceOverlay.
        private const float NativeCanvasFallbackDistance = 4f;
        private float nativeCanvasDistance = NativeCanvasFallbackDistance;
        private Canvas nativeInfoCanvas;
        private RectTransform nativeCanvasRect;
        private Camera nativeHudCamera;
        private int nativeHudLayer = -1;
        private float nativeUnitScale = 1f;
        private float nativeFitFov = -1f, nativeFitAspect = -1f, nativeFitScale = -1f;
        private float nativeBobPhase;
        private Vector3 nativeBobOffset;
        private Image nativeNextPanel, nativeNextImage;
        private TMP_Text nativeNextTitle, nativeNextName, nativeNextState;
        private Canvas nativeNextGunCanvas;
        private RectTransform nativeNextCardRect, nativeNextGunRect, nativeNextSpeedRect, nativeNextHealthRect;
        private HealthBar nativeHealthTemplate;
        private Image nativePanelTemplate;
        private TMP_FontAsset nativeInfoFont;
        private readonly List<NativeFriendView> nativeFriends = new List<NativeFriendView>();
        private readonly List<PlayerSnapshot> nativeFriendScratch = new List<PlayerSnapshot>(4);
        private static readonly Comparison<PlayerSnapshot> FriendIdComparison = (a, b) => a.PlayerId.CompareTo(b.PlayerId);
        private readonly Dictionary<TMP_Text, float> nativeLabelSizes = new Dictionary<TMP_Text, float>();
        private int nativeInfoScene = -1;
        private float nativeInfoNext, nativeInfoRetry;

        private void ClearNativeInfoHud()
        {
            if (nativeNextPanel != null) Destroy(nativeNextPanel.gameObject);
            if (nativeInfoCanvas != null) Destroy(nativeInfoCanvas.gameObject);
            nativeNextCardRect = nativeNextGunRect = nativeNextSpeedRect = nativeNextHealthRect = null;
            nativeInfoCanvas = null; nativeCanvasRect = null; nativeHudCamera = null; nativeHudLayer = -1;
            nativeUnitScale = 1f; nativeFitFov = nativeFitAspect = nativeFitScale = -1f;
            nativeFriends.Clear(); nativeLabelSizes.Clear(); nativeFriendSource = null;
            nativeHealthTemplate = null; nativePanelTemplate = null; nativeInfoFont = null;
            nativeNextPanel = nativeNextImage = null; nativeNextGunCanvas = null;
            nativeNextTitle = nativeNextName = nativeNextState = null;
            nativeBobPhase = 0f; nativeBobOffset = Vector3.zero;
            nativeInfoScene = -1; nextLevelPreview = null; nextLevelScene = nextLevelName = nextLevelNumber = null; nextLevelRefreshAt = 0;
        }
        private static void SetLayerRecursive(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++) SetLayerRecursive(root.GetChild(i), layer);
        }
        private RectTransform WorldAnchor(Transform parent, string name, Vector2 min, Vector2 max)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            if (nativeHudLayer >= 0) go.layer = nativeHudLayer;
            var rect = (RectTransform)go.transform;
            rect.anchorMin = min; rect.anchorMax = max; rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one; rect.localRotation = Quaternion.identity;
            return rect;
        }
        private Image NativeWorldPanel(Transform parent, string title, Vector2 min, Vector2 max)
        {
            var rect = WorldAnchor(parent, title, min, max);
            Image image;
            if (nativePanelTemplate != null)
            {
                var guard = new GameObject("Native HUD copy guard"); guard.SetActive(false);
                try
                {
                    var go = Instantiate(nativePanelTemplate.gameObject, guard.transform, false);
                    foreach (var script in go.GetComponentsInChildren<MonoBehaviour>(true)) if (!(script is Graphic)) DestroyImmediate(script);
                    for (int i = go.transform.childCount - 1; i >= 0; i--) DestroyImmediate(go.transform.GetChild(i).gameObject);
                    image = go.GetComponent<Image>(); if (image == null) image = go.AddComponent<Image>();
                    go.transform.SetParent(rect, false);
                    if (nativeHudLayer >= 0) SetLayerRecursive(go.transform, nativeHudLayer);
                    var inner = (RectTransform)go.transform;
                    inner.anchorMin = Vector2.zero; inner.anchorMax = Vector2.one; inner.offsetMin = inner.offsetMax = Vector2.zero;
                    inner.localScale = Vector3.one; inner.localRotation = Quaternion.identity;
                    go.name = title + " frame";
                }
                finally { Destroy(guard); }
            }
            else
            {
                image = rect.gameObject.AddComponent<Image>();
                image.color = new Color(.24f, .24f, .25f, .78f);
            }
            image.raycastTarget = false;
            return image;
        }
        private TMP_Text NativeWorldLabel(Transform parent, string value, Vector2 min, Vector2 max, float px, TMP_FontAsset font, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var rect = WorldAnchor(parent, "Label", min, max);
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.text = value; text.fontSize = px * nativeUnitScale;
            text.color = Color.white; text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis; text.alignment = alignment;
            text.raycastTarget = false; text.margin = Vector4.zero;
            nativeLabelSizes[text] = px;
            return text;
        }
        private TMP_Text NativeCardLabel(Transform parent, string value, Vector2 min, Vector2 max, float px, TMP_FontAsset font, TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
        {
            var rect = WorldAnchor(parent, "Label", min, max);
            var local = rect.localPosition; local.z = -.1f; rect.localPosition = local;
            var text = rect.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.text = value; text.fontSize = px;
            text.color = Color.white; text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis; text.alignment = alignment;
            text.raycastTarget = false; text.margin = Vector4.zero;
            return text;
        }
        private void CreateNativeNextCard(HudController hud)
        {
            if (hud == null || hud.gunCanvas == null || hud.weaponIcon == null) return;
            var gunRect = hud.gunCanvas.transform as RectTransform;
            var weaponRect = hud.weaponIcon.transform as RectTransform;
            if (gunRect == null || weaponRect == null) return;
            var go = new GameObject("Next level / native weapon HUD copy", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(gunRect, false);
            if (nativeHudLayer >= 0) SetLayerRecursive(rect, nativeHudLayer);
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.pivot = new Vector2(.5f, 0f);
            rect.localRotation = Quaternion.identity;
            rect.localScale = weaponRect.localScale;
            rect.sizeDelta = new Vector2(Mathf.Max(120f, weaponRect.rect.width), 48f);
            var image = go.GetComponent<Image>();
            var source = hud.speedometer != null ? hud.speedometer.GetComponent<Image>() : null;
            if (source == null) source = nativePanelTemplate;
            if (source != null && source.sprite != null)
            {
                image.sprite = source.sprite;
                image.material = source.material;
                image.type = source.type;
                image.color = source.color;
                image.preserveAspect = source.preserveAspect;
                image.fillCenter = source.fillCenter;
                image.fillMethod = source.fillMethod;
                image.fillOrigin = source.fillOrigin;
                image.fillAmount = source.fillAmount;
                image.pixelsPerUnitMultiplier = source.pixelsPerUnitMultiplier;
            }
            else image.color = new Color(0f, 0f, 0f, .49f);
            image.raycastTarget = false;
            if (hud.hudBackgrounds != null) hud.hudBackgrounds = hud.hudBackgrounds.Concat(new[] { image }).ToArray();
            nativeNextPanel = image; nativeNextCardRect = rect; nativeNextGunCanvas = hud.gunCanvas.GetComponent<Canvas>();
            nativeNextGunRect = weaponRect;
            nativeNextSpeedRect = hud.speedometer != null ? hud.speedometer.rect : null;
            Transform health = nativeHealthTemplate != null ? nativeHealthTemplate.transform : null;
            while (health != null && health.parent != null && health.parent != gunRect) health = health.parent;
            nativeNextHealthRect = health != null && health.parent == gunRect ? health as RectTransform : null;
            var previewRect = WorldAnchor(rect, "Level preview", new Vector2(.028f, .10f), new Vector2(.26f, .90f));
            var previewLocal = previewRect.localPosition; previewLocal.z = -.1f; previewRect.localPosition = previewLocal;
            nativeNextImage = previewRect.gameObject.AddComponent<Image>();
            nativeNextImage.preserveAspect = true; nativeNextImage.raycastTarget = false; nativeNextImage.color = Color.white;
            nativeNextTitle = NativeCardLabel(rect, "", new Vector2(.29f, .52f), new Vector2(.99f, .90f), 14f, nativeInfoFont);
            nativeNextName = NativeCardLabel(rect, "", new Vector2(.29f, .26f), new Vector2(.99f, .55f), 11f, nativeInfoFont);
            nativeNextState = NativeCardLabel(rect, "", new Vector2(.29f, .02f), new Vector2(.99f, .27f), 9f, nativeInfoFont);
            if (nativeHealthTemplate != null && nativeHealthTemplate.hpText != null && nativeHealthTemplate.hpText.fontSharedMaterial != null)
            {
                var material = nativeHealthTemplate.hpText.fontSharedMaterial;
                nativeNextTitle.fontSharedMaterial = material;
                nativeNextName.fontSharedMaterial = material;
                nativeNextState.fontSharedMaterial = material;
            }
            LayoutNativeNextCard();
        }
        private void LayoutNativeNextCard()
        {
            if (nativeNextCardRect == null || nativeNextGunRect == null) return;
            // The classic HUD switches the 3D gun canvas off: the card then rides the information canvas.
            bool stock = nativeNextGunCanvas == null || nativeNextGunCanvas.enabled;
            var home = stock ? nativeNextGunRect.parent : nativeCanvasRect;
            if (home != null && nativeNextCardRect.parent != home)
            {
                nativeNextCardRect.SetParent(home, false); nativeNextCardRect.localRotation = Quaternion.identity;
                nativeNextCardRect.anchorMin = nativeNextCardRect.anchorMax = stock ? Vector2.zero : Vector2.one;
                nativeNextCardRect.pivot = stock ? new Vector2(.5f, 0f) : Vector2.one;
                if (stock) nativeNextCardRect.localScale = nativeNextGunRect.localScale;
            }
            if (!stock)
            {
                float unit = nativeCanvasRect.rect.width * .2f / Mathf.Max(1f, nativeNextCardRect.sizeDelta.x);
                nativeNextCardRect.localScale = new Vector3(unit, unit, unit);
                nativeNextCardRect.anchoredPosition3D = new Vector3(-nativeCanvasRect.rect.width * .018f, -nativeCanvasRect.rect.height * .05f, 0f);
                return;
            }
            float center = nativeNextGunRect.anchoredPosition.x + nativeNextGunRect.rect.width * nativeNextGunRect.localScale.x * .5f;
            float top = 0f;
            if (nativeNextGunRect.gameObject.activeInHierarchy)
                top = nativeNextGunRect.anchoredPosition.y + nativeNextGunRect.rect.height * nativeNextGunRect.localScale.y;
            if (nativeNextSpeedRect != null && nativeNextSpeedRect.gameObject.activeInHierarchy)
                top = Mathf.Max(top, nativeNextSpeedRect.anchoredPosition.y + nativeNextSpeedRect.rect.height * nativeNextSpeedRect.localScale.y);
            if (nativeNextHealthRect != null && nativeNextHealthRect.gameObject.activeInHierarchy)
                top = Mathf.Max(top, nativeNextHealthRect.anchoredPosition.y + nativeNextHealthRect.rect.height * nativeNextHealthRect.localScale.y);
            // Written once and only when it moved: every write rebuilds the canvas.
            var place = new Vector3(center, top + 12f, nativeNextSpeedRect != null ? nativeNextSpeedRect.localPosition.z : 45f);
            if (nativeNextCardRect.anchoredPosition3D != place) nativeNextCardRect.anchoredPosition3D = place;
        }
        private void EnsureNativeInfoHud()
        {
            int scene = SceneManager.GetActiveScene().handle;
            if (nativeInfoCanvas != null && nativeInfoScene == scene) return;
            if (Time.unscaledTime < nativeInfoRetry) return;
            nativeInfoRetry = Time.unscaledTime + 1f;
            ClearNativeInfoHud();
            var hud = HudController.Instance;
            Camera hudCam;
            if (hud == null || hud.gunCanvas == null ||
                !MonoSingleton<PostProcessV2_Handler>.TryGetInstance(out var pipeline) || pipeline == null || pipeline.hudCam == null) return;
            hudCam = pipeline.hudCam;
            var hudCanvas = hud.gunCanvas.GetComponent<Canvas>();
            if (hudCanvas == null) return;
            nativeHealthTemplate = hud.gunCanvas.GetComponentsInChildren<HealthBar>(true).FirstOrDefault(h => h.gameObject.activeInHierarchy && !h.antiHpText && h.hpSliders != null &&
                h.hpSliders.Any(slider => slider != null) && h.GetComponentInParent<Canvas>(true) == hudCanvas);
            if (nativeHealthTemplate == null) return;
            nativeInfoScene = scene;
            nativeHudCamera = hudCam;
            // Place the panel plane at the same camera-local distance as the
            // stock GunCanvas so both share identical near/far clipping, and
            // clamp inside the camera's far plane as an extra safety.
            var gunLocalZ = hudCam.transform.InverseTransformPoint(hud.gunCanvas.transform.position).z;
            float farClip = hudCam.farClipPlane;
            if (float.IsNaN(farClip) || farClip < 1f) farClip = 100f;
            nativeCanvasDistance = float.IsNaN(gunLocalZ) || gunLocalZ < .5f
                ? NativeCanvasFallbackDistance : Mathf.Clamp(gunLocalZ, .5f, Mathf.Max(.5f, farClip * .9f));
            // Use a layer that the HUD camera demonstrably renders (the live
            // health bar's own layer) rather than the GunCanvas root layer,
            // which may differ from the layers of its rendered children.
            nativeHudLayer = nativeHealthTemplate.gameObject.layer;
            nativeInfoFont = nativeHealthTemplate.hpText != null ? nativeHealthTemplate.hpText.font : terminalFont;
            var weapon = hud.gunCanvas.GetComponentsInChildren<WeaponHUD>(true).FirstOrDefault(w => w.gameObject.activeInHierarchy);
            if (weapon != null && weapon.transform.parent != null)
            {
                var images = weapon.transform.parent.GetComponentsInChildren<Image>(true);
                nativePanelTemplate = images.FirstOrDefault(i => i.gameObject != weapon.gameObject && i.sprite != null &&
                    (i.name.ToLowerInvariant().Contains("background") || i.name.ToLowerInvariant().Contains("frame") || i.name.ToLowerInvariant().Contains("back")));
                if (nativePanelTemplate == null) nativePanelTemplate = weapon.GetComponentsInParent<Image>(true).FirstOrDefault(i => i.gameObject != weapon.gameObject);
            }
            var root = new GameObject("Bloodlink 3D information HUD", typeof(RectTransform), typeof(Canvas));
            root.transform.SetParent(hudCam.transform, false);
            root.layer = nativeHudLayer;
            SetLayerRecursive(root.transform, nativeHudLayer);
            nativeInfoCanvas = root.GetComponent<Canvas>();
            nativeInfoCanvas.renderMode = RenderMode.WorldSpace;
            nativeInfoCanvas.worldCamera = hudCam;
            nativeInfoCanvas.sortingOrder = hudCanvas.sortingOrder + 10;
            nativeCanvasRect = (RectTransform)root.transform;
            nativeCanvasRect.localRotation = Quaternion.identity;
            nativeCanvasRect.localScale = Vector3.one;
            FitNativePanels();
            CreateNativeNextCard(hud);
            nativeInfoNext = 0;
        }
        private void FitNativePanels()
        {
            if (nativeCanvasRect == null || nativeHudCamera == null) return;
            float fov = nativeHudCamera.fieldOfView, aspect = nativeHudCamera.aspect, scaleX = nativeHudCamera.transform.lossyScale.x;
            if (Mathf.Abs(fov - nativeFitFov) < .01f && Mathf.Abs(aspect - nativeFitAspect) < .0001f && Mathf.Abs(scaleX - nativeFitScale) < .0001f) return;
            nativeFitFov = fov; nativeFitAspect = aspect; nativeFitScale = scaleX;
            float width, height;
            ULTRAKILL.Bloodlink.UI.NativeHudGeometry.WorldSize(fov, aspect, scaleX, nativeCanvasDistance, out width, out height);
            nativeCanvasRect.sizeDelta = new Vector2(width, height);
            nativeCanvasRect.localPosition = new Vector3(0f, 0f, nativeCanvasDistance);
            nativeUnitScale = height / 1080f;
            foreach (var pair in nativeLabelSizes) if (pair.Key != null) pair.Key.fontSize = pair.Value * nativeUnitScale;
            foreach (var view in nativeFriends) LayoutNativeFriendCard(view);
        }
        private static Color NativeHealthTextColor(float hp, bool change, bool yellow, Color normal)
        {
            if (hp <= 30 && (change || normal == Color.white)) return Color.red;
            if (change) return hp <= 50 && yellow ? Color.yellow : normal;
            if (normal == Color.white && MonoSingleton<ColorBlindSettings>.TryGetInstance(out var colors)) return colors.GetHudColor(HudColorType.healthText);
            return normal;
        }
        // The stock HealthBar rules: damage drops the bar at once and the white
        // after-image drains towards it; healing fills the bar up.
        private static void AnimateFriendHealth(NativeFriendView view, float dt)
        {
            if (view.Binding == null || view.Shown < 0f) return;
            ULTRAKILL.Bloodlink.UI.NativeHealthTrail.Step(ref view.Shown, ref view.Trail, view.Target, dt);
            foreach (var slider in view.Binding.hpSliders ?? Array.Empty<Slider>()) if (slider != null) slider.SetValueWithoutNotify(view.Shown);
            foreach (var slider in view.Binding.afterImageSliders ?? Array.Empty<Slider>()) if (slider != null) slider.SetValueWithoutNotify(view.Trail);
            int text = Mathf.RoundToInt(view.Shown);
            if (view.Binding.hpText != null && view.Text != text)
            {
                view.Text = text; view.Binding.hpText.text = text.ToString();
                view.Binding.hpText.color = NativeHealthTextColor(text, view.Binding.changeTextColor, view.Binding.yellowColor, view.Binding.normalTextColor);
            }
            view.Settled = view.Shown == view.Target && view.Trail == view.Target;
        }
        private void UpdateNativeInfoHud()
        {
            if (SceneManager.GetActiveScene().name == "Main Menu") { if (nativeInfoCanvas != null) nativeInfoCanvas.gameObject.SetActive(false); if (nativeNextPanel != null) nativeNextPanel.gameObject.SetActive(false); return; }
            EnsureNativeInfoHud(); if (nativeInfoCanvas == null) return;
            FitNativePanels();
            bool visible = localPlayer != null && !showPanel && !loadingOverlayInputActive && cinemaCamera == null &&
                !replayLoading && !(replayActive && replayHideControls) && !ULTRAKILL.Cheats.HideUI.Active;
            nativeInfoCanvas.gameObject.SetActive(visible);
            if (nativeNextPanel != null) nativeNextPanel.gameObject.SetActive(visible);
            if (visible) LayoutNativeNextCard();
            if (!visible) return;
            foreach (var view in nativeFriends) if (view.Card != null && nativeFriendSource != null)
                view.Card.localRotation = Quaternion.Inverse(nativeCanvasRect.rotation) * nativeFriendSource.rotation;
            // Native HUD language: the panels ride the HUD camera (shake, zoom,
            // aspect) and add the same gentle walking sway as the stock HUD,
            // scaled by the configurable motion option.
            float motion = hudMotionConfig != null ? hudMotionConfig.Value : 1f;
            Vector3 targetPosition = new Vector3(0f, 0f, nativeCanvasDistance);
            if (motion > .001f && localPlayer.gc != null && localPlayer.gc.onGround && !localPlayer.dead && localPlayer.rb != null)
            {
                var planar = new Vector3(localPlayer.rb.velocity.x, 0f, localPlayer.rb.velocity.z);
                float speed = planar.magnitude;
                if (speed > .4f)
                {
                    float rate = Mathf.Clamp(speed / 8f, .4f, 1.4f);
                    nativeBobPhase += Time.unscaledDeltaTime * rate * Mathf.PI * 2f;
                    float amplitude = .022f * (nativeCanvasDistance / 6f) * motion;
                    targetPosition += new Vector3(Mathf.Cos(nativeBobPhase * .5f) * amplitude * .55f, Mathf.Sin(nativeBobPhase) * amplitude, 0f);
                }
            }
            nativeBobOffset = Vector3.Lerp(nativeBobOffset, targetPosition - new Vector3(0f, 0f, nativeCanvasDistance), 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
            nativeCanvasRect.localPosition = new Vector3(0f, 0f, nativeCanvasDistance) + nativeBobOffset;
            foreach (var view in nativeFriends) if (!view.Settled) AnimateFriendHealth(view, replayActive ? Time.unscaledDeltaTime : Time.deltaTime); // playback holds the game's time at zero
            if (Time.unscaledTime < nativeInfoNext) return; nativeInfoNext = Time.unscaledTime + .1f;
            foreach (var view in nativeFriends) LayoutNativeFriendCard(view);
            if (Time.unscaledTime >= nextLevelRefreshAt)
            {
                nextLevelRefreshAt = Time.unscaledTime + .5f; RefreshNextLevelInfo(replayActive);
                if (nativeNextTitle != null) nativeNextTitle.text = ReplayUiWord("NEXT // ", "PRÓXIMA // ") + (nextLevelNumber ?? "?");
                if (nativeNextName != null) nativeNextName.text = nextLevelName ?? ReplayUiWord("UNKNOWN DESTINATION", "DESTINO DESCONHECIDO");
                if (nativeNextState != null) nativeNextState.text = Localize(nextLevelState ?? "");
                if (nativeNextImage != null) { nativeNextImage.sprite = nextLevelPreview; nativeNextImage.enabled = nextLevelPreview != null; }
            }
            uint excluded = replayActive ? (replayPov >= 0 ? (uint)replayPov : 0) : network.LocalPlayerId;
            nativeFriendScratch.Clear();
            if (replayActive)
            {
                if (replayA?.players != null) foreach (var player in replayA.players)
                    if (player != null && player.PlayerId != excluded) nativeFriendScratch.Add(player);
            }
            else if (network.IsConnected) foreach (var player in network.Players.Values)
                if (player != null && player.PlayerId != excluded) nativeFriendScratch.Add(player);
            nativeFriendScratch.Sort(FriendIdComparison);
            bool rebuild = nativeFriends.Count != nativeFriendScratch.Count;
            if (!rebuild)
                for (int i = 0; i < nativeFriendScratch.Count; i++)
                    if (nativeFriends[i].Id != nativeFriendScratch[i].PlayerId) { rebuild = true; break; }
            if (rebuild)
            {
                foreach (var view in nativeFriends) { if (view.Name != null) nativeLabelSizes.Remove(view.Name); if (view.Card != null) Destroy(view.Card.gameObject); } nativeFriends.Clear();
                for (int i = 0; i < nativeFriendScratch.Count; i++)
                {
                    var view = new NativeFriendView { Id = nativeFriendScratch[i].PlayerId };
                    CreateNativeFriendCard(view, i);
                    if (view.Card == null || view.Name == null || view.Binding == null)
                    { if (view.Card != null) Destroy(view.Card.gameObject); nativeInfoNext = Time.unscaledTime + 1f; return; }
                    nativeFriends.Add(view);
                    LayoutNativeFriendCard(view);
                }
            }
            for (int i = 0; i < nativeFriends.Count && i < nativeFriendScratch.Count; i++)
            {
                var view = nativeFriends[i]; var player = nativeFriendScratch[i];
                bool dead = (player.MovementFlags & 4) != 0;
                if (view.LastPlayerName != player.PlayerName || view.LastDead != dead)
                {
                    view.LastPlayerName = player.PlayerName; view.LastDead = dead;
                    view.Name.text = ShortName(player.PlayerName);
                    if (dead) view.Name.text += " // " + Localize("DEAD");
                }
                RefreshNativeFriendFrame(view);
                if (view.Binding != null)
                {
                    int health = Mathf.Clamp((int)player.Health, 0, 200);
                    if (view.LastHealth != health) { view.LastHealth = health; view.Target = health; view.Settled = false; if (view.Shown < 0f) view.Shown = view.Trail = health; }
                    if (view.Binding.antiHpSliderFill != null) view.Binding.antiHpSliderFill.enabled = false;
                }
            }
        }
    }
}
