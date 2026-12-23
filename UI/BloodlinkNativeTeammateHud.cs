using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private RectTransform nativeFriendSource;
        private void CreateNativeFriendCard(NativeFriendView view, int index)
        {
            var hud = HudController.Instance;
            if (hud == null || hud.gunCanvas == null || nativeHealthTemplate == null) return;
            Transform source = nativeHealthTemplate.transform;
            while (source.parent != null && source.parent != hud.gunCanvas.transform) source = source.parent;
            if (source.parent != hud.gunCanvas.transform || !(source is RectTransform sourceRect)) return;
            nativeFriendSource = sourceRect; view.Slot = index;
            float top = .975f - index * .122f;
            view.Card = WorldAnchor(nativeCanvasRect, "Native teammate " + view.Id,
                new Vector2(.018f, top - .108f), new Vector2(.265f, top));
            view.Card.localRotation = Quaternion.Inverse(nativeCanvasRect.rotation) * source.rotation;
            var guard = new GameObject("Native teammate HUD construction"); guard.SetActive(false);
            try
            {
                var copy = Instantiate(source.gameObject, guard.transform, false);
                var binding = copy.GetComponentsInChildren<HealthBar>(true).FirstOrDefault(bar => !bar.antiHpText);
                if (binding == null) { Destroy(copy); return; }
                var keep = new HashSet<Transform> { copy.transform };
                void Keep(Transform target)
                {
                    if (target == null || !(target == copy.transform || target.IsChildOf(copy.transform))) return;
                    foreach (var child in target.GetComponentsInChildren<Transform>(true)) keep.Add(child);
                    for (var parent = target; parent != null; parent = parent.parent)
                    { keep.Add(parent); if (parent == copy.transform) break; }
                }
                var sliders = (binding.hpSliders ?? Array.Empty<Slider>()).Concat(binding.afterImageSliders ?? Array.Empty<Slider>()).Where(bar => bar != null).ToArray();
                if (sliders.Any(bar => !bar.transform.IsChildOf(copy.transform)) || binding.hpText == null || !binding.hpText.transform.IsChildOf(copy.transform))
                { Destroy(copy); return; }
                foreach (var slider in sliders) Keep(slider.transform);
                Keep(binding.hpText.transform);
                for (var parent = binding.transform; parent != null; parent = parent.parent)
                { keep.Add(parent); if (parent == copy.transform) break; }
                foreach (var target in copy.GetComponentsInChildren<Transform>(true).Reverse())
                    if (target != copy.transform && !keep.Contains(target)) DestroyImmediate(target.gameObject);
                foreach (var script in copy.GetComponentsInChildren<MonoBehaviour>(true))
                    if (script != binding && !(script is Graphic || script is Slider || script is Mask || script is RectMask2D || script is LayoutGroup || script is ContentSizeFitter)) DestroyImmediate(script);
                foreach (var behaviour in copy.GetComponentsInChildren<Behaviour>(true))
                    if (!(behaviour is Graphic || behaviour is Slider || behaviour is Mask || behaviour is RectMask2D || behaviour is LayoutGroup || behaviour is ContentSizeFitter)) behaviour.enabled = false;
                foreach (var graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
                foreach (var slider in sliders) slider.interactable = false;
                foreach (var group in copy.GetComponentsInChildren<CanvasGroup>(true)) { group.alpha = 1f; group.interactable = false; group.blocksRaycasts = false; }
                foreach (var target in sliders.Select(slider => slider.transform).Concat(new[] { binding.hpText.transform }))
                    for (var parent = target; parent != null; parent = parent.parent)
                    { parent.gameObject.SetActive(true); if (parent == copy.transform) break; }
                var rect = (RectTransform)copy.transform;
                rect.SetParent(view.Card, false);
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f); rect.pivot = new Vector2(0f, 1f);
                rect.localRotation = Quaternion.identity;
                SetLayerRecursive(rect, nativeHudLayer);
                view.HealthRect = rect; view.Binding = binding;
                view.SourceWidth = sourceRect.rect.width; view.SourceHeight = sourceRect.rect.height;
                var parentScale = nativeCanvasRect.lossyScale;
                var scale = source.lossyScale;
                view.SourceScale = new Vector3(Mathf.Abs(scale.x / parentScale.x), Mathf.Abs(scale.y / parentScale.y), Mathf.Abs(scale.z / parentScale.z));
                view.Background = copy.GetComponent<Image>();
                view.Name = NativeWorldLabel(view.Card, "", new Vector2(.015f, .72f), new Vector2(.985f, .99f), 21f, binding.hpText.font);
                view.Name.fontSharedMaterial = binding.hpText.fontSharedMaterial;
                var position = view.Name.rectTransform.localPosition; position.z = -.001f; view.Name.rectTransform.localPosition = position;
                copy.name = "Native StatsPanel / teammate " + view.Id;
                copy.SetActive(true);
                view.Graphics = view.Card.GetComponentsInChildren<Graphic>(true);
            }
            finally { Destroy(guard); }
        }
        private void LayoutNativeFriendCard(NativeFriendView view)
        {
            if (view == null || view.Card == null || view.HealthRect == null) return;
            FitNativeFriendToScreen(view);
        }
        private void RefreshNativeFriendFrame(NativeFriendView view)
        {
            if (view.Background != null && nativeFriendSource != null)
            {
                var original = nativeFriendSource.GetComponent<Image>();
                if (original != null) view.Background.color = original.color;
            }
        }
    }
}
