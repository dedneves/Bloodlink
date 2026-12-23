using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.UI
{
    internal sealed class MainMenuButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private const float HoverAlpha = 0.65f;
        private const float FadeDuration = 0.12f;
        private Image background;
        private Button button;

        internal void Initialize(Image image, Button owner)
        {
            background = image;
            button = owner;
            RestoreOpaque();
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (background != null && button != null && button.IsInteractable())
                background.CrossFadeAlpha(HoverAlpha, FadeDuration, true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (background != null) background.CrossFadeAlpha(1f, FadeDuration, true);
        }

        private void OnEnable() => RestoreOpaque();
        private void OnDisable() => RestoreOpaque();

        private void RestoreOpaque()
        {
            if (background != null) background.CrossFadeAlpha(1f, 0f, true);
        }
    }
}
