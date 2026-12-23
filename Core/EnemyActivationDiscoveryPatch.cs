using HarmonyLib;
using ULTRAKILL.Bloodlink.Enemies;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [HarmonyPatch(typeof(EnemyIdentifier), "OnEnable")]
        private static class EnemyActivationDiscoveryPatch
        {
            private static void Postfix(EnemyIdentifier __instance)
            {
                var plugin = Instance;
                if (plugin != null && plugin.IsConnected) plugin.enemySync.NoteEnemyActivation(__instance);
            }
        }
    }
}
