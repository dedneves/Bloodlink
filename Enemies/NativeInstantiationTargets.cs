using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
namespace ULTRAKILL.Bloodlink.Enemies
{
    // Metadata-only scan at Harmony setup. No ILGenerator (Harmony's old
    // mscorlib signature is not callable from this netstandard target).
    internal static class NativeInstantiationTargets
    {
        private static readonly Dictionary<short, OpCode> codes = Build();
        private static Dictionary<short, OpCode> Build()
        {
            var result = new Dictionary<short, OpCode>();
            foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Static | BindingFlags.Public))
                if (field.GetValue(null) is OpCode code) result[code.Value] = code;
            return result;
        }
        internal static IEnumerable<MethodInfo> Calls(MethodBase method, Type nativeType)
        {
            var bytes = method.GetMethodBody()?.GetILAsByteArray(); if (bytes == null) yield break;
            for (int offset = 0; offset < bytes.Length;)
            {
                short value = bytes[offset++];
                if (value == 0xfe) { if (offset >= bytes.Length) throw new InvalidOperationException("Incomplete native IL opcode."); value = unchecked((short)(0xfe00 | bytes[offset++])); }
                if (!codes.TryGetValue(value, out var code)) throw new InvalidOperationException("Unknown native IL opcode.");
                int size;
                switch (code.OperandType)
                {
                    case OperandType.InlineNone: size = 0; break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: size = 1; break;
                    case OperandType.InlineVar: size = 2; break;
                    case OperandType.InlineI8: case OperandType.InlineR: size = 8; break;
                    case OperandType.InlineSwitch:
                        if (offset + 4 > bytes.Length) throw new InvalidOperationException("Incomplete native switch.");
                        int count = BitConverter.ToInt32(bytes, offset);
                        if (count < 0 || count > (bytes.Length - offset - 4) / 4) throw new InvalidOperationException("Invalid native switch.");
                        size = 4 + count * 4; break;
                    default: size = 4; break;
                }
                if (offset + size > bytes.Length) throw new InvalidOperationException("Incomplete native IL operand.");
                if ((code == OpCodes.Call || code == OpCodes.Callvirt) && code.OperandType == OperandType.InlineMethod)
                {
                    var target = method.Module.ResolveMethod(BitConverter.ToInt32(bytes, offset), method.DeclaringType?.GetGenericArguments(),
                        method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes) as MethodInfo;
                    if (target != null && target.DeclaringType == nativeType && target.Name == "Instantiate" && target.IsGenericMethod) yield return target;
                }
                offset += size;
            }
        }
    }
}
