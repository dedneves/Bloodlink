using System;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class LevelExitPolicy
    {
        internal static bool CanReplace(string currentScene, string currentPath, bool currentSecond,
            string nextScene, string nextPath, bool nextSecond)
        {
            if (string.IsNullOrWhiteSpace(nextScene) || string.IsNullOrWhiteSpace(nextPath)) return false;
            if (currentPath == null) return true;
            return string.Equals(currentScene, nextScene, StringComparison.Ordinal) && currentPath != nextPath && !currentSecond && nextSecond;
        }
        internal static bool IsReachable(bool fresh, bool alive, float snapshotDistanceSquared, float triggerDistanceSquared)
        {
            return fresh && alive && Finite(snapshotDistanceSquared) && Finite(triggerDistanceSquared) &&
                snapshotDistanceSquared >= 0f && snapshotDistanceSquared <= 1024f &&
                triggerDistanceSquared >= 0f && triggerDistanceSquared <= 9f;
        }
        // Seconds a party may take from the first pit to the second. The fall is
        // under two; past this the host moves everybody on.
        internal const float SecondPitAfter = 5f;
        // The two pits of one exit stand 20 m apart; the triggers are narrower.
        internal static bool IsSamePlace(float horizontalSquared, float vertical) => Finite(horizontalSquared) && Finite(vertical) &&
            horizontalSquared >= 0f && horizontalSquared <= 225f && Math.Abs(vertical) <= 130f;
        internal static bool MustAdvance(bool host, bool committed, bool second, bool tried, float seconds) =>
            host && committed && !second && !tried && seconds >= SecondPitAfter;
        // Whoever waits for the answer keeps falling straight down.
        internal const float LongestFall = 500f;
        internal static float DistanceSinceEntry(float horizontalSquared, float drop) =>
            drop >= 0f && drop <= LongestFall ? horizontalSquared : horizontalSquared + drop * drop;
        // A confirmed exit whose name is unknown here: the name may still arrive
        // with a room being copied, so the place only decides after a moment.
        internal static bool MaySearchByPlace(float waited) => waited >= .5f;
        // The results screen only continues after the last pit of the exit.
        internal static bool ResultsClosed(bool pitSent, bool resultsSent, bool lastPit, bool reachedLast) =>
            pitSent && resultsSent && (!lastPit || reachedLast);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
