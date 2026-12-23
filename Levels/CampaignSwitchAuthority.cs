using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    [HarmonyPatch(typeof(LimboSwitch), nameof(LimboSwitch.Pressed))]
    internal static class CampaignSwitchAuthority
    {
        private static LimboSwitch applying;

        private static bool Prefix(LimboSwitch __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || plugin.IsHost ||
                applying == __instance || !NativeMechanismCoordinator.Eligible(__instance);
        }

        private static void Postfix(LimboSwitch __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin != null && plugin.IsConnected && plugin.IsHost && __instance.beenPressed)
                plugin.NativeMechanisms.PublishCampaignSwitch(__instance);
        }

        internal static bool Apply(LimboSwitch button)
        {
            // Start prepares the renderer before the native animation and audio.
            if (!button.isActiveAndEnabled || button.mr == null || button.GetComponent<UnityEngine.AudioSource>() == null) return false;
            var previous = applying;
            applying = button;
            try { button.Pressed(); }
            finally { applying = previous; }
            return button.beenPressed;
        }
    }

    internal sealed partial class NativeMechanismCoordinator
    {
        internal void PublishCampaignSwitch(LimboSwitch button)
        {
            var network = Plugin?.Network;
            if (network == null || !network.IsHost) return;
            var entry = Get(button, Networking.MechanismKind.CampaignSwitch);
            if (entry != null && entry.Last?.Flags != 1)
                Publish(entry, Capture(entry), network);
        }
    }
}
