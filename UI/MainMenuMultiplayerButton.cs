using System;
using System.Collections;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    [HarmonyPatch(typeof(MainMenuAgony), "Start")]
    internal static class MainMenuMultiplayerButtonPatch
    {
        private static void Postfix(MainMenuAgony __instance)
        {
            if (__instance.GetComponent<MainMenuMultiplayerButton>() == null)
                __instance.gameObject.AddComponent<MainMenuMultiplayerButton>();
        }
    }

    internal sealed class MainMenuMultiplayerButton : MonoBehaviour
    {
        internal static bool UiPresent { get; private set; }

        private GameObject bloodlinkObject;
        private RectTransform museumRect;
        private Vector2 museumPosition;
        private Vector2 museumSize;
        private Vector2 museumPivot;
        private Vector3 museumScale;
        private HudOpenEffect museumEffect;
        private bool museumEffectEnabled;
        private ObjectActivateInSequence sequence;
        private GameObject[] originalSequence;
        private Button museumButton;
        private Navigation originalMuseumNavigation;
        private bool injected;
        private float nextSearch;
        private float nextDiagnostic;

        private void Update()
        {
            if (injected || Time.unscaledTime < nextSearch) return;
            nextSearch = Time.unscaledTime + 0.25f;
            var menu = GetComponent<MainMenuAgony>();
            if (menu == null || menu.mainMenu == null) return;

            // These are the native objects in specialscenes_scenes_mainmenu.bundle:
            // Canvas/Main Menu (1)/LeftSide/{Continue,Credits}. Credits opens MUSEUM.
            // Use their complete image/button/text objects, never a detached label.
            var side = menu.mainMenu.transform.Find("LeftSide");
            if (side == null) return;
            var play = FindNativeButton(side, "Continue", "PLAY", "START");
            var museum = FindNativeButton(side, "Credits", "MUSEUM");
            if (play == null || museum == null)
            {
                if (Time.unscaledTime >= nextDiagnostic)
                {
                    nextDiagnostic = Time.unscaledTime + 5f;
                    Core.BloodlinkPlugin.Instance?.LogMainMenuButtonSearch(
                        side.GetComponentsInChildren<Button>(true).Length, play != null, museum != null,
                        "LeftSide native controls");
                }
                return;
            }

            var sourceRect = play.transform as RectTransform;
            var nativeMuseumRect = museum.transform as RectTransform;
            if (sourceRect == null || nativeMuseumRect == null || nativeMuseumRect.rect.width <= MainMenuButtonRow.Gap) return;
            Inject(side, play, museum, nativeMuseumRect);
        }

        private void Inject(Transform side, Button play, Button museum, RectTransform nativeMuseumRect)
        {
            Core.BloodlinkPlugin.Instance?.RegisterNativeTerminalTemplate(museum, side.parent.gameObject);
            museumRect = nativeMuseumRect;
            museumButton = museum;
            museumPosition = museumRect.anchoredPosition;
            museumSize = museumRect.sizeDelta;
            museumPivot = museumRect.pivot;
            museumScale = museumRect.localScale;
            originalMuseumNavigation = museum.navigation;
            var row = new MainMenuButtonRow(museumRect.rect.width, museumRect.rect.height,
                museumPosition.x, museumPosition.y, museumPivot.x, museumPivot.y);

            // Instantiate under an inactive parent so copied gamepad/open effects
            // cannot select the clone or play its single-player opening sequence.
            var staging = new GameObject("Bloodlink menu staging", typeof(RectTransform));
            staging.SetActive(false);
            staging.transform.SetParent(side, false);
            bloodlinkObject = NativeMenuButtonFactory.Clone(play, staging.transform,
                "Bloodlink", "BLOODLINK", OpenPanel);
            bloodlinkObject.name = "Bloodlink";
            bloodlinkObject.SetActive(false);

            foreach (var selector in bloodlinkObject.GetComponentsInChildren<GamepadObjectSelector>(true))
            {
                selector.enabled = false;
                Destroy(selector);
            }
            foreach (var effect in bloodlinkObject.GetComponentsInChildren<HudOpenEffect>(true))
            {
                effect.animating = false;
                effect.enabled = false;
            }

            var button = bloodlinkObject.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            button.onClick.AddListener(OpenPanel);
            button.enabled = true;
            button.interactable = true;
            SetNativeLabel(bloodlinkObject, "BLOODLINK");
            ApplyOutlinedStyle(button, museum);

            var rect = (RectTransform)bloodlinkObject.transform;
            rect.SetParent(side, false);
            rect.SetSiblingIndex(museumRect.GetSiblingIndex() + 1);
            rect.anchorMin = museumRect.anchorMin;
            rect.anchorMax = museumRect.anchorMax;
            rect.pivot = new Vector2(0f, 1f);
            rect.localRotation = museumRect.localRotation;
            rect.localScale = Vector3.one;
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, row.BloodlinkWidth);
            rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, row.Height);
            rect.anchoredPosition = new Vector2(row.BloodlinkLeft, row.Top);
            ConfigureOpeningAnimation(rect, play.GetComponent<HudOpenEffect>());

            museumEffect = museumRect.GetComponent<HudOpenEffect>();
            if (museumEffect != null)
            {
                museumEffectEnabled = museumEffect.enabled;
                museumEffect.animating = false;
                museumEffect.enabled = false;
            }
            museumRect.pivot = new Vector2(0f, 1f);
            museumRect.localScale = Vector3.one;
            museumRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, row.MuseumWidth);
            museumRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, row.Height);
            museumRect.anchoredPosition = new Vector2(row.Left, row.Top);

            RegisterOpeningSequence(side, museum.gameObject);
            ConnectNavigation(side, museum, button);
            // Keep the clone hidden until its turn in the native opening sequence.
            // The coroutine also covers injection after that sequence has started.
            StartCoroutine(RevealWithNativeMenu(museum));
            Destroy(staging);

            injected = true;
            UiPresent = isActiveAndEnabled && bloodlinkObject.activeInHierarchy;
            Core.BloodlinkPlugin.Instance?.LogMainMenuButtonSearch(
                side.GetComponentsInChildren<Button>(true).Length, true, true,
                "Native LeftSide row: MUSEUM=" + row.MuseumWidth + ", BLOODLINK=" + row.BloodlinkWidth +
                ", gap=" + MainMenuButtonRow.Gap + ", top=" + row.Top + ", height=" + row.Height);
            Core.BloodlinkPlugin.Instance?.LogMainMenuInjected();
        }

        private static Button FindNativeButton(Transform side, string name, params string[] labels)
        {
            var named = side.Find(name);
            var candidate = named != null ? named.GetComponent<Button>() : null;
            if (candidate != null && HasLabel(candidate, labels)) return candidate;
            foreach (var button in side.GetComponentsInChildren<Button>(true))
                if (button.transform.parent == side && HasLabel(button, labels)) return button;
            return null;
        }

        private static bool HasLabel(Button button, string[] labels)
        {
            foreach (var text in button.GetComponentsInChildren<TMP_Text>(true))
                foreach (var label in labels)
                    if (string.Equals(text.text.Trim(), label, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void SetNativeLabel(GameObject root, string value)
        {
            foreach (var text in root.GetComponentsInChildren<TMP_Text>(true))
            {
                if (!string.Equals(text.text.Trim(), "PLAY", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(text.text.Trim(), "START", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(text.text.Trim(), value, StringComparison.OrdinalIgnoreCase)) continue;
                text.text = value;
                text.enableWordWrapping = false;
                text.enableAutoSizing = true;
                text.fontSizeMax = text.fontSize;
                text.fontSizeMin = Math.Min(20f, text.fontSize);
                text.margin = new Vector4(8f, 0f, 8f, 0f);
                text.color = Color.white;
            }
        }

        private static void ApplyOutlinedStyle(Button button, Button museum)
        {
            // Keep PLAY's filled silhouette behind MUSEUM's native sliced outline.
            // Separate images let the fill be translucent without fading the border.
            var background = button.GetComponent<Image>();
            var nativeOutline = museum.GetComponent<Image>();
            if (background == null || nativeOutline == null) return;
            background.color = Color.black;
            background.fillCenter = true;
            background.raycastTarget = true;

            var frameObject = new GameObject("Native white border", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            var frameRect = (RectTransform)frameObject.transform;
            frameRect.SetParent(button.transform, false);
            frameRect.SetAsFirstSibling();
            frameRect.anchorMin = Vector2.zero;
            frameRect.anchorMax = Vector2.one;
            frameRect.offsetMin = Vector2.zero;
            frameRect.offsetMax = Vector2.zero;
            var frame = frameObject.GetComponent<Image>();
            frame.sprite = nativeOutline.sprite;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = nativeOutline.pixelsPerUnitMultiplier;
            frame.fillCenter = false;
            frame.color = Color.white;
            frame.raycastTarget = false;
            button.targetGraphic = frame;
            button.transition = Selectable.Transition.ColorTint;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.65f);
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.disabledColor = new Color(1f, 1f, 1f, 0.4f);
            colors.colorMultiplier = 1f;
            button.colors = colors;
            button.gameObject.AddComponent<MainMenuButtonHover>().Initialize(background, button);
        }

        private static void ConfigureOpeningAnimation(RectTransform rect, HudOpenEffect source)
        {
            var effect = rect.GetComponent<HudOpenEffect>();
            if (effect == null) effect = rect.gameObject.AddComponent<HudOpenEffect>();
            // HudOpenEffect caches the transform's scale. A clone made while PLAY
            // is appearing can inherit 0.05 as its final scale, so reset the cache
            // to the full scale before enabling the native effect on the clone.
            effect.originalDimensions = Vector2.one;
            effect.targetDimensions = Vector2.one;
            effect.gotValues = true;
            effect.animating = false;
            effect.reverse = false;
            effect.skip = false;
            effect.dontUseScale = false;
            effect.YFirst = source != null && source.YFirst;
            effect.originalSpeed = source != null && source.speed > 0f ? source.speed : 30f;
            effect.speed = effect.originalSpeed;
            effect.enabled = true;
        }

        private IEnumerator RevealWithNativeMenu(Button museum)
        {
            while (museum != null && bloodlinkObject != null && !museum.gameObject.activeInHierarchy)
                yield return null;
            if (museum == null || bloodlinkObject == null) yield break;
            if (sequence != null && sequence.delay > 0f) yield return new WaitForSeconds(sequence.delay);
            if (bloodlinkObject != null) bloodlinkObject.SetActive(true);
        }

        private void RegisterOpeningSequence(Transform side, GameObject museum)
        {
            sequence = side.GetComponent<ObjectActivateInSequence>();
            if (sequence == null || sequence.objectsToActivate == null) return;
            originalSequence = sequence.objectsToActivate;
            var museumIndex = Array.IndexOf(originalSequence, museum);
            if (museumIndex < 0) return;
            var updated = new GameObject[originalSequence.Length + 1];
            Array.Copy(originalSequence, 0, updated, 0, museumIndex + 1);
            updated[museumIndex + 1] = bloodlinkObject;
            Array.Copy(originalSequence, museumIndex + 1, updated, museumIndex + 2,
                originalSequence.Length - museumIndex - 1);
            sequence.objectsToActivate = updated;
        }

        private static void ConnectNavigation(Transform side, Button museum, Button bloodlink)
        {
            var optionsTransform = side.Find("Options");
            var quitTransform = side.Find("Quit");
            var navigation = museum.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = optionsTransform != null ? optionsTransform.GetComponent<Button>() : null;
            navigation.selectOnDown = quitTransform != null ? quitTransform.GetComponent<Button>() : null;
            navigation.selectOnLeft = bloodlink;
            navigation.selectOnRight = bloodlink;
            museum.navigation = navigation;
            navigation.selectOnLeft = museum;
            navigation.selectOnRight = museum;
            bloodlink.navigation = navigation;
        }

        private static void OpenPanel() => Core.BloodlinkPlugin.Instance?.OpenMultiplayerPanel();

        private void OnEnable()
        {
            UiPresent = injected && bloodlinkObject != null && bloodlinkObject.activeInHierarchy;
        }

        private void OnDisable() { UiPresent = false; }

        private void OnDestroy()
        {
            UiPresent = false;
            if (sequence != null && originalSequence != null) sequence.objectsToActivate = originalSequence;
            if (museumRect != null)
            {
                museumRect.pivot = museumPivot;
                museumRect.anchoredPosition = museumPosition;
                museumRect.sizeDelta = museumSize;
                museumRect.localScale = museumScale;
            }
            if (museumButton != null) museumButton.navigation = originalMuseumNavigation;
            if (museumEffect != null) museumEffect.enabled = museumEffectEnabled;
            if (bloodlinkObject != null) Destroy(bloodlinkObject);
        }
    }
}
