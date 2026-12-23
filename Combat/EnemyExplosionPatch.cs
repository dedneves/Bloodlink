using System;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(Explosion), "Start")]
    internal static class EnemyExplosionPatch
    {
        private static void Prefix(Explosion __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || __instance == null) return;

            if (plugin.IsHost)
            {
                // The charged Sisyphus blast is authored as a non-enemy explosion,
                // which the enemy explosion relay skips. Mark it as enemy so remote
                // players take the same reliable blast damage as the host player.
                if (!__instance.enemy && IsSisyphusCharged(__instance)) __instance.enemy = true;
                return;
            }

            if (!__instance.enemy) return;

            // Enemy explosions on clients are replicas. The host applies health changes and
            // sends the reliable visual event; allow the local launch response, but prevent
            // this duplicate scene copy from applying health before the host event arrives.
            __instance.harmless = true;
            __instance.damage = 0;
            __instance.playerDamageOverride = 0;
        }

        private static bool IsSisyphusCharged(Explosion explosion)
        {
            for (var current = explosion.transform; current != null; current = current.parent)
                if (current.name.StartsWith("Explosion Sisyphus Prime Charged", StringComparison.Ordinal)) return true;
            return false;
        }

        private static void Postfix(Explosion __instance)
        {
            BloodlinkPlugin.Instance?.NotifyEnemyExplosion(__instance);
        }
    }
}
