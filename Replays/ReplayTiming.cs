using System;
namespace ULTRAKILL.Bloodlink.Replays
{
    // Samples, events and fast-motion tracks use unscaled elapsed seconds.
    // Their poses already contain the effects of the original game's timescale.
    // Applying that scale again slows the recording twice; zero also prevents
    // the cursor from ever reaching the next sample that ends a hitstop.
    internal static class ReplayTiming
    {
        internal static float Advance(float clock, float elapsed, float playbackSpeed, float duration)
        {
            if (float.IsNaN(clock) || float.IsInfinity(clock)) clock = 0f;
            if (float.IsNaN(duration) || float.IsInfinity(duration)) duration = clock;
            duration = Math.Max(0f, duration);
            clock = Math.Max(0f, Math.Min(clock, duration));
            if (float.IsNaN(elapsed) || float.IsInfinity(elapsed) || elapsed <= 0f) return clock;
            if (float.IsNaN(playbackSpeed) || float.IsInfinity(playbackSpeed) || playbackSpeed <= 0f) return clock;
            return (float)Math.Min(duration, (double)clock + elapsed * (double)playbackSpeed);
        }
    }
}
