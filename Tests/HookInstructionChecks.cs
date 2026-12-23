using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Levels;

internal static class HookInstructionChecks
{
    public sealed class Source { public int LastAction, Reverts; public string Name; }
    public sealed class Event
    {
        public int NativeInvokes, NativeReverts;
        public void Invoke(string name = "") { NativeInvokes++; }
        public void Revert() { NativeReverts++; }
    }
    public static void Route(Event evt, string name, Source point, byte action) { point.Name = name; point.LastAction = action; }
    public static void Reverse(Event evt, Source point) { point.Reverts++; }
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static MethodInfo Method(Type type, string name) => type.GetMethod(name, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);
    private static CodeInstruction[] Rewrite(IEnumerable<CodeInstruction> input, byte action) =>
        HookEventInstructions.Rewrite(input, Method(typeof(Event), "Invoke"), Method(typeof(HookInstructionChecks), "Route"),
            Method(typeof(Event), "Revert"), Method(typeof(HookInstructionChecks), "Reverse"), action).ToArray();
    private static Action<Source, Event> Compile(DynamicMethod method, IEnumerable<CodeInstruction> instructions)
    {
        var il = method.GetILGenerator();
        foreach (var code in instructions)
        {
            foreach (var label in code.labels) il.MarkLabel(label);
            if (code.operand == null) il.Emit(code.opcode);
            else if (code.operand is string text) il.Emit(code.opcode, text);
            else if (code.operand is MethodInfo called) il.Emit(code.opcode, called);
            else if (code.operand is int number) il.Emit(code.opcode, number);
            else if (code.operand is Label label) il.Emit(code.opcode, label);
            else throw new Exception("Unhandled operand in test emitter.");
        }
        return (Action<Source, Event>)method.CreateDelegate(typeof(Action<Source, Event>));
    }
    private static void Main()
    {
        for (byte action = 1; action <= 4; action++)
        {
            var method = new DynamicMethod("HookEvent" + action, typeof(void), new[] { typeof(Source), typeof(Event) }, typeof(HookInstructionChecks).Module, true);
            var notNull = method.GetILGenerator().DefineLabel();
            var name = new CodeInstruction(OpCodes.Ldstr, "native optional argument"); name.labels.Add(notNull);
            var original = new[] { new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Brtrue_S, notNull), new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Ret), name,
                new CodeInstruction(OpCodes.Callvirt, Method(typeof(Event), "Invoke")), new CodeInstruction(OpCodes.Ret) };
            var rewritten = Rewrite(original, action);
            Check(rewritten.Length == original.Length + 2, "forward loads source and action");
            var run = Compile(method, rewritten); var source = new Source(); var evt = new Event();
            run(source, evt);
            Check(source.LastAction == action && source.Name == "native optional argument", "actual IL stack forwards string, source and byte");
            Check(evt.NativeInvokes == 0, "original local progression does not execute");
            source.LastAction = 0; run(source, null); Check(source.LastAction == 0, "native null-conditional branch preserved");
        }
        var reverse = new DynamicMethod("HookRevert", typeof(void), new[] { typeof(Source), typeof(Event) }, typeof(HookInstructionChecks).Module, true);
        var reverseBody = Rewrite(new[] { new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Callvirt, Method(typeof(Event), "Revert")), new CodeInstruction(OpCodes.Ret) }, 4);
        var reverseRun = Compile(reverse, reverseBody); var reverseSource = new Source(); var reverseEvent = new Event();
        reverseRun(reverseSource, reverseEvent);
        Check(reverseSource.Reverts == 1 && reverseEvent.NativeReverts == 0, "cooldown reversion uses authoritative route");
        var labeled = new CodeInstruction(OpCodes.Callvirt, Method(typeof(Event), "Invoke"));
        labeled.labels.Add(reverse.GetILGenerator().DefineLabel());
        labeled.blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
        var moved = Rewrite(new[] { labeled }, 1);
        Check(moved[0].opcode == OpCodes.Ldarg_0 && moved[0].labels.SequenceEqual(labeled.labels), "call labels move to source load");
        Check(moved[0].blocks.Count == 1 && moved[1].blocks.Count == 0 && moved[2].blocks.Count == 0, "exception markers retained exactly once");
        try { Rewrite(Array.Empty<CodeInstruction>(), 0); throw new Exception("invalid action accepted"); }
        catch (InvalidOperationException) { checks++; }
        Console.WriteLine("PASS: " + checks + " production hook IL rewrite checks; emitted methods executed without Unity or Steam.");
    }
}
