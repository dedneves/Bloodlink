using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Native tracking/timers stay on the host. Only its replicated live column
    // can hit this client's player, once per authored spell instance.
    internal sealed class RemoteInsigniaDamage : MonoBehaviour
    {
        internal VirtueInsignia Spell;
        internal int Damage;
        private bool hit;
        internal void Touch(Collider other)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (hit || plugin == null || !plugin.IsConnected || plugin.IsHost ||
                SceneLoadPatch.BlocksSharedWorldSimulation || Time.timeScale <= 0 ||
                Spell == null || Spell.explosion == null || !Spell.explosion.activeInHierarchy ||
                other == null || !other.gameObject.CompareTag("Player")) return;
            var player = MonoSingleton<NewMovement>.Instance;
            if (player == null || player.dead || other.GetComponentInParent<NewMovement>() != player) return;
            hit = true;
            player.LaunchFromPoint(player.transform.position, 200f, 5f);
            player.GetHurt(Damage, true);
        }
    }

    [HarmonyPatch(typeof(VirtueInsignia), "Start")]
    internal static class InsigniaRegistrationPatch
    {
        private static void Postfix(VirtueInsignia __instance) => FraudAttackSync.RegisterInsignia(__instance);
    }

    [HarmonyPatch(typeof(Drone), "Start")]
    internal static class DroneAttackAssetPrewarmPatch
    {
        private static void Postfix(Drone __instance) => FraudAttackSync.PrewarmDrone(__instance);
    }

    [HarmonyPatch(typeof(EnemyIdentifier), "OnEnable")]
    internal static class StreamedDroneAttackPrewarmPatch
    {
        private static void Postfix(EnemyIdentifier __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin != null && plugin.IsConnected && !plugin.IsHost)
                FraudAttackSync.PrewarmDrone(__instance.GetComponent<Drone>());
        }
    }

    [HarmonyPatch(typeof(VirtueInsignia), "OnTriggerEnter")]
    internal static class InsigniaRemoteDamagePatch
    {
        private static bool Prefix(VirtueInsignia __instance, Collider other)
        {
            var remote = __instance.GetComponent<RemoteInsigniaDamage>();
            if (remote == null) return true;
            remote.Touch(other);
            return false;
        }
    }
}
