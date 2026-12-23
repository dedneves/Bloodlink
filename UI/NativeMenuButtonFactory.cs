using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    internal static class NativeMenuButtonFactory
    {
        // The parent must remain inactive while configuring the copied controls.
        // This preserves sprites, materials, slicing, fonts and native transitions
        // without firing copied menu opening or controller selection callbacks.
        internal static GameObject Clone(Button source, Transform inactiveParent, string name,
            string label, UnityAction clicked)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (inactiveParent == null || inactiveParent.gameObject.activeInHierarchy)
                throw new ArgumentException("Native controls must be cloned under an inactive parent.", nameof(inactiveParent));
            var clone = UnityEngine.Object.Instantiate(source.gameObject, inactiveParent, false);
            clone.SetActive(false);
            clone.name = name;
            var button = clone.GetComponent<Button>();
            button.enabled = true;
            button.interactable = true;
            var image = clone.GetComponent<Image>();
            if (image != null) { image.enabled = true; image.raycastTarget = true; }
            button.onClick = new Button.ButtonClickedEvent();
            if (clicked != null) button.onClick.AddListener(clicked);
            foreach (var selector in clone.GetComponentsInChildren<GamepadObjectSelector>(true))
            {
                selector.enabled = false;
                UnityEngine.Object.Destroy(selector);
            }
            foreach (var effect in clone.GetComponentsInChildren<HudOpenEffect>(true))
            {
                effect.enabled = false;
                effect.animating = false;
            }
            foreach (var text in clone.GetComponentsInChildren<TMP_Text>(true))
            {
                text.raycastTarget = false;
                if (string.Equals(text.text?.Trim(), "PLAY", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(text.text?.Trim(), "START", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(text.text?.Trim(), "MUSEUM", StringComparison.OrdinalIgnoreCase))
                    text.text = label;
            }
            clone.transform.localScale = Vector3.one;
            return clone;
        }
    }
}
