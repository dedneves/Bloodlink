namespace ULTRAKILL.Bloodlink.Networking
{
    // Host attack IDs are monotonic within a scene. Keep a bounded window of
    // revisions/tombstones without imposing a lifetime limit on attack count.
    internal sealed class AttackRevisionWindow
    {
        private const int Capacity = 8192;
        private readonly uint[] ids = new uint[Capacity];
        private readonly uint[] revisions = new uint[Capacity];
        private uint newest;

        internal bool Accept(uint id, uint revision)
        {
            if (id == 0 || revision == 0) return false;
            if (newest != 0 && unchecked((int)(id - newest)) <= 0 &&
                unchecked(newest - id) >= Capacity) return false;
            int slot = (int)(id % Capacity);
            if (ids[slot] == id && unchecked((int)(revision - revisions[slot])) <= 0) return false;
            if (newest == 0 || unchecked((int)(id - newest)) > 0) newest = id;
            ids[slot] = id; revisions[slot] = revision;
            return true;
        }

        internal void Clear()
        {
            System.Array.Clear(ids, 0, ids.Length);
            System.Array.Clear(revisions, 0, revisions.Length);
            newest = 0;
        }
    }
}
