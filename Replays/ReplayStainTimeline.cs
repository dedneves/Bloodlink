using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Replays
{
    internal enum ReplayStainOp : byte { Add, Save, Load, Clear, ClearParent }

    // Blood stains are permanent state built by a stream of events: each hit
    // adds one, a checkpoint saves the current set, a respawn restores it and
    // a destroyed surface drops its own. This replays that stream so the set
    // visible at any time is known without storing it in every sample.
    // Pure bookkeeping (no Unity objects): the entries are indices of the
    // recorded events.
    internal sealed class ReplayStainTimeline
    {
        private struct Entry { internal float Time; internal ReplayStainOp Op; internal string Parent; internal int Source; }
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<int> live = new List<int>();
        private int[] saved = Array.Empty<int>();
        private int cursor; private bool sorted = true;

        // Gasoline spots: they burn away on their own and a checkpoint neither
        // saves nor restores them.
        internal const string TransientPrefix = "oil:";
        internal static bool IsTransient(string parent) => parent != null && parent.StartsWith(TransientPrefix, StringComparison.Ordinal);
        // "oil:<number>:<recorded path of a moving surface, or nothing>"
        internal static string TransientSurface(string parent)
        { int colon = parent.IndexOf(':', TransientPrefix.Length); return colon >= 0 ? parent.Substring(colon + 1) : ""; }
        private readonly List<int> kept = new List<int>();
        private void KeepTransient()
        {
            kept.Clear();
            foreach (var index in live) if (IsTransient(entries[index].Parent)) kept.Add(index);
            live.Clear();
        }

        internal int Count => entries.Count;
        internal void Record(float time, ReplayStainOp op, string parent, int source)
        {
            if (float.IsNaN(time) || float.IsInfinity(time)) return;
            if (entries.Count > 0 && time < entries[entries.Count - 1].Time) sorted = false;
            entries.Add(new Entry { Time = time, Op = op, Parent = parent ?? "", Source = source });
        }

        internal void Rewind() { cursor = 0; live.Clear(); saved = Array.Empty<int>(); }

        // Moves forward to `time`. New stains are appended to `added`. Returns
        // false when the visible set changed in a way that is not an addition
        // (respawn, clear) or time went backwards: the caller then redraws Live.
        internal bool Advance(float time, List<int> added, List<string> clearedParents)
        {
            EnsureOrder();
            added.Clear(); clearedParents.Clear();
            bool incremental = true;
            if (cursor > 0 && entries[cursor - 1].Time > time) { Rewind(); incremental = false; }
            while (cursor < entries.Count && entries[cursor].Time <= time)
            {
                var entry = entries[cursor++];
                switch (entry.Op)
                {
                    case ReplayStainOp.Add: live.Add(cursor - 1); added.Add(entry.Source); break;
                    case ReplayStainOp.Save: saved = live.FindAll(index => !IsTransient(entries[index].Parent)).ToArray(); break;
                    case ReplayStainOp.Load: KeepTransient(); live.AddRange(saved); live.AddRange(kept); incremental = false; break;
                    case ReplayStainOp.Clear: KeepTransient(); live.AddRange(kept); incremental = false; break;
                    case ReplayStainOp.ClearParent:
                        if (IsTransient(entry.Parent))
                        {
                            // One spot, usually a recent one: hundreds burn in a row.
                            int spot = live.Count - 1; while (spot >= 0 && entries[live[spot]].Parent != entry.Parent) spot--;
                            if (spot < 0) break;
                            live.RemoveAt(spot);
                        }
                        else if (live.RemoveAll(index => entries[index].Parent == entry.Parent) == 0) break;
                        // Stains added and removed inside the same step would be
                        // drawn after the removal; redraw instead.
                        if (added.Count > 0) incremental = false; else clearedParents.Add(entry.Parent);
                        break;
                }
            }
            return incremental;
        }

        // Newest `limit` stains (the game overwrites its oldest ones too).
        internal void CopyLive(List<int> target, int limit)
        {
            target.Clear();
            for (int i = Math.Max(0, live.Count - limit); i < live.Count; i++) target.Add(entries[live[i]].Source);
        }

        private void EnsureOrder()
        {
            if (sorted) return;
            var order = new int[entries.Count]; for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => { int by = entries[a].Time.CompareTo(entries[b].Time); return by != 0 ? by : a.CompareTo(b); });
            var copy = entries.ToArray(); for (int i = 0; i < order.Length; i++) entries[i] = copy[order[i]];
            sorted = true; Rewind();
        }
    }
}
