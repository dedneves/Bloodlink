using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class WickedAuthority
    {
        internal static bool IsReplica(Wicked actor)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin != null && plugin.IsConnected && !plugin.IsHost && actor != null && actor.GetComponent<EnemyReplicaAuthority>() != null;
        }
    }
    // Disabled MonoBehaviours can still receive physics callbacks. Native
    // Wicked.GetHit also runs its own NavMesh warp and must stay host-owned.
    [HarmonyPatch(typeof(Wicked), "OnCollisionEnter")]
    internal static class WickedReplicaCollisionPatch
    { private static bool Prefix(Wicked __instance) => !WickedAuthority.IsReplica(__instance); }
    [HarmonyPatch(typeof(Wicked), nameof(Wicked.GetHit))]
    internal static class WickedReplicaHitPatch
    { private static bool Prefix(Wicked __instance) => !WickedAuthority.IsReplica(__instance); }
    [HarmonyPatch(typeof(Wicked), "Update")]
    internal static class WickedRemoteTargetPatch
    {
        private static void Prefix(Wicked __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !plugin.IsHost) return;
            var movement = MonoSingleton<NewMovement>.Instance;
            if (movement != null && !movement.dead) { __instance.player = movement.gameObject; return; }
            var current = __instance.player != null ? __instance.player.GetComponent<RemotePlayerTargetProxy>() : null;
            if (current != null && current.ValidForLegacyTarget) return;
            if (RemotePlayerTargetProxy.TryGetNextLegacyTarget(out var next)) __instance.player = next.gameObject;
        }
    }
}
