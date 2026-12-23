using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class RemoteLegacyTarget
    {
        internal static RemotePlayerTargetProxy Resolve(EnemyTarget target)
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin != null && plugin.IsConnected && plugin.IsHost && target != null && target.isPlayer && target.targetTransform != null
                ? RemotePlayerTargetProxy.At(target.targetTransform) : null;
        }
    }
    // Native isPlayer accessors otherwise consult the HOST's camera/ground state,
    // even when targetTransform is the remote player's proxy.
    [HarmonyPatch(typeof(EnemyTarget), "get_headTransform")]
    internal static class RemoteLegacyHeadPatch
    {
        private static bool Prefix(EnemyTarget __instance, ref Transform __result)
        {
            var proxy = RemoteLegacyTarget.Resolve(__instance);
            if (proxy == null) return true;
            __result = proxy.HeadTransform; return false;
        }
    }
    [HarmonyPatch(typeof(EnemyTarget), "get_isOnGround")]
    internal static class RemoteLegacyGroundPatch
    {
        private static bool Prefix(EnemyTarget __instance, ref bool __result)
        {
            var proxy = RemoteLegacyTarget.Resolve(__instance);
            if (proxy == null) return true;
            __result = proxy.IsGrounded; return false;
        }
    }
    [HarmonyPatch(typeof(EnemyTarget), "get_isValid")]
    internal static class RemoteLegacyValidPatch
    {
        private static bool Prefix(EnemyTarget __instance, ref bool __result)
        {
            var proxy = RemoteLegacyTarget.Resolve(__instance);
            if (proxy == null) return true;
            __result = proxy.ValidForLegacyTarget; return false;
        }
    }
    [HarmonyPatch(typeof(EnemyTarget), nameof(EnemyTarget.IsTargetTransform))]
    internal static class RemoteLegacyTransformPatch
    {
        private static bool Prefix(EnemyTarget __instance, Transform other, ref bool __result)
        {
            var proxy = RemoteLegacyTarget.Resolve(__instance);
            if (proxy == null) return true;
            __result = other != null && (other == proxy.transform || other.IsChildOf(proxy.transform)); return false;
        }
    }
}
