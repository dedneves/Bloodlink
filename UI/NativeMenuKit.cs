using TMPro;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.UI
{
    // Small helpers every BLOODLINK canvas shares: placing a part from the top left
    // and writing a caption without rebuilding a text that did not change.
    internal static class NativeMenuKit
    {
        internal static readonly Color Red = new Color(1f, .16f, .16f, 1f);

        internal static RectTransform Rect(string name, Transform parent, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y); rect.sizeDelta = new Vector2(width, height);
            return rect;
        }
        internal static void Stretch(RectTransform rect, float margin = 0f)
        {
            rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(margin, margin); rect.offsetMax = new Vector2(-margin, -margin);
        }
        internal static TMP_Text CaptionOf(Component control) => control.GetComponentInChildren<TMP_Text>(true);
        internal static void SetCaption(Component control, string value)
        {
            var label = CaptionOf(control);
            var localized = label != null ? label.GetComponent<BloodlinkLocalizedLabel>() : null;
            if (localized != null) localized.Set(value);
            else if (label != null && label.text != value) label.text = value;
        }
    }
}
