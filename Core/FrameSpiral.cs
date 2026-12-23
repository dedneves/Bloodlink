using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // The game simulates 125 fixed steps per second and lets one frame run up to a
    // tenth of a second of them. When a step gets expensive the frame gets longer, so
    // the next one owes more steps and gets longer still, until every frame runs the
    // maximum of twelve. In a session one frame owes at most five: below 25 frames
    // per second time passes a little slower instead of the frame rate collapsing.
    internal static class FrameSpiral
    {
        private const float Limit = FrameSpiralPolicy.Limit;
        private static bool applied;
        private static float own;

        internal static void Update(bool connected, bool loading)
        {
            if (applied)
            {
                if (connected && !loading && Mathf.Approximately(Time.maximumDeltaTime, Limit)) return;
                Restore();
            }
            float current = Time.maximumDeltaTime;
            if (!FrameSpiralPolicy.Wanted(connected, loading, current)) return;
            own = current; applied = true; Time.maximumDeltaTime = Limit;
        }

        internal static void Restore()
        {
            if (!applied) return;
            applied = false;
            // Somebody else changed it since: theirs stays.
            if (Mathf.Approximately(Time.maximumDeltaTime, Limit)) Time.maximumDeltaTime = own;
        }
    }
}
