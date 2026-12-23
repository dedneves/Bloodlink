using System;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Connection statistics are reused by every attack's latency compensation.
    // Read Steam once per interval, rather than once per enemy/player/frame.
    internal sealed class TimedLatencyCache
    {
        private readonly double interval;
        private double sampledAt;
        private int value;
        private bool sampled;
        internal TimedLatencyCache(double interval = .1)
        {
            if (double.IsNaN(interval) || double.IsInfinity(interval) || interval <= 0)
                throw new ArgumentOutOfRangeException(nameof(interval));
            this.interval = interval;
        }
        internal int Read(double now, Func<int> read)
        {
            if (double.IsNaN(now) || double.IsInfinity(now)) return sampled ? value : 0;
            if (!sampled || now < sampledAt || now - sampledAt >= interval)
            {
                int next = Math.Max(0, read());
                value = next; sampledAt = now; sampled = true;
            }
            return value;
        }
    }
}
