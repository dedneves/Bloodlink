namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class EnemyStateOrderPolicy
    {
        internal static bool CanReplayImpact(bool impactDead, bool hostDead) => !impactDead || hostDead;
        internal static bool NeedsDeathCompletion(bool hostDead, bool identityDead, bool hasBody, bool bodyLimp) =>
            hostDead && (!identityDead || (hasBody && !bodyLimp));
        internal static bool DamageOverridesSnapshot(uint snapshotFrame, uint damageFrame) =>
            unchecked((int)(snapshotFrame - damageFrame)) <= 0;
        internal static bool IsDead(uint snapshotFrame, bool snapshotDead, bool hasDamage, uint damageFrame, bool damageDead) =>
            hasDamage && DamageOverridesSnapshot(snapshotFrame, damageFrame) ? damageDead : snapshotDead;

        /// <summary>
        /// How many enemies the host samples on this frame. Every enemy still
        /// goes out once per interval; sampling all of them on the same frame
        /// made one frame in three pay for the whole arena.
        /// </summary>
        internal static int CaptureSlice(int total, int remaining, float deltaTime, float interval, int datagram)
        {
            if (remaining <= 0 || total <= 0) return 0;
            if (!(deltaTime > 0f) || !(interval > 0f)) return remaining;
            // Half the interval: the cycle always ends before the next is due.
            float share = total * deltaTime / (interval * .5f);
            if (share >= remaining) return remaining;
            int count = (int)share + 1;
            if (datagram > 1 && count % datagram != 0) count += datagram - count % datagram;
            return count < remaining ? count : remaining;
        }
    }
}
