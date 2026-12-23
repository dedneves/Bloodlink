using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Match ActivateNextWave authority for health-triggered boss phases. Clients
    // run the authored transition only on a host commit, never from local health.
    [HarmonyPatch(typeof(ActivateNextWaveHP), "Update")]
    internal static class HealthWaveAuthorityPatch
    {
        private static bool Prefix(ActivateNextWaveHP __instance, out bool __state)
        {
            __state = __instance.activated;
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost ||
                LevelProgressionCoordinator.PermittedHealthWave == __instance;
        }
        private static void Postfix(ActivateNextWaveHP __instance, bool __state) =>
            LevelProgressionCoordinator.HealthWaveCompleted(__instance, __state);
    }
}
