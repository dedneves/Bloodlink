using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // Two players on one computer share one graphics card. The window nobody is
    // looking at used to render as fast as it could and took half of it. It keeps
    // running the session, but no faster than this limit, and gets its own
    // settings back as soon as it is in front again.
    internal static class BackgroundFrameLimit
    {
        private static bool limited;
        private static int savedFrameRate, savedVSync, appliedFrameRate;

        internal static bool Wanted(bool connected, bool focused, bool loading, int limit) => connected && !focused && !loading && limit > 0;

        // The rate to use, or 0 when the window is already slower than that.
        internal static int Rate(int limit, int current, int vSync, int refreshRate)
        {
            limit = limit < 30 ? 30 : limit;
            if (vSync > 0 && refreshRate > 0 && refreshRate / vSync <= limit) return 0;
            return vSync == 0 && current > 0 && current <= limit ? 0 : limit;
        }

        internal static void Update(bool connected, bool loading, int limit)
        {
            if (!Wanted(connected, Application.isFocused, loading, limit)) { Restore(); return; }
            // The options menu of an unfocused window cannot change these; a level
            // intro can, and its value becomes the one to return to.
            if (limited && Application.targetFrameRate == appliedFrameRate && QualitySettings.vSyncCount == 0) return;
            int rate = Rate(limit, Application.targetFrameRate, QualitySettings.vSyncCount, (int)System.Math.Round(Screen.currentResolution.refreshRateRatio.value));
            if (!limited) savedVSync = QualitySettings.vSyncCount;
            savedFrameRate = Application.targetFrameRate;
            if (rate == 0) return;
            limited = true; appliedFrameRate = rate;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = rate;
        }

        internal static void Restore()
        {
            if (!limited) return;
            limited = false;
            if (Application.targetFrameRate == appliedFrameRate) Application.targetFrameRate = savedFrameRate;
            if (QualitySettings.vSyncCount == 0) QualitySettings.vSyncCount = savedVSync;
        }
    }
}
