using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal static class EnemyDeathAuthority
    {
        internal static bool CanApply(EnemyIdentifier enemy)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost || EnemySyncRegistry.CanApplyAuthoritativeDeathFor(enemy);
        }
    }
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.InstaKill))]
    internal static class ReplicaInstantDeathPatch
    {
        private static bool Prefix(EnemyIdentifier __instance) => EnemyDeathAuthority.CanApply(__instance);
    }
    [HarmonyPatch(typeof(global::Enemy), nameof(global::Enemy.GoLimp), new[] { typeof(bool) })]
    internal static class ReplicaLimpAuthorityPatch
    {
        private static bool Prefix(global::Enemy __instance) =>
            EnemyDeathAuthority.CanApply(__instance.GetComponent<EnemyIdentifier>());
    }
    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.ProcessDeath))]
    internal static class ReplicaDeathCommitPatch
    {
        private static bool Prefix(EnemyIdentifier __instance, out bool __state)
        {
            var plugin = BloodlinkPlugin.Instance;
            var session = plugin != null && plugin.IsConnected;
            __state = __instance != null && EnemyDeathPolicy.IsRepeat(session, __instance.dead, __instance.enemyType == EnemyType.MaliciousFace);
            if (!session) return true;
            if (!__state && __instance != null && plugin != null && plugin.IsHost)
                WaveIntegrityVerifier.Observe(__instance.GetComponentInParent<ActivateNextWave>());
            return !__state && EnemyDeathAuthority.CanApply(__instance);
        }
        private static void Postfix(EnemyIdentifier __instance, bool __state)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (__state || __instance == null || !__instance.dead || plugin == null || !plugin.IsConnected || !plugin.IsHost) return;
            WaveIntegrityVerifier.RecordDeath(__instance);
            plugin.NotifyHostEnemyDeath(__instance);
        }
    }
}
