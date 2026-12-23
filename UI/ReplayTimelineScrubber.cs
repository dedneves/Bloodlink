using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ULTRAKILL.Bloodlink.UI
{
    // Replay timeline hit area. Press/drag report a normalized position; the
    // plugin turns it into a seek request (and applies it on release while
    // dragging, so a scrub does not reload the world every frame).
    internal sealed class ReplayTimelineScrubber : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler, IInitializePotentialDragHandler
    {
        internal Action<float, bool> Seek;
        internal bool Dragging { get; private set; }
        internal float Preview { get; private set; } = -1f;

        public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;
        public void OnPointerDown(PointerEventData eventData) { Dragging = true; Report(eventData, false); }
        public void OnDrag(PointerEventData eventData) { if (Dragging) Report(eventData, false); }
        public void OnPointerUp(PointerEventData eventData) { if (!Dragging) return; Report(eventData, true); Dragging = false; Preview = -1f; }
        private void OnDisable() { Dragging = false; Preview = -1f; }

        private void Report(PointerEventData eventData, bool commit)
        {
            var rect = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position, eventData.pressEventCamera, out var local)) return;
            float normalized = Normalize(local.x, rect.rect.xMin, rect.rect.width);
            Preview = normalized;
            Seek?.Invoke(normalized, commit);
        }

        internal static float Normalize(float x, float min, float width)
        {
            if (float.IsNaN(x) || float.IsInfinity(x) || width <= 0f) return 0f;
            return Math.Max(0f, Math.Min(1f, (x - min) / width));
        }
    }
}
