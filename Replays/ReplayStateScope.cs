using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Capture once, before mutation. Restore in reverse order even if one Unity
    // object has been destroyed or one restoration callback fails.
    internal sealed class ReplayStateScope
    {
        private readonly HashSet<object> captured = new HashSet<object>();
        private readonly List<Action> restorations = new List<Action>();

        internal void Remember(object owner, Action restore)
        {
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (restore == null) throw new ArgumentNullException(nameof(restore));
            if (captured.Add(owner)) restorations.Add(restore);
        }

        internal void Restore(Action<Exception> report)
        {
            var pending = restorations.ToArray();
            restorations.Clear();
            captured.Clear();
            for (int index = pending.Length - 1; index >= 0; index--)
            {
                try { pending[index](); }
                catch (Exception error) { report?.Invoke(error); }
            }
        }
    }
}
