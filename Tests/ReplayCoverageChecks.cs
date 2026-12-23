using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

// Replay coverage (format 12): re-parented limbs/gibs/debris, sprite and trail
// visuals, unique recorder paths, material instances, glass/breakable/gib/limb
// hooks. Exercised through the built DLL and the installed game assembly.
internal static class ReplayCoverageChecks
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static Action<bool, string> check;
    private static object Read(object target, string field) => target.GetType().GetField(field, All).GetValue(target);
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string V(float x, float y, float z) => "{\"x\":" + F(x) + ",\"y\":" + F(y) + ",\"z\":" + F(z) + "}";
    private const string Identity = "{\"x\":0,\"y\":0,\"z\":0,\"w\":1}";

    internal static void Run(Assembly assembly, Type plugin, Type frameType, Action<bool, string> verify)
    {
        check = verify;
        CodecChecks(assembly, plugin, frameType);
        EncoderChecks(assembly, plugin, frameType);
        HelperChecks(assembly, plugin);
        HookChecks();
        SourceChecks();
    }

    private static object Frame(Assembly assembly, Type frameType, string json) =>
        assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayJson", true).GetMethod("FromJson", All).MakeGenericMethod(frameType).Invoke(null, new object[] { json });

    private static string Pose(string path, string name, string parent) =>
        "{\"path\":\"" + path + "\",\"name\":\"" + name + "\"" + (parent != null ? ",\"parent\":\"" + parent + "\"" : "") + ",\"p\":" + V(1, 2, 3) + ",\"r\":" + Identity + ",\"s\":" + V(1, 1, 1) + ",\"active\":true,\"visible\":true}";

    private static string CoverageFrameJson(float t) =>
        "{\"t\":" + F(t) + ",\"clock\":10,\"timescale\":1,\"players\":[],\"objects\":[],\"poses\":[" +
        Pose("0:Arena/0:Enemy/0:Spine/0:Arm", "Arm", "0:Arena/0:GoreZone/0:Gib Zone") + "," + Pose("0:Arena/0:Crate/0:Plank", "Plank", "/") + "," + Pose("0:NailEnemy(Clone)", "NailEnemy(Clone)", null) + "]," +
        "\"visuals\":[" +
        "{\"path\":\"0:NailgunMuzzleFlash(Clone)/0:Sprite\",\"kind\":4,\"meshName\":\"muzzleflash\",\"materials\":[\"Muzzleflash\"],\"color\":{\"r\":1,\"g\":0.5,\"b\":0.25,\"a\":0.75}}," +
        "{\"path\":\"0:Coin(Clone)/0:Trail\",\"kind\":5,\"meshName\":\"\",\"materials\":[\"Trail (Instance)\"],\"color\":{\"r\":0.2,\"g\":0.4,\"b\":0.6,\"a\":1}}," +
        "{\"path\":\"0:Explosion(Clone)/0:Sphere\",\"kind\":1,\"meshName\":\"Sphere\",\"meshVertices\":24,\"meshSubmeshes\":1,\"materials\":[\"Basic Color - White Unlit (Instance)\"]}]}";

    private static byte[] Encode(Assembly assembly, Type plugin, object frame, byte? tag)
    {
        var codec = plugin.GetNestedType("ReplayFrameCodec", All);
        var writerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringWriter", true);
        var memory = new MemoryStream(); var output = new BinaryWriter(memory);
        var strings = Activator.CreateInstance(writerType, true);
        if (tag.HasValue) codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 4).Invoke(null, new object[] { output, strings, frame, tag.Value });
        else codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 3).Invoke(null, new object[] { output, strings, frame });
        output.Flush(); return memory.ToArray();
    }

    private static object Decode(Assembly assembly, Type plugin, byte[] bytes)
    {
        var codec = plugin.GetNestedType("ReplayFrameCodec", All);
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true);
        return codec.GetMethod("Read", All).Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes)), Activator.CreateInstance(readerType, true), false });
    }

    private static object ByPath(object frame, string field, string path) { foreach (var value in (Array)Read(frame, field)) if ((string)Read(value, "path") == path) return value; return null; }

    private static void CodecChecks(Assembly assembly, Type plugin, Type frameType)
    {
        var frame = Frame(assembly, frameType, CoverageFrameJson(.5f));
        var bytes = Encode(assembly, plugin, frame, null);
        check(bytes[0] == 12, "new samples are written with binary tag 12");
        var decoded = Decode(assembly, plugin, bytes);
        check((string)Read(ByPath(decoded, "poses", "0:Arena/0:Enemy/0:Spine/0:Arm"), "parent") == "0:Arena/0:GoreZone/0:Gib Zone",
            "a detached limb keeps the gore-zone parent it was moved to (format 12)");
        check((string)Read(ByPath(decoded, "poses", "0:Arena/0:Crate/0:Plank"), "parent") == "/", "debris moved to the scene root keeps the root marker");
        check(Read(ByPath(decoded, "poses", "0:NailEnemy(Clone)"), "parent") == null, "an object under its original parent carries no parent value");
        var sprite = ByPath(decoded, "visuals", "0:NailgunMuzzleFlash(Clone)/0:Sprite");
        check(sprite != null && (int)Read(sprite, "kind") == 4 && (string)Read(sprite, "meshName") == "muzzleflash", "sprite visuals (muzzle flashes, projectile cores) survive the codec with their sprite name");
        var color = Read(sprite, "color");
        check((float)Read(color, "g") == .5f && (float)Read(color, "a") == .75f, "sprite tint survives the codec");
        var trail = ByPath(decoded, "visuals", "0:Coin(Clone)/0:Trail");
        check(trail != null && (int)Read(trail, "kind") == 5 && (float)Read(Read(trail, "color"), "b") == .6f, "trail visuals survive the codec with their colour");
        var mesh = ByPath(decoded, "visuals", "0:Explosion(Clone)/0:Sphere");
        check(mesh != null && (float)Read(Read(mesh, "color"), "r") == 1f && (int)Read(mesh, "meshVertices") == 24, "mesh visuals keep their layout (no colour on the wire)");

        var legacy = Decode(assembly, plugin, Encode(assembly, plugin, frame, (byte)11));
        check(Read(ByPath(legacy, "poses", "0:Arena/0:Enemy/0:Spine/0:Arm"), "parent") == null, "a tag-11 sample (format 11 file) has no parent field");
        check((float)Read(Read(ByPath(legacy, "visuals", "0:NailgunMuzzleFlash(Clone)/0:Sprite"), "color"), "g") == 1f, "a tag-11 visual decodes with a white tint");
        check(Decode(assembly, plugin, Encode(assembly, plugin, frame, (byte)10)) != null, "tag-10 samples still encode and decode");
        // The parent flag is only legal in tag 12.
        var forged = (byte[])bytes.Clone(); forged[0] = 11;
        bool rejected = false;
        try { Decode(assembly, plugin, forged); } catch (TargetInvocationException error) when (error.InnerException is InvalidDataException || error.InnerException is EndOfStreamException) { rejected = true; }
        check(rejected, "a tag-11 sample cannot smuggle the format-12 parent flag");

        var probe = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFormat", true).GetMethod("IsBinaryTag", All);
        check((bool)probe.Invoke(null, new object[] { 12 }) && (bool)probe.Invoke(null, new object[] { 10 }) && !(bool)probe.Invoke(null, new object[] { 13 }) && !(bool)probe.Invoke(null, new object[] { 9 }),
            "the recording probe accepts binary tags 10-12 only");
    }

    // The disk worker rebuilds every keyframe from deltas; a re-parented pose
    // must reach the keyframe so a seek restores it.
    private static void EncoderChecks(Assembly assembly, Type plugin, Type frameType)
    {
        var encoderType = plugin.GetNestedType("ReplayRecordingEncoder", All);
        var encoder = Activator.CreateInstance(encoderType, All, null, new object[] { 10f }, null);
        var encode = encoderType.GetMethod("Encode", All);
        var first = new MemoryStream(); var writer = new BinaryWriter(first);
        encode.Invoke(encoder, new object[] { Frame(assembly, frameType, CoverageFrameJson(.05f)), writer }); writer.Flush();
        var deltaOnly = "{\"t\":0.1,\"clock\":10,\"timescale\":1,\"players\":[],\"objects\":[],\"poses\":[]}";
        var second = new MemoryStream(); writer = new BinaryWriter(second);
        encode.Invoke(encoder, new object[] { Frame(assembly, frameType, deltaOnly), writer }); writer.Flush();
        var key = new MemoryStream(); writer = new BinaryWriter(key);
        bool full = (bool)encode.Invoke(encoder, new object[] { Frame(assembly, frameType, deltaOnly.Replace("0.1", "10.5")), writer }); writer.Flush();
        check(full, "the encoder writes a keyframe after the keyframe interval");
        var keyframe = Decode(assembly, plugin, key.ToArray());
        check(key.ToArray()[0] == 12 && (string)Read(ByPath(keyframe, "poses", "0:Arena/0:Enemy/0:Spine/0:Arm"), "parent") == "0:Arena/0:GoreZone/0:Gib Zone",
            "a rebuilt keyframe keeps the recorded parent of a detached limb");
        check((int)Read(ByPath(keyframe, "visuals", "0:NailgunMuzzleFlash(Clone)/0:Sprite"), "kind") == 4, "a rebuilt keyframe keeps sprite visuals");
    }

    private static object Call(Type type, string name, params object[] args) =>
        type.GetMethods(All).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args);

    private static void HelperChecks(Assembly assembly, Type plugin)
    {
        check((string)Call(plugin, "ReplayMaterialAssetName", "Basic Color - White Unlit (Instance)") == "Basic Color - White Unlit", "an explosion's instanced material resolves to its asset name");
        check((string)Call(plugin, "ReplayMaterialAssetName", "ChainsawBladeMotion (Instance) (Instance)") == "ChainsawBladeMotion", "repeated instancing is stripped");
        check((string)Call(plugin, "ReplayMaterialAssetName", "Muzzleflash") == "Muzzleflash" && (string)Call(plugin, "ReplayMaterialAssetName", (object)null) == "", "asset names are unchanged");
        check((bool)Call(plugin, "ReplaySameParent", null, "") && !(bool)Call(plugin, "ReplaySameParent", "/", null) && (bool)Call(plugin, "ReplaySameParent", "0:A", "0:A"),
            "interpolation treats a missing and an empty parent alike and never blends across a re-parent");
        int keep = (int)Call(plugin, "ReplayTrailKeep", 200, 4096);
        check(keep == 48, "a long trail is subsampled to 48 points");
        check((int)Call(plugin, "ReplayTrailSourceIndex", 0, keep, 200) == 0 && (int)Call(plugin, "ReplayTrailSourceIndex", keep - 1, keep, 200) == 199, "subsampling keeps the trail's tail and head");
        var indices = Enumerable.Range(0, keep).Select(n => (int)Call(plugin, "ReplayTrailSourceIndex", n, keep, 200)).ToArray();
        check(indices.Zip(indices.Skip(1), (a, b) => b > a).All(x => x), "subsampled trail points stay in order");
        check((int)Call(plugin, "ReplayTrailKeep", 10, 4096) == 10 && (int)Call(plugin, "ReplayTrailSourceIndex", 7, 10, 10) == 7, "short trails are copied unchanged");
        check((int)Call(plugin, "ReplayTrailKeep", 200, 5) == 5, "the per-sample trail point budget bounds the copy");
        check((int)plugin.GetField("ReplayUniqueOrdinalBase", All).GetRawConstantValue() >= 1000000, "unique recorder ordinals cannot collide with natural scene ordinals");
    }

    private static MethodInfo Method(Type type, string name, params Type[] parameters) =>
        parameters.Length == 0 ? type.GetMethods(All | BindingFlags.DeclaredOnly).FirstOrDefault(m => m.Name == name) : type.GetMethod(name, All | BindingFlags.DeclaredOnly, null, parameters, null);

    // Every new hook resolves against the installed game, and the transpiled
    // CreateParticle still contains the exact Instantiate call it redirects.
    private static void HookChecks()
    {
        var game = Assembly.Load("Assembly-CSharp");
        var unity = Assembly.Load("UnityEngine.CoreModule");
        Type T(string name) => game.GetType(name, true);
        var gameObject = unity.GetType("UnityEngine.GameObject", true); var transform = unity.GetType("UnityEngine.Transform", true);
        check(Method(T("Glass"), "Shatter") != null && T("Glass").GetField("broken") != null, "installed game declares Glass.Shatter and Glass.broken");
        check(Method(T("Breakable"), "Break", typeof(float)) != null && T("Breakable").GetField("broken") != null && T("Breakable").GetField("activateOnBreak") != null && T("Breakable").GetField("destroyOnBreak") != null,
            "installed game declares Breakable.Break(float) and its break lists");
        var create = Method(T("Breakable"), "CreateParticle", gameObject);
        check(create != null, "installed game declares Breakable.CreateParticle(GameObject)");
        bool instantiates = false;
        var il = create.GetMethodBody().GetILAsByteArray();
        for (int i = 0; i + 4 < il.Length; i++)
        {
            if (il[i] != 0x28) continue; // call
            try
            {
                var called = create.Module.ResolveMethod(BitConverter.ToInt32(il, i + 1), create.DeclaringType.GetGenericArguments(), null) as MethodInfo;
                if (called != null && called.Name == "Instantiate" && called.IsGenericMethod && called.GetGenericArguments()[0] == gameObject && called.GetParameters().Length == 3 &&
                    called.GetParameters()[1].ParameterType.Name == "Vector3" && called.GetParameters()[2].ParameterType.Name == "Quaternion") instantiates = true;
            }
            catch (ArgumentException) { }
        }
        check(instantiates, "Breakable.CreateParticle still calls Instantiate<GameObject>(GameObject, Vector3, Quaternion), the call the replay transpiler redirects");
        var gib = Method(T("BloodsplatterManager"), "GetGib");
        check(gib != null && gib.ReturnType == gameObject, "installed game declares BloodsplatterManager.GetGib returning the pooled gib");
        var limb = Method(T("EnemyIdentifier"), "DestroyLimb");
        check(limb != null && limb.GetParameters()[0].ParameterType == transform, "EnemyIdentifier.DestroyLimb names the limb Transform first");
        check(Method(T("EnemyIdentifierIdentifier"), "Detach") != null && Method(T("EnemyIdentifierIdentifier"), "DetachChildren") != null &&
            Method(T("EnemyIdentifierIdentifier"), "Break", typeof(bool), typeof(bool)) != null, "installed game declares the limb detach/break methods");
        var source = Source("ReplaySpawnPatch.cs");
        foreach (var hook in new[] { "typeof(Glass), \"Shatter\"", "typeof(Breakable), \"Break\"", "typeof(Breakable), \"CreateParticle\"", "typeof(BloodsplatterManager), \"GetGib\"",
            "typeof(EnemyIdentifier), nameof(EnemyIdentifier.DestroyLimb)", "typeof(EnemyIdentifierIdentifier), \"Detach\"", "typeof(EnemyIdentifierIdentifier), \"DetachChildren\"", "typeof(EnemyIdentifierIdentifier), \"Break\"" })
            check(source.Contains(hook), "replay hook source targets " + hook);
        check(!System.Text.RegularExpressions.Regex.IsMatch(Between(source, "class ReplaySpawnPatch", "class ReplayGibPatch"), "__result"), "the shared spawn postfix takes no __result (its targets include void methods)");
    }

    private static string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    private static string Between(string text, string start, string end) { int a = text.IndexOf(start, StringComparison.Ordinal); int b = a < 0 ? -1 : text.IndexOf(end, a + 1, StringComparison.Ordinal); return a < 0 || b < 0 ? "" : text.Substring(a, b - a); }

    private static void SourceChecks()
    {
        var recorder = Source("BloodlinkReplayRecorder.cs");
        var describe = Between(Source("BloodlinkReplayVisuals.cs"), "private ReplayVisual DescribeReplayVisual", "private void PrepareReplayVisualResources");
        check(describe.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(recorder + describe, "(?<![A-Za-z])ReplayPath\\("),
            "the recorder and visual descriptors name every object through the unique recorder path allocator");
        check(recorder.Contains("Owner.ReplayParentPathFor(Path, parent)") && recorder.Contains("parent = ParentPath"), "recorded poses carry the parent of re-parented objects");
        check(recorder.Contains("ReplayCorpseSeconds") && recorder.Contains("enemy.DeadAt"), "a fresh corpse keeps its rig on the per-sample poll");
        check(recorder.Contains("EnsureReplayTrail(trail)") && recorder.Contains("CaptureReplayTrail(record, ref trailBudget)"), "spawned trails are recorded as bounded point lists");
        check(recorder.Contains("ReplaySpawnRoot(component.transform)"), "a hook on a child component records its whole prefab instance");
        var discovery = Source("BloodlinkReplayDiscovery.cs");
        check(discovery.Contains("EnsureReplayTrail(trail)"), "scene trails are discovered");
        var paths = Source("ReplayRecorderPaths.cs");
        check(paths.Contains("ReplayPathOwnerHolds(owner)") && paths.Contains("ReplayUniqueOrdinalBase + ++replayPathSerial"), "a path held by another live object is never reused");
        var visuals = Source("BloodlinkReplayVisuals.cs");
        check(visuals.Contains("renderer is SpriteRenderer sprite") && visuals.Contains("renderer is TrailRenderer trail") && visuals.Contains("ReplayRecordPath(bones[i])"),
            "sprite and trail renderers are described, bone paths use recorder identities");
        check(visuals.Contains("AddComponent<SpriteRenderer>()") && visuals.Contains("replayTrailProxies.Add(line)") && visuals.Contains("ReplayMaterial(names[i])"),
            "playback builds sprite and trail proxies and resolves instanced materials");
        var states = Source("BloodlinkReplayObjectStates.cs");
        check(states.Contains("ApplyReplayParent(binding.Target, pose.parent)") && states.Contains("replayOriginalParents") && states.Contains("desired.IsChildOf(target)"),
            "playback re-parents recorded objects, restores the original parent on a seek and refuses cycles");
    }

    // Diagnostic over a real recording: duplicated pose paths in one delta
    // sample mean two live objects shared one identity (fixed in format 12).
    internal static void RealRecordingCoverage(Assembly assembly, Type plugin, string path, int format)
    {
        if (format < 10) return;
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFileReader", true);
        var stringsType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true);
        var decode = plugin.GetMethods(All).Single(m => m.Name == "DecodeReplayFrame" && m.GetParameters().Length == 3);
        var reader = (IDisposable)Activator.CreateInstance(readerType, All, null, new object[] { path, format }, null);
        try
        {
            var times = (List<float>)readerType.GetProperty("Times", All).GetValue(reader);
            var keys = (List<bool>)readerType.GetProperty("Keyframes", All).GetValue(reader);
            var segment = readerType.GetMethod("ReadPayloadSegment", All); var strings = Activator.CreateInstance(stringsType, true);
            int duplicateSamples = 0, sprites = 0, trails = 0, parented = 0; var kinds = new Dictionary<int, int>();
            for (int i = 0; i < times.Count; i++)
            {
                var frame = decode.Invoke(null, new object[] { segment.Invoke(reader, new object[] { i, format }), strings, keys[i] });
                var seen = new HashSet<string>(StringComparer.Ordinal); bool duplicate = false;
                foreach (var pose in (Array)Read(frame, "poses")) { if (!seen.Add((string)Read(pose, "path"))) duplicate = true; if (Read(pose, "parent") != null) parented++; }
                if (duplicate && !keys[i]) duplicateSamples++;
                foreach (var visual in (Array)Read(frame, "visuals")) { int kind = (int)Read(visual, "kind"); kinds[kind] = kinds.TryGetValue(kind, out var n) ? n + 1 : 1; if (kind == 4) sprites++; if (kind == 5) trails++; }
            }
            Console.WriteLine("Replay coverage: format=" + format + ", samples=" + times.Count + ", delta samples with a shared pose path=" + duplicateSamples +
                ", visual kinds=" + string.Join("/", kinds.OrderBy(k => k.Key).Select(k => k.Key + ":" + k.Value)) + ", re-parented poses=" + parented + ".");
            if (format >= 12) check(duplicateSamples == 0, "a format-12 recording never writes two live objects under one path");
        }
        finally { reader.Dispose(); }
    }
}
