using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    [DefaultExecutionOrder(2000)]
    internal sealed class PrimeNativeSpawnCapture : MonoBehaviour
    {
        internal MonoBehaviour Owner;
        internal byte Kind;
        private void LateUpdate()
        {
            if (Owner != null)
            {
                if (Kind == 14)
                {
                    var line = GetComponentInChildren<LineRenderer>(true);
                    if (line != null && line.positionCount >= 2)
                    {
                        var start = line.GetPosition(0); var end = line.GetPosition(line.positionCount - 1);
                        if (!line.useWorldSpace) { start = line.transform.TransformPoint(start); end = line.transform.TransformPoint(end); }
                        PrimeAttackEffectSync.Publish(Owner, Kind, 0, end, start);
                    }
                }
                else PrimeAttackEffectSync.Publish(Owner, Kind, 0, transform.position, transform.rotation.eulerAngles);
            }
            enabled = false;
            Destroy(this);
        }
        internal static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation, MonoBehaviour actor)
        {
            var instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
            var plugin = BloodlinkPlugin.Instance; var minos = actor as MinosPrime; var sisyphus = actor as SisyphusPrime;
            if (plugin == null || !plugin.IsConnected || !plugin.IsHost || plugin.Network.Players.Count <= 1 || (minos == null && sisyphus == null)) return instance;
            var trail = minos != null ? minos.attackTrail : sisyphus.attackTrail;
            var rubble = minos != null ? minos.bigRubble : sisyphus.bigRubble;
            byte kind = prefab == trail ? (byte)14 : prefab == rubble ? (byte)15 : (byte)0;
            if (kind != 0)
            {
                var capture = instance.AddComponent<PrimeNativeSpawnCapture>(); capture.Owner = actor; capture.Kind = kind;
            }
            return instance;
        }
    }

    [HarmonyPatch]
    internal static class PrimeImpactSpawnPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(MinosPrime), "AirRaycastAttack");
            yield return AccessTools.Method(typeof(SisyphusPrime), "DropAttackActivate");
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            FraudInstantiationInstructions.Rewrite(instructions, typeof(UnityEngine.Object),
                AccessTools.Method(typeof(PrimeNativeSpawnCapture), nameof(PrimeNativeSpawnCapture.Instantiate)), null);
    }
}
