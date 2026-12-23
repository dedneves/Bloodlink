using System.Collections;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    internal sealed class NativeButtonOpacity : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private Image image;
        private Button button;
        private Coroutine fade;
        private float hoverAlpha = 0.5f, duration = 0.1f;
        internal void Initialize(Image target, Button owner, ColorBlock nativeColors)
        {
            image = target; button = owner;
            hoverAlpha = Mathf.Clamp(nativeColors.highlightedColor.a, 0.1f, 0.95f);
            duration = Mathf.Clamp(nativeColors.fadeDuration, 0.01f, 0.5f);
            SetAlpha(1f);
        }
        public void OnPointerEnter(PointerEventData data) { if (button != null && button.IsInteractable()) BeginFade(hoverAlpha); }
        public void OnPointerExit(PointerEventData data) => BeginFade(1f);
        private void BeginFade(float target)
        {
            if (image == null) return;
            if (fade != null) StopCoroutine(fade);
            fade = StartCoroutine(Fade(target));
        }
        private IEnumerator Fade(float target)
        {
            var start = image.color.a;
            for (var elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            { SetAlpha(Mathf.Lerp(start, target, elapsed / duration)); yield return null; }
            SetAlpha(target); fade = null;
        }
        private void SetAlpha(float alpha) { if (image != null) { var color = image.color; color.a = alpha; image.color = color; } }
        private void OnEnable() => SetAlpha(1f);
        private void OnDisable() { if (fade != null) StopCoroutine(fade); fade = null; SetAlpha(1f); }
    }
}
