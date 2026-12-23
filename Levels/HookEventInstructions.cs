using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class HookEventInstructions
    {
        internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            MethodInfo invoke, MethodInfo route, MethodInfo revert, MethodInfo routeRevert, byte action)
        {
            // Include Invoke's optional string parameter in the replacement's
            // stack contract. Optional C# arguments are still real IL arguments.
            if (invoke == null || revert == null || route == null || routeRevert == null ||
                invoke.GetParameters().Length != 1 || invoke.GetParameters()[0].ParameterType != typeof(string) ||
                route.GetParameters().Length != 4 || route.GetParameters()[0].ParameterType != invoke.DeclaringType ||
                route.GetParameters()[1].ParameterType != typeof(string) || route.GetParameters()[3].ParameterType != typeof(byte) ||
                revert.GetParameters().Length != 0 || routeRevert.GetParameters().Length != 2 ||
                routeRevert.GetParameters()[0].ParameterType != revert.DeclaringType || action < 1 || action > 4)
                throw new InvalidOperationException("Unsupported native hook event signature.");
            foreach (var instruction in instructions)
            {
                bool forwards = instruction.Calls(invoke), reverses = instruction.Calls(revert);
                if (!forwards && !reverses) { yield return instruction; continue; }
                // Copy labels/exception blocks onto the first added instruction.
                // Branches targeting the original call must load the source too.
                yield return new CodeInstruction(instruction) { opcode = OpCodes.Ldarg_0, operand = null };
                if (forwards) yield return new CodeInstruction(OpCodes.Ldc_I4, (int)action);
                yield return new CodeInstruction(OpCodes.Call, forwards ? route : routeRevert);
            }
        }
    }
}
