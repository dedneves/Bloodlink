using System;
using System.IO;
using System.IO.Compression;
using ULTRAKILL.Bloodlink.Replays;

// Values that change now and then, screen texts and rig timing of a replay.
internal static class ReplayStateChecks
{
    internal static void Run(string root, Action<bool, string> check)
    {
        Tracks(check); Text(check); Hurt(check); Subtitles(check); Rig(check); Capture(check); Packing(check); Looks(check); Reader(root, check);
    }

    private static void Tracks(Action<bool, string> check)
    {
        var states = new ReplayStateTracks();
        check(ReplayStateTracks.IsState("~boss") && !ReplayStateTracks.IsState("shot") && !ReplayStateTracks.IsState("") && !ReplayStateTracks.IsState(null), "state events are told apart from sounds and shots");
        states.Add("~boss", 5f, "b"); states.Add("~boss", 1f, "a"); states.Add("~boss", 9f, null); states.Add("~vm/gun/0:arm", 2f, "1"); states.Add("~vm/other", 2f, "0");
        states.Complete();
        check(states.At("boss", .5f, out var since) == null && since == 0f, "nothing is known before the first change");
        check(states.At("boss", 1f, out since) == "a" && since == 0f, "a change counts from its own moment");
        check(states.At("boss", 4.5f, out since) == "a" && Math.Abs(since - 3.5f) < 1e-5f, "a value holds until the next change");
        check(states.At("boss", 5f, out _) == "b" && states.At("boss", 100f, out _) == "", "events out of order are sorted and a cleared value is empty, not missing");
        check(states.At("boss", 2f, out _) == "a", "seeking back needs no history");
        check(states.At("unknown", 2f, out _) == null && states.Find(null) == null, "an unknown key is not an error");
        int under = 0; foreach (var pair in states.Under("vm/gun/")) under++;
        check(under == 1 && states.Count == 3, "tracks are listed by prefix");
        var random = new Random(11); var times = new float[500]; var values = new string[500]; float at = 0f;
        for (int i = 0; i < times.Length; i++) { at += .01f + (float)random.NextDouble(); times[i] = at; values[i] = i.ToString(); }
        var track = new ReplayStateTrack(times, values); bool same = true;
        for (int k = 0; k < 2000; k++)
        {
            float time = (float)random.NextDouble() * (at + 5f); int expected = -1;
            for (int i = 0; i < times.Length; i++) if (times[i] <= time) expected = i;
            if (track.IndexAt(time) != expected) same = false;
        }
        check(same, "the binary search agrees with a plain scan at 2000 random moments");
    }

    private static void Text(Action<bool, string> check)
    {
        check(ReplayStateText.Clean("a\u001fb\u001ec") == "a b c" && ReplayStateText.Clean(null) == "" && ReplayStateText.Clean("<color=red>x</color>") == "<color=red>x</color>", "game text cannot break the field layout and keeps its tags");
        check(ReplayStateText.Clean(new string('x', 10000)).Length == ReplayStateText.MaxText, "a huge text is bounded");
        check(ReplayStateText.Number(1234.5f) == "1234.5" && ReplayStateText.Number("0.25") == .25f && ReplayStateText.Number("0,25x", 7f) == 7f && ReplayStateText.Number("NaN", 3f) == 3f, "numbers ignore the computer's language and reject garbage");
        var color = ReplayStateText.Color(1f, .5f, 0f, 2f);
        check(color == "ff8000ff" && ReplayStateText.Color(color, out var r, out var g, out var b, out var a) && r == 1f && Math.Abs(g - .5f) < .01f && b == 0f && a == 1f, "colours survive and are clamped");
        check(!ReplayStateText.Color("zz8000ff", out _, out _, out _, out _) && !ReplayStateText.Color("ff80", out _, out _, out _, out _) && !ReplayStateText.Color(null, out _, out _, out _, out _), "bad colours are refused");
    }

    private static void Hurt(Action<bool, string> check)
    {
        var hurt = new ReplayHurtTrack();
        hurt.Observe(0f, 100, false); hurt.Observe(1f, 80, false); hurt.Observe(2f, 100, false); hurt.Observe(3f, 0, true); hurt.Observe(4f, 100, false); hurt.Observe(5f, 60, false);
        check(hurt.Count == 2, "damage flashes; healing, dying and coming back do not");
        check(hurt.At(.5f) == 0f && Math.Abs(hurt.At(1f) - .8f) < 1e-5f && Math.Abs(hurt.At(1.4f) - .4f) < 1e-4f && hurt.At(1.9f) == 0f, "the red clears within a second");
    }

    private static void Subtitles(Action<bool, string> check)
    {
        check(Math.Abs(ReplaySubtitles.Hold("<color=red>ABCDE</color>") - 2.5f) < 1e-5f && ReplaySubtitles.Hold(null) == 2f, "tags do not lengthen a subtitle");
        var ends = ReplaySubtitles.Ends(new[] { 0f, 1f, 20f }, new[] { new string('a', 50), "hi", "x" });
        check(Math.Abs(ends[0] - 7f) < 1e-4f && ends[1] == ends[0] && Math.Abs(ends[2] - 22.1f) < 1e-4f, "a short line waits for the one above it");
        check(ReplaySubtitles.Alpha(-1f, 0f, 2f) == 0f && ReplaySubtitles.Alpha(1f, 0f, 2f) == 1f && ReplaySubtitles.Alpha(2f + ReplaySubtitles.FadeSeconds, 0f, 2f) == 0f, "subtitles appear, stay and fade");
    }

    private static void Rig(Action<bool, string> check)
    {
        check(ReplayRigTiming.NeedsRest(1f, 1.5f) && !ReplayRigTiming.NeedsRest(1.5f, 1.5f), "the last moment at rest is written before a part moves");
        check(ReplayRigTiming.Holds(1f, 1.5f) && !ReplayRigTiming.Holds(1f, 1f + 1f / ReplayRigTiming.SamplesPerSecond), "a pause is held, consecutive samples are blended");
    }

    private static void Capture(Action<bool, string> check)
    {
        check(ReplayParryFlash.Shows("1", 0f) && ReplayParryFlash.Shows("1", .35f) && !ReplayParryFlash.Shows("", 0f) && !ReplayParryFlash.Shows(null, 0f) && !ReplayParryFlash.Shows("1", -.1f) && !ReplayParryFlash.Shows("1", ReplayParryFlash.Longest), "the parry flash lasts until its end was recorded, never forever");
        check(ReplaySubtitles.Alpha(2f + ReplaySubtitles.FadeSeconds / 2f, 0f, 2f) is > .4f and < .6f, "a jump into the end of a subtitle finds it half faded");
        check(ReplayCapturePolicy.IsPlayableScene("Level 8-1") && ReplayCapturePolicy.IsPlayableScene("Endless") && ReplayCapturePolicy.IsPlayableScene("uk_construct"), "campaign, Cyber Grind and Sandbox are recorded");
        check(!ReplayCapturePolicy.IsPlayableScene("Main Menu") && !ReplayCapturePolicy.IsPlayableScene("CreditsMuseum2") && !ReplayCapturePolicy.IsPlayableScene(null), "menus are not");
        check(ReplayCapturePolicy.RecordsPlayer(false, 999f, false) && ReplayCapturePolicy.RecordsPlayer(true, 1f, true) && !ReplayCapturePolicy.RecordsPlayer(true, 1f, false) && !ReplayCapturePolicy.RecordsPlayer(true, ReplayCapturePolicy.ResultsSeconds, true), "the results are recorded for a while, never started on");
        check(ReplayCapturePolicy.RecordsPlayer(true, 20f, true, .5f) && !ReplayCapturePolicy.RecordsPlayer(true, 24f, true, .5f) && !ReplayCapturePolicy.RecordsPlayer(true, 12f, true, 5f) && !ReplayCapturePolicy.RecordsPlayer(true, 61f, true, 0f), "a slowed down game gets the time its results need");
    }

    private static void Looks(Action<bool, string> check)
    {
        check(ReplayRope.Offset(1, 0f) == 3f && ReplayRope.Offset(2, 0f) == -1.5f && ReplayRope.Offset(3, 0f) == 1f && ReplayRope.Offset(0, 0f) == 0f, "the whiplash's rope whips like the game's");
        check(ReplayRope.Offset(1, ReplayRope.WarpSeconds / 2f) is > 1.49f and < 1.51f && ReplayRope.Offset(1, ReplayRope.WarpSeconds) == 0f && ReplayRope.Offset(1, float.MaxValue) == 0f && ReplayRope.Offset(1, -1f) == 0f, "and is straight right after");
        check(ReplayLook.Empty.Write() == "" && ReplayLook.Read("").IsEmpty && ReplayLook.Read(null).Slot == -1, "a part without a look writes nothing");
        var glow = ReplayLook.Empty; glow.Slot = 1; glow.Set = ReplayLook.Intensity | ReplayLook.Emissive; glow.IntensityValue = ReplayLook.Step(2.5f); glow.EmissiveValue = ReplayLook.Pack(1f, .5f, 0f, 1f); glow.EmissiveTexture = "Meter 3"; glow.Material = "Metal";
        var back = ReplayLook.Read(glow.Write());
        check(back.Equals(glow) && back.IntensityValue / ReplayLook.IntensitySteps == 2.5f && back.Texture == null, "a glowing part is read back as it was");
        var painted = ReplayLook.Empty; painted.Set = ReplayLook.Tint | ReplayLook.Heat | ReplayLook.Custom1 | ReplayLook.Custom2 | ReplayLook.Custom3; painted.TintValue = 0u; painted.HeatValue = 0xffffffffu; painted.Custom1Value = 0x0a0b0c0du; painted.Custom2Value = 0x80000001u; painted.Custom3Value = 7u;
        check(ReplayLook.Read(painted.Write()).Equals(painted), "all colours keep their own place");
        check(ReplayLook.Pack(1f, 0f, 1f, .50f) == ReplayLook.Pack(1f, 0f, 1f, .505f) && ReplayLook.Pack(1f, 0f, 1f, .5f) != ReplayLook.Pack(1f, 0f, 1f, .56f) && ReplayLook.Channel(ReplayLook.Pack(1f, 0f, .2f, 1f), 3) == 1f, "heat changes in steps, so it is not written on every sample");
        check(Math.Abs(ReplayLook.Channel(ReplayLook.Pack(.2f, .4f, .6f, 0f), 1) - .4f) < .003f && ReplayLook.Pack(float.NaN, -1f, 9f, 0f) == 0x0000ff00u, "colours are exact to a byte and always valid");
        var odd = ReplayLook.Read("s99" + ReplayStateText.Field + "izz" + ReplayStateText.Field + "e12345678901" + ReplayStateText.Field + "?" + ReplayStateText.Field + "i-4");
        check(odd.Slot == -1 && odd.Set == ReplayLook.Intensity && odd.IntensityValue == -4, "unknown or broken parts of a look are ignored");
        check(ReplayLook.BaseName("Metal (Instance)") == "Metal" && ReplayLook.BaseName("Metal") == "Metal" && ReplayLook.BaseName(null) == null, "an instance keeps its material's name");
    }

    private static void Packing(Action<bool, string> check)
    {
        var random = new Random(5); bool half = true, step = true, turn = true;
        for (int i = 0; i < 20000; i++)
        {
            float value = (float)((random.NextDouble() - .5) * Math.Pow(10, random.Next(-3, 5))), back = ReplayPacking.FromHalf(ReplayPacking.ToHalf(value));
            if (Math.Abs(back - value) > Math.Max(Math.Abs(value) / 2000f, 1e-6f)) half = false;
            float low = (float)random.NextDouble() * 1000f - 500f, range = (float)random.NextDouble() * 200f, at = low + range * (float)random.NextDouble();
            if (Math.Abs(ReplayPacking.FromStep(ReplayPacking.ToStep(at, low, range), low, range) - at) > range / 65535f + 1e-4f) step = false;
            float degrees = (float)(random.NextDouble() * 2000 - 1000), error = Math.Abs(ReplayPacking.FromTurn(ReplayPacking.ToTurn(degrees)) - (degrees - 360f * (float)Math.Floor(degrees / 360f)));
            if (Math.Min(error, 360f - error) > .01f) turn = false;
        }
        check(half, "sizes and lifetimes keep three digits"); check(step, "a particle stays within a 65535th of its cloud"); check(turn, "rotations keep a hundredth of a degree, whole turns removed");
        check(ReplayPacking.FromHalf(ReplayPacking.ToHalf(0f)) == 0f && ReplayPacking.FromHalf(ReplayPacking.ToHalf(1f)) == 1f && ReplayPacking.FromHalf(ReplayPacking.ToHalf(-2.5f)) == -2.5f, "simple values are exact");
        check(ReplayPacking.FromHalf(ReplayPacking.ToHalf(1e9f)) == ReplayPacking.MaxHalf && ReplayPacking.FromHalf(ReplayPacking.ToHalf(float.PositiveInfinity)) == ReplayPacking.MaxHalf && ReplayPacking.ToHalf(float.NaN) == 0, "endless lifetimes end at the largest number, never at infinity");
        check(ReplayPacking.ToStep(5f, 5f, 0f) == 0 && ReplayPacking.FromStep(0, 5f, 0f) == 5f && ReplayPacking.ToStep(float.NaN, 0f, 1f) == 0 && ReplayPacking.ToTurn(float.NaN) == 0, "a single point and broken values are safe");
        var data = new byte[10]; int write = 0, read = 0;
        ReplayPacking.Write(data, ref write, (ushort)0xBEEF); ReplayPacking.Write(data, ref write, 0xFEDCBA98u); ReplayPacking.Write(data, ref write, -1.25f);
        check(ReplayPacking.ReadShort(data, ref read) == 0xBEEF && ReplayPacking.ReadInt(data, ref read) == 0xFEDCBA98u && ReplayPacking.ReadFloat(data, ref read) == -1.25f && write == 10 && read == 10, "packed fields are read back in order");
    }

    // The index is built on another thread while the loading screen is up.
    private static void Reader(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "indexed.blr");
        using (var file = new BinaryWriter(File.Create(path)))
            for (int i = 0; i < 3; i++)
            {
                var body = new MemoryStream();
                using (var gzip = new GZipStream(body, CompressionMode.Compress, true)) gzip.Write(new[] { (byte)i }, 0, 1);
                file.Write(i * .05f); file.Write(i == 0); file.Write((int)body.Length); file.Write(body.ToArray());
            }
        var opening = System.Threading.Tasks.Task.Run(() => new ReplayFileReader(path, 12));
        using (var reader = opening.GetAwaiter().GetResult())
            check(reader.Times.Count == 3 && reader.Keyframes[0] && !reader.Keyframes[1] && reader.ReadPayload(2, 12)[0] == 2 && reader.FindInterval(.07f) == 1, "a file indexed on another thread reads the same");
        File.WriteAllBytes(path, new byte[7]);
        bool refused = false;
        try { System.Threading.Tasks.Task.Run(() => new ReplayFileReader(path, 12)).GetAwaiter().GetResult(); } catch (InvalidDataException) { refused = true; }
        check(refused, "a cut file reports its own error, not a task wrapper");
        File.Delete(path);
        check(!File.Exists(path), "a refused file is not left open");
    }
}
