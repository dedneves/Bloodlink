using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Engine-free interpolation and scheduling math shared by capture and
    // playback. Kept free of UnityEngine so it can be verified without Unity.
    internal static class ReplayInterpolation
    {
        // Non-uniform Catmull-Rom (cubic Hermite with finite-difference
        // tangents). p0/p3 are the neighbours of the [p1,p2] interval; when a
        // neighbour is unknown pass the interval endpoint and its time.
        internal static float CatmullRom(float p0, float t0, float p1, float t1, float p2, float t2, float p3, float t3, float time)
        {
            float span = t2 - t1;
            if (!(span > 1e-6f)) return p2;
            float u = Clamp01((time - t1) / span);
            float m1 = t2 - t0 > 1e-6f ? (p2 - p0) / (t2 - t0) * span : p2 - p1;
            float m2 = t3 - t1 > 1e-6f ? (p3 - p1) / (t3 - t1) * span : p2 - p1;
            return Hermite(p1, m1, p2, m2, u);
        }

        // Cubic Hermite on a unit interval; m1/m2 are tangents already scaled
        // by the interval length (for velocities: velocity * seconds).
        internal static float Hermite(float p1, float m1, float p2, float m2, float u)
        {
            u = Clamp01(u);
            float u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * p1 + (u3 - 2f * u2 + u) * m1 + (-2f * u3 + 3f * u2) * p2 + (u3 - u2) * m2;
        }

        // A portal, respawn or room change moves an object further than anything
        // in the game travels in that time. Interpolating it would sweep the view
        // across the map between two samples.
        internal static bool IsTeleport(float squaredDistance, float seconds)
        {
            float reach = 2f + 500f * Math.Max(0f, seconds);
            return !(squaredDistance <= reach * reach);
        }

        internal static float Clamp01(float value) => value < 0f ? 0f : value > 1f ? 1f : float.IsNaN(value) ? 0f : value;

        internal static float InverseLerp(float a, float b, float value)
        {
            float span = b - a;
            return span > 1e-6f || span < -1e-6f ? Clamp01((value - a) / span) : 0f;
        }

        // Index of the last time <= value (clamped to [0, count - 2] so the
        // pair index/index+1 is always valid for count >= 2).
        internal static int FindInterval(IReadOnlyList<float> times, int count, float value)
        {
            if (count < 2) return 0;
            int low = 0, high = count - 1;
            while (low < high)
            {
                int middle = (low + high + 1) >> 1;
                if (times[middle] <= value) low = middle; else high = middle - 1;
            }
            return Math.Min(low, count - 2);
        }
    }

    // Fixed-rate sampling decoupled from the render frame rate. Due() reports
    // whether a capture is owed at "now"; a long hitch drops the backlog instead
    // of bursting several captures in one frame.
    internal sealed class ReplaySampleClock
    {
        private double next = double.NegativeInfinity;
        internal double Interval { get; private set; }
        internal ReplaySampleClock(double rate) { SetRate(rate); }
        internal void SetRate(double rate)
        {
            if (double.IsNaN(rate) || double.IsInfinity(rate)) rate = 20;
            Interval = 1d / Math.Max(1d, Math.Min(120d, rate));
        }
        internal void Reset() => next = double.NegativeInfinity;
        internal bool Due(double now)
        {
            if (now < next) return false;
            next = double.IsNegativeInfinity(next) || now - next >= Interval ? now + Interval : next + Interval;
            return true;
        }
    }
}
