using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(Projectile), "OnEnable")]
    internal static class ProjectileEnabledPatch
    {
        private static void Postfix(Projectile __instance) => BloodlinkPlugin.Instance?.TrackEnemyProjectile(__instance, true);
    }
    [HarmonyPatch(typeof(Projectile), "OnDisable")]
    internal static class ProjectileDisabledPatch
    {
        private static void Prefix(Projectile __instance) => BloodlinkPlugin.Instance?.TrackEnemyProjectile(__instance, false);
    }
    [HarmonyPatch(typeof(Projectile), "OnDestroy")]
    internal static class ProjectileDestroyedPatch
    {
        private static void Prefix(Projectile __instance) => BloodlinkPlugin.Instance?.TrackEnemyProjectile(__instance, false);
    }
}
