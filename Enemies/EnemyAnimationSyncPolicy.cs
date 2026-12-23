using System;
using System.Text;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class EnemyAnimationSyncPolicy
    {
        internal static ulong ComponentKey(string relativePath, int componentIndex)
        {
            string path = (relativePath ?? "") + "@Animator:" + componentIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                foreach (byte value in Encoding.UTF8.GetBytes(path)) { hash ^= value; hash *= 1099511628211UL; }
                return hash <= 1 ? hash + 2 : hash;
            }
        }
        internal static float DeathPlaybackSpeed(float nativeSpeed) =>
            float.IsNaN(nativeSpeed) || float.IsInfinity(nativeSpeed) || nativeSpeed <= 0 ? 1f : Math.Min(16f, nativeSpeed);

        internal static bool DeathAnimatorEnabled(bool originalEnabled, bool hasReplicatedState, bool replicatedEnabled) =>
            hasReplicatedState ? replicatedEnabled : originalEnabled;

        internal static bool SynchronizeDeathAnimator(bool snapshotDead, bool specialDeath, bool chestExploding) =>
            snapshotDead && (specialDeath || chestExploding);

        internal static int CandidateScore(bool activeInHierarchy, bool visibleGeometry, bool nativePrimary, bool enabled)
            => (activeInHierarchy ? 8 : 0) + (activeInHierarchy && visibleGeometry ? 4 : 0) + (nativePrimary ? 2 : 0) + (enabled ? 1 : 0);

        internal static float SampleTime(float time, bool loop)
        {
            if (float.IsNaN(time) || float.IsInfinity(time)) return 0f;
            if (!loop) return Math.Max(0f, Math.Min(1f, time));
            return time - (float)Math.Floor(time);
        }

        internal static float Difference(float current, float target, bool loop)
        {
            float difference = Math.Abs(SampleTime(current, loop) - SampleTime(target, loop));
            return loop ? Math.Min(difference, 1f - difference) : difference;
        }

        internal static float PlaybackSpeed(float animatorSpeed, float hostTimeScale)
        {
            if (float.IsNaN(animatorSpeed) || float.IsInfinity(animatorSpeed)) animatorSpeed = 1f;
            if (float.IsNaN(hostTimeScale) || float.IsInfinity(hostTimeScale)) hostTimeScale = 1f;
            return Math.Max(0f, Math.Min(16f, animatorSpeed * Math.Max(0f, hostTimeScale)));
        }
    }
}
