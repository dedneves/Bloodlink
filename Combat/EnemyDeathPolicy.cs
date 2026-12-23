namespace ULTRAKILL.Bloodlink.Combat
{
    // EnemyIdentifier.ProcessDeath runs a death once: events, kill count, wave.
    // Every enemy sets "dead" inside it, so "already dead" means a repeat -
    // except the Malicious Face. Its body marks the identity dead first and
    // DeliverDamage calls ProcessDeath right after. Refusing that call lost its
    // onDeath events (in 4-4 they raise the exit) and its kill.
    // In 1-3 and 2-3 a room only unlocks after that kill, also for one player with
    // no lobby at all: without a session the game's own deaths are left alone.
    internal static class EnemyDeathPolicy
    {
        internal static bool IsRepeat(bool session, bool dead, bool bodyMarksIdentityFirst) => session && dead && !bodyMarksIdentityFirst;
    }
}
