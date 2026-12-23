using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class FraudInstantiationInstructions
    {
        internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, Type nativeObjectType, MethodInfo factory, FieldInfo coroutineOwner)
        {
            var parameters = factory?.GetParameters();
            if (parameters == null || parameters.Length != 4 || !factory.IsStatic || factory.ReturnType != parameters[0].ParameterType ||
                coroutineOwner != null && !parameters[3].ParameterType.IsAssignableFrom(coroutineOwner.FieldType))
                throw new InvalidOperationException("Unsupported Fraud factory signature.");
            foreach (var instruction in instructions)
            {
                if (!(instruction.operand is MethodInfo method) || method.DeclaringType != nativeObjectType || method.Name != "Instantiate" || !method.IsGenericMethod ||
                    method.GetGenericArguments()[0] != parameters[0].ParameterType || method.GetParameters().Length != 3 ||
                    method.GetParameters()[1].ParameterType != parameters[1].ParameterType || method.GetParameters()[2].ParameterType != parameters[2].ParameterType)
                { yield return instruction; continue; }
                // Preserve the native prefab/position/rotation values already on
                // the IL stack, and append the exact source actor, not a search.
                yield return new CodeInstruction(instruction) { opcode = OpCodes.Ldarg_0, operand = null };
                if (coroutineOwner != null) yield return new CodeInstruction(OpCodes.Ldfld, coroutineOwner);
                yield return new CodeInstruction(OpCodes.Call, factory);
            }
        }
    }
}
