namespace ULTRAKILL.Bloodlink.Core
{
    // How much game time one frame may owe in a session (see FrameSpiral).
    internal static class FrameSpiralPolicy
    {
        internal const float Limit = .04f;
        internal static bool Wanted(bool connected, bool loading, float current) => connected && !loading && current > Limit;

        // Length of a frame once it has settled: drawing it, plus the fixed steps the
        // frame before it owes at this price each.
        internal static float Settled(float drawing, float step, float interval, float limit)
        {
            float frame = drawing;
            for (int i = 0; i < 200; i++) frame = drawing + step * (System.Math.Min(frame, limit) / interval);
            return frame;
        }
    }
}
