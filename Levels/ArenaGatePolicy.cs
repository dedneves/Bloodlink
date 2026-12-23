namespace ULTRAKILL.Bloodlink.Levels
{
    // Pure decisions for the arena watchdog so the skull/puzzle gate rules are
    // testable without the game engine. Skull doors stay fully native: the
    // combat-end rule must not clear locks or replicate an Unlock while any
    // authored skull remains unspent.
    internal static class ArenaGatePolicy
    {
        internal static bool AwaitNativeOutro(bool active, float elapsed) => active && elapsed >= 0f && elapsed < 30f;
        internal static bool SkullLockPending(int lockCount, int openLocks) => lockCount > 0 && openLocks < lockCount;
        internal static bool CombatEndReleases(int lockCount, int openLocks) => !SkullLockPending(lockCount, openLocks);
    }
}
