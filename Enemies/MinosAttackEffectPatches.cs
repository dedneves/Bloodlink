using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Native hit volumes/projectiles remain under their existing authority.
    // These messages reproduce only effects skipped with client AI/events.
    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.SnakeSwingStart))]
    internal static class MinosSnakeEffectPatch
    {
        private static void Postfix(MinosPrime __instance, int limb) =>
            PrimeAttackEffectSync.Publish(__instance, 2, limb, default, __instance.playerPos);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.UppercutActivate))]
    internal static class MinosUppercutEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 13);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.DamageStop))]
    internal static class MinosSnakeStopEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 3);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.ProjectileCharge))]
    internal static class MinosProjectileChargeEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 4);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.ProjectileShoot))]
    internal static class MinosProjectileShootEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 5);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.Teleport))]
    internal static class MinosTeleportEffectPatch
    {
        private static void Prefix(MinosPrime __instance, out Vector3 __state) => __state = __instance.transform.position;
        private static void Postfix(MinosPrime __instance, Vector3 __state) =>
            PrimeAttackEffectSync.Publish(__instance, 6, 0, __instance.transform.position, __state);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.Parryable))]
    internal static class MinosParryFlashEffectPatch
    {
        private static void Postfix(MinosPrime __instance)
        {
            // Same condition as the native method.
            if (__instance.difficulty < 3 || !__instance.enraged)
                PrimeAttackEffectSync.Publish(__instance, 9, 0,
                    __instance.head != null ? __instance.head.position : __instance.transform.position);
        }
    }

    [HarmonyPatch(typeof(MinosPrime), "WarningFlash")]
    internal static class MinosWarningFlashEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 10, 0,
            __instance.head != null ? __instance.head.position : __instance.transform.position);
    }

    [HarmonyPatch(typeof(MinosPrime), nameof(MinosPrime.Rubble))]
    internal static class MinosRubbleEffectPatch
    {
        private static void Postfix(MinosPrime __instance) => PrimeAttackEffectSync.Publish(__instance, 11, 0,
            __instance.transform.position + __instance.transform.forward, __instance.transform.forward);
    }
}
