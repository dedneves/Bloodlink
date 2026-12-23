using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

// Replay HUD/blood/saw/loading fixes, exercised through the built DLL.
internal static class ReplayFixChecks
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static Action<bool, string> check;
    private static object Read(object target, string field) => target.GetType().GetField(field, All).GetValue(target);
    private static void Write(object target, string field, object value) => target.GetType().GetField(field, All).SetValue(target, value);

    internal static void Run(Assembly assembly, Type plugin, Type frameType, Action<bool, string> verify)
    {
        check = verify;
        HudRuleChecks(assembly);
        ExtendedHudCodecChecks(assembly, plugin, frameType);
        TeammateHudChecks(assembly);
        PackedParticleChecks(plugin);
        FrameRateChecks(assembly);
        EncoderTagChecks(assembly, plugin, frameType);
        LoadProgressChecks(assembly);
        SceneLoadPatchChecks(assembly);
        ScrubberChecks(assembly);
        SourceContractChecks();
        RealRecordingBloodChecks(assembly, plugin);
    }

    private static object Call(Type type, string name, params object[] args) =>
        type.GetMethods(All).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(null, args);

    // The values the stock widgets display for a recorded state.
    private static void HudRuleChecks(Assembly assembly)
    {
        var rules = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayHudRules", true);
        check((float)Call(rules, "RailFill", 2f) == .5f, "railcannon meter fills raicharge/4 like RailcannonMeter (2 -> 0.5)");
        check((float)Call(rules, "RailFill", 4f) == 1f && !(bool)Call(rules, "RailFull", 4f), "charge 4 is a full bar but not yet the 'full' colour");
        check((float)Call(rules, "RailFill", 5f) == 1f && (bool)Call(rules, "RailFull", 5f), "charge above 4 is the full railcannon state");
        check((string)Call(rules, "StaminaText", 250f) == "2.50" && (string)Call(rules, "StaminaText", 33f) == "0.33", "stamina text is stamina/100 with two decimals, culture-invariant");
        check((string)Call(rules, "HardDamageText", 30f) == "/70", "hard damage text is '/' + (100 - antiHp)");
        check((float)Call(rules, "FistFill", 1f) == .5f && (float)Call(rules, "FistFill", 3f) == 1f, "fist icon fill is punchStamina/2, clamped");
        check((string)Call(rules, "Speed", 2, 3f, 4f, 4f, false) == "SPEED: 5.00 hu/s", "horizontal speedometer matches the native format");
        check((string)Call(rules, "Speed", 3, 3f, -4f, 0f, true) == "4", "classic vertical speedometer is the rounded absolute value");
        var longText = new string('A', 900);
        check(((string)Call(rules, "ClampStyleInfo", longText)).Length == 512, "style feed text is capped at 512 characters");
    }

    private static string V(float x, float y, float z) => "{\"x\":" + F(x) + ",\"y\":" + F(y) + ",\"z\":" + F(z) + "}";
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static object Frame(Assembly assembly, Type frameType, string json) =>
        assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayJson", true).GetMethod("FromJson", All).MakeGenericMethod(frameType).Invoke(null, new object[] { json });

    private static string HudFrameJson(string hud) =>
        "{\"t\":0.5,\"clock\":10,\"timescale\":1,\"players\":[],\"poses\":[],\"objects\":[],\"views\":[{\"player\":1,\"position\":" + V(1, 2, 3) +
        ",\"rotation\":{\"x\":0,\"y\":0,\"z\":0,\"w\":1},\"fov\":90,\"received\":9.9,\"hud\":" + hud + ",\"hasNativeHudPose\":false}]}";

    private static object RoundTrip(Assembly assembly, Type plugin, object frame, byte? tag)
    {
        var codec = plugin.GetNestedType("ReplayFrameCodec", All);
        var writerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringWriter", true);
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true);
        var memory = new MemoryStream(); var output = new BinaryWriter(memory);
        var strings = Activator.CreateInstance(writerType, true);
        if (tag.HasValue) codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 4).Invoke(null, new object[] { output, strings, frame, tag.Value });
        else codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 3).Invoke(null, new object[] { output, strings, frame });
        output.Flush();
        var bytes = memory.ToArray();
        check(bytes[0] == (tag ?? 12), "binary sample starts with tag " + (tag ?? 12));
        return codec.GetMethod("Read", All).Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes)), Activator.CreateInstance(readerType, true), false });
    }

    private static object HudOf(object frame) => Read(((Array)Read(frame, "views")).GetValue(0), "hud");

    private static void ExtendedHudCodecChecks(Assembly assembly, Type plugin, Type frameType)
    {
        string hud = "{\"hardDamage\":12,\"stamina\":150,\"rail\":2.5,\"styleMeter\":0.25,\"styleRank\":2,\"weaponIcon\":\"ShotgunSaw\",\"weaponGlow\":\"ShotgunSawGlow\"," +
            "\"extended\":true,\"comboActive\":true,\"punchStamina\":1.5,\"freshness\":7.5,\"fistIcon\":\"FeedbackerIcon\",\"styleInfo\":\"+ <color=orange>DOUBLE KILL</color>\\n+ KILL\"," +
            "\"freshnessText\":\"FRESH\",\"fistR\":0.2,\"fistG\":0.6,\"fistB\":1,\"fistA\":1}";
        var frame = Frame(assembly, frameType, HudFrameJson(hud));
        var decoded = HudOf(RoundTrip(assembly, plugin, frame, null));
        check((bool)Read(decoded, "extended") && (bool)Read(decoded, "comboActive"), "format 11 keeps the extended HUD flag and combo state");
        check((float)Read(decoded, "punchStamina") == 1.5f && (string)Read(decoded, "fistIcon") == "FeedbackerIcon" && (float)Read(decoded, "fistG") == .6f, "arm icon, punch stamina and arm colour survive the codec");
        check((string)Read(decoded, "styleInfo") == "+ <color=orange>DOUBLE KILL</color>\n+ KILL" && (string)Read(decoded, "freshnessText") == "FRESH" && (float)Read(decoded, "freshness") == 7.5f,
            "style feed and weapon freshness survive the codec");
        check((float)Read(decoded, "rail") == 2.5f && (int)Read(decoded, "styleRank") == 2 && (string)Read(decoded, "weaponIcon") == "ShotgunSaw", "base HUD values are unchanged in format 11");
        var legacy = HudOf(RoundTrip(assembly, plugin, frame, (byte)10));
        check(!(bool)Read(legacy, "extended") && (string)Read(legacy, "styleInfo") == null && (float)Read(legacy, "stamina") == 150f,
            "a tag-10 sample (format 10 file) decodes without the extended block");
        var basic = HudOf(RoundTrip(assembly, plugin, Frame(assembly, frameType, HudFrameJson("{\"hardDamage\":0,\"stamina\":300,\"rail\":5,\"styleMeter\":0,\"styleRank\":0,\"weaponIcon\":\"\",\"weaponGlow\":\"\"}")), null));
        check(!(bool)Read(basic, "extended"), "a remote view (network HUD, no extension) stays non-extended in format 11");
        // The network HUD codec never carries the extension (protocol unchanged).
        var hudType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayHudStats", true);
        var hudCodec = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayHudCodec", true);
        var network = new MemoryStream(); var networkWriter = new BinaryWriter(network);
        hudCodec.GetMethod("Write", All).Invoke(null, new object[] { networkWriter, Read(((Array)Read(frame, "views")).GetValue(0), "hud") });
        networkWriter.Flush();
        var networkHud = hudCodec.GetMethod("Read", All).Invoke(null, new object[] { new BinaryReader(new MemoryStream(network.ToArray())) });
        check(networkHud != null && !(bool)Read(networkHud, "extended") && network.Length < 64, "the live ReplayCamera HUD payload is still the protocol-100 layout");
        check(hudType.GetField("MaxStyleInfoChars", All) != null, "extended HUD declares its style-feed bound");
    }

    // The part of a teammate's HUD the base message leaves out.
    private static void TeammateHudChecks(Assembly assembly)
    {
        var hudType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayHudStats", true);
        var codec = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayHudCodec", true);
        var bytes = new Func<object, byte[]>(hud =>
        {
            var stream = new MemoryStream(); var writer = new BinaryWriter(stream);
            codec.GetMethod("WriteExtra", All).Invoke(null, new[] { writer, hud }); writer.Flush(); return stream.ToArray();
        });
        var read = new Func<byte[], object, bool>((data, hud) => (bool)codec.GetMethod("ReadExtra", All).Invoke(null, new[] { new BinaryReader(new MemoryStream(data)), hud }));
        var sent = Activator.CreateInstance(hudType, true);
        Write(sent, "extended", true); Write(sent, "comboActive", true); Write(sent, "punchStamina", 1.5f); Write(sent, "freshness", 7.25f);
        Write(sent, "fistIcon", "Feedbacker"); Write(sent, "freshnessText", "FRESH"); Write(sent, "styleInfo", "+ <color=orange>DOUBLE KILL</color>\n+ KILL");
        Write(sent, "fistR", 1f); Write(sent, "fistG", .5f); Write(sent, "fistA", 1f);
        var got = Activator.CreateInstance(hudType, true); var payload = bytes(sent);
        check(read(payload, got) && (bool)Read(got, "extended") && (bool)Read(got, "comboActive") && (float)Read(got, "punchStamina") == 1.5f && (float)Read(got, "freshness") == 7.25f &&
            (string)Read(got, "fistIcon") == "Feedbacker" && (string)Read(got, "freshnessText") == "FRESH" && (string)Read(got, "styleInfo") == (string)Read(sent, "styleInfo") &&
            (float)Read(got, "fistR") == 1f && Math.Abs((float)Read(got, "fistG") - .5f) < .01f, "a teammate's arm, combo feed and freshness arrive whole");
        check(bytes(null).Length == 1 && !read(bytes(null), got), "a message without news costs one byte");
        Write(sent, "styleInfo", string.Join("\n", Enumerable.Repeat("+ <color=#00ffffff>ÁÉÍ PROJECTILE BOOST</color>", 40)));
        var bounded = Activator.CreateInstance(hudType, true); var large = bytes(sent);
        check(large.Length <= (int)codec.GetField("MaxExtraBytes", All).GetRawConstantValue() && read(large, bounded), "a long combo feed stays inside the message limit");
        var kept = (string)Read(bounded, "styleInfo");
        check(kept.Length > 0 && kept.Split('\n').All(line => line.EndsWith("</color>", StringComparison.Ordinal)), "the feed is cut between lines, never inside a tag");
        int refused = 0;
        for (int cut = 1; cut < payload.Length; cut++)
            try { read(payload.Take(cut).ToArray(), Activator.CreateInstance(hudType, true)); } catch (TargetInvocationException) { refused++; }
        check(refused == payload.Length - 1, "every cut-off message is refused");
        var broken = (byte[])payload.Clone(); BitConverter.GetBytes(float.NaN).CopyTo(broken, 2);
        bool invalid = false; try { read(broken, Activator.CreateInstance(hudType, true)); } catch (TargetInvocationException error) { invalid = error.InnerException is InvalidDataException; }
        check(invalid, "a value that is not a number is refused");
        var later = Activator.CreateInstance(hudType, true); Call(codec, "KeepExtra", got, later);
        check((bool)Read(later, "extended") && (string)Read(later, "fistIcon") == "Feedbacker", "the last known arm and feed stay between two messages");
        check(!(bool)Call(codec, "ExtraChanged", got, later) && (bool)Call(codec, "ExtraChanged", null, later), "only news are sent at once");
        Write(later, "styleInfo", "+ KILL"); check((bool)Call(codec, "ExtraChanged", got, later), "a new combo line is news");
    }

    // Playback keeps every particle of the recording in memory, packed.
    private static void PackedParticleChecks(Type plugin)
    {
        var particleType = plugin.GetNestedType("ReplayParticle", All); var systemType = plugin.GetNestedType("ReplayParticles", All);
        var vector = particleType.GetField("p", All).FieldType; var color = particleType.GetField("color", All).FieldType; var random = new Random(9);
        Func<float, float, float, object> V = (x, y, z) => Activator.CreateInstance(vector, x, y, z);
        foreach (var uniform in new[] { true, false })
        {
            const int Count = 300; var values = Array.CreateInstance(particleType, Count + 5);
            for (int i = 0; i < Count; i++)
            {
                var item = Activator.CreateInstance(particleType); float size = .05f + (float)random.NextDouble();
                Write(item, "p", V(600f + (float)random.NextDouble() * 20f, -40f, (float)random.NextDouble() * 5f)); Write(item, "size", V(size, uniform ? size : size * 2f, size));
                Write(item, "color", Activator.CreateInstance(color, 1f, .5f, 0f, .25f)); Write(item, "rotation", (float)random.NextDouble() * 359f); Write(item, "life", 1.5f); Write(item, "start", 3f); Write(item, "seed", (uint)random.Next());
                values.SetValue(item, i);
            }
            var packed = (byte[])Call(plugin, "PackReplayParticles", values, Count);
            check(packed.Length < Count * 27, "a particle takes at most 26 bytes in memory (" + packed.Length / Count + ")");
            var state = Activator.CreateInstance(systemType, true); Write(state, "packed", packed);
            var unpack = plugin.GetMethod("UnpackReplayParticles", All); var arguments = new object[] { state, null, int.MaxValue };
            check((int)unpack.Invoke(null, arguments) == Count, "every particle comes back"); var back = (Array)arguments[1]; bool same = true;
            for (int i = 0; i < Count; i++)
            {
                object a = values.GetValue(i), b = back.GetValue(i);
                foreach (var axis in new[] { "x", "y", "z" })
                    if (Math.Abs((float)Read(Read(a, "p"), axis) - (float)Read(Read(b, "p"), axis)) > .001f || Math.Abs((float)Read(Read(a, "size"), axis) - (float)Read(Read(b, "size"), axis)) > .001f) same = false;
                if ((uint)Read(a, "seed") != (uint)Read(b, "seed") || Math.Abs((float)Read(a, "rotation") - (float)Read(b, "rotation")) > .01f || (float)Read(b, "life") != 1.5f || (float)Read(b, "start") != 3f ||
                    Math.Abs((float)Read(Read(b, "color"), "g") - .5f) > .003f || (float)Read(Read(b, "color"), "r") != 1f) same = false;
            }
            check(same, "packed particles keep place, size, colour, rotation, life and identity");
            check((int)unpack.Invoke(null, new object[] { state, null, 10 }) == 10, "the screen's own limit is respected");
            var broken = values.GetValue(0); Write(broken, "p", V(float.NaN, 0f, 0f)); values.SetValue(broken, 0);
            Write(state, "packed", Call(plugin, "PackReplayParticles", values, Count)); arguments = new object[] { state, null, int.MaxValue }; unpack.Invoke(null, arguments);
            check(Math.Abs((float)Read(Read(((Array)arguments[1]).GetValue(1), "p"), "x") - (float)Read(Read(values.GetValue(1), "p"), "x")) < .001f, "one broken particle does not move the others");
        }
        var plain = Activator.CreateInstance(systemType, true); Write(plain, "packed", Call(plugin, "PackReplayParticles", Array.CreateInstance(particleType, 0), 0));
        check((int)plugin.GetMethod("UnpackReplayParticles", All).Invoke(null, new object[] { plain, null, int.MaxValue }) == 0, "an empty system stays empty");
    }

    // The window in the background and the enemies sampled per frame.
    private static void FrameRateChecks(Assembly assembly)
    {
        var limit = assembly.GetType("ULTRAKILL.Bloodlink.Core.BackgroundFrameLimit", true);
        check((bool)Call(limit, "Wanted", true, false, false, 60) && !(bool)Call(limit, "Wanted", true, true, false, 60) && !(bool)Call(limit, "Wanted", false, false, false, 60) &&
            !(bool)Call(limit, "Wanted", true, false, true, 60) && !(bool)Call(limit, "Wanted", true, false, false, 0), "only a connected window in the background is limited, never while loading");
        check((int)Call(limit, "Rate", 60, -1, 0, 144) == 60 && (int)Call(limit, "Rate", 5, -1, 0, 144) == 30, "the limit never drops below 30");
        check((int)Call(limit, "Rate", 60, 40, 0, 144) == 0 && (int)Call(limit, "Rate", 60, -1, 1, 60) == 0 && (int)Call(limit, "Rate", 60, -1, 1, 144) == 60, "a window that is already slower is left alone");
        var order = assembly.GetType("ULTRAKILL.Bloodlink.Enemies.EnemyStateOrderPolicy", true);
        foreach (var total in new[] { 1, 7, 40, 200 })
            foreach (var delta in new[] { 1f / 240f, 1f / 60f, 1f / 20f })
            {
                int remaining = total, frames = 0, most = 0; float time = 0f;
                while (remaining > 0 && frames < 1000)
                {
                    int slice = (int)Call(order, "CaptureSlice", total, remaining, delta, 1f / 20f, 4);
                    if (slice <= 0 || slice > remaining) break;
                    remaining -= slice; most = Math.Max(most, slice); frames++; time += delta;
                }
                check(remaining == 0 && time <= 1f / 20f + delta, "every enemy is sampled inside one interval (" + total + " enemies, " + delta + " s)");
                if (total == 200 && delta < .005f) check(most <= 40, "a big arena is spread over several frames");
            }
        check((int)Call(order, "CaptureSlice", 10, 0, .01f, .05f, 4) == 0 && (int)Call(order, "CaptureSlice", 10, 6, float.NaN, .05f, 4) == 6, "an odd frame time never loses an enemy");
        var buffer = assembly.GetType("ULTRAKILL.Bloodlink.Core.BloodlinkPlugin", true).GetNestedType("ReplayPlaybackFrames", All);
        check((long)Call(buffer, "MemoryBudget", 0) == 512L << 20 && (long)Call(buffer, "MemoryBudget", 8192) == 2048L << 20 && (long)Call(buffer, "MemoryBudget", 65536) == 3072L << 20, "a replay may use a quarter of the memory, 512 MB to 3 GB");
    }

    private static void EncoderTagChecks(Assembly assembly, Type plugin, Type frameType)
    {
        var encoderType = plugin.GetNestedType("ReplayRecordingEncoder", All);
        var encoder = Activator.CreateInstance(encoderType, All, null, new object[] { 10f }, null);
        var memory = new MemoryStream(); var writer = new BinaryWriter(memory);
        encoderType.GetMethod("Encode", All).Invoke(encoder, new object[] { Frame(assembly, frameType, HudFrameJson("null")), writer });
        writer.Flush();
        check(memory.ToArray()[0] == 12, "the recorder writes tag-12 samples");
    }

    private static void LoadProgressChecks(Assembly assembly)
    {
        var progress = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayLoadProgress", true);
        Func<int, float, float, float, float> weighted = (stage, data, scene, resources) => (float)Call(progress, "Weighted", stage, data, scene, resources);
        float previous = -1f;
        foreach (var point in new[] { (1, 0f, 0f, 0f), (1, .5f, 0f, 0f), (1, 1f, 0f, 0f), (2, 1f, 0f, 0f), (3, 1f, 0f, 0f), (3, 1f, .5f, 0f), (3, 1f, 1f, 0f), (4, 1f, 1f, 0f), (5, 1f, 1f, 0f), (5, 1f, 1f, 1f), (6, 1f, 1f, 1f) })
        {
            float value = weighted(point.Item1, point.Item2, point.Item3, point.Item4);
            check(value >= previous - 1e-6f && value >= 0f && value <= 1f, "loading percentage never goes backwards across stages (" + point + " -> " + value + ")");
            previous = value;
        }
        check(weighted(6, 0, 0, 0) == 1f && weighted(0, 1, 1, 1) == 0f, "playing is 100%, idle is 0%");
        check(Math.Abs(weighted(1, .5f, 0, 0) - .25f) < 1e-5f, "decoding half the recording shows 25%");
        check(weighted(3, 1f, float.NaN, 0) == weighted(3, 1f, 0f, 0), "an invalid scene progress value is treated as 0");
        check((string)Call(progress, "StageLabel", 3) == "LOADING LEVEL" && (string)Call(progress, "StageLabel", 1) == "DECODING RECORDING", "stage labels are native-style uppercase");
    }

    private static void SceneLoadPatchChecks(Assembly assembly)
    {
        var patch = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplaySceneLoadProgressPatch", true);
        var targets = ((IEnumerable)patch.GetMethod("TargetMethods", All).Invoke(null, null)).Cast<MethodBase>().ToArray();
        check(targets.Length >= 1 && targets.All(t => t.Name == "LoadSceneAsync"), "installed Addressables exposes the scene-load overload the loading screen observes (" + targets.Length + ")");
        check((bool)patch.GetMethod("Prepare", All).Invoke(null, null), "the scene-load progress patch prepares (a missing overload would skip it, never break PatchAll)");
        check(Math.Abs((float)patch.GetProperty("Progress", All).GetValue(null)) < 1e-6f, "no captured handle reads as 0% scene progress");
    }

    private static void ScrubberChecks(Assembly assembly)
    {
        var plugin = assembly.GetType("ULTRAKILL.Bloodlink.Core.BloodlinkPlugin", true);
        check((string)Call(plugin, "ReplayMeshAssetName", "Body Instance Instance") == "Body" && (string)Call(plugin, "ReplayMeshAssetName", "Replay Body") == "Body" && (string)Call(plugin, "ReplayMeshAssetName", new object[] { null }) == "",
            "copies of a mesh are the mesh");
        var same = plugin.GetMethod("SameReplayRope", All); var vector = same.GetParameters()[0].ParameterType.GetElementType().GetElementType();
        Array Line(params float[] x) { var line = Array.CreateInstance(vector, x.Length); for (int i = 0; i < x.Length; i++) line.SetValue(Activator.CreateInstance(vector, x[i], 0f, 0f), i); return line; }
        bool Same(Array[] a, Array[] b)
        {
            Array Rope(Array[] pieces) { var rope = Array.CreateInstance(vector.MakeArrayType(), pieces.Length); for (int i = 0; i < pieces.Length; i++) rope.SetValue(pieces[i], i); return rope; }
            return (bool)same.Invoke(null, new object[] { Rope(a), Rope(b) });
        }
        check(Same(new[] { Line(0, 5, 10), Line(100, 120) }, new[] { Line(3, 6, 10.5f), Line(100, 140) }), "a flying hook and a walking player keep the rope's pieces");
        check(!Same(new[] { Line(0, 5, 10), Line(100, 120) }, new[] { Line(101, 120) }) && !Same(new[] { Line(0, 10), Line(100, 120) }, new[] { Line(0, 40), Line(200, 220) }) &&
            !Same(new[] { Line(0, 5, 10) }, new[] { Line(0, 10) }) && !Same(new Array[0], new Array[0]), "pieces on other sides of a portal are never joined");
        var scrubber = assembly.GetType("ULTRAKILL.Bloodlink.UI.ReplayTimelineScrubber", true);
        check((float)Call(scrubber, "Normalize", 50f, 0f, 200f) == .25f, "timeline press maps to its normalized position");
        check((float)Call(scrubber, "Normalize", -40f, 0f, 200f) == 0f && (float)Call(scrubber, "Normalize", 900f, 0f, 200f) == 1f, "timeline clamps outside the track");
        check((float)Call(scrubber, "Normalize", float.NaN, 0f, 200f) == 0f && (float)Call(scrubber, "Normalize", 5f, 0f, 0f) == 0f, "timeline ignores invalid geometry");
    }

    private static string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    private static string Between(string text, string start, string end) { int a = text.IndexOf(start, StringComparison.Ordinal); int b = text.IndexOf(end, a + 1, StringComparison.Ordinal); return a < 0 || b < 0 ? "" : text.Substring(a, b - a); }

    // Regression guards on the playback paths that cannot run without Unity.
    private static void SourceContractChecks()
    {
        var rig = Source("BloodlinkReplayPovRig.cs");
        check(!rig.Contains("replayHeldOriginal.SetActive") && rig.Contains("HideReplayHeldOriginal(false);"), "a carried item never changes whether the scene object exists");
        var recorded = Source("BloodlinkReplayEvents.cs"); recorded = recorded.Substring(recorded.IndexOf("string listener", StringComparison.Ordinal), 220);
        check(recorded.IndexOf("Canvas", StringComparison.Ordinal) < recorded.IndexOf("NewMovement", StringComparison.Ordinal), "sounds of the screen are told apart from sounds of the body");
        check(rig.Contains("ApplyReplayPortalRope(rig);") && rig.IndexOf("ApplyReplayPortalRope(rig);", StringComparison.Ordinal) < rig.IndexOf("if (!rig.Rope.enabled) return;", StringComparison.Ordinal),
            "a rope drawn in pieces through a portal is shown although the arm's own line is off");
        var visuals = Source("BloodlinkReplayVisuals.cs");
        check(Between(visuals, "private void ApplyReplayLook", "private readonly HashSet<LineRenderer>").Contains("skin.sharedMesh = mesh"), "a dying enemy's other mesh replaces the living one");
        var proxy = Between(visuals, "private ParticleSystem CreateReplayParticleProxy", "private ParticleSystemRenderer ReplayParticleTemplate");
        check(proxy.Contains("system.Play(") && !proxy.Contains(".Stop("), "particle proxies (blood) are left playing, never stopped, so SetParticles draws");
        check(proxy.Contains("CopyReplayParticleLook"), "particle proxies copy the native renderer look by material");
        check(visuals.Contains("UpdateReplayLineInterpolation") && visuals.Contains("pair.Follow.position"), "chains/beams interpolate per frame and the saw chain follows the 60 Hz saw");
        var scene = Source("BloodlinkReplaySceneParticles.cs");
        check(scene.Contains("playOnAwake = false") && scene.Contains("useUnscaledTime = true"), "native pooled blood cannot replay its own burst; uncaptured ambience keeps running");
        var native = Source("BloodlinkReplayNativeHud.cs");
        check(!native.Contains("renderer.enabled = true") && native.Contains("SettleReplayHudOpenEffect"), "the HUD no longer force-enables hidden renderers and settles open animations");
        var pov = Source("BloodlinkReplayPovHud.cs");
        check(!pov.Contains("group.alpha = 1f") && pov.Contains("ReplayHudRules.RailFill") && pov.Contains("replayFistBinding") && pov.Contains("replayShowStandardHud"),
            "POV HUD emulates the native widget rules (rail, fist, HUD type) without forcing CanvasGroups visible");
        check(Source("BloodlinkReplayFriendHud.cs").Contains("nativeInfoCanvas == null"), "replay friend cards are only a fallback for the native info HUD cards");
        var ui = Source("BloodlinkReplayNativeUi.cs");
        check(!ui.Contains("GUILayout") && !ui.Contains("OnGUI") && ui.Contains("NativeMenuButtonFactory.Clone(terminalTemplate"), "replay UI is uGUI built from the native terminal templates");
        check(ui.Contains("ReplayLoadProgress.Weighted") && ui.Contains("PreparationProgress") && ui.Contains("ReplaySceneLoadProgressPatch.Progress"), "loading screen percentage comes from data, scene and resource progress");
        var recorder = Source("BloodlinkReplayRecorder.cs");
        check(Between(recorder, "private int ReplayLookKey", "private static int ReplayColorStep").Contains("skin.sharedMesh"), "a changed mesh is a changed look");
        check(Between(recorder, "private void SweepReplayRecords", "private void PollReplayHotRecords").Contains("PollReplayRecord(record, replayBaselineRemaining <= 0)"), "the first sample does not read the whole level again");
        var loops = Between(recorder, "private void CaptureReplayLoops", "private void CaptureReplayLines");
        check(loops.Contains("if (!source.loop || clip == null) continue;") && loops.IndexOf("record.Playing = false;", StringComparison.Ordinal) < loops.IndexOf("if (!source.loop", StringComparison.Ordinal),
            "the stop sound of a platform is not written as a loop as well, and its loop is still watched");
        check(recorder.Contains("if (replayBaselineRemaining > 0 || replaySecondLook > 0) return;"), "what moved while the level was read is read again before the first keyframe");
        check(recorder.Contains("IsReplayFastProjectile(part)") && recorder.Contains("EnsureReplayAudio(audio, true)"), "remote saws get 60 Hz tracks and spawned saw loops are polled immediately");
    }

    // A real format-10 recording (Level 0-1) decodes with the format-11 build
    // and carries the blood that playback must draw.
    private static void RealRecordingBloodChecks(Assembly assembly, Type plugin)
    {
        string path = Environment.GetEnvironmentVariable("BLOODLINK_REPLAY_SAMPLE") ??
            @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL\BepInEx\config\BloodlinkReplays\20261128-003522-691\frames.blr";
        if (!File.Exists(path)) { Console.WriteLine("Real recording blood check skipped (no sample at " + path + ")."); return; }
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFileReader", true);
        var reader = (IDisposable)Activator.CreateInstance(readerType, All, null, new object[] { path, 10 }, null);
        try
        {
            var times = (List<float>)readerType.GetProperty("Times", All).GetValue(reader);
            var keys = (List<bool>)readerType.GetProperty("Keyframes", All).GetValue(reader);
            var segment = readerType.GetMethod("ReadPayloadSegment", All);
            var decode = plugin.GetMethods(All).Single(m => m.Name == "DecodeReplayFrame" && m.GetParameters().Length == 3);
            var strings = Activator.CreateInstance(assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true), true);
            int bloodSystems = 0, bloodParticles = 0, legacyHud = 0, extendedHud = 0;
            for (int i = 0; i < Math.Min(times.Count, 1200); i++)
            {
                var frame = decode.Invoke(null, new object[] { segment.Invoke(reader, new object[] { i, 10 }), strings, keys[i] });
                foreach (var view in (Array)Read(frame, "views")) { var hud = Read(view, "hud"); if (hud != null) { if ((bool)Read(hud, "extended")) extendedHud++; else legacyHud++; } }
                foreach (var system in (Array)Read(frame, "particles"))
                {
                    var p = (string)Read(system, "path"); var material = (string)Read(system, "material");
                    if (p.IndexOf("BloodsplatterManager", StringComparison.Ordinal) < 0 || material == null || !material.StartsWith("BloodDrop", StringComparison.Ordinal)) continue;
                    bloodSystems++;
                    foreach (var particle in (Array)Read(system, "particles"))
                    {
                        var size = Read(particle, "size"); var color = Read(particle, "color");
                        check((float)Read(size, "x") > 0f && (float)Read(color, "a") > 0f && (float)Read(color, "r") > (float)Read(color, "g") && (float)Read(particle, "life") > 0f,
                            "recorded blood particles are visible red particles with a lifetime");
                        bloodParticles++;
                    }
                }
            }
            check(bloodSystems > 0 && bloodParticles > 0, "the real 0-1 recording contains pooled blood particle systems (" + bloodSystems + " systems / " + bloodParticles + " particles)");
            check(legacyHud > 0 && extendedHud == 0, "format-10 HUD views decode as non-extended with the format-11 decoder");
            Console.WriteLine("Real recording: " + bloodSystems + " blood systems, " + bloodParticles + " blood particles in the first 1200 samples.");
        }
        finally { reader.Dispose(); }
    }
}
