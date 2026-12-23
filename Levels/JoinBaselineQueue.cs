using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Someone joins while the others play: the whole world used to be written in
    // one host frame. It now takes a few milliseconds of each frame, and START
    // follows it on the same ordered channel. What changes meanwhile reaches the
    // newcomer live; the refresh it asks for right after START covers the rest.
    internal sealed class JoinBaselineQueue
    {
        private sealed class Entry { internal uint Player; internal IEnumerator<KeyValuePair<string, Action>> Sections; internal Func<bool> Wanted; internal Action Finished; }
        private readonly List<Entry> entries = new List<Entry>();
        internal int Count => entries.Count;
        internal void Clear() => entries.Clear();

        internal void Add(uint player, IEnumerable<KeyValuePair<string, Action>> sections, Func<bool> wanted, Action finished)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                if (entries[i].Player != player) continue;
                // READY repeats until START arrives.
                if (entries[i].Wanted()) return;
                entries.RemoveAt(i);
            }
            entries.Add(new Entry { Player = player, Sections = sections.GetEnumerator(), Wanted = wanted, Finished = finished });
        }

        // At least one section per call, one player at a time.
        internal void Pump(Func<uint, bool> present, Action<string, Action> send, FrameWorkBudget budget)
        {
            if (entries.Count == 0) return;
            var current = entries[0];
            if (!present(current.Player) || !current.Wanted()) { entries.RemoveAt(0); return; }
            for (int sent = 0; budget.Allows(sent); sent++)
            {
                if (current.Sections.MoveNext()) { send(current.Sections.Current.Key, current.Sections.Current.Value); continue; }
                entries.Remove(current);
                current.Finished();
                return;
            }
        }
    }
}
