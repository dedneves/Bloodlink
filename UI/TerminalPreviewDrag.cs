using System;
using UnityEngine;
using UnityEngine.EventSystems;
namespace ULTRAKILL.Bloodlink.UI
{
    internal sealed class TerminalPreviewDrag : MonoBehaviour, IDragHandler, IScrollHandler
    {
        internal Action<float> Rotate;
        internal Action<float> Zoom;
        public void OnDrag(PointerEventData eventData) => Rotate?.Invoke(eventData.delta.x * 0.8f);
        public void OnScroll(PointerEventData eventData) => Zoom?.Invoke(-eventData.scrollDelta.y * 0.12f);
    }
}
