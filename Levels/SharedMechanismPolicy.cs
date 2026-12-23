namespace ULTRAKILL.Bloodlink.Levels
{
    // A host that has no remote participant must keep native single-player
    // activation behaviour. Once a client is present, the host drives shared
    // activators from authoritative snapshots instead.
    internal static class SharedMechanismPolicy
    {
        internal static bool KeepNativeAuthority(bool isHost, bool connected, int playerCount)
        {
            if (!connected) return true;
            return isHost && playerCount <= 1;
        }
    }

    // Every participant has the room list the game would have for them alone: a
    // room stays theirs until they pass a door that unloads it. The party keeps
    // the union of those lists. Someone who was warped ahead never passes that
    // door, so an unreleased room counts only while they can reach or see it:
    // near its geometry, near the far end of a portal that leads into it, or
    // shortly after either.
    //
    // Fraud rooms used to stay loaded forever as soon as they held a portal end.
    // In 8-1 that kept both halves of the level (20 000 objects, every light and
    // rigidbody in them) running until the end of the session.
    internal static class RoomStreamingPolicy
    {
        internal const float HoldRange = 40f, PortalRange = 60f, LingerSeconds = 20f;

        internal static bool Holds(bool released, bool inRange, float now, float lastInRange)
        {
            return !released && (inRange || now - lastInRange < LingerSeconds);
        }

        internal static bool KeepActive(bool heldBySomeone, bool physicallyOccupied, bool showsPassageInUse)
        {
            return heldBySomeone || physicallyOccupied || showsPassageInUse;
        }

        // A room this session unloaded comes back for a player whose own list
        // still has it. A room the level itself turned off never does.
        internal static bool MayReload(bool unloadedHere, bool heldInRange)
        {
            return unloadedHere && heldInRange;
        }

        // Loaded for a teammate only: the original game would have it off for
        // this player. Every reason to see it has to be gone for a while first.
        internal const float HideAfterSeconds = 3f;
        internal static bool MayHide(float quietSeconds) => quietSeconds >= HideAfterSeconds;
        internal static bool Shows(bool released, bool measured, bool cameraInside, bool doorOpen, bool passageNear, bool watchingSomebodyElse)
        {
            return !released || !measured || cameraInside || doorOpen || passageNear || watchingSomebodyElse;
        }
    }
}
