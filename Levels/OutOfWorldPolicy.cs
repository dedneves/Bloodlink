namespace ULTRAKILL.Bloodlink.Levels
{
    // Something that left the level keeps falling for as long as the level is open,
    // hundreds of kilometres in one recorded match, and costs simulation the whole
    // time. The game ends an enemy at terminal velocity, but only while its own fall
    // state is set. Nothing 2 km under the lowest player, still falling at that
    // speed, comes back.
    internal static class OutOfWorldPolicy
    {
        internal const float TerminalSpeed = -500f, Depth = 2000f;
        internal static bool Lost(float height, float speed, float lowestPlayer) =>
            !float.IsNaN(height) && !float.IsNaN(speed) && !float.IsNaN(lowestPlayer) && !float.IsInfinity(lowestPlayer) &&
            speed < TerminalSpeed && height < lowestPlayer - Depth;
    }
}
