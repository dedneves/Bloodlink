using HarmonyLib;
namespace ULTRAKILL.Bloodlink.Enemies
{
    [HarmonyPatch(typeof(MaliciousFace),"ChargeBeam")]
    internal static class MaliciousFaceChargePresentationPatch
    {
        private static void Postfix(MaliciousFace __instance)
            =>FraudAttackSync.RegisterFaceEffect(__instance,__instance.currentCE,__instance.chargeEffect);
    }
    [HarmonyPatch(typeof(MaliciousFace),nameof(MaliciousFace.Enrage))]
    internal static class MaliciousFaceEnragePresentationPatch
    {
        private static void Postfix(MaliciousFace __instance)
            =>FraudAttackSync.RegisterFaceEffect(__instance,__instance.currentEnrageEffect,__instance.enrageEffect);
    }
}
