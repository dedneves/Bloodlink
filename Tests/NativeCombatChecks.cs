using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Mono.Cecil;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Enemies;
using UnityEngine;
using NativeObject = UnityEngine.Object;

internal static class NativeCombatChecks
{
    private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;
    private static void Check(bool ok, string why) { checks++; if (!ok) throw new Exception(why); }
    private static void Reject(Action action)
    { try { action(); } catch (InvalidDataException) { checks++; return; } catch (EndOfStreamException) { checks++; return; } throw new Exception("Accepted malformed native combat data"); }
    private static FraudAttackState Sample(byte kind) => new FraudAttackState
    {
        Id = 1, Owner = 2, Revision = 3, Kind = kind, Qw = 1,
        Nodes = new[] { new FraudAttackNode { HurtFlags = 15, HurtDamage = 30, HurtCooldown = .2f, HurtHardDamage = .5f, HurtBounce = 25 } }
    };
    private static void Packets()
    {
        for (int k = 32; k <= (byte)NativeEnemyEffectKind.Last; k++)
        {
            byte kind = (byte)k;
            var source = Sample(kind); var data = FraudAttackCodec.Encode(source); var result = FraudAttackCodec.Decode(data);
            Check(result.Kind == kind && result.Nodes[0].HurtFlags == 15 && result.Nodes[0].HurtDamage == 30 && result.Nodes[0].HurtHardDamage == .5f && result.Nodes[0].HurtCooldown == .2f && result.Nodes[0].HurtBounce == 25, "native resource and HurtZone semantics roundtrip");
            for (int n = 0; n < data.Length; n++) { var truncated = data.Take(n).ToArray(); Reject(() => FraudAttackCodec.Decode(truncated)); }
            var copy = FraudAttackSnapshot.Copy(source, null); source.Nodes[0].HurtDamage = 99;
            Check(copy.Nodes[0].HurtDamage == 30 && !ReferenceEquals(copy.Nodes[0], source.Nodes[0]), "display snapshot preserves new fields independently");
        }
        foreach (byte kind in new byte[] { 0, 17, 31, (byte)NativeEnemyEffectKind.Last + 1, 255 }) Reject(() => FraudAttackCodec.Encode(Sample(kind)));
        foreach (byte flags in new byte[] { 2, 4, 6, 8, 14, 16, 255 }) { var s = Sample(32); s.Nodes[0].HurtFlags = flags; Reject(() => FraudAttackCodec.Encode(s)); }
        foreach (float value in new[] { float.NaN, float.PositiveInfinity, -1f, 10001f }) { var s = Sample(32); s.Nodes[0].HurtDamage = value; Reject(() => FraudAttackCodec.Encode(s)); }
        foreach (uint id in new uint[] { 1, 255, 65536, uint.MaxValue })
            foreach (PlayerStatusKind kind in Enum.GetValues(typeof(PlayerStatusKind)))
            {
                var data = PlayerStatusCodec.Encode(new PlayerStatusEvent { PlayerId = id, Kind = kind, Blessed = id % 2 == 0, WithFist = kind == PlayerStatusKind.Parry, Text = kind == PlayerStatusKind.Parry ? "GUARD BREAK" : "" });
                var read = PlayerStatusCodec.Decode(data);
                Check(read.PlayerId == id && read.Kind == kind && read.Blessed == (id % 2 == 0) && read.WithFist == (kind == PlayerStatusKind.Parry) && read.Text == (kind == PlayerStatusKind.Parry ? "GUARD BREAK" : ""), "player status roundtrip");
                for (int n = 0; n < data.Length; n++) { var truncated = data.Take(n).ToArray(); Reject(() => PlayerStatusCodec.Decode(truncated)); }
                Reject(() => PlayerStatusCodec.Decode(data.Concat(new byte[1]).ToArray()));
                foreach (var bad in new[] { (4, (byte)0), (4, (byte)99), (5, (byte)4), (6, (byte)200) }) { var copy = (byte[])data.Clone(); copy[bad.Item1] = bad.Item2; Reject(() => PlayerStatusCodec.Decode(copy)); }
            }
        Reject(() => PlayerStatusCodec.Decode(new byte[7]));
        { bool refused = false; try { PlayerStatusCodec.Encode(new PlayerStatusEvent { PlayerId = 0, Kind = PlayerStatusKind.Parry }); } catch (ArgumentOutOfRangeException) { refused = true; } Check(refused, "a status without a recipient is never sent"); }
        Check(PlayerStatusCodec.Decode(PlayerStatusCodec.Encode(new PlayerStatusEvent { PlayerId = 2, Kind = PlayerStatusKind.Parry, Text = new string('x', 300) })).Text == "", "an oversized caption is dropped, not the reward");
        for (int hp = 1; hp <= 200; hp++) Check(NativeAttackContactPolicy.BlackHoleDamage(hp) == (hp > 10 ? hp - 1 : 10), "native black hole HP rule");
    }
    private static IEnumerable<Mono.Cecil.TypeDefinition> Flatten(Mono.Cecil.TypeDefinition type)
    { yield return type; foreach (var child in type.NestedTypes) foreach (var nested in Flatten(child)) yield return nested; }
    private static void NativeIL(Assembly production)
    {
        var resource = production.GetType("ULTRAKILL.Bloodlink.Enemies.NativeEnemyEffectResources", true);
        var sourceTypes = (Type[])resource.GetField("SourceTypes", All).GetValue(null);
        var types = new HashSet<string>(sourceTypes.Select(t => t.FullName)) { "LightningStrikeExplosive", "BlackHoleProjectile", "GabrielCombinedSwordsThrown" };
        var factory = production.GetType("ULTRAKILL.Bloodlink.Enemies.NativeEnemyEffectFactoryPatch", true);
        var targets = ((IEnumerable<MethodBase>)factory.GetMethod("TargetMethods", All).Invoke(null, null)).ToArray();
        var tokens = new HashSet<int>(targets.Select(m => m.MetadataToken));
        Check(tokens.Count == targets.Length && targets.Length > 100, "unique native factory targets discovered without Unity execution");
        using var native = ModuleDefinition.ReadModule(typeof(EnemyIdentifier).Assembly.Location);
        int methods = 0, sites = 0;
        foreach (var type in native.Types.SelectMany(Flatten))
        {
            string owner = type.IsNested ? type.DeclaringType.FullName : type.FullName;
            if (!types.Contains(owner)) continue;
            foreach (var method in type.Methods)
            {
                if (!method.HasBody || method.IsStatic || method.IsConstructor) continue;
                var expected = method.Body.Instructions.Where(i => i.Operand is GenericInstanceMethod m && m.DeclaringType.FullName == "UnityEngine.Object" && m.Name == "Instantiate").ToArray();
                var actualMethod = typeof(EnemyIdentifier).Assembly.ManifestModule.ResolveMethod(method.MetadataToken.ToInt32());
                var calls = NativeInstantiationTargets.Calls(actualMethod, typeof(NativeObject)).ToArray();
                Check(calls.Length == expected.Length, "independent Cecil/native IL parser agreement: " + type.Name + "." + method.Name);
                if (expected.Length == 0) continue;
                Check(tokens.Contains(method.MetadataToken.ToInt32()), "each native Instantiate method included: " + type.Name + "." + method.Name);
                methods++; sites += calls.Length;
            }
        }
        Console.WriteLine($"Native IL: {sourceTypes.Length} typed actors, {targets.Length} targets, {methods} independently verified methods, {sites} native Instantiate sites.");
        var transpiler = factory.GetMethod("Transpiler", All);
        var ownerMethod = typeof(Drone).GetMethod("Update", All);
        var overloads = typeof(NativeObject).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Instantiate" && m.IsGenericMethodDefinition).ToArray();
        Check(overloads.Length == 5, "installed native generic Instantiate overload count");
        foreach (var overload in overloads)
        {
            var original = new CodeInstruction(OpCodes.Call, overload.MakeGenericMethod(typeof(GameObject)));
            original.labels.Add(new DynamicMethod("Label", typeof(void), Type.EmptyTypes).GetILGenerator().DefineLabel());
            original.blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock)); original.blocks.Add(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock));
            var rewritten = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { new[] { original }, ownerMethod })).ToArray();
            Check(rewritten.Length == 2 && rewritten[0].opcode == OpCodes.Ldarg_0 && rewritten[1].opcode == OpCodes.Call, "factory preserves stack and appends actor");
            var wrapped = (MethodInfo)rewritten[1].operand;
            Check(wrapped.GetParameters().Length == overload.GetParameters().Length + 1 && wrapped.GetGenericArguments()[0] == typeof(GameObject), "all native overload signatures retained");
            Check(rewritten[0].labels.Count == 1 && rewritten[0].blocks.Single().blockType == ExceptionBlockType.BeginExceptionBlock && rewritten[1].blocks.Single().blockType == ExceptionBlockType.EndExceptionBlock, "branch labels and both exception boundaries retained");
            var composed = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { rewritten, ownerMethod })).ToArray();
            Check(composed.Length == rewritten.Length && ReferenceEquals(composed.Last(), rewritten.Last()), "already wrapped factories are not replicated twice");
        }
        foreach (var coroutine in targets.Where(m => m.Name == "MoveNext"))
        {
            var nativeCall = new CodeInstruction(OpCodes.Call, overloads.Single(m => m.GetParameters().Length == 1).MakeGenericMethod(typeof(GameObject)));
            var rewritten = ((IEnumerable<CodeInstruction>)transpiler.Invoke(null, new object[] { new[] { nativeCall }, coroutine })).ToArray();
            Check(rewritten.Length == 3 && rewritten[1].opcode == OpCodes.Ldfld && ((FieldInfo)rewritten[1].operand).FieldType == coroutine.DeclaringType.DeclaringType, "coroutine passes actor, never a captured target/local");
        }
    }
    // Protocol 102: retired enemy projectile IDs ride on projectile snapshots.
    private static void ProjectileRetirement(Assembly production)
    {
        var codec = production.GetType("ULTRAKILL.Bloodlink.Enemies.EnemyProjectileCodec", true);
        var stateType = production.GetType("ULTRAKILL.Bloodlink.Enemies.EnemyProjectileState", true);
        var encode = codec.GetMethod("EncodeBatch", All); var decode = codec.GetMethod("DecodeBatch", All);
        var states = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(stateType));
        object Invoke(MethodInfo method, params object[] values)
        { try { return method.Invoke(null, values); } catch (TargetInvocationException error) { throw error.InnerException; } }
        var retired = new List<uint>();
        var only = (byte[])Invoke(encode, 5u, states, 0, 0, new List<uint> { 7, 9 });
        Check(((IList)Invoke(decode, only, retired)).Count == 0 && retired.SequenceEqual(new uint[] { 7, 9 }), "retirement-only projectile batch carries host-removed IDs");
        var state = Activator.CreateInstance(stateType);
        void Set(string name, object value) => stateType.GetField(name, All).SetValue(state, value);
        Set("Id", 3u); Set("SafeEnemyType", (int)EnemyType.Providence); Set("PrefabName", "Orb"); Set("BulletType", ""); Set("WeaponType", "");
        Set("Damage", 25); Set("CollisionRadius", .5f); Set("Rotation", new Quaternion(0, 0, 0, 1)); Set("Position", new Vector3(1, 2, 3));
        states.Add(state);
        var mixed = (byte[])Invoke(encode, 6u, states, 0, 1, new List<uint> { 11 });
        var decoded = (IList)Invoke(decode, mixed, retired);
        Check(decoded.Count == 1 && retired.SequenceEqual(new uint[] { 11 }), "live states and retired IDs share one snapshot");
        var plain = (byte[])Invoke(encode, 6u, states, 0, 1, null);
        Check(((IList)Invoke(decode, plain, retired)).Count == 1 && retired.Count == 0, "snapshot without retirements decodes an empty list");
        Reject(() => Invoke(decode, new byte[] { 5, 0, 0, 0, 0, 0 }, retired));
        Reject(() => Invoke(decode, only.Take(only.Length - 1).ToArray(), retired));
        Reject(() => Invoke(decode, only.Concat(new byte[] { 0 }).ToArray(), retired));
        var zero = (byte[])only.Clone(); zero[6] = 0; zero[7] = 0; zero[8] = 0; zero[9] = 0;
        Reject(() => Invoke(decode, zero, retired));
        bool refused = false;
        try { Invoke(encode, 5u, states, 0, 0, null); } catch (ArgumentOutOfRangeException) { refused = true; }
        Check(refused, "an empty projectile snapshot is never sent");
    }
    // One unresolved target makes the whole patch pass fail at startup.
    private static void HarmonyTargets(Assembly production)
    {
        int found = 0; var missing = new List<string>();
        foreach (var type in production.GetTypes())
        {
            var attributes = type.GetCustomAttributes(typeof(HarmonyLib.HarmonyPatch), false).Cast<HarmonyLib.HarmonyPatch>().Select(a => a.info).ToArray();
            if (attributes.Length == 0) continue;
            bool dynamicTargets = type.GetMethod("TargetMethod", All) != null || type.GetMethod("TargetMethods", All) != null;
            if (dynamicTargets) continue;
            var owner = attributes.Select(a => a.declaringType).LastOrDefault(t => t != null);
            var member = attributes.Select(a => a.methodName).LastOrDefault(n => n != null);
            var arguments = attributes.Select(a => a.argumentTypes).LastOrDefault(a => a != null);
            var kind = attributes.Select(a => a.methodType).LastOrDefault(k => k != null) ?? HarmonyLib.MethodType.Normal;
            if (owner == null || member == null) continue; // targets declared on the methods
            const BindingFlags Declared = All | BindingFlags.DeclaredOnly;
            var candidates = kind == HarmonyLib.MethodType.Getter ? new MethodBase[] { owner.GetProperty(member, Declared)?.GetGetMethod(true) }
                : kind == HarmonyLib.MethodType.Setter ? new MethodBase[] { owner.GetProperty(member, Declared)?.GetSetMethod(true) }
                : owner.GetMethods(Declared).Where(m => m.Name == member && (arguments == null || m.GetParameters().Select(p => p.ParameterType).SequenceEqual(arguments))).ToArray();
            candidates = candidates.Where(m => m != null).ToArray();
            if (candidates.Length != 1) { missing.Add(type.FullName + " -> " + owner.Name + "." + member + " (" + candidates.Length + " matches)"); continue; }
            var method = candidates[0];
            found++;
            var parameters = new HashSet<string>(method.GetParameters().Select(p => p.Name));
            foreach (var name in new[] { "Prefix", "Postfix", "Finalizer" })
            {
                var patch = type.GetMethod(name, All); if (patch == null) continue;
                foreach (var argument in patch.GetParameters())
                    if (!argument.Name.StartsWith("__") && !parameters.Contains(argument.Name))
                        missing.Add(type.FullName + "." + name + " asks for unknown argument '" + argument.Name + "'");
                if (BadArgument(patch, method) is string bad) missing.Add(type.FullName + "." + name + " has a wrong argument " + bad);
            }
        }
        if (missing.Count > 0) throw new Exception("Harmony targets missing from the installed game:\n" + string.Join("\n", missing));
        Check(found > 150, "Harmony targets were really inspected: " + found);
        Console.WriteLine("Harmony targets resolved: " + found);
    }
    // Names written as text escape the compiler: a renamed native member would
    // only show up as a null reference in the middle of a level.
    private static void NamedLookups(string file, string game)
    {
        var resolver = new Mono.Cecil.DefaultAssemblyResolver();
        foreach (string folder in new[] { Path.Combine(game, "ULTRAKILL_Data", "Managed"), Path.Combine(game, "BepInEx", "core"), Path.GetDirectoryName(file) }) resolver.AddSearchDirectory(folder);
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(file, new Mono.Cecil.ReaderParameters { AssemblyResolver = resolver });
        int found = 0; var missing = new List<string>();
        IEnumerable<Mono.Cecil.TypeDefinition> Nested(Mono.Cecil.TypeDefinition t) => new[] { t }.Concat(t.NestedTypes.SelectMany(Nested));
        foreach (var method in module.Types.SelectMany(Nested).SelectMany(t => t.Methods).Where(m => m.HasBody))
            foreach (var call in method.Body.Instructions)
            {
                if (call.Operand is not Mono.Cecil.MethodReference target || target.DeclaringType.FullName != "HarmonyLib.AccessTools" ||
                    target.Parameters.Count < 2 || target.Parameters[0].ParameterType.FullName != "System.Type" || target.Parameters[1].ParameterType.FullName != "System.String") continue;
                var name = call.Previous; while (name != null && name.OpCode != Mono.Cecil.Cil.OpCodes.Ldstr) name = name.Previous;
                var token = name?.Previous?.Previous;
                if (token == null || token.OpCode != Mono.Cecil.Cil.OpCodes.Ldtoken || token.Operand is not Mono.Cecil.TypeReference reference) continue;
                string wanted = (string)name.Operand; found++;
                bool exists = false;
                for (var type = reference.Resolve(); type != null && !exists; type = type.BaseType?.Resolve())
                    exists = target.Name.Contains("Field") ? type.Fields.Any(f => f.Name == wanted) :
                        target.Name.Contains("Property") ? type.Properties.Any(p => p.Name == wanted) : type.Methods.Any(m => m.Name == wanted);
                if (!exists) missing.Add(method.FullName + " looks for " + reference.Name + "." + wanted);
                // Without a parameter list a name shared by overloads is refused, unless
                // one of them takes nothing: AccessTools falls back to that one.
                else if (target.Name.EndsWith("Method") && name.Next.OpCode == Mono.Cecil.Cil.OpCodes.Ldnull)
                {
                    var signatures = new HashSet<string>(); bool own = true;
                    for (var type = reference.Resolve(); type != null; type = target.Name.StartsWith("Declared") ? null : type.BaseType?.Resolve(), own = false)
                        foreach (var overload in type.Methods.Where(m => m.Name == wanted && (own || !m.IsPrivate && !m.IsStatic))) signatures.Add(string.Join(",", overload.Parameters.Select(p => p.ParameterType.FullName)));
                    if (signatures.Count > 1 && !signatures.Contains("")) missing.Add(method.FullName + " names " + reference.Name + "." + wanted + ", which has " + signatures.Count + " overloads");
                }
            }
        if (missing.Count > 0) throw new Exception("Named members missing from the installed game:\n" + string.Join("\n", missing));
        Check(found > 30, "named lookups were really inspected: " + found);
        Console.WriteLine("Named lookups resolved: " + found);
    }
    // The replay follows the flash of the player's own guns from the native call
    // that creates it: that exact overload has to be there, method by method.
    private static void MuzzleFlashes(string game)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(Path.Combine(game, "ULTRAKILL_Data", "Managed", "Assembly-CSharp.dll"));
        foreach (var (type, name, flashes) in new[] { ("Shotgun", "Shoot", true), ("Shotgun", "ShootSinks", true), ("Nailgun", "Shoot", true), ("Nailgun", "BurstFire", true),
            ("Nailgun", "SuperSaw", true), ("RocketLauncher", "Shoot", true), ("RocketLauncher", "ShootCannonball", true), ("Breakable", "CreateParticle", false) })
        {
            var body = module.GetType(type).Methods.Single(m => m.Name == name).Body.Instructions;
            int calls = body.Count(i => i.Operand is Mono.Cecil.GenericInstanceMethod call && call.DeclaringType.FullName == "UnityEngine.Object" && call.Name == "Instantiate" &&
                call.GenericArguments[0].FullName == "UnityEngine.GameObject" && call.Parameters.Count == 3 &&
                call.Parameters[1].ParameterType.FullName == "UnityEngine.Vector3" && call.Parameters[2].ParameterType.FullName == "UnityEngine.Quaternion");
            Check(calls > 0, type + "." + name + " creates its effect with the recorded overload");
            Check(!flashes || body.Any(i => i.Operand is Mono.Cecil.FieldReference field && field.Name.StartsWith("muzzleFlash")), type + "." + name + " has a muzzle flash");
        }
    }
    // Sand, blessing, radiance, puppet and electricity effects of an enemy are
    // recorded from the native call that creates each of them.
    private static void EnemyEffects(string game, Assembly production)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(Path.Combine(game, "ULTRAKILL_Data", "Managed", "Assembly-CSharp.dll"));
        var patch = production.GetType("ULTRAKILL.Bloodlink.Replays.ReplayEnemyEffectPatch", true);
        var targets = ((IEnumerable)patch.GetMethod("TargetMethods", All).Invoke(null, null)).Cast<MethodBase>().ToArray();
        int tracked = 0;
        foreach (var name in new[] { "Sandify", "Bless", "UpdateBuffs", "PuppetSpawn", "Zap" })
        {
            Check(targets.Count(m => m.Name == name) > 0, "the recorder finds EnemyIdentifier." + name);
            foreach (var method in module.GetType("EnemyIdentifier").Methods.Where(m => m.Name == name && m.HasBody))
                tracked += method.Body.Instructions.Count(i => i.Operand is Mono.Cecil.GenericInstanceMethod call && call.DeclaringType.FullName == "UnityEngine.Object" && call.Name == "Instantiate" &&
                    call.Parameters.Count == 3 && call.Parameters[1].ParameterType.FullName == "UnityEngine.Vector3" && call.Parameters[2].ParameterType.FullName == "UnityEngine.Quaternion");
        }
        Check(tracked >= 3, "enemy effects are created with the recorded overload: " + tracked);
        Console.WriteLine("Enemy effect calls recorded: " + tracked);
    }
    // A replica's parts are looked up once per binding. An enemy that loses its
    // binding or is hidden until the host confirms it must be looked up again,
    // or it stays invisible after it is bound a second time.
    private static void ReplicaCache(string dll)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(dll);
        var registry = module.Types.Single(t => t.Name == "EnemySyncRegistry");
        bool Calls(Mono.Cecil.MethodDefinition method, string field, params string[] names)
        {
            var code = method.Body.Instructions;
            for (int i = 0; i < code.Count; i++)
            {
                if (!(code[i].Operand is Mono.Cecil.FieldReference used) || used.Name != field) continue;
                for (int n = i + 1; n < code.Count && n < i + 8; n++)
                    if (code[n].Operand is Mono.Cecil.MethodReference call && call.DeclaringType.Name.StartsWith("Dictionary")) { if (names.Contains(call.Name)) return true; break; }
            }
            return false;
        }
        int unbound = 0, hidden = 0;
        foreach (var method in registry.Methods.Where(m => m.HasBody))
        {
            if (Calls(method, "idsByEnemy", "Remove", "Clear")) { unbound++; Check(Calls(method, "replicas", "Remove", "Clear"), method.Name + " forgets the cached replica with its binding"); }
            if (method.Body.Instructions.Any(i => i.Operand is Mono.Cecil.MethodReference call && call.DeclaringType.Name == "PendingEnemyPresentation" && call.Name == "Hide"))
            { hidden++; Check(Calls(method, "replicas", "Remove"), method.Name + " forgets the cached replica it hides"); }
        }
        Check(unbound >= 4 && hidden == 1, "the places that unbind and hide enemies were found: " + unbound + ", " + hidden);
    }
    // Harmony refuses a patch whose special arguments do not fit the target.
    private static string BadArgument(MethodInfo patch, MethodBase target)
    {
        foreach (var argument in patch.GetParameters())
        {
            var type = argument.ParameterType.IsByRef ? argument.ParameterType.GetElementType() : argument.ParameterType;
            if (argument.Name == "__instance" && (target.IsStatic || !type.IsAssignableFrom(target.DeclaringType))) return argument.Name + " : " + type.Name;
            if (argument.Name == "__result" && (target is not MethodInfo native || !type.IsAssignableFrom(native.ReturnType))) return argument.Name + " : " + type.Name;
            var original = target.GetParameters().FirstOrDefault(p => p.Name == argument.Name);
            var passed = original == null ? null : original.ParameterType.IsByRef ? original.ParameterType.GetElementType() : original.ParameterType;
            if (passed != null && !type.IsAssignableFrom(passed)) return argument.Name + " : " + type.Name + " instead of " + passed.Name;
        }
        return null;
    }
    private static void ParryPath(Assembly production)
    {
        var nearest = production.GetType("ULTRAKILL.Bloodlink.Networking.EnemyProjectileParryPath", true).GetMethod("Nearest", BindingFlags.Static | BindingFlags.NonPublic);
        UnityEngine.Vector3 At(float x, float y, UnityEngine.Vector3 from, UnityEngine.Vector3 to) =>
            (UnityEngine.Vector3)nearest.Invoke(null, new object[] { new UnityEngine.Vector3(x, y, 0), from, to });
        var a = new UnityEngine.Vector3(0, 0, 0); var b = new UnityEngine.Vector3(10, 0, 0);
        Check(At(4, 3, a, b).x == 4 && At(4, 3, a, b).y == 0, "parry is measured against the projectile's path");
        Check(At(-5, 0, a, b).x == 0 && At(50, 0, a, b).x == 10, "parry never extends past the travelled path");
        Check(At(3, 3, b, b).x == 10, "a projectile that did not move");
    }
    private static void Nameplate(Assembly production)
    {
        var type = production.GetType("ULTRAKILL.Bloodlink.Players.PlayerNameplate", true);
        float Call(string name, float distance) => (float)type.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { distance });
        Check(Call("DistanceScale", 3) == 1 && Call("DistanceScale", 30) > 2 && Call("DistanceScale", 100000) == 9, "name keeps a readable, bounded size");
        Check(Call("DistanceAlpha", .5f) == 0 && Call("DistanceAlpha", 20) == 1 && Math.Abs(Call("DistanceAlpha", 500) - .55f) < .001f, "name fades in the face and far away, never out");
    }
    private static void Main(string[] args)
    {
        string game = @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string folder in new[] { Path.Combine(game, "ULTRAKILL_Data", "Managed"), Path.Combine(game, "BepInEx", "core") })
            { string path = Path.Combine(folder, file); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        var production = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        Packets(); HarmonyTargets(production); NamedLookups(Path.GetFullPath(args[0]), game); MuzzleFlashes(game); EnemyEffects(game, production); ReplicaCache(Path.GetFullPath(args[0])); ParryPath(production); Nameplate(production); NativeIL(production); ProjectileRetirement(production);
        Console.WriteLine($"PASS: {checks} native combat checks; installed managed code and actual production adapter. Unity/Steam not started.");
    }
}
