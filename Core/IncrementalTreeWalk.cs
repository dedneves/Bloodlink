using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Core
{
    // Each child edge is a work item too: a node with thousands of children
    // cannot bypass the budget by enqueuing all of them in a single visit.
    internal sealed class IncrementalTreeWalk<T> where T : class
    {
        private struct Cursor { internal T Node; internal int Child; }
        private readonly Stack<Cursor> pending = new Stack<Cursor>();
        private readonly Func<T, bool> valid;
        private readonly Func<T, int> count;
        private readonly Func<T, int, T> child;
        private readonly Action<T> visit;
        internal bool Active => pending.Count != 0;

        internal IncrementalTreeWalk(Func<T, bool> valid, Func<T, int> count, Func<T, int, T> child, Action<T> visit)
        { this.valid = valid; this.count = count; this.child = child; this.visit = visit; }

        internal void Begin(IEnumerable<T> roots)
        {
            Clear();
            foreach (var root in roots) pending.Push(new Cursor { Node = root, Child = -1 });
        }

        internal void Clear() => pending.Clear();

        internal bool Advance(int maximumSteps, FrameWorkBudget budget)
        {
            int completed = 0;
            while (pending.Count != 0 && completed < maximumSteps && budget.Allows(completed))
            {
                var cursor = pending.Pop(); completed++;
                if (!valid(cursor.Node)) continue;
                if (cursor.Child < 0)
                {
                    visit(cursor.Node); cursor.Child = 0; pending.Push(cursor);
                }
                else if (cursor.Child < count(cursor.Node))
                {
                    var next = child(cursor.Node, cursor.Child++);
                    pending.Push(cursor); pending.Push(new Cursor { Node = next, Child = -1 });
                }
            }
            return !Active;
        }
    }
}
