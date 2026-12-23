using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class LegacyEnemyTargetSelection
    {
        private static uint targetChoice;

        public static void ReplaceWithRemoteTarget(ref EnemyTarget current)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (current == null || plugin == null || !plugin.IsConnected || !plugin.IsHost) return;

            // TrackPlayerIfAllowed calls the already-patched TrackPlayer. Do not
            // choose a second target in its postfix or bounce between players.
            var existing = RemoteLegacyTarget.Resolve(current);
            if (existing != null && existing.ValidForLegacyTarget) return;
            var local = MonoSingleton<NewMovement>.Instance;
            unchecked { targetChoice++; }
            if (local != null && !local.dead && (targetChoice & 1) != 0) return;
            RemotePlayerTargetProxy proxy;
            if (!RemotePlayerTargetProxy.TryGetNextLegacyTarget(out proxy) || proxy == null) return;

            current = proxy.LegacyTarget;
        }
    }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.UpdateTarget))]
    internal static class KeepLivingEnemyTargetPatch
    {
        private static void Prefix(EnemyIdentifier __instance, out EnemyTarget __state) => __state = __instance.target;

        private static void Postfix(EnemyIdentifier __instance, EnemyTarget __state)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost || !plugin.IsConnected || __instance.dead) return;
            // Native UpdateTarget calls TrackPlayer repeatedly. Preserve a live
            // assigned teammate unless the game chose a non-player target.
            var next = __instance.target;
            if (next == null || !next.isPlayer) return;
            var previous = RemoteLegacyTarget.Resolve(__state);
            if (previous != null && previous.ValidForLegacyTarget)
                __instance.target = previous.LegacyTarget;
        }
    }

    [HarmonyPatch(typeof(EnemyTarget), "TrackPlayerIfAllowed")]
    internal static class TrackPlayerIfAllowedPatch
    {
        private static void Postfix(ref EnemyTarget __result)
        {
            LegacyEnemyTargetSelection.ReplaceWithRemoteTarget(ref __result);
        }
    }

    [HarmonyPatch(typeof(EnemyTarget), "TrackPlayer")]
    internal static class TrackPlayerPatch
    {
        private static void Postfix(ref EnemyTarget __result)
        {
            LegacyEnemyTargetSelection.ReplaceWithRemoteTarget(ref __result);
        }
    }

    [HarmonyPatch(typeof(EnemyTarget), "GetVelocity")]
    internal static class EnemyTargetVelocityPatch
    {
        private static bool Prefix(EnemyTarget __instance, ref Vector3 __result)
        {
            if (__instance == null || !__instance.isPlayer || __instance.targetTransform == null) return true;
            var proxy = RemotePlayerTargetProxy.At(__instance.targetTransform);
            if (proxy == null) return true;
            __result = proxy.Velocity;
            return false;
        }
    }

    // The game's formula, with the teammate's ground state instead of the host's.
    [HarmonyPatch(typeof(EnemyTarget), nameof(EnemyTarget.PredictTargetPosition))]
    internal static class EnemyTargetPredictionPatch
    {
        private static bool Prefix(EnemyTarget __instance, float time, bool includeGravity, bool assumeGroundMovement, ref Vector3 __result)
        {
            var proxy = RemoteLegacyTarget.Resolve(__instance);
            if (proxy == null) return true;
            var travel = proxy.Velocity * time;
            if (includeGravity && !proxy.IsGrounded) travel += .5f * Physics.gravity * (time * time);
            var origin = proxy.Position;
            __result = !assumeGroundMovement && Physics.Raycast(origin, travel, out var hit, travel.magnitude, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)
                ? hit.point : origin + travel;
            return false;
        }
    }

}
