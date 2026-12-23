using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private readonly Vector3[] nativeFriendCorners = new Vector3[4];
        private void FitNativeFriendToScreen(NativeFriendView view)
        {
            if (nativeHudCamera == null || view.Graphics == null || nativeCanvasRect == null) return;
            var pixels = nativeHudCamera.pixelRect;
            if (pixels.width <= 0 || pixels.height <= 0) return;
            var safe = Screen.safeArea;
            var area = Rect.MinMaxRect(Mathf.Max(pixels.xMin, safe.xMin), Mathf.Max(pixels.yMin, safe.yMin),
                Mathf.Min(pixels.xMax, safe.xMax), Mathf.Min(pixels.yMax, safe.yMax));
            if (area.width <= 0 || area.height <= 0) area = pixels;
            // Projecting every graphic up to fifteen times is only worth it when the view changed.
            int count = Mathf.Max(nativeFriends.Count, view.Slot + 1); var lens = new Vector3(nativeFitFov, nativeFitAspect, nativeFitScale);
            if (view.FitArea == area && view.FitCount == count && view.FitCamera == lens && Quaternion.Dot(view.FitRotation, view.Card.localRotation) > .99999f) return;
            view.FitArea = area; view.FitCount = count; view.FitCamera = lens; view.FitRotation = view.Card.localRotation;
            ULTRAKILL.Bloodlink.UI.NativeHudGeometry.TeammateBox(area.width, area.height, view.Slot,
                count, out var left, out var bottom, out var width, out var height);
            var target = new Rect((area.x + left - pixels.x) / pixels.width, (area.y + bottom - pixels.y) / pixels.height,
                width / pixels.width, height / pixels.height);
            float depth = Mathf.Clamp(nativeCanvasDistance, nativeHudCamera.nearClipPlane + .1f, nativeHudCamera.farClipPlane * .9f);
            var lower = nativeCanvasRect.InverseTransformPoint(nativeHudCamera.ViewportToWorldPoint(new Vector3(target.xMin, target.yMin, depth)));
            var upper = nativeCanvasRect.InverseTransformPoint(nativeHudCamera.ViewportToWorldPoint(new Vector3(target.xMax, target.yMax, depth)));
            view.Card.anchorMin = view.Card.anchorMax = new Vector2(.5f, .5f);
            view.Card.pivot = new Vector2(0f, 1f);
            view.Card.sizeDelta = new Vector2(Mathf.Abs(upper.x - lower.x), Mathf.Abs(upper.y - lower.y));
            view.Card.localScale = Vector3.one;
            view.Card.position = nativeHudCamera.ViewportToWorldPoint(new Vector3(target.xMin, target.yMax, depth));
            float fit = ULTRAKILL.Bloodlink.UI.NativeHudGeometry.FitPanel(view.SourceWidth, view.SourceHeight,
                view.SourceScale.x, view.SourceScale.y, view.Card.rect.width, view.Card.rect.height * .68f);
            view.HealthRect.localScale = view.SourceScale * fit;
            view.HealthRect.anchoredPosition = new Vector2(0f, -view.Card.rect.height * .32f);
            var local = view.HealthRect.localPosition; local.z = 0f; view.HealthRect.localPosition = local;
            view.Card.ForceUpdateRectTransforms();
            // Measure the actual cloned graphics, not just the wrapper: native
            // descendants have their own scales, offsets and perspective depth.
            for (int pass = 0; pass < 5; pass++)
            {
                if (!ProjectedFriendBounds(view, out var bounds)) { view.Card.localScale *= .25f; continue; }
                float shrink = Mathf.Min(1f, Mathf.Min(target.width / Mathf.Max(bounds.width, .000001f),
                    target.height / Mathf.Max(bounds.height, .000001f)) * .98f);
                if (shrink < .999f) view.Card.localScale *= shrink;
                if (!ProjectedFriendBounds(view, out bounds)) { view.Card.localScale *= .25f; continue; }
                var origin = nativeHudCamera.WorldToViewportPoint(view.Card.position);
                origin.x += target.xMin - bounds.xMin;
                origin.y += target.yMax - bounds.yMax;
                view.Card.position = nativeHudCamera.ViewportToWorldPoint(origin);
                if (ProjectedFriendBounds(view, out bounds) && bounds.xMin >= target.xMin - .0001f &&
                    bounds.yMin >= target.yMin - .0001f && bounds.xMax <= target.xMax + .0001f && bounds.yMax <= target.yMax + .0001f) break;
            }
        }
        private bool ProjectedFriendBounds(NativeFriendView view, out Rect bounds)
        {
            bounds = default;
            float minX = float.PositiveInfinity, minY = float.PositiveInfinity, maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            foreach (var graphic in view.Graphics)
            {
                if (graphic == null || !graphic.isActiveAndEnabled) continue;
                graphic.rectTransform.GetWorldCorners(nativeFriendCorners);
                foreach (var corner in nativeFriendCorners)
                {
                    var projected = nativeHudCamera.WorldToViewportPoint(corner);
                    if (projected.z <= nativeHudCamera.nearClipPlane || float.IsNaN(projected.x) || float.IsInfinity(projected.x) || float.IsNaN(projected.y) || float.IsInfinity(projected.y)) return false;
                    minX = Mathf.Min(minX, projected.x); minY = Mathf.Min(minY, projected.y);
                    maxX = Mathf.Max(maxX, projected.x); maxY = Mathf.Max(maxY, projected.y);
                }
            }
            if (float.IsInfinity(minX)) return false;
            bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return true;
        }
    }
}
