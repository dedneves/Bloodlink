using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Levels
{
    [HarmonyPatch(typeof(OnCameraVisible), "Update")]
    internal static class CoopViewSurfacePatch
    {
        private static void Postfix(OnCameraVisible __instance)
        {
            var plugin=BloodlinkPlugin.Instance;
            if(plugin==null||!plugin.IsConnected||plugin.Network.Players.Count<=1||__instance==null||
                __instance.gameObject.activeSelf||!LocalViewCulling.PreserveSurface(__instance))return;
            // Native Revert may stop the screen audio normally, but retiring a
            // verified cosmetic surface must not remove a co-op return passage.
            // Mixed progression graphs are deliberately excluded by the classifier.
            __instance.gameObject.SetActive(true);
        }
    }
}
