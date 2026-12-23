using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Mono.Cecil;
using ULTRAKILL.Bloodlink.Networking;

internal static class EnemyPresentationChecks
{
    private static int checks;
    private static void Check(bool value, string why) { checks++; if (!value) throw new Exception(why); }
    private static void Reject(Action action, string why)
    {
        try { action(); }
        catch (InvalidDataException) { checks++; return; }
        catch (EndOfStreamException) { checks++; return; }
        throw new Exception("Accepted invalid presentation: " + why);
    }
    private static byte[] Encode(EnemyAnimatorState[] states)
    { using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); EnemyPresentationCodec.WriteAnimation(writer, states); return stream.ToArray(); }
    private static EnemyAnimatorState[] Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes); using var reader = new BinaryReader(stream);
        var result = EnemyPresentationCodec.ReadAnimation(reader);
        Check(stream.Position == stream.Length, "all animation track bytes consumed"); return result;
    }
    private static EnemyAnimationLayer Layer(int index) => new EnemyAnimationLayer
    {
        Hash = 100 + index, Time = index / 10f, Weight = index == 0 ? 1 : .5f, Loop = (index & 1) == 0,
        InTransition = true, NextHash = 200 + index, NextTime = .35f, NextLength = 2.5f, NextLoop = true,
        TransitionTime = .6f, TransitionDuration = .25f, FixedDuration = (index & 1) != 0
    };
    private static EnemyAnimatorState Rig(int index, int layers = 8) => new EnemyAnimatorState
    {
        Key = (ulong)(500 + index), Enabled = index % 3 != 2, Speed = index == 0 ? 0 : 1.5f,
        Layers = Enumerable.Range(0, layers).Select(Layer).ToArray(),
        Parameters = Enumerable.Range(0, 32).Select(i => new EnemyAnimatorParameter { Hash = 5000 * index + i, Type = (byte)(i % 3 == 0 ? 1 : i % 3 == 1 ? 3 : 4), Value = i % 3 == 2 ? 1 : i }).ToArray()
    };
    private static IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> roots)
    { foreach (var type in roots) { yield return type; foreach (var child in Types(type.NestedTypes)) yield return child; } }
    private static void VerifyNativeLegacyUsage()
    {
        const string game = @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL\ULTRAKILL_Data\Managed\Assembly-CSharp.dll";
        using var native = AssemblyDefinition.ReadAssembly(game);
        var types = Types(native.MainModule.Types).ToArray();
        var fields = types.SelectMany(t => t.Fields).Where(f => f.FieldType.GetElementType().FullName == "UnityEngine.Animation").ToArray();
        int calls = 0;
        foreach (var method in types.SelectMany(t => t.Methods))
            if (method.HasBody) foreach (var instruction in method.Body.Instructions)
                if (instruction.Operand is MethodReference called && called.DeclaringType.FullName == "UnityEngine.Animation") calls++;
        Check(fields.Length == 0 && calls == 0, "current native assembly has no direct legacy Animation fields/calls; review if a future game patch introduces them");
        Console.WriteLine("Native legacy Animation fields/calls: " + fields.Length + "/" + calls + " (serialized auto-play assets are not covered by this check)");
    }
    private static void Main()
    {
        var profiles=ULTRAKILL.Bloodlink.Enemies.EnemyReplicationCatalog.Entries;
        Check(profiles.Select(p=>p.Type).Distinct().Count()==profiles.Length,"per-enemy catalog has no duplicates");
        foreach(EnemyType type in Enum.GetValues(typeof(EnemyType)))Check(profiles.Any(p=>p.Type==type),"installed enemy has an explicit profile: "+type);
        Check(Decode(Encode(Array.Empty<EnemyAnimatorState>())).Length == 0, "enemies without controllers are valid");
        for (int count = 1; count <= 8; count++)
        {
            var source = Enumerable.Range(0, count).Select(i => Rig(i)).ToArray(); var bytes = Encode(source); var result = Decode(bytes);
            Check(result.Length == count && result.Last().Key == source.Last().Key, "all phase/attachment rigs retain stable identity");
            Check(result[0].Speed == 0 && result[0].Layers.Length == 8, "host hitstop and all layers survive wire");
            for (int rig = 0; rig < count; rig++)
            {
                var actual = result[rig]; Check(actual.Parameters.Length == 32 && actual.Parameters[0].Hash == rig * 5000, "parameters belong to each rig");
                for (int layer = 0; layer < 8; layer++)
                {
                    var value = actual.Layers[layer]; Check(value.InTransition && value.Hash == 100 + layer && value.NextHash == 200 + layer, "source/next state identities retained");
                    Check(value.Time == layer / 10f && value.NextTime == .35f && value.TransitionTime == .6f && value.TransitionDuration == .25f && value.NextLength == 2.5f,
                        "real source/next/blend phases and duration retained");
                    Check(value.FixedDuration == ((layer & 1) != 0) && value.NextLoop, "fixed and normalized blends retain their mode");
                }
            }
            for (int length = 0; length < bytes.Length; length++)
            { var truncated = bytes.Take(length).ToArray(); Reject(() => Decode(truncated), "every truncation of multi-rig/layer/parameter track"); }
            Check(bytes.Length <= 8192, "maximum per-actor animation track stays below8KiB");
        }
        Reject(() => Encode(Enumerable.Range(0, 9).Select(i => Rig(i)).ToArray()), "animator count budget");
        Reject(() => Encode(new[] { Rig(1), Rig(1) }), "duplicate rig identity");
        var invalid = Rig(0); invalid.Key = 0; Reject(() => Encode(new[] { invalid }), "zero rig identity");
        invalid = Rig(0); invalid.Layers = new EnemyAnimationLayer[9]; Reject(() => Encode(new[] { invalid }), "layer count budget");
        invalid = Rig(0); invalid.Speed = float.NaN; Reject(() => Encode(new[] { invalid }), "nonfinite speed");
        invalid = Rig(0); invalid.Speed = 17; Reject(() => Encode(new[] { invalid }), "excessive speed");
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, -.01f, 1.01f })
        {
            foreach (int field in Enumerable.Range(0, 4))
            {
                invalid = Rig(0,1); var layer = invalid.Layers[0];
                if(field == 0) layer.Time = bad; if(field == 1) layer.Weight = bad; if(field == 2) layer.NextTime = bad; if(field == 3) layer.TransitionTime = bad;
                invalid.Layers[0] = layer; Reject(() => Encode(new[] { invalid }), "invalid source/next/weight/blend phase");
            }
        }
        foreach (float bad in new[] { float.NaN, float.NegativeInfinity, 0, -1, 61 })
        { invalid = Rig(0,1); var layer = invalid.Layers[0]; layer.TransitionDuration = bad; invalid.Layers[0] = layer; Reject(() => Encode(new[] { invalid }), "invalid transition duration"); }
        invalid = Rig(0,1); var next = invalid.Layers[0]; next.NextHash = 0; invalid.Layers[0] = next; Reject(() => Encode(new[] { invalid }), "transition requires a next state");
        invalid = Rig(0,1); next = invalid.Layers[0]; next.NextLength = 0; invalid.Layers[0] = next; Reject(() => Encode(new[] { invalid }), "fixed time conversion requires valid next length");
        var single = Rig(0,1); single.Parameters = Array.Empty<EnemyAnimatorParameter>(); var original = Encode(new[] {single});
        foreach (int offset in new[] {10,19,23,33,37,42,46})
        { var corrupt = (byte[])original.Clone(); Array.Copy(BitConverter.GetBytes(float.NaN),0,corrupt,offset,4); Reject(() => Decode(corrupt), "nonfinite data rejected on read, not only write"); }
        var legacy = Rig(0,1); legacy.Key = 1; next = legacy.Layers[0]; next.InTransition = false; legacy.Layers[0] = next;
        Check(Decode(Encode(new[] {legacy}))[0].Key == 1, "legacy primary fallback remains readable as a track identity");
        var visual = new EnemyVisualState { Scene="Level P-2", NetworkId=1, Revision=1, Type=(EnemyType)0, Meshes=Array.Empty<EnemyMeshState>() };
        foreach (ushort special in new ushort[] { 0, 2048, 2048 | 4096 | 128, 2048 | 4096 | 8, 2048 | 16, 8191, 8192, 16383 })
        {
            visual.SpecialFlags = special;
            Check(EnemyPresentationCodec.Decode(EnemyPresentationCodec.Encode(visual)).SpecialFlags == special,
                "V2 observed hitboxes survive intro/knockout/chase/death presentation packets");
        }
        visual.SpecialFlags = 4096;
        Reject(() => EnemyPresentationCodec.Encode(visual), "enabled hitbox requires observed-state marker");
        visual.SpecialFlags = 16384;
        Reject(() => EnemyPresentationCodec.Encode(visual), "unknown special-state bit");
        visual.SpecialFlags = 0;
        for (byte look = 0; look < 8; look++)
        {
            visual.Look = look; visual.StatusFlags = (byte)(look * 4 + 3); var read = EnemyPresentationCodec.Decode(EnemyPresentationCodec.Encode(visual));
            Check(read.Look == look && read.StatusFlags == visual.StatusFlags, "warning colours, blinking and radiance reach the guest");
        }
        visual.Look = 8; Reject(() => EnemyPresentationCodec.Encode(visual), "unknown warning colour");
        visual.Look = 0; visual.StatusFlags = 32; Reject(() => EnemyPresentationCodec.Encode(visual), "unknown status flag"); visual.StatusFlags = 0;
        for (byte flags=0;flags<32;flags++)
        {
            visual.Effects = new[] {new EnemyEffectState {Key=42,Flags=flags}};
            if(flags>7 && (flags&16)==0) Reject(() => EnemyPresentationCodec.Encode(visual), "activation bit requires presence marker");
            else Check(EnemyPresentationCodec.Decode(EnemyPresentationCodec.Encode(visual)).Effects[0].Flags == flags, "legacy and explicit active/inactive effect flags roundtrip");
        }
        visual.Effects = new[] {new EnemyEffectState{Key=42,Flags=32}}; Reject(() => EnemyPresentationCodec.Encode(visual), "unknown effect flag");
        for(byte token=0;token<=32;token++)
        {
            visual.Meshes=new[]{new EnemyMeshState{Key=7,Flags=3,LayerToken=token}};
            visual.Effects=new[]{new EnemyEffectState{Key=42,Flags=31,LayerToken=token}};
            var roundtrip=EnemyPresentationCodec.Decode(EnemyPresentationCodec.Encode(visual));
            Check(roundtrip.Meshes[0].LayerToken==token&&roundtrip.Effects[0].LayerToken==token,"native portal layers and legacy unspecified token roundtrip");
        }
        visual.Meshes=new[]{new EnemyMeshState{Key=7,Flags=3,LayerToken=33}};
        Reject(()=>EnemyPresentationCodec.Encode(visual),"invalid mesh rendering layer");
        visual.Meshes=Array.Empty<EnemyMeshState>();visual.Effects=new[]{new EnemyEffectState{Key=42,Flags=31,LayerToken=33}};
        Reject(()=>EnemyPresentationCodec.Encode(visual),"invalid particle/light rendering layer");
        VerifyNativeLegacyUsage();
        Console.WriteLine("PASS: " + checks + " production multi-animator/transition/effect codec checks. Unity and Steam not launched.");
    }
}
