using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class LatencyWindow
    {
        private readonly Queue<int> samples;
        private readonly int capacity;
        private readonly List<int> ordered;
        private bool dirty;
        private int percentile95;

        public LatencyWindow(int capacity = 128)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            samples = new Queue<int>(capacity); ordered = new List<int>(capacity);
        }

        public int Count { get { return samples.Count; } }

        public void Add(int milliseconds)
        {
            if (milliseconds < 0) return;
            while (samples.Count >= capacity) samples.Dequeue();
            samples.Enqueue(milliseconds); dirty = true;
        }

        public int Percentile95
        {
            get
            {
                if (samples.Count == 0) return 0;
                if (!dirty) return percentile95;
                ordered.Clear(); foreach (var sample in samples) ordered.Add(sample);
                ordered.Sort();
                var index = (int)Math.Ceiling(ordered.Count * 0.95d) - 1;
                percentile95 = ordered[Math.Max(0, Math.Min(index, ordered.Count - 1))];
                dirty = false; return percentile95;
            }
        }

        public void Clear() { samples.Clear(); ordered.Clear(); dirty = false; percentile95 = 0; }
    }
}
