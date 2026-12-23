using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Only instance resources observed after native initialization are owned.
    // Every authored resource is registered before the effect is enabled.
    internal sealed class OwnedEffectResources<T> where T : class
    {
        private readonly HashSet<T> authored = new HashSet<T>();
        private readonly HashSet<T> owned = new HashSet<T>();
        internal IEnumerable<T> Owned => owned;
        internal int Count => owned.Count;
        internal void RegisterAuthored(T value)
        {
            if (ReferenceEquals(value, null)) return;
            authored.Add(value); owned.Remove(value);
        }
        internal void Observe(T value)
        {
            if (!ReferenceEquals(value, null) && !authored.Contains(value)) owned.Add(value);
        }
        internal void Clear() { authored.Clear(); owned.Clear(); }
    }
}
