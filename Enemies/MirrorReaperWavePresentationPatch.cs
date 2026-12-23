using HarmonyLib;
namespace ULTRAKILL.Bloodlink.Enemies
{
    [HarmonyPatch(typeof(MirrorReaper),nameof(MirrorReaper.SpawnGroundWave))]
    internal static class MirrorReaperWavePresentationPatch
    {
        private static void Postfix(MirrorReaper __instance)
        {
            var waves=__instance.currentGroundWaves;
            if(waves==null||waves.Count==0||__instance.groundWave==null)return;
            var wave=waves[waves.Count-1];
            if(wave!=null)FraudAttackSync.RegisterNativeEffect(__instance,wave.gameObject,__instance.groundWave.gameObject,14);
        }
    }
    [HarmonyPatch(typeof(GroundWave),nameof(GroundWave.ChangeVelocity))]
    internal static class RemoteGroundWaveParryPatch
    {
        private static bool Prefix(GroundWave __instance)
        {
            if(__instance.GetComponent<RemoteFraudAttackMarker>()==null)return true;
            FraudAttackSync.RequestWaveParry(__instance);return false;
        }
    }
}
