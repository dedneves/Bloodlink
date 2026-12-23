using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Networking;

internal static class FraudAttackChecks
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidDataException) { checks++; return; } catch (EndOfStreamException) { checks++; return; }
        throw new Exception("Accepted invalid Fraud payload: " + message);
    }
    private static FraudAttackState Example(byte kind) => new FraudAttackState { Id = 14, Owner = 7, Revision = 100, Kind = kind,
        X = 500, Y = -200, Z = 700, Progress = .4f, Nodes = new[] { new FraudAttackNode { Flags = 127, Layer=17, LightIntensity=4.5f, LightRange=37.25f, Sx = .25f, Sy = .33f, Sz = .25f },
            new FraudAttackNode { Flags = 6, VisualKind = 2, Width = .5f, BeamDamage = 30, BeamRadius = .35f,
                Segments = new[] { 1f, 2f, 3f, 50f, 60f, 70f, -500f, -10f, 800f, 1f, 4f, 5f } } } };
    public sealed class Actor { public int Routed; }
    public sealed class Iterator { public Actor Owner; }
    public sealed class Prefab { }
    public struct Position { }
    public struct Rotation { }
    public static class Native
    {
        public static T Instantiate<T>(T prefab, Position position, Rotation rotation) => prefab;
    }
    public static Prefab Factory(Prefab prefab, Position position, Rotation rotation, Actor actor) { actor.Routed++; return prefab; }
    private static void CheckInstructions(bool coroutine)
    {
        var source = coroutine ? typeof(Iterator) : typeof(Actor);
        var dm = new DynamicMethod("FraudFactoryTest", typeof(Prefab), new[] { source, typeof(Prefab), typeof(Position), typeof(Rotation) }, typeof(FraudAttackChecks).Module, true);
        var factory = typeof(FraudAttackChecks).GetMethod(nameof(Factory));
        var instantiate = typeof(Native).GetMethod("Instantiate").MakeGenericMethod(typeof(Prefab));
        var original = new CodeInstruction(OpCodes.Call, instantiate); original.labels.Add(dm.GetILGenerator().DefineLabel());
        original.blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
        var input = new[] { new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_2), new CodeInstruction(OpCodes.Ldarg_3), original, new CodeInstruction(OpCodes.Ret) };
        var rewrite = FraudInstantiationInstructions.Rewrite(input, typeof(Native), factory, coroutine ? typeof(Iterator).GetField(nameof(Iterator.Owner)) : null).ToArray();
        Check(rewrite.Length == input.Length + (coroutine ? 2 : 1), "factory appends actor without changing native arguments");
        Check(rewrite[3].labels.SequenceEqual(original.labels) && rewrite[3].blocks.Count == 1, "factory keeps original labels and exception metadata");
        var il = dm.GetILGenerator();
        foreach (var instruction in rewrite)
        {
            foreach (var label in instruction.labels) il.MarkLabel(label);
            if (instruction.operand == null) il.Emit(instruction.opcode);
            else if (instruction.operand is MethodInfo called) il.Emit(instruction.opcode, called);
            else if (instruction.operand is FieldInfo field) il.Emit(instruction.opcode, field);
        }
        var actor = new Actor(); var prefab = new Prefab();
        object result;
        if (coroutine) result = ((Func<Iterator, Prefab, Position, Rotation, Prefab>)dm.CreateDelegate(typeof(Func<Iterator, Prefab, Position, Rotation, Prefab>)))(new Iterator { Owner = actor }, prefab, default, default);
        else result = ((Func<Actor, Prefab, Position, Rotation, Prefab>)dm.CreateDelegate(typeof(Func<Actor, Prefab, Position, Rotation, Prefab>)))(actor, prefab, default, default);
        Check(ReferenceEquals(result, prefab) && actor.Routed == 1, "emitted IL executes with direct/coroutine actor and original prefab");
    }
    private static System.Collections.Generic.IEnumerable<Mono.Cecil.TypeDefinition> Types(Mono.Cecil.TypeDefinition root)
    {
        yield return root;
        foreach(var nested in root.NestedTypes)foreach(var type in Types(nested))yield return type;
    }
    private static void CheckInstalledNativeTargets()
    {
        var game=Environment.GetEnvironmentVariable("BLOODLINK_GAME_DIR")??@"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
        using var module=Mono.Cecil.ModuleDefinition.ReadModule(Path.Combine(game,"ULTRAKILL_Data","Managed","Assembly-CSharp.dll"));
        var types=module.Types.SelectMany(Types).ToArray();
        var geryon=types.Single(t=>t.FullName=="Geryon");var catcher=types.Single(t=>t.FullName=="Deathcatcher");var drone=types.Single(t=>t.FullName=="Drone");
        var targets=new System.Collections.Generic.List<Mono.Cecil.MethodDefinition>();
        foreach(var name in new[]{"BowUpShoot","BowForwardShoot","WaveClapShoot","DustHands"})targets.Add(geryon.Methods.Single(m=>m.Name==name));
        var coroutine=geryon.Methods.Single(m=>m.Name=="SpawnBeamCoroutine");
        var stateMachine=(Mono.Cecil.TypeReference)coroutine.CustomAttributes.Single(a=>a.AttributeType.Name=="IteratorStateMachineAttribute").ConstructorArguments[0].Value;
        var iterator=types.Single(t=>t.FullName==stateMachine.FullName);
        Check(iterator.Fields.Any(f=>f.FieldType.FullName=="Geryon"),"installed coroutine retains exact Geryon owner field");
        targets.Add(iterator.Methods.Single(m=>m.Name=="MoveNext"));targets.Add(catcher.Methods.Single(m=>m.Name=="Update"));targets.Add(drone.Methods.Single(m=>m.Name=="ShootSecondary"));
        var face=types.Single(t=>t.FullName=="MaliciousFace");targets.Add(face.Methods.Single(m=>m.Name=="BeamFire"));targets.Add(face.Methods.Single(m=>m.Name=="BeamChargeEnd"));
        var reaper=types.Single(t=>t.FullName=="MirrorReaper");targets.Add(reaper.Methods.Single(m=>m.Name=="Teleport"&&m.Parameters.Count==1));targets.Add(reaper.Methods.Single(m=>m.Name=="TeleportNow"));
        var minos=types.Single(t=>t.FullName=="MinosPrime");targets.Add(minos.Methods.Single(m=>m.Name=="AirRaycastAttack"));
        var sisyphus=types.Single(t=>t.FullName=="SisyphusPrime");targets.Add(sisyphus.Methods.Single(m=>m.Name=="DropAttackActivate"));
        var helperType=types.Single(t=>t.FullName=="ParryHelper");Check(!helperType.Methods.Any(m=>m.Name.StartsWith("OnTrigger")||m.Name.StartsWith("OnCollision")),"native parry helper is passive target metadata");
        var wave=types.Single(t=>t.FullName=="GroundWave");Check(!wave.Methods.Any(m=>m.Name.StartsWith("OnTrigger")||m.Name.StartsWith("OnCollision")),"installed GroundWave has no hidden physics callbacks on the parry collider");
        Check(reaper.Methods.Single(m=>m.Name=="SpawnGroundWave").Body.Instructions.Any(i=>i.Operand is Mono.Cecil.GenericInstanceMethod g&&g.Name=="Instantiate"&&g.GenericArguments[0].Name=="GroundWave"),"native Mirror Reaper really creates the typed ground wave");
        foreach(var target in targets)
        {
            int matched=target.Body.Instructions.Count(code=>code.Operand is Mono.Cecil.GenericInstanceMethod method&&
                method.DeclaringType.FullName=="UnityEngine.Object"&&method.Name=="Instantiate"&&method.GenericArguments.Count==1&&
                method.GenericArguments[0].FullName=="UnityEngine.GameObject"&&method.Parameters.Count==3&&
                method.Parameters[1].ParameterType.FullName=="UnityEngine.Vector3"&&method.Parameters[2].ParameterType.FullName=="UnityEngine.Quaternion");
            Check(matched>0,"installed native target contains exact generic instantiation contract: "+target.FullName);
            Console.WriteLine("Native Fraud IL: "+target.DeclaringType.FullName+"."+target.Name+" -> "+matched+" typed GameObject instantiation(s)");
        }
    }
    private static void Main()
    {
        var request=EnemyProjectileParryCodec.EncodeRequest(8,21,44);
        var message=NetworkMessage.Decode(new NetworkMessage(MessageType.WaveParryRequest,1,request,9).Encode());
        var decodedRequest=EnemyProjectileParryCodec.DecodeRequest(message.Payload);
        Check(message.Type==MessageType.WaveParryRequest&&message.WorldEpoch==9&&decodedRequest.Sequence==8&&decodedRequest.SnapshotTick==21&&decodedRequest.ProjectileId==44,"wave parry preserves epoch, source id and historical tick");
        for(int n=0;n<12;n++)Reject(()=>EnemyProjectileParryCodec.DecodeRequest(request.Take(n).ToArray()),"truncated wave parry");
        Reject(()=>EnemyProjectileParryCodec.DecodeRequest(request.Concat(new byte[]{0}).ToArray()),"trailing wave parry");

        for(int step=0;step<=20;step++)
        {
            float t=step/20f;
            EffectInterpolation.Rotation(0,0,0,1,0,0,0,-1,t,out var x,out var y,out var z,out var w);
            Check(Math.Abs(x*x+y*y+z*z+w*w-1)<.00001f&&Math.Abs(w)>.999f,"antipodal rotations remain valid throughout beam rebase");
        }
        EffectInterpolation.Rotation(0,0,0,1,0,1,0,0,.5f,out var qx,out var qy,out var qz,out var qw);
        Check(Math.Abs(qy-.7071067f)<.0001f&&Math.Abs(qw-.7071067f)<.0001f,"beam rotation uses the normalized shortest arc");
        var layout = new EffectHierarchyLayout(new[] { "Pincer", "Beam", "Impact", "Beam", "Impact", "Symbol" }, new[] { -1, 0, 1, 0, 3, 0 });
        var withPortalChildren = layout.Resolve(new[] { "Pincer(Clone)", "Beam", "Impact", "_PortalSegments", "PortalSegment_0", "PortalSegment_1", "Beam", "Impact", "Symbol", "Dynamic FX" },
            new[] { -1, 0, 1, 1, 3, 3, 0, 6, 0, 0 });
        Check(withPortalChildren.SequenceEqual(new[] { 0, 1, 2, 6, 7, 8 }), "runtime portal children cannot shift authored node identity");
        Check(layout.Count == 6, "portal renderers do not consume the authored node budget");
        var destroyedChild = layout.Resolve(new[] { "Pincer(Clone)", "Beam", "Impact", "Beam", "Symbol" }, new[] { -1, 0, 1, 0, 0 });
        Check(destroyedChild.SequenceEqual(new[] { 0, 1, 2, 3, -1, 4 }), "destroyed native child is absent without freezing surviving nodes");
        var slashNames = new EffectHierarchyLayout(new[] { "Root", "Beam/Left", "Beam/Left" }, new[] { -1, 0, 0 });
        Check(slashNames.Resolve(new[] { "Clone", "Runtime", "Beam/Left", "Beam/Left" }, new[] { -1, 0, 0, 0 }).SequenceEqual(new[] { 0, 2, 3 }), "native names containing separators and duplicate siblings remain distinct");
        Check(EffectInterpolation.Fraction(1, 1, .05f) == 0, "interpolation starts at previous captured pose");
        Check(Math.Abs(EffectInterpolation.Fraction(1.025f, 1, .05f) - .5f) < .0001f, "beam endpoints advance between two packet arrivals");
        Check(EffectInterpolation.Fraction(1.1f, 1, .05f) == 1 && EffectInterpolation.Fraction(.9f, 1, .05f) == 0, "interpolation is bounded and cannot predict across walls");
        Check(EffectInterpolation.Component(0, 10, .5f) == 5, "beam interpolation preserves endpoint midpoint");
        Check(EffectInterpolation.Interval(10) == .2f && EffectInterpolation.Interval(0) == .025f && EffectInterpolation.Interval(float.NaN) == .05f, "packet gaps and invalid intervals remain bounded");
        Check(FraudAttackCodec.PresentationTimeout(9) == 2f && FraudAttackCodec.PresentationTimeout(1) == 1.5f, "live Pincer has a bounded visual timeout distinct from generic effects");
        foreach(byte visual in new byte[]{3,4})
        {
            var material=Example(15);material.Nodes[0].VisualKind=visual;material.Nodes[0].A=.25f;
            Check(FraudAttackCodec.Decode(FraudAttackCodec.Encode(material)).Nodes[0].A==.25f,"native mesh fade color survives production codec");
        }
        var window = new AttackRevisionWindow();
        for (uint attack = 1; attack <= 30000; attack++)
        {
            Check(window.Accept(attack, attack * 2), "long session accepts new attack");
            Check(window.Accept(attack, attack * 2 + 1), "removal accepted");
            Check(!window.Accept(attack, attack * 2), "late state cannot resurrect removal");
        }
        Check(!window.Accept(1, 999999), "evicted old attack cannot resurrect");
        Check(window.Accept(29999, 999999), "recent reordered update accepted");
        window.Clear();
        Check(window.Accept(uint.MaxValue - 1, uint.MaxValue - 1), "ID near wrap");
        Check(window.Accept(uint.MaxValue, uint.MaxValue), "ID at wrap");
        Check(window.Accept(1, 1), "wrapped nonzero ID");
        Check(!window.Accept(uint.MaxValue, uint.MaxValue - 1), "pre-wrap duplicate rejected");
        window.Clear();
        Check(window.Accept(1, 1), "scene reset clears history");
        for (byte variant = 0; variant <= 2; variant++)
        {
            var spriteState = Example(16); spriteState.Nodes[0].VisualKind = 1; spriteState.Nodes[0].SpriteVariant = variant;
            var encodedSprite = FraudAttackCodec.Encode(spriteState);
            Check(FraudAttackCodec.Decode(encodedSprite).Nodes[0].SpriteVariant == variant, "native warning sprite variant retained");
            for (int truncated = 0; truncated < encodedSprite.Length; truncated++)
            { var partial = encodedSprite.Take(truncated).ToArray(); Reject(() => FraudAttackCodec.Decode(partial), "truncated sprite variant packet"); }
        }
        var badSprite = Example(16); badSprite.Nodes[0].VisualKind = 1; badSprite.Nodes[0].SpriteVariant = 3;
        Reject(() => FraudAttackCodec.Encode(badSprite), "unknown sprite variant");
        var lightState = Example(16);
        var lightCopy = FraudAttackCodec.Decode(FraudAttackCodec.Encode(lightState));
        Check(lightCopy.Nodes[0].LightRange == 37.25f, "authored light range survives transport");
        lightState.Nodes[0].LightRange = float.NaN;
        Reject(() => FraudAttackCodec.Encode(lightState), "non-finite light range");
        lightState.Nodes[0].LightRange = -1;
        Reject(() => FraudAttackCodec.Encode(lightState), "negative light range");
        for (byte kind = 1; kind <= 16; kind++)
        {
            var state = Example(kind); var bytes = FraudAttackCodec.Encode(state); var decoded = FraudAttackCodec.Decode(bytes);
            Check(decoded.Kind == kind && decoded.Owner == 7 && decoded.Nodes.Length == 2 && decoded.Nodes[0].Sy == .33f, "all typed prefabs roundtrip");
            Check(decoded.Nodes[0].Layer==17,"portal rendering layer roundtrip");
            state.Nodes[0].Layer=32;Reject(()=>FraudAttackCodec.Encode(state),"invalid Unity layer");state.Nodes[0].Layer=17;
            Check(decoded.Nodes[0].LightIntensity==4.5f,"authored charge light intensity roundtrip");
            state.Nodes[0].LightIntensity=float.NaN;Reject(()=>FraudAttackCodec.Encode(state),"nonfinite charge light");state.Nodes[0].LightIntensity=4.5f;
            Check(decoded.Nodes[1].Segments.SequenceEqual(state.Nodes[1].Segments) && decoded.Nodes[1].BeamDamage == 30, "actual multi-portal beam segments retained");
            for (int n = 0; n < bytes.Length; n++) Reject(() => FraudAttackCodec.Decode(bytes.Take(n).ToArray()), "truncated snapshot");
            Reject(() => FraudAttackCodec.Decode(bytes.Concat(new byte[] { 0 }).ToArray()), "trailing snapshot");
            state.Id = 0; Reject(() => FraudAttackCodec.Encode(state), "zero id"); state.Id = 14;
            state.Kind = 17; Reject(() => FraudAttackCodec.Encode(state), "unknown prefab kind"); state.Kind = kind;
            state.Nodes[0].Qw = 0; Reject(() => FraudAttackCodec.Encode(state), "zero rotation"); state.Nodes[0].Qw = 1;
            state.Nodes[1].Segments[0] = float.PositiveInfinity; Reject(() => FraudAttackCodec.Encode(state), "nonfinite segment"); state.Nodes[1].Segments[0] = 0;
            state.Nodes[1].Width = float.NaN; Reject(() => FraudAttackCodec.Encode(state), "nonfinite beam width"); state.Nodes[1].Width = 1;
            state.Nodes[1].Segments = new float[102]; Reject(() => FraudAttackCodec.Encode(state), "segment budget");
            state = Example(kind); state.Removed = true; Reject(() => FraudAttackCodec.Encode(state), "tombstone cannot include node state");
            state.Nodes = Array.Empty<FraudAttackNode>(); decoded = FraudAttackCodec.Decode(FraudAttackCodec.Encode(state)); Check(decoded.Removed && decoded.Nodes.Length == 0, "typed reliable removal");
        }
        var many = Example(9); many.Nodes = Enumerable.Range(0, FraudAttackCodec.MaximumNodes).Select(i => new FraudAttackNode { VisualKind = 2, Segments = new float[96] }).ToArray();
        var maximum = FraudAttackCodec.Encode(many); Check(maximum.Length <= 65536 && FraudAttackCodec.Decode(maximum).Nodes.Length == FraudAttackCodec.MaximumNodes, "maximum bounded beam snapshot fits budget");
        many.Nodes = new FraudAttackNode[FraudAttackCodec.MaximumNodes+1]; Reject(() => FraudAttackCodec.Encode(many), "node budget");
        // Protocol 102: the old Removed byte is a flags byte (bit 1 owner-relative).
        var attached = Example(9); attached.OwnerRelative = true;
        var attachedBytes = FraudAttackCodec.Encode(attached); var attachedDecoded = FraudAttackCodec.Decode(attachedBytes);
        Check(attachedDecoded.OwnerRelative && !attachedDecoded.Removed && attachedDecoded.Nodes[1].Segments.SequenceEqual(attached.Nodes[1].Segments), "attached Pincer keeps owner-space pose and segments");
        Check(!FraudAttackCodec.Decode(FraudAttackCodec.Encode(Example(9))).OwnerRelative, "world-space attacks stay world-space");
        Check(attachedBytes[13] == 2, "owner-relative flag occupies the former removal byte");
        attachedBytes[13] = 4; Reject(() => FraudAttackCodec.Decode(attachedBytes), "unknown Fraud attack flag");
        var copied = FraudAttackSnapshot.Copy(attached, null); Check(copied.OwnerRelative, "display buffer copy keeps the attack space");
        FraudAttackState Beam(float x)
        {
            var state=Example(9);state.Nodes=new[]{new FraudAttackNode{Flags=3,VisualKind=2,Width=.5f,BeamDamage=30,BeamRadius=.35f,Segments=new[]{x,0f,0f,x,0f,10f}}};return state;
        }
        var history=new FraudBeamHistory();history.Add(Beam(0),1);history.Add(Beam(10),1.1f);
        Check(history.Authorize(0,true,1.2f,0,0,5)==30,"recent actual host pose accepts normal network delay");
        Check(history.Authorize(0,true,1.251f,0,0,5)==0,"old host pose expires after 250 ms");
        Check(history.Authorize(0,false,1.2f,0,0,5)==0,"inactive or removed native beam cannot use prior active history");
        Check(history.Authorize(0,true,.9f,0,0,5)==0,"future samples do not authorize");
        Check(history.Authorize(1,true,1.2f,0,0,5)==0,"history cannot select an unknown node");
        Check(history.Authorize(0,true,1.2f,3,0,5)==0,"latency compensation does not enlarge authored contact radius");
        var noDouble=new FraudBeamHistory();noDouble.Add(Beam(0),1);noDouble.Add(Beam(10),1.01f);
        Check(noDouble.Authorize(0,true,1.1f,0,0,5)==0&&noDouble.Authorize(0,true,1.1f,10,0,5)==30,"same tick latejoin snapshot replaces latest slot");
        var inactive=Beam(0);inactive.Nodes[0].Flags=2;var inactiveHistory=new FraudBeamHistory();inactiveHistory.Add(inactive,1);
        Check(inactiveHistory.Authorize(0,true,1.1f,0,0,5)==0,"inactive authored node cannot deal damage");
        var zeroWidth=Beam(0);zeroWidth.Nodes[0].Width=0;inactiveHistory.Add(zeroWidth,1.05f);
        Check(inactiveHistory.Authorize(0,true,1.1f,0,0,5)==0,"invisible zero width beam cannot deal damage");
        for(int n=0;n<30;n++)history.Authorize(0,true,1.2f,0,0,5);
        long before=GC.GetAllocatedBytesForCurrentThread();int sum=0;for(int n=0;n<10000;n++)sum+=history.Authorize(0,true,1.2f,0,0,5);
        Check(GC.GetAllocatedBytesForCurrentThread()==before&&sum==300000,"production beam history authorization does not allocate per damage request");
        CheckInstructions(false); CheckInstructions(true); CheckInstalledNativeTargets();
        Console.WriteLine("PASS: " + checks + " Fraud codec and production IL factory checks; Unity and Steam were not launched.");
    }
}
