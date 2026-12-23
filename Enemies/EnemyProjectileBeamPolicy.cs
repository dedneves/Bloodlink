namespace ULTRAKILL.Bloodlink.Enemies
{
    // Beams that belong to a flying shot. A free beam (Providence's cross) only
    // needs its own transform, so a guest's copy runs it like the game does. A
    // beam strung between two shots needs both ends; the copy has none.
    internal static class EnemyProjectileBeamPolicy
    {
        internal static bool RunsAlone(bool usesProjectileEnds, bool hasEndPoint, bool cancelsWhenBlocked, bool diesWithEndPoint) =>
            !usesProjectileEnds && !hasEndPoint && !cancelsWhenBlocked && !diesWithEndPoint;
        // A copy follows the host's positions smoothly. A step this long is a
        // portal: sliding there would drag beam and trail across the level.
        internal static bool IsPortalStep(float distance, float speed) => distance > 6f + speed * .4f;
    }
}
