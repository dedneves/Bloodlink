using System;
namespace ULTRAKILL.Bloodlink.UI
{
    // Pure frustum math shared by the 3D information HUD. The HUD camera's
    // horizontal scale compensates aspect ratio, so the visible world rectangle
    // at a fixed distance depends on fov, aspect and the camera X scale.
    internal static class NativeHealthTrail
    {
        internal static void Step(ref float shown, ref float trail, float target, float dt)
        {
            if (shown < target) shown = Toward(shown, target, dt * ((target - shown) * 5f + 5f));
            else shown = target;
            if (trail < shown) trail = shown;
            else if (trail > shown) trail = Toward(trail, shown, dt * ((trail - shown) * 5f + 5f));
        }
        private static float Toward(float value, float target, float step) => System.Math.Abs(target - value) <= step ? target : value + System.Math.Sign(target - value) * step;
    }
    internal static class NativeHudGeometry
    {
        internal static void TeammateBox(float screenWidth, float screenHeight, int slot, int count,
            out float left, out float bottom, out float width, out float height)
        {
            float scale = screenHeight / 1080f;
            float margin = 18f * scale, gap = Math.Min(12f * scale, screenHeight * .15f / Math.Max(1, count - 1));
            count = Math.Max(1, count); slot = Math.Max(0, Math.Min(slot, count - 1));
            width = Math.Max(1f, Math.Min(340f * scale, screenWidth - 2f * margin));
            height = Math.Max(1f, Math.Min(88f * scale, (screenHeight * .70f - (count - 1) * gap) / count));
            left = margin;
            bottom = screenHeight - margin - height - slot * (height + gap);
        }
        internal static float FitPanel(float width, float height, float scaleX, float scaleY, float boxWidth, float boxHeight)
        {
            var values = new[] { width, height, scaleX, scaleY, boxWidth, boxHeight };
            foreach (var value in values) if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f) return 0f;
            return Math.Min(boxWidth / (width * scaleX), boxHeight / (height * scaleY));
        }
        internal static void WorldSize(float fov, float aspect, float scaleX, float distance, out float width, out float height)
        {
            if (float.IsNaN(fov) || float.IsInfinity(fov)) fov = 90f;
            if (float.IsNaN(aspect) || float.IsInfinity(aspect) || aspect <= 0f) aspect = 16f / 9f;
            if (float.IsNaN(scaleX) || float.IsInfinity(scaleX) || scaleX <= 0f) scaleX = 1f;
            if (float.IsNaN(distance) || float.IsInfinity(distance) || distance <= 0f) distance = 6f;
            double half = distance * Math.Tan(Math.Max(0.5, Math.Min(179, fov)) * 0.5 * (Math.PI / 180.0));
            height = (float)Math.Max(0.01, half * 2.0);
            width = (float)Math.Max(0.01, height * aspect * scaleX);
        }
    }
}
