using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Per-enemy reliable events remain independent of the latest pose snapshot.
    // Limit unresolved backlog so a missing scene object cannot grow it forever.
    internal sealed class EnemyImpactQueue<T>
    {
        internal const int Capacity = 64;
        private readonly Queue<T> events = new Queue<T>();
        internal void Enqueue(T value)
        {
            if (events.Count >= Capacity) events.Dequeue();
            events.Enqueue(value);
        }
        internal bool TryDequeue(out T value)
        {
            if (events.Count == 0) { value = default(T); return false; }
            value = events.Dequeue();
            return true;
        }
    }
}
