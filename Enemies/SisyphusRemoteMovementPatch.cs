using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    [HarmonyPatch(typeof(SisyphusPrime), "CustomPhysics")]
    internal static class SisyphusRemoteMovementPatch
    {
        private static bool IsSliding(NewMovement local, SisyphusPrime boss)
        {
            var remote = RemoteLegacyTarget.Resolve(boss.eid.target);
            return remote != null ? remote.IsSliding : local != null && local.sliding;
        }

        private static Vector3 PlayerVelocity(Rigidbody local, SisyphusPrime boss)
        {
            var remote = RemoteLegacyTarget.Resolve(boss.eid.target);
            return remote != null ? remote.Velocity : local != null ? local.velocity : Vector3.zero;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var sliding = AccessTools.Field(typeof(NewMovement), nameof(NewMovement.sliding));
            var body = AccessTools.Field(typeof(NewMovement), nameof(NewMovement.rb));
            var velocity = AccessTools.PropertyGetter(typeof(Rigidbody), nameof(Rigidbody.velocity));
            var readSlide = AccessTools.Method(typeof(SisyphusRemoteMovementPatch), nameof(IsSliding));
            var readSpeed = AccessTools.Method(typeof(SisyphusRemoteMovementPatch), nameof(PlayerVelocity));
            bool playerBody = false;
            foreach (var instruction in instructions)
            {
                if (instruction.LoadsField(sliding) || (playerBody && instruction.Calls(velocity)))
                {
                    var method = instruction.LoadsField(sliding) ? readSlide : readSpeed;
                    yield return new CodeInstruction(instruction) { opcode = OpCodes.Ldarg_0, operand = null };
                    yield return new CodeInstruction(OpCodes.Call, method);
                }
                else yield return instruction;
                playerBody = instruction.LoadsField(body);
            }
        }
    }
}
