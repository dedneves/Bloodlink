namespace ULTRAKILL.Bloodlink.Levels
{
    // The channel switch is allowed to progress locally only after THIS player
    // has used the original TV. A leader must not consume a follower's entrance.
    internal sealed class FraudTvRoutePolicy
    {
        internal bool PassedOriginal { get; private set; }
        internal bool WantsAlternative { get; private set; }
        internal bool UseAlternative => PassedOriginal && WantsAlternative;
        internal FraudTvRoutePolicy(bool alreadyAlternative)
        { PassedOriginal = WantsAlternative = alreadyAlternative; }
        internal void Request(bool alternative, bool active)
        {
            // Retirement alone never removes the last route. A channel changes
            // only when the authored event also selects its replacement.
            if (active) WantsAlternative = alternative;
        }
        internal void CrossOriginal() { PassedOriginal = true; }
    }
}
