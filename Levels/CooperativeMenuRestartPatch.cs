using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Explicit menu actions restart the PARTY. The death-screen R interceptor
    // remains separate and cannot grant a personal respawn in normal mode.
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.RestartMission))]
    internal static class CooperativeMissionMenuRestartPatch
    {
        private static bool Prefix()
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected) return true;
            p.RequestMenuRestart(true);
            return false;
        }
    }
}
