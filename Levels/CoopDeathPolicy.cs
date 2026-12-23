namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class CoopDeathPolicy
    {
        internal const int Normal = 0;
        internal const int Chess = 1;
        internal const int Chaos = 2;

        internal static bool AllowsManualRespawn(int mode) => mode == Chess || mode == Chaos;

        internal static bool MustWaitForCheckpoint(int mode, bool localIsDead, bool authoritativeIsDead, bool checkpointCommitPending)
            => mode == Normal && localIsDead && !authoritativeIsDead && checkpointCommitPending;

        internal static bool CanTeamWipe(int mode, int connectedCount, int aliveCount,
            bool allSnapshotsFresh, bool transitioning)
        {
            return mode == Normal && connectedCount > 0 && aliveCount == 0 &&
                allSnapshotsFresh && !transitioning;
        }
    }
}
