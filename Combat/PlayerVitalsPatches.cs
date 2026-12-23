using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.Respawn))]
    internal static class CoopPlayerRespawnPatch
    {
        private static bool Prefix(NewMovement __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || plugin.PrepareCoopRespawn(__instance);
        }

        private static void Postfix(NewMovement __instance)
        {
            BloodlinkPlugin.Instance?.FinishCoopRespawn(__instance);
        }
    }

    // Intercept before StatsManager.Restart stops arena music or reloads a scene
    // without a checkpoint. A co-op recovery must never reset the other player.
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.RestartCheckpoint))]
    internal static class CoopCheckpointButtonPatch
    {
        private static bool Prefix(OptionsManager __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.ApplyingNativePartyReset) return true;
            __instance.UnPause();
            plugin.RequestMenuRestart(false);
            return false;
        }
    }

    [HarmonyPatch(typeof(StatsManager), nameof(StatsManager.Restart))]
    internal static class CoopNativeRestartAuthorityPatch
    {
        private static bool Prefix()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.ApplyingNativePartyReset) return true;
            plugin.InterceptNativeCheckpointRespawn();
            return false;
        }
    }

    [HarmonyPatch(typeof(CheckPoint), nameof(CheckPoint.OnRespawn))]
    internal static class CoopCheckpointRespawnPatch
    {
        private static bool Prefix()
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.InterceptNativeCheckpointRespawn();
        }
    }

    [HarmonyPatch(typeof(NewMovement), "GetHurt")]
    internal static class PlayerDamageAuthorityPatch
    {
        private static bool Prefix(NewMovement __instance, int damage, bool invincible, float scoreLossMultiplier, bool explosion,
            float hardDamageMultiplier, bool ignoreInvincibility)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.InterceptLocalPlayerDamage(__instance, damage, invincible, scoreLossMultiplier, explosion,
                hardDamageMultiplier, ignoreInvincibility);
        }

        private static void Postfix(NewMovement __instance)
        {
            BloodlinkPlugin.Instance?.OnLocalPlayerVitalsChanged(__instance);
        }
    }

    [HarmonyPatch(typeof(NewMovement), "GetHealth")]
    internal static class PlayerHealAuthorityPatch
    {
        private static bool Prefix(NewMovement __instance, int health, bool silent, bool fromExplosion)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.InterceptLocalPlayerHeal(__instance, health, silent, fromExplosion);
        }

        private static void Postfix(NewMovement __instance)
        {
            BloodlinkPlugin.Instance?.OnLocalPlayerVitalsChanged(__instance);
        }
    }

    [HarmonyPatch(typeof(NewMovement), "SuperCharge")]
    internal static class PlayerSuperChargeAuthorityPatch
    {
        private static bool Prefix(NewMovement __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.InterceptLocalPlayerSuperCharge(__instance);
        }

        private static void Postfix(NewMovement __instance)
        {
            BloodlinkPlugin.Instance?.OnLocalPlayerVitalsChanged(__instance);
        }
    }
}
