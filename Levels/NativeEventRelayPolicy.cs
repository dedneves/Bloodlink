namespace ULTRAKILL.Bloodlink.Levels
{
    // Engine-free decisions for NativeEventRelay, compiled into the regression
    // checks. They describe the relay contract only; they do not prove that a
    // native callback ran in a real session.
    internal static class NativeEventRelayPolicy
    {
        // MovingPlatform.FixedUpdate invokes onReachPoint[currentPoint] in the
        // same call that clears `moving`. A reach event may restart the platform
        // itself (NextPoint), which leaves `moving` set but retargets it; nothing
        // else inside FixedUpdate changes targetPosition.
        internal static bool PlatformReached(bool wasMoving, bool movingAfter, bool targetChanged) =>
            wasMoving && (!movingAfter || targetChanged);

        // One relayed revision runs its native callback at most once per client
        // room lifetime. Live events and resync/late-join replays share the rule;
        // a checkpoint room reset clears the applied revisions so the restored
        // rooms receive the host's state again.
        internal static bool ShouldReplay(bool hasApplied, uint appliedRevision, uint revision) =>
            revision != 0 && (!hasApplied || unchecked((int)(revision - appliedRevision)) > 0);

        // True when the path starting at `start` is one of the rooms or inside one.
        internal static bool IsUnderAny(string text, int start, System.Collections.Generic.List<string> rooms)
        {
            if (text == null || rooms == null) return false;
            foreach (var room in rooms)
            {
                if (string.IsNullOrEmpty(room) || string.CompareOrdinal(text, start, room, 0, room.Length) != 0) continue;
                int end = start + room.Length;
                if (end == text.Length || end < text.Length && (text[end] == '/' || text[end] == '|')) return true;
            }
            return false;
        }

        internal static uint SelectionMask(bool[] active)
        {
            uint mask = 0;
            if (active == null) return 0;
            for (int i = 0; i < active.Length && i < Networking.NativeEventRelayCodec.MaximumRandomEntries; i++)
                if (active[i]) mask |= 1u << i;
            return mask;
        }

        internal static bool SelectionActive(uint mask, int index) =>
            index >= 0 && index < Networking.NativeEventRelayCodec.MaximumRandomEntries && (mask & (1u << index)) != 0;

        // Only entries the mask can address are host-authoritative. A larger
        // randomizer keeps native behaviour rather than truncating its choice.
        internal static bool CanRelaySelection(int entryCount) =>
            entryCount > 0 && entryCount <= Networking.NativeEventRelayCodec.MaximumRandomEntries;
    }
}
