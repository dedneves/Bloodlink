namespace ULTRAKILL.Bloodlink.Levels
{
    // A guest's door waits for players standing in it before it closes. That is
    // for doors that close because somebody walked away. A forced close, or the
    // close of a door the level itself leaves open, is an event (4-4 raises its
    // exit building this way) and happens with players around.
    internal static class DoorClosePolicy
    {
        internal static bool MayWait(bool closes, bool force, bool startOpen) => closes && !force && !startOpen;
    }
}
