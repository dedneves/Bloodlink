using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace ULTRAKILL.Bloodlink.UI
{
    // Replace the monitor's main-window content, never a White/Black subpanel.
    // Its original Canvas, terminal interaction and EventSystem retain ownership.
    internal sealed class MuseumChessPanel : MonoBehaviour
    {
        private Button versus, promotion, bot, settings;
        private Button nativeSource;
        private GameObject container, nativeSettings;
        private TMP_Text status;
        private Text legacyStatus;
        private readonly Dictionary<GameObject, bool> hiddenNative = new Dictionary<GameObject, bool>();
        private float nextSearch, nextRefresh;

        private void Update()
        {
            if (versus == null)
            {
                if (Time.unscaledTime < nextSearch) return;
                nextSearch = Time.unscaledTime + 1f;
                TryCreate();
                return;
            }
            if (Time.unscaledTime < nextRefresh) return;
            nextRefresh = Time.unscaledTime + 0.1f;
            RefreshControls();
        }

        private void RefreshControls()
        {
            var plugin = BloodlinkPlugin.Instance;
            versus.interactable = plugin != null && plugin.IsConnected && plugin.Network.Players.Count >= 2;
            SetLabel(versus, "VS PLAYER");
            bot.interactable = !MuseumChessSession.Active || (plugin != null && plugin.IsHost);
            SetLabel(bot, "VS BOT");
            settings.interactable = nativeSettings != null && bot.interactable;
            SetLabel(promotion, "PROMOTION: " + ((ChessPieceData.PieceType)MuseumChessSession.Promotion).ToString().ToUpperInvariant());
            var message = BloodlinkLocalization.Text(MuseumChessSession.Active ? MuseumChessSession.Status : "HOST: WHITE / GUEST: BLACK");
            if (status != null && status.text != message) status.text = message;
            if (legacyStatus != null && legacyStatus.text != message) legacyStatus.text = message;
        }

        private void TryCreate()
        {
            var manager = GetComponent<ChessManager>();
            Button source = null;
            foreach (var button in Resources.FindObjectsOfTypeAll<Button>())
            {
                if (button == null || button.gameObject.scene != gameObject.scene || button.GetComponentInParent<Canvas>() == null) continue;
                for (var index = 0; index < button.onClick.GetPersistentEventCount(); index++)
                    if (button.onClick.GetPersistentTarget(index) == manager &&
                        button.onClick.GetPersistentMethodName(index) == nameof(ChessManager.SetupNewGame))
                    { source = button; break; }
                if (source != null) break;
            }
            if (source == null) return;
            var window = source.transform.parent as RectTransform;
            if (window == null) return;
            nativeSource = source;
            nativeSettings = window.Find("Settings")?.gameObject;

            container = new GameObject("Bloodlink Chess Multiplayer", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            container.SetActive(false);
            var root = (RectTransform)container.transform;
            root.SetParent(window, false);
            root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one;
            root.offsetMin = root.offsetMax = Vector2.zero;
            container.GetComponent<Image>().color = Color.black;
            foreach (Transform child in window)
            {
                if (child == root || child.gameObject == nativeSettings) continue;
                hiddenNative[child.gameObject] = child.gameObject.activeSelf;
                child.gameObject.SetActive(false);
            }
            // Keep the original ELO/settings popup above the replacement content.
            if (nativeSettings != null) nativeSettings.transform.SetAsLastSibling();

            versus = CreateButton("VS PLAYER", MuseumChessLayout.Player, MuseumChessSession.RequestStart);
            bot = CreateButton("VS BOT", MuseumChessLayout.Bot, MuseumChessSession.StartBotGame);
            settings = CreateButton("...", MuseumChessLayout.Settings, () =>
            { if (nativeSettings != null) nativeSettings.SetActive(true); });
            promotion = CreateButton("PROMOTION: QUEEN", MuseumChessLayout.Promotion,
                () => MuseumChessSession.Promotion = (byte)(MuseumChessSession.Promotion % 4 + 1));
            BuildStatus();
            container.SetActive(true);
            RefreshControls();
        }

        private static void Fit(RectTransform rect, TerminalBounds bounds)
        {
            rect.anchorMin = new Vector2(bounds.X / MuseumChessLayout.Width,
                1f - (bounds.Y + bounds.Height) / MuseumChessLayout.Height);
            rect.anchorMax = new Vector2((bounds.X + bounds.Width) / MuseumChessLayout.Width,
                1f - bounds.Y / MuseumChessLayout.Height);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localScale = Vector3.one;
        }

        private Button CreateButton(string label, TerminalBounds bounds, UnityEngine.Events.UnityAction action)
        {
            // Parent remains inactive until every copied control is configured.
            var obj = NativeMenuButtonFactory.Clone(nativeSource, container.transform, label, label, action);
            Fit((RectTransform)obj.transform, bounds);
            var fitter = obj.GetComponent<ContentSizeFitter>();
            if (fitter != null) fitter.enabled = false;
            foreach (var text in obj.GetComponentsInChildren<TMP_Text>(true))
            {
                text.raycastTarget = false; text.enableAutoSizing = true;
                text.fontSizeMin = 6; text.fontSizeMax = text.fontSize = 10;
                text.enableWordWrapping = false; text.overflowMode = TextOverflowModes.Ellipsis;
                text.alignment = TextAlignmentOptions.Center;
                text.margin = new Vector4(2, 0, 2, 0);
                StretchLabel((RectTransform)text.transform);
            }
            foreach (var text in obj.GetComponentsInChildren<Text>(true))
            {
                text.raycastTarget = false; text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 6; text.resizeTextMaxSize = text.fontSize = 10;
                text.alignment = TextAnchor.MiddleCenter;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                StretchLabel((RectTransform)text.transform);
            }
            var button = obj.GetComponent<Button>();
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            SetLabel(button, label);
            obj.SetActive(true);
            return button;
        }

        private static void StretchLabel(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(2, 1); rect.offsetMax = new Vector2(-2, -1);
        }
        private void BuildStatus()
        {
            var obj = new GameObject("Chess match status", typeof(RectTransform));
            obj.transform.SetParent(container.transform, false);
            Fit((RectTransform)obj.transform, MuseumChessLayout.Status);
            var original = nativeSource.GetComponentInChildren<TMP_Text>(true);
            if (original != null)
            {
                status = obj.AddComponent<TextMeshProUGUI>();
                status.font = original.font; status.fontSharedMaterial = original.fontSharedMaterial;
                status.color = Color.white; status.raycastTarget = false; status.richText = false;
                status.enableAutoSizing = true; status.fontSizeMin = 6; status.fontSizeMax = status.fontSize = 8;
                status.enableWordWrapping = true; status.overflowMode = TextOverflowModes.Ellipsis;
                status.alignment = TextAlignmentOptions.Center;
            }
            else
            {
                legacyStatus = obj.AddComponent<Text>();
                var sourceText = nativeSource.GetComponentInChildren<Text>(true);
                legacyStatus.font = sourceText != null ? sourceText.font : Resources.GetBuiltinResource<Font>("Arial.ttf");
                legacyStatus.color = Color.white; legacyStatus.raycastTarget = false;
                legacyStatus.resizeTextForBestFit = true; legacyStatus.resizeTextMinSize = 6; legacyStatus.resizeTextMaxSize = 8;
                legacyStatus.alignment = TextAnchor.MiddleCenter;
            }
        }
        private static void SetLabel(Button button, string value)
        {
            value = BloodlinkLocalization.Text(value);
            foreach (var text in button.GetComponentsInChildren<TMP_Text>(true))
                if (text.text != value) text.text = value;
            foreach (var text in button.GetComponentsInChildren<Text>(true))
                if (text.text != value) text.text = value;
        }
        private void OnDestroy()
        {
            if (container != null) container.SetActive(false);
            foreach (var pair in hiddenNative) if (pair.Key != null) pair.Key.SetActive(pair.Value);
            hiddenNative.Clear();
            if (container != null) Destroy(container);
        }
    }
}
