using System;
using System.Collections.Generic;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // CheckPoint clones its rooms active: OnEnable callbacks inside a clone (an
    // arena with activateOnEnable, a RandomSetActive) run before the clone has a
    // shared identity. Announced at that moment they carried a path the other
    // peer cannot resolve, or were dropped. Hold them until the clones are
    // registered, which happens in the same native call.
    internal static class CheckpointIdentityHold
    {
        private static readonly List<Action> held = new List<Action>();
        private static int depth;
        internal static bool Active => depth > 0;
        internal static void Begin() { depth++; }
        internal static void Defer(Action action) { if (held.Count < 1024) held.Add(action); }
        internal static void End()
        {
            if (depth > 0) depth--;
            if (depth > 0 || held.Count == 0) return;
            var ready = held.ToArray(); held.Clear();
            foreach (var action in ready)
                try { action(); }
                catch (Exception error) { Debug.LogWarning("Bloodlink checkpoint room event failed: " + error.Message); }
        }
    }
}
