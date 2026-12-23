using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Deferred births and stops keep their order for the same enemy, even when
    // another enemy's resources are already available. Work and memory bounded.
    internal sealed class OrderedEffectQueue<T> where T : class
    {
        private struct Entry { internal uint Owner; internal T State; internal float Received; }
        private readonly Queue<Entry> entries;
        private readonly HashSet<uint> blocked = new HashSet<uint>();
        private readonly int capacity;
        internal OrderedEffectQueue(int capacity)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity; entries = new Queue<Entry>(capacity);
        }
        internal int Count => entries.Count;
        internal bool Enqueue(uint owner, T state, float now)
        {
            if (owner == 0 || state == null || entries.Count >= capacity) return false;
            entries.Enqueue(new Entry { Owner = owner, State = state, Received = now }); return true;
        }
        internal void Clear() { entries.Clear(); blocked.Clear(); }
        internal int Process(float now, float maximumAge, int budget, Func<T, bool> apply)
        {
            blocked.Clear(); int attempted = 0, count = entries.Count;
            while (count-- > 0)
            {
                var entry = entries.Dequeue();
                if (now - entry.Received > maximumAge) continue;
                if (attempted >= budget || blocked.Contains(entry.Owner))
                { blocked.Add(entry.Owner); entries.Enqueue(entry); continue; }
                attempted++;
                if (!apply(entry.State)) { blocked.Add(entry.Owner); entries.Enqueue(entry); }
            }
            return attempted;
        }
    }
}
