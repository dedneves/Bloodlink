using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

internal static class ReplayProductionChecks
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    private static void Check(bool value, string why) { checks++; if (!value) throw new Exception(why); }
    private static object Read(object target, string field) => target.GetType().GetField(field, All).GetValue(target);
    private static Assembly assembly;
    private static Type plugin, frameType;
    private static MethodInfo parse, serialize;

    private static void Main(string[] args)
    {
        string game = Environment.GetEnvironmentVariable("BLOODLINK_GAME_DIR") ?? @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var folder in new[] { Path.Combine(game, "ULTRAKILL_Data", "Managed"), Path.Combine(game, "BepInEx", "core") })
            { string path = Path.Combine(folder, file); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        plugin = assembly.GetType("ULTRAKILL.Bloodlink.Core.BloodlinkPlugin", true);
        var expectedVersion = args.Length > 2 ? args[2] : "0.156.0";
        Check((string)plugin.GetField("PluginVersion", All).GetRawConstantValue() == expectedVersion, "actual built DLL reports the release being verified");
        frameType = plugin.GetNestedType("ReplayFrame", All);
        var particle = plugin.GetNestedType("ReplayParticle", All);
        Check(particle.IsValueType, "actual production particles stored contiguously without one managed object per particle");
        var jsonType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayJson", true);
        parse = jsonType.GetMethod("FromJson", All).MakeGenericMethod(frameType);
        serialize = jsonType.GetMethod("ToJson", All);
        string particles = string.Join(",", Enumerable.Repeat("{\"p\":{\"x\":1,\"y\":2,\"z\":3},\"seed\":42,\"life\":0.4,\"start\":1}", 64));
        string legacy = "{\"t\":0.1,\"timescale\":0,\"players\":[],\"poses\":[],\"objects\":[],\"particles\":[{\"path\":\"blood\",\"particles\":[" + particles + "]}]}";
        object decoded = parse.Invoke(null, new object[] { legacy });
        var groups = (Array)Read(decoded, "particles"); var values = (Array)Read(groups.GetValue(0), "particles");
        Check(values.Length == 64 && (uint)Read(values.GetValue(0), "seed") == 42, "class-era JSON particle arrays load into actual production struct DTO");
        string saved = Json(decoded);
        object roundtrip = parse.Invoke(null, new object[] { saved });
        var roundParticles = (Array)Read(((Array)Read(roundtrip, "particles")).GetValue(0), "particles");
        Check((float)Read(Read(roundParticles.GetValue(0), "p"), "y") == 2f && (float)Read(roundtrip, "timescale") == 0f,
            "particle position and hitstop provenance survive the actual serializer");

        var format = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFormat", true);
        Check((int)format.GetField("Current", All).GetRawConstantValue() == 12, "new recordings use binary replay format 12 (re-parenting, sprites, trails)");
        Check((int)format.GetField("Binary", All).GetRawConstantValue() == 10, "format 10 remains the first binary layout");
        var validate = format.GetMethod("Validate", All);
        foreach (int readable in new[] { 2, 9, 10, 11, 12 }) validate.Invoke(null, new object[] { readable, 100 });
        bool future = false;
        try { validate.Invoke(null, new object[] { 13, 100 }); } catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { future = true; }
        Check(future, "format 13 is rejected while formats 2-12 load");
        CodecRoundtripChecks(); ViewmodelMotionChecks(); RecycledCaptureChecks();
        ReplayFixChecks.Run(assembly, plugin, frameType, Check);
        ReplayCoverageChecks.Run(assembly, plugin, frameType, Check);
        // Every replay hook must resolve against the installed game assembly; a
        // missing target is skipped at runtime and would silently lose coverage.
        // (Harmony's AccessTools cannot initialize outside Unity, so the same
        // type/method pairs are resolved with plain reflection.)
        var gameAssembly = Assembly.Load("Assembly-CSharp");
        var hooks = new[] { "EnemyIdentifier.OnEnable", "Projectile.OnEnable", "Bloodsplatter.OnEnable", "Explosion.Start", "Coin.Start", "Nail.Start", "Chainsaw.Start",
            "Grenade.Start", "Cannonball.Start", "GasolineProjectile.Start", "RevolverBeam.Start", "ContinuousBeam.Start", "Harpoon.Start", "Landmine.Start",
            "ExplosionController.Start", "GoreSplatter.OnEnable", "PhysicalShockwave.Start", "VirtueInsignia.Start", "LightningStrikeExplosive.Start",
            "UltrakillEvent.Invoke", "UltrakillEvent.Revert", "Door.Open", "Door.Close" };
        var source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ReplaySpawnPatch.cs"));
        foreach (var hook in hooks)
        {
            var parts = hook.Split('.');
            var type = gameAssembly.GetType(parts[0], false);
            Check(type != null && type.GetMethods(All | BindingFlags.DeclaredOnly).Any(m => m.Name == parts[1]), "installed game declares replay hook target " + hook);
            Check(source.Contains("typeof(" + parts[0] + "), \"" + parts[1] + "\"") || source.Contains("typeof(" + parts[0] + "),\"" + parts[1] + "\""), "replay hook source still targets " + hook);
        }
        string root = Path.Combine(Path.GetTempPath(), "bloodlink-replay-production-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            SyntheticRecordingChecks(root, true);
            SyntheticRecordingChecks(root, false);
            ScaleChecks(root);
        }
        finally
        {
            var resolved = Path.GetFullPath(root);
            if (!resolved.StartsWith(Path.Combine(Path.GetFullPath(Path.GetTempPath()), "bloodlink-replay-production-"), StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected cleanup path.");
            Directory.Delete(resolved, true);
        }

        if (args.Length > 1)
        {
            // Optional real recording; its format comes from the adjacent info.json.
            int fileFormat = 9;
            var info = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1])), "info.json");
            if (File.Exists(info))
            {
                var match = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(info), "\"format\"\\s*:\\s*(\\d+)");
                if (match.Success) fileFormat = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            }
            PrepareAndMeasure(Path.GetFullPath(args[1]), fileFormat, "Actual DLL replay");
            ReplayCoverageChecks.RealRecordingCoverage(assembly, plugin, Path.GetFullPath(args[1]), fileFormat);
        }
        Console.WriteLine("PASS: " + checks + " actual-DLL replay codec/recording/preparation checks. No Unity or Steam started.");
    }

    private static string Json(object value) => (string)serialize.Invoke(null, new object[] { value, false });
    private static object Frame(string json) => parse.Invoke(null, new object[] { json });
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static string V(float x, float y, float z) => "{\"x\":" + F(x) + ",\"y\":" + F(y) + ",\"z\":" + F(z) + "}";
    private static string Q(float x, float y, float z, float w) => "{\"x\":" + F(x) + ",\"y\":" + F(y) + ",\"z\":" + F(z) + ",\"w\":" + F(w) + "}";
    private static string C(float r, float g, float b, float a) => "{\"r\":" + F(r) + ",\"g\":" + F(g) + ",\"b\":" + F(b) + ",\"a\":" + F(a) + "}";
    private static string Player(uint id, string name, float x) =>
        "{\"PlayerId\":" + id + ",\"PlayerName\":\"" + name + "\",\"Position\":" + V(x, 1, 2) + ",\"Rotation\":" + Q(0, .2f, 0, .98f) + ",\"ViewRotation\":" + Q(.1f, 0, 0, .99f) +
        ",\"Velocity\":" + V(3, 0, -1) + ",\"MovementFlags\":9,\"WeaponSlot\":2,\"WeaponVariation\":1,\"WeaponAlternate\":true,\"WeaponName\":\"Shotgun Saw(Clone)\",\"WeaponInventoryMask\":50790659," +
        "\"Health\":87,\"Tick\":5870,\"PrimaryColor\":13381437,\"SecondaryColor\":3159099,\"LightColor\":7723519,\"GlowIntensity\":96,\"AnimatorStateHash\":-12345,\"AnimatorNormalizedTime\":0.25}";

    // Every DTO field, encoded by the production binary codec and decoded back,
    // must equal the JSON roundtrip of the same frame.
    private static void Set(object target, string field, object value) => target.GetType().GetField(field, All).SetValue(target, value);

    // The live recorder reuses its records: what is on disk must be the same as
    // with fresh ones, and the number of records must stop growing.
    private static void RecycledCaptureChecks()
    {
        const int objects = 60, samples = 90;
        var vector = frameType.Assembly.GetType("ULTRAKILL.Bloodlink.Core.BloodlinkPlugin").GetNestedType("ReplayPose", All).GetField("p", All).FieldType;
        var poseType = plugin.GetNestedType("ReplayPose", All); var motionType = plugin.GetNestedType("ReplayMotion", All);
        var systemType = plugin.GetNestedType("ReplayParticles", All); var particleType = plugin.GetNestedType("ReplayParticle", All);
        var pools = Activator.CreateInstance(plugin.GetNestedType("ReplayCapturePools", All), true);
        var encoder = Activator.CreateInstance(plugin.GetNestedType("ReplayRecordingEncoder", All), All, null, new object[] { 1f }, null);
        encoder.GetType().GetField("Pools", All).SetValue(encoder, pools);
        var encode = encoder.GetType().GetMethod("Encode", All); var decode = plugin.GetMethods(All).Single(m => m.Name == "DecodeReplayFrame" && m.GetParameters().Length == 3);
        var strings = Activator.CreateInstance(assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true), true);
        object Take(string pool) { var source = pools.GetType().GetField(pool, All).GetValue(pools); return source.GetType().GetMethod("Take", All).Invoke(source, null); }
        object V(float x) => Activator.CreateInstance(vector, x, 1f, 2f);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var latest = new float[objects]; int keyframes = 0;
        for (int k = 0; k < samples; k++)
        {
            // Every object moves on even samples, a third of them on odd ones.
            var moving = Enumerable.Range(0, objects).Where(i => k % 2 == 0 || i % 3 == 0).ToArray();
            var poses = Array.CreateInstance(poseType, moving.Length);
            for (int n = 0; n < moving.Length; n++)
            {
                var pose = Take("Poses"); seen.Add(pose); latest[moving[n]] = k * 100 + moving[n];
                Set(pose, "path", "0:Root/" + moving[n]); Set(pose, "name", "Bone"); Set(pose, "parent", null); Set(pose, "active", true); Set(pose, "visible", k % 5 != 0);
                Set(pose, "p", V(latest[moving[n]])); poses.SetValue(pose, n);
            }
            var motion = Array.CreateInstance(motionType, 3);
            for (int n = 0; n < 3; n++) { var m = Take("Motions"); seen.Add(m); Set(m, "path", "@view/1"); Set(m, "t", k * .05f + n * .01f); Set(m, "p", V(n)); motion.SetValue(m, n); }
            int used = 1 + k % 7; var system = Take("Particles"); seen.Add(system);
            var values = (Array)system.GetType().GetField("particles", All).GetValue(system) ?? Array.CreateInstance(particleType, 32);
            for (int n = 0; n < used; n++) { var p = Activator.CreateInstance(particleType); particleType.GetField("seed", All).SetValue(p, (uint)(k * 10 + n)); values.SetValue(p, n); }
            Set(system, "path", "blood"); Set(system, "particles", values); Set(system, "used", used);
            var systems = Array.CreateInstance(systemType, 1); systems.SetValue(system, 0);
            var frame = Activator.CreateInstance(frameType, true);
            Set(frame, "t", k * .05f); Set(frame, "poses", poses); Set(frame, "motion", motion); Set(frame, "particles", systems);
            using var memory = new MemoryStream(); using var output = new BinaryWriter(memory);
            bool full = (bool)encode.Invoke(encoder, new object[] { frame, output }); output.Flush(); if (full) keyframes++;
            var read = decode.Invoke(null, new object[] { new ArraySegment<byte>(memory.ToArray()), strings, full });
            var written = Field(read, "poses"); Check(written.Length == (full ? objects : moving.Length), "a recycled sample holds every changed object");
            foreach (var pose in written) { int i = int.Parse(((string)Read(pose, "path")).Substring(7)); if ((float)Read(Read(pose, "p"), "x") != latest[i]) throw new Exception("recycled pose " + i + " at sample " + k); }
            var particles = (Array)Read(Field(read, "particles").GetValue(0), "particles");
            Check(particles.Length == used && (uint)Read(particles.GetValue(used - 1), "seed") == (uint)(k * 10 + used - 1), "only the particles of this sample are written");
            Check(Field(read, "motion").Length == 3 && (float)Read(Field(read, "motion").GetValue(2), "t") == k * .05f + .02f, "recycled motion keeps its time");
        }
        Check(keyframes >= 4, "keyframes are rebuilt from the recycled records");
        Check(seen.Count <= objects * 2 + 4, "records are reused instead of allocated (" + seen.Count + " for " + samples + " samples)");
    }

    private static void ViewmodelMotionChecks()
    {
        var names = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayViewmodelMotion", true).GetMethod("Names", All);
        string First(byte slot, byte variation, bool alternate, byte kind, byte detail = 0) => ((string[])names.Invoke(null, new object[] { slot, variation, alternate, kind, detail })).FirstOrDefault();
        Check(First(1, 0, false, 0) == "Shoot" && First(1, 0, false, 1) == "ChargeShoot", "revolver shots use their own animations");
        Check(First(2, 0, false, 2) == "Fire" && First(2, 1, false, 2) == "PumpFire" && First(2, 0, false, 3) == "Secondary Fire" && First(2, 2, false, 4) == "FireNoReload", "shotgun shots use their own animations");
        Check(First(2, 0, true, 10, 0) == "Fire" && First(2, 0, true, 10, 1) == "FireStrong" && First(2, 0, true, 10, 2) == "FireStrongest", "the hammer swings as hard as it hit");
        Check(First(3, 0, false, 6) == "Shoot" && First(4, 0, false, 5) == "Shoot" && First(5, 0, false, 7) == "Fire" && First(5, 2, false, 9) == "Spray", "nailgun, railcannon and rocket launcher");
        Check(First(0, 0, false, 0) == null, "no weapon, no animation");
    }

    private static void CodecRoundtripChecks()
    {
        string json = "{\"t\":1.5,\"clock\":123.25,\"timescale\":0.5,\"players\":[" + Player(1, "dedneves", 4) + "," + Player(2, "IDK ação", -4) + "]," +
            "\"poses\":[{\"path\":\"0:Room/0:Enemy/0:Hips\",\"name\":\"Hips\",\"p\":" + V(1, 2, 3) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, .7071f, 0, .7071f) + ",\"active\":true,\"visible\":false}]," +
            "\"enemies\":[{\"path\":\"0:Room/0:Enemy\",\"name\":\"Stray\",\"type\":7,\"p\":" + V(5, 6, 7) + ",\"r\":" + Q(0, 0, 0, 1) + "}]," +
            "\"events\":[{\"t\":1.45,\"kind\":\"fire\",\"clip\":null,\"payload\":\"AQID\",\"position\":" + V(1, 1, 1) + ",\"volume\":0.5,\"pitch\":1.1,\"spatial\":1,\"trace\":true,\"end\":" + V(9, 9, 9) + "}]," +
            "\"views\":[{\"player\":1,\"position\":" + V(1, 2, 3) + ",\"rotation\":" + Q(0, 0, 0, 1) + ",\"fov\":105,\"received\":123.2,\"hud\":{\"hardDamage\":12,\"stamina\":300,\"rail\":5,\"styleMeter\":0.5,\"styleRank\":3,\"weaponIcon\":\"ShotgunSaw\",\"weaponGlow\":\"ShotgunSawGlow\"},\"hasNativeHudPose\":true,\"nativeHudPosition\":" + V(-1, -.5f, 1) + ",\"nativeHudRotation\":" + Q(0, .25f, 0, .96f) + ",\"nativeHudFov\":90}," +
            "{\"player\":2,\"position\":" + V(4, 5, 6) + ",\"rotation\":" + Q(0, 0, 0, 1) + ",\"fov\":90,\"received\":122.9,\"hud\":null,\"hasNativeHudPose\":false,\"nativeHudPosition\":" + V(0, 0, 0) + ",\"nativeHudRotation\":" + Q(0, 0, 0, 0) + ",\"nativeHudFov\":0}]," +
            "\"visuals\":[{\"path\":\"0:Room/0:Enemy/0:Body\",\"meshName\":\"Body\",\"meshFile\":\"\",\"root\":\"0:Room/0:Enemy/0:Hips\",\"kind\":2,\"meshVertices\":1234,\"meshSubmeshes\":2,\"materials\":[\"Mat A\",\"\"],\"bones\":[\"0:Room/0:Enemy/0:Hips\",\"\"]}," +
            "{\"path\":\"0:Lamp\",\"meshName\":\"Cube\",\"meshFile\":null,\"root\":null,\"kind\":1,\"meshVertices\":24,\"meshSubmeshes\":1,\"materials\":[\"Lit\"],\"bones\":null}]," +
            "\"particles\":[{\"path\":\"0:Blood\",\"position\":" + V(1, 0, 1) + ",\"scale\":" + V(1, 1, 1) + ",\"rotation\":" + Q(0, 0, 0, 1) + ",\"space\":1,\"mode\":0,\"material\":\"Blood\",\"mesh\":\"\",\"particles\":[" +
            "{\"p\":" + V(1, 2, 3) + ",\"v\":" + V(0, 0, 0) + ",\"size\":" + V(.1f, .1f, .1f) + ",\"color\":" + C(1, 0, 0, .5f) + ",\"rotation\":45,\"life\":.3,\"start\":1,\"seed\":4000000000}]}]," +
            "\"lines\":[{\"path\":\"0:Beam\",\"points\":[" + V(0, 0, 0) + "," + V(0, 0, 10) + "],\"world\":true,\"start\":0.1,\"end\":0.05,\"a\":" + C(1, 1, 1, 1) + ",\"b\":" + C(0, 0, 1, 0) + "}]," +
            "\"loops\":[{\"path\":\"0:Ambience\",\"clip\":\"Wind\",\"position\":" + V(0, 3, 0) + ",\"time\":2.5,\"volume\":0.7,\"pitch\":1,\"spatial\":0.5}]," +
            "\"lights\":[{\"path\":\"0:Lamp\",\"enabled\":true,\"color\":" + C(1, .5f, .2f, 1) + ",\"intensity\":3,\"range\":12,\"spot\":30,\"type\":2}]," +
            "\"environment\":{\"fog\":true,\"fogColor\":" + C(.1f, .2f, .3f, 1) + ",\"ambient\":" + C(.4f, .4f, .4f, 1) + ",\"fogDensity\":0.02}," +
            "\"objects\":[{\"path\":\"0:Room\",\"active\":true,\"pose\":true,\"p\":" + V(0, 0, 50) + ",\"s\":" + V(2, 2, 2) + ",\"r\":" + Q(0, 1, 0, 0) + ",\"renderers\":[true,false,true]}," +
            "{\"path\":\"0:Room/0:Enemy\",\"active\":false,\"pose\":false,\"p\":" + V(0, 0, 0) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, 0, 0, 1) + ",\"renderers\":[]}]," +
            "\"motion\":[{\"path\":\"@view/1\",\"t\":1.49,\"fov\":105,\"p\":" + V(1, 2, 3) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, 0, 0, 1) + "}]}";
        var source = Frame(json);
        var codec = plugin.GetNestedType("ReplayFrameCodec", All);
        var writerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringWriter", true);
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayStringReader", true);
        var memory = new MemoryStream(); var output = new BinaryWriter(memory);
        var strings = Activator.CreateInstance(writerType, true);
        codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 3).Invoke(null, new[] { output, strings, source });
        codec.GetMethods(All).First(m => m.Name == "Write" && m.GetParameters().Length == 3).Invoke(null, new[] { output, strings, source });
        output.Flush();
        long single = memory.Length / 2;
        memory.Position = 0; var input = new BinaryReader(memory);
        var table = Activator.CreateInstance(readerType, true);
        var read = codec.GetMethod("Read", All);
        // Read consumes until end of stream; split the two copies.
        var bytes = memory.ToArray();
        int firstLength = FindSecondFrame(bytes);
        object first = read.Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes, 0, firstLength)), table, false });
        object second = read.Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes, firstLength, bytes.Length - firstLength)), table, false });
        string expected = Json(source).Replace("\"t\":1.5", "\"t\":0.0");
        Check(Json(first) == expected, "binary codec preserves every replay field:\n" + Json(first) + "\n" + expected);
        Check(Json(second) == expected, "second frame decodes through the interned string table");
        Check(bytes.Length - firstLength < firstLength * .8, "repeated paths/names are interned (" + firstLength + " -> " + (bytes.Length - firstLength) + " bytes)");
        Check(firstLength < Encoding.UTF8.GetByteCount(Json(source)) * .7, "binary frame is smaller than its JSON (" + firstLength + " vs " + Encoding.UTF8.GetByteCount(Json(source)) + " bytes)");
        bool trailing = false;
        try { read.Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes)), Activator.CreateInstance(readerType, true), false }); }
        catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { trailing = true; }
        Check(trailing, "decoder rejects a payload with trailing bytes");
        bool truncated = false;
        try { read.Invoke(null, new object[] { new BinaryReader(new MemoryStream(bytes, 0, firstLength / 2)), Activator.CreateInstance(readerType, true), false }); }
        catch (TargetInvocationException error) when (error.InnerException is EndOfStreamException || error.InnerException is InvalidDataException) { truncated = true; }
        Check(truncated, "decoder rejects a truncated payload");
    }

    // Both copies start with the frame tag (10) followed by timescale 0.5f and
    // clock 123.25f; find the second header.
    private static int FindSecondFrame(byte[] bytes)
    {
        var tag = (byte)plugin.GetNestedType("ReplayFrameCodec", All).GetField("Tag", All).GetRawConstantValue();
        var header = new List<byte> { tag }; header.AddRange(BitConverter.GetBytes(.5f)); header.AddRange(BitConverter.GetBytes(123.25f));
        for (int i = 1; i + header.Count <= bytes.Length; i++)
        {
            bool match = true;
            for (int n = 0; match && n < header.Count; n++) match = bytes[i + n] == header[n];
            if (match) return i;
        }
        throw new Exception("second frame not found");
    }

    private const int SampleCount = 60;
    private static float SampleTime(int k) => k / 20f;
    // Delta frames as the recorder queues them: only what changed since the last sample.
    private static string DeltaFrame(int k, bool complete)
    {
        float t = SampleTime(k);
        var poses = new List<string>(); var objects = new List<string>(); var lights = new List<string>(); var visuals = new List<string>();
        string Pose(string path, string name, float x, bool active) => "{\"path\":\"" + path + "\",\"name\":\"" + name + "\",\"p\":" + V(x, 0, 0) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, 0, 0, 1) + ",\"active\":" + (active ? "true" : "false") + ",\"visible\":true}";
        if (k == 0 || complete)
        {
            poses.Add(Pose("0:Root", "Root", 0, true)); poses.Add(Pose("0:Root/0:Static", "Static", 5, true));
            objects.Add("{\"path\":\"0:Root\",\"active\":true,\"pose\":false,\"p\":" + V(0, 0, 0) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, 0, 0, 1) + ",\"renderers\":[true]}");
            visuals.Add("{\"path\":\"0:Root/0:Arm\",\"meshName\":\"Arm\",\"meshFile\":\"\",\"root\":null,\"kind\":1,\"meshVertices\":24,\"meshSubmeshes\":1,\"materials\":[\"Mat\"],\"bones\":null}");
        }
        poses.Add(Pose("0:Root/0:Arm", "Arm", k * .1f, true));
        if (k >= 30 && (k == 30 || k == 40 || complete)) poses.Add(Pose("1:Spawned", "Spawned", 9, k < 40));
        if (k % 10 == 0 || complete) lights.Add("{\"path\":\"0:Lamp\",\"enabled\":true,\"color\":" + C(1, 1, 1, 1) + ",\"intensity\":" + F(k / 10) + ",\"range\":10,\"spot\":30,\"type\":2}");
        var motion = new List<string>();
        for (int s = 2; s >= 0; s--) { float mt = t - s / 60f; motion.Add("{\"path\":\"@view/1\",\"t\":" + F(mt) + ",\"fov\":105,\"p\":" + V(mt * 2, 0, 0) + ",\"s\":" + V(1, 1, 1) + ",\"r\":" + Q(0, 0, 0, 1) + "}"); }
        float clock = 500 + t;
        // Written out of order on purpose: relayed sounds are dated in the past.
        var events = new List<string>();
        if (k % 3 == 0) foreach (float back in new[] { .01f, .04f }) events.Add("{\"t\":" + F(t - back) + ",\"kind\":\"audio\",\"clip\":\"Clip\",\"payload\":null,\"position\":" + V(1, 2, 3) + ",\"end\":" + V(1, 20, 0) + ",\"volume\":0.5,\"pitch\":1,\"spatial\":1,\"trace\":false}");
        if (k == 6) events.Add("{\"t\":" + F(-1) + ",\"kind\":\"stain\",\"clip\":\"0:Root\",\"payload\":null,\"position\":" + V(1, 2, 3) + ",\"end\":" + V(0, 1, 0) + ",\"volume\":0,\"pitch\":0,\"spatial\":0,\"trace\":true}");
        string views = "{\"player\":1,\"position\":" + V(t, 0, 0) + ",\"rotation\":" + Q(0, 0, 0, 1) + ",\"fov\":100,\"received\":" + F(clock) + ",\"hud\":null,\"hasNativeHudPose\":false}," +
            "{\"player\":2,\"position\":" + V(0, t, 0) + ",\"rotation\":" + Q(0, 0, 0, 1) + ",\"fov\":90,\"received\":" + F(500 + SampleTime(k - k % 4) - .01f) + ",\"hud\":null,\"hasNativeHudPose\":false}";
        return "{\"t\":" + F(t) + ",\"clock\":" + F(clock) + ",\"timescale\":1,\"players\":[" + Player(1, "a", t) + "," + Player(2, "b", -t) + "]," +
            "\"poses\":[" + string.Join(",", poses) + "],\"objects\":[" + string.Join(",", objects) + "],\"lights\":[" + string.Join(",", lights) + "],\"visuals\":[" + string.Join(",", visuals) + "]," +
            "\"enemies\":[],\"events\":[" + string.Join(",", events) + "],\"views\":[" + views + "],\"particles\":[],\"lines\":[],\"loops\":[],\"motion\":[" + string.Join(",", motion) + "]}";
    }

    private static Array Field(object frame, string name) => (Array)Read(frame, name) ?? Array.CreateInstance(typeof(object), 0);
    private static object ByPath(Array values, string path) { foreach (var value in values) if ((string)Read(value, "path") == path) return value; return null; }

    // Writes a real recording through the production writer/encoder (binary)
    // or the legacy JSON path, then prepares it with the production buffer.
    private static void SyntheticRecordingChecks(string root, bool binary)
    {
        var directory = Path.Combine(root, binary ? "binary" : "json"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "frames.blr");
        var writerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter", true);
        var writer = Activator.CreateInstance(writerType, All, null, new object[] { path, true, 64 }, null);
        var encoderDelegateType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayChunkEncoder", true);
        var tryWriteBinary = writerType.GetMethod("TryWrite", All, null, new[] { typeof(float), typeof(object), encoderDelegateType }, null);
        var tryWriteJson = writerType.GetMethod("TryWrite", All, null, new[] { typeof(float), typeof(object), typeof(Func<object, string>), typeof(bool) }, null);
        object encoder = null; Delegate encode = null;
        if (binary)
        {
            encoder = Activator.CreateInstance(plugin.GetNestedType("ReplayRecordingEncoder", All), All, null, new object[] { 1f }, null);
            encode = Delegate.CreateDelegate(encoderDelegateType, encoder, encoder.GetType().GetMethod("Encode", All));
        }
        Func<object, string> json = value => Json(value);
        for (int k = 0; k < SampleCount; k++)
        {
            var frame = Frame(DeltaFrame(k, !binary && k % 10 == 0));
            bool queued = binary ? (bool)tryWriteBinary.Invoke(writer, new object[] { SampleTime(k), frame, encode })
                                 : (bool)tryWriteJson.Invoke(writer, new object[] { SampleTime(k), frame, json, k % 10 == 0 });
            Check(queued, "synthetic sample queued");
        }
        ((IDisposable)writer).Dispose();
        var timer = Stopwatch.StartNew();
        while (!(bool)writerType.GetProperty("IsFinished", All).GetValue(writer)) { if (timer.ElapsedMilliseconds > 10000) throw new Exception("writer did not finish"); Thread.Sleep(5); }
        Check(writerType.GetProperty("Error", All).GetValue(writer) == null && File.Exists(path + ".ready"), "synthetic recording completed");
        int format = binary ? 10 : 9;
        var probe = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayRecordingProbe", true).GetMethod("HasPlayers", All);
        Check((bool)probe.Invoke(null, new object[] { path, format }), "recording probe finds players in format " + format);
        // Only the first sample reached the disk: nothing to play between.
        var cut = Path.Combine(directory, "cut.blr"); var whole = File.ReadAllBytes(path);
        File.WriteAllBytes(cut, whole.Take(9 + BitConverter.ToInt32(whole, 5)).ToArray());
        Check(!(bool)probe.Invoke(null, new object[] { cut, format }), "a recording with a single sample is not listed");
        File.WriteAllBytes(cut, whole.Take(9 + BitConverter.ToInt32(whole, 5) + 12).ToArray());
        Check(!(bool)probe.Invoke(null, new object[] { cut, format }), "a second sample cut in the middle does not count");
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFileReader", true);
        object reader = Activator.CreateInstance(readerType, All, null, new object[] { path, format }, null);
        var keyframes = (List<bool>)readerType.GetProperty("Keyframes", All).GetValue(reader);
        Check(keyframes.Count == SampleCount, "every sample indexed");
        Check(!binary || (keyframes.Count(k => k) == 3 && keyframes[0] && keyframes[20] && keyframes[40]), "worker emits a keyframe every second of recording");
        var bufferType = plugin.GetNestedType("ReplayPlaybackFrames", All);
        var buffer = Activator.CreateInstance(bufferType, All, null, new object[] { reader, format }, null);
        try
        {
            timer.Restart();
            while (!(bool)bufferType.GetProperty("IsPrepared", All).GetValue(buffer)) { if (timer.Elapsed.TotalSeconds > 30) throw new Exception("preparation timeout"); Thread.Sleep(5); }
            var pair = bufferType.GetMethod("TryGetPair", All); var sampleOf = bufferType.GetMethod("TryGetSample", All);
            foreach (int index in new[] { 35, 10, 45, 59, 0, 21 })
            {
                object[] call = { index, null, null };
                Check((bool)pair.Invoke(buffer, call), "expanded pair available at " + index);
                var poses = Field(call[1], "poses");
                Check(poses.Length == (index >= 30 ? 4 : 3), format + ": complete world reconstructed from deltas at " + index + " (" + poses.Length + " poses)");
                var arm = ByPath(poses, "0:Root/0:Arm");
                Check(arm != null && Math.Abs((float)Read(Read(arm, "p"), "x") - index * .1f) < 1e-5f, "moving pose has its sample value at " + index);
                var spawned = ByPath(poses, "1:Spawned");
                Check(index < 30 || (spawned != null && (bool)Read(spawned, "active") == index < 40), "spawned object appears and later deactivates at " + index);
                var lamp = ByPath(Field(call[1], "lights"), "0:Lamp");
                Check(lamp != null && (float)Read(lamp, "intensity") == index / 10, "light state carried between its changes at " + index);
                Check(Field(call[1], "objects").Length == 1 && Field(call[1], "visuals").Length == 1, "objects and visual descriptors persist across keyframes");
            }
            object Sample(int index) { object[] call = { index, null }; Check((bool)sampleOf.Invoke(buffer, call), "sample " + index + " available"); return call[1]; }
            var steady = Sample(25);
            var next = (Array)Read(steady, "PoseNext");
            Check(next.Length == 1 && (string)Read(next.GetValue(0), "path") == "0:Root/0:Arm", format + ": a sample only transitions the poses that changed");
            Check((float)Read(Read(((Array)Read(steady, "PosePrev")).GetValue(0), "p"), "x") == 24 * .1f, "transition carries the previous value for interpolation");
            var key = Sample(20);
            Check(((Array)Read(key, "PoseNext")).Length == 1 && ((Array)Read(key, "ObjectNext")).Length == 0, format + ": keyframes do not re-apply the unchanged world");
            var appear = Sample(30);
            bool foundNew = false; var appearNext = (Array)Read(appear, "PoseNext"); var appearPrev = (Array)Read(appear, "PosePrev");
            for (int i = 0; i < appearNext.Length; i++) if ((string)Read(appearNext.GetValue(i), "path") == "1:Spawned") foundNew = appearPrev.GetValue(i) == null;
            Check(foundNew, "new objects arrive as transitions without a previous value");
            Check(((Array)Read(Sample(10), "LightNext")).Length == 1 && ((Array)Read(Sample(11), "LightNext")).Length == 0, "light transitions only when the light changes");
            var tracks = (IDictionary)bufferType.GetProperty("MotionTracks", All).GetValue(buffer);
            var view = tracks["@view/1"];
            var times = (float[])Read(view, "Times");
            Check(times.Length == SampleCount * 3 - 2 || times.Length == SampleCount * 3, "60 Hz camera samples collected into one continuous track (" + times.Length + ")");
            bool increasing = true; for (int i = 1; i < times.Length; i++) increasing &= times[i] > times[i - 1];
            Check(increasing, "motion track is strictly time ordered");
            var played = (Array)bufferType.GetProperty("Events", All).GetValue(buffer); bool ordered = true;
            for (int i = 1; i < played.Length; i++) ordered &= (float)Read(played.GetValue(i), "t") >= (float)Read(played.GetValue(i - 1), "t");
            Check(played.Length == (SampleCount + 2) / 3 * 2 && ordered, format + ": every sound of the recording is played once, in time order (" + played.Length + ")");
            var stains = bufferType.GetProperty("Stains", All).GetValue(buffer);
            Check((int)stains.GetType().GetProperty("Count", All).GetValue(stains) == 1, "blood dated before the recording is kept apart from its sounds");
            var viewTracks = (IDictionary)bufferType.GetProperty("ViewTracks", All).GetValue(buffer);
            if (binary)
            {
                var remote = viewTracks[2u];
                var remoteTimes = (float[])Read(remote, "Times");
                Check(remoteTimes.Length == SampleCount / 4, "remote camera track keeps each network view once (" + remoteTimes.Length + ")");
                Check(Math.Abs(remoteTimes[1] - (SampleTime(4) - .01f)) < 1e-3f, "remote view placed at its arrival time on the recording clock");
            }
            else Check(viewTracks.Count == 0, "legacy recordings without sample clocks keep the per-sample view path");
        }
        finally { ((IDisposable)buffer).Dispose(); }
        Console.WriteLine((binary ? "Binary" : "JSON") + " synthetic recording: " + new FileInfo(path).Length + " bytes for " + SampleCount + " samples.");
    }

    // Scene-sized recording (the 1-1/5-1 user recordings had ~12.8k poses and
    // ~16.5k objects): one baseline, then 50 changes per sample at 20 Hz.
    private static void ScaleChecks(string root)
    {
        const int Baseline = 15000, Samples = 420, Changes = 50;
        var directory = Path.Combine(root, "scale"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "frames.blr");
        var poseType = plugin.GetNestedType("ReplayPose", All); var objectType = plugin.GetNestedType("ReplayObjectState", All);
        var vector = poseType.GetField("p", All).FieldType; var quaternion = poseType.GetField("r", All).FieldType;
        object Vec(float x, float y, float z) { var v = Activator.CreateInstance(vector); vector.GetField("x").SetValue(v, x); vector.GetField("y").SetValue(v, y); vector.GetField("z").SetValue(v, z); return v; }
        var identity = Activator.CreateInstance(quaternion); quaternion.GetField("w").SetValue(identity, 1f);
        var paths = new string[Baseline];
        for (int i = 0; i < Baseline; i++) paths[i] = "0:Level/" + (i / 100) + ":Room " + (i / 100) + "/" + (i % 100) + ":Object " + i;
        Array Poses(int count, Func<int, int> pick, float x)
        {
            var result = Array.CreateInstance(poseType, count);
            for (int i = 0; i < count; i++)
            {
                var pose = Activator.CreateInstance(poseType, true); int id = pick(i);
                poseType.GetField("path", All).SetValue(pose, paths[id]); poseType.GetField("name", All).SetValue(pose, "Object " + id);
                poseType.GetField("p", All).SetValue(pose, Vec(x, id, 0)); poseType.GetField("s", All).SetValue(pose, Vec(1, 1, 1)); poseType.GetField("r", All).SetValue(pose, identity);
                poseType.GetField("active", All).SetValue(pose, true); poseType.GetField("visible", All).SetValue(pose, true);
                result.SetValue(pose, i);
            }
            return result;
        }
        Array Objects(int count)
        {
            var result = Array.CreateInstance(objectType, count);
            for (int i = 0; i < count; i++)
            {
                var state = Activator.CreateInstance(objectType, true);
                objectType.GetField("path", All).SetValue(state, paths[i]); objectType.GetField("active", All).SetValue(state, true);
                objectType.GetField("s", All).SetValue(state, Vec(1, 1, 1)); objectType.GetField("r", All).SetValue(state, identity); objectType.GetField("renderers", All).SetValue(state, new[] { true });
                result.SetValue(state, i);
            }
            return result;
        }
        var writerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFrameWriter", true);
        var writer = Activator.CreateInstance(writerType, All, null, new object[] { path, true, 64 }, null);
        var encoderDelegateType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayChunkEncoder", true);
        var tryWrite = writerType.GetMethod("TryWrite", All, null, new[] { typeof(float), typeof(object), encoderDelegateType }, null);
        var encoder = Activator.CreateInstance(plugin.GetNestedType("ReplayRecordingEncoder", All), All, null, new object[] { 10f }, null);
        var encode = Delegate.CreateDelegate(encoderDelegateType, encoder, encoder.GetType().GetMethod("Encode", All));
        var empty = Frame("{\"players\":[" + Player(1, "a", 0) + "],\"poses\":[],\"objects\":[]}");
        var watch = Stopwatch.StartNew(); int dropped = 0;
        for (int k = 0; k < Samples; k++)
        {
            var frame = Frame(Json(empty));
            frameType.GetField("t", All).SetValue(frame, k / 20f);
            frameType.GetField("poses", All).SetValue(frame, k == 0 ? Poses(Baseline, i => i, 0) : Poses(Changes, i => (i * 997 + k) % Baseline, k));
            if (k == 0) frameType.GetField("objects", All).SetValue(frame, Objects(Baseline));
            // The recorder keeps rejected changes pending; here: retry the sample.
            while (!(bool)tryWrite.Invoke(writer, new object[] { k / 20f, frame, encode })) { dropped++; Thread.Sleep(1); }
        }
        ((IDisposable)writer).Dispose();
        while (!(bool)writerType.GetProperty("IsFinished", All).GetValue(writer)) { if (watch.Elapsed.TotalSeconds > 60) throw new Exception("scale writer timeout"); Thread.Sleep(5); }
        double seconds = watch.Elapsed.TotalSeconds;
        Check(writerType.GetProperty("Error", All).GetValue(writer) == null, "scale recording completed");
        var sizes = new List<int>(); var full = new List<bool>();
        using (var input = new BinaryReader(File.OpenRead(path)))
            while (input.BaseStream.Position < input.BaseStream.Length) { input.ReadSingle(); full.Add(input.ReadBoolean()); int size = input.ReadInt32(); sizes.Add(size); input.BaseStream.Seek(size, SeekOrigin.Current); }
        Check(full.Count == Samples, "every scale sample written");
        Check(full.Count(f => f) == 3, "keyframes rebuilt by the worker every 10 s (" + full.Count(f => f) + ")");
        double keyBytes = sizes.Where((s, i) => full[i]).Average(), deltaBytes = sizes.Where((s, i) => !full[i]).Average();
        Check(deltaBytes < keyBytes * .02, "a delta sample costs a small fraction of a keyframe (" + deltaBytes.ToString("F0") + " vs " + keyBytes.ToString("F0") + " bytes)");
        Console.WriteLine("Scale recording: " + Baseline + " objects, " + Samples + " samples written as fast as possible (" + dropped + " back-pressure retries), keyframe=" + (keyBytes / 1024).ToString("F0") +
            " KB, delta=" + (deltaBytes / 1024).ToString("F1") + " KB, file=" + (new FileInfo(path).Length / 1048576d).ToString("F2") + " MB, wall=" + seconds.ToString("F2") + " s (includes reflection-built DTOs).");
    }

    private static void PrepareAndMeasure(string path, int format, string label)
    {
        var readerType = assembly.GetType("ULTRAKILL.Bloodlink.Replays.ReplayFileReader", true);
        object reader = Activator.CreateInstance(readerType, All, null, new object[] { path, format }, null);
        int count = ((ICollection)readerType.GetProperty("Times", All).GetValue(reader)).Count;
        var bufferType = plugin.GetNestedType("ReplayPlaybackFrames", All);
        long memory = GC.GetTotalMemory(true); var watch = Stopwatch.StartNew();
        var buffer = Activator.CreateInstance(bufferType, All, null, new object[] { reader, format }, null);
        try
        {
            while (!(bool)bufferType.GetProperty("IsPrepared", All).GetValue(buffer))
            { if (watch.Elapsed.TotalSeconds > 90) throw new Exception("Replay preparation timeout"); Thread.Sleep(10); }
            double prepared = watch.Elapsed.TotalMilliseconds;
            Check(Math.Abs((float)bufferType.GetProperty("PreparationProgress", All).GetValue(buffer) - 1f) < 1e-6f, "a prepared replay reports 100% data preparation");
            var particlePaths = ((IEnumerable)bufferType.GetProperty("ParticlePaths", All).GetValue(buffer))?.Cast<object>().ToArray();
            Check(particlePaths != null, "preparation lists the recorded particle-system paths");
            Console.WriteLine(label + ": " + particlePaths.Length + " recorded particle-system paths.");
            var pair = bufferType.GetMethod("TryGetPair", All); var sampleOf = bufferType.GetMethod("TryGetSample", All); double worst = 0, worstSample = 0;
            long transitions = 0;
            foreach (int index in new[] { 0, Math.Max(0, count / 2), count - 1, 0, Math.Max(0, count / 3), count - 1 })
            {
                object[] call = { index, null, null }; watch.Restart();
                Check((bool)pair.Invoke(buffer, call), "prepared production replay returns both samples without buffering");
                worst = Math.Max(worst, watch.Elapsed.TotalMilliseconds);
                Check(call[1] != null && call[2] != null && (Array)Read(call[1], "players") != null, "real saved replay retains required player state after seek");
            }
            for (int index = 1; index < count; index++)
            {
                object[] call = { index, null }; watch.Restart();
                Check((bool)sampleOf.Invoke(buffer, call), "sequential sample available");
                worstSample = Math.Max(worstSample, watch.Elapsed.TotalMilliseconds);
                transitions += ((Array)Read(call[1], "PoseNext")).Length + ((Array)Read(call[1], "ObjectNext")).Length;
            }
            Console.WriteLine(label + ": format=" + format + ", samples=" + count + ", preparationMs=" + prepared.ToString("F1") +
                ", retainedMB=" + ((GC.GetTotalMemory(true) - memory) / 1048576d).ToString("F1") + ", worstSeekMs=" + worst.ToString("F2") +
                ", worstSequentialSampleMs=" + worstSample.ToString("F3") + ", meanTransitionsPerSample=" + (transitions / (double)Math.Max(1, count - 1)).ToString("F1"));
        }
        finally { ((IDisposable)buffer).Dispose(); }
    }
}
