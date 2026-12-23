using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class LatestSpawnQueue<T> where T : class
    {
        private sealed class Entry { internal uint Frame; internal float Received; internal T State; }
        private readonly Dictionary<uint, Entry> entries = new Dictionary<uint, Entry>();
        private readonly Queue<uint> order = new Queue<uint>();
        private readonly int capacity;
        internal LatestSpawnQueue(int capacity) { if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity)); this.capacity = capacity; }
        internal int Count => entries.Count;
        internal void Clear() { entries.Clear(); order.Clear(); }
        internal bool Enqueue(uint id, uint frame, T state, float now)
        {
            if (id == 0 || frame == 0 || state == null) return false;
            if (entries.TryGetValue(id, out var entry))
            {
                if (unchecked((int)(frame - entry.Frame)) <= 0) return false;
                entry.Frame = frame; entry.State = state; entry.Received = now; return true;
            }
            if (entries.Count >= capacity) return false;
            entries[id] = new Entry { Frame = frame, State = state, Received = now }; order.Enqueue(id); return true;
        }
        internal bool TryTake(float now, float maximumAge, out T state)
        {
            while (order.Count > 0)
            {
                var id = order.Dequeue(); var entry = entries[id]; entries.Remove(id);
                if (now - entry.Received > maximumAge) continue;
                state = entry.State; return true;
            }
            state = null; return false;
        }
    }
}
