using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Small records that travel from the Unity thread to the disk worker and
    // back. A fight writes tens of thousands of them per second; allocating each
    // one kept the garbage collector running during play.
    // Whoever gives an item back must not read it again.
    internal sealed class ReplayPool<T> where T : class, new()
    {
        private readonly object gate = new object();
        private readonly int limit;
        private T[] items = new T[64];
        private int count;
        internal ReplayPool(int limit) { this.limit = Math.Max(1, limit); }
        internal int Count { get { lock (gate) return count; } }

        internal T Take()
        {
            lock (gate)
                if (count > 0) { var item = items[--count]; items[count] = null; return item; }
            return new T();
        }

        internal void Give(IReadOnlyList<T> values)
        {
            if (values == null) return;
            lock (gate)
                for (int i = 0; i < values.Count && count < limit; i++)
                {
                    if (values[i] == null) continue;
                    if (count == items.Length) Array.Resize(ref items, Math.Min(limit, items.Length * 2));
                    items[count++] = values[i];
                }
        }
    }
}
