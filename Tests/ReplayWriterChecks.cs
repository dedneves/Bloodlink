using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using ULTRAKILL.Bloodlink.Replays;

internal static class ReplayWriterChecks
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception(message); }
    private static void Finish(ReplayFrameWriter writer)
    {
        writer.Dispose();
        var timer = Stopwatch.StartNew();
        while (!writer.IsFinished && timer.ElapsedMilliseconds < 5000) Thread.Sleep(1);
        Check(writer.IsFinished, "writer completes without a main-thread join");
    }
    private static byte[] Inflate(byte[] compressed)
    {
        using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var output = new MemoryStream(); gzip.CopyTo(output); return output.ToArray();
    }

    // The binary path: the encoder runs on the worker, decides keyframes and
    // writes raw bytes into a reused buffer; the header carries its flag.
    private static void BinaryEncoderChecks(string root)
    {
        var directory = Path.Combine(root, "binary"); Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "frames.blr");
        var caller = Thread.CurrentThread.ManagedThreadId; int encoderThread = caller; int encoded = 0;
        var writer = new ReplayFrameWriter(path, true);
        ReplayChunkEncoder encoder = (snapshot, output) =>
        {
            encoderThread = Thread.CurrentThread.ManagedThreadId;
            int value = (int)snapshot; encoded++;
            // Large payloads exercise buffer growth and shrink-back.
            output.Write(value); output.Write(new byte[value % 7 == 0 ? 3 * 1024 * 1024 : 64]);
            return value % 20 == 0;
        };
        for (int i = 0; i < 60; i++)
        {
            var timer = Stopwatch.StartNew();
            while (!writer.TryWrite(i * .05f, i, encoder)) { if (timer.ElapsedMilliseconds > 5000) throw new Exception("binary queue never drained"); Thread.Sleep(1); }
        }
        writer.SetMetadata("{}", value => (string)value);
        Finish(writer);
        Check(writer.Error == null && encoded == 60, "every queued binary frame is encoded exactly once");
        Check(encoderThread != caller, "binary frame encoding runs off the Unity caller thread");
        Check(writer.WrittenFrames == 60 && writer.WrittenBytes > 0, "writer reports written frames and bytes");
        using (var input = new BinaryReader(File.OpenRead(path)))
        {
            int keyframes = 0;
            for (int i = 0; i < 60; i++)
            {
                float time = input.ReadSingle(); bool full = input.ReadBoolean(); int size = input.ReadInt32();
                var payload = Inflate(input.ReadBytes(size));
                Check(Math.Abs(time - i * .05f) < 1e-6f, "binary frame timestamp preserved");
                Check(full == (i % 20 == 0), "keyframe flag comes from the worker-side encoder");
                Check(BitConverter.ToInt32(payload, 0) == i && payload.Length == 4 + (i % 7 == 0 ? 3 * 1024 * 1024 : 64), "reused raw buffer never leaks bytes of an earlier frame");
                if (full) keyframes++;
            }
            Check(keyframes == 3 && input.BaseStream.Position == input.BaseStream.Length, "binary file contains exactly the queued frames");
        }
    }

    // A slow disk must never block the game thread: TryWrite fails fast once
    // the bounded queue is full, and the worker drains it afterwards.
    private static void QueueBackpressureChecks(string root)
    {
        var directory = Path.Combine(root, "backpressure"); Directory.CreateDirectory(directory);
        var gate = new ManualResetEventSlim(false);
        var writer = new ReplayFrameWriter(Path.Combine(directory, "frames.blr"), true, 4);
        ReplayChunkEncoder slow = (snapshot, output) => { gate.Wait(); output.Write((int)snapshot); return true; };
        int accepted = 0; var timer = Stopwatch.StartNew();
        for (int i = 0; i < 32; i++) if (writer.TryWrite(i * .05f, i, slow)) accepted++;
        Check(timer.ElapsedMilliseconds < 1000, "TryWrite never blocks the caller on a stalled disk worker");
        Check(accepted >= 4 && accepted <= 6, "bounded queue rejects samples instead of growing (accepted " + accepted + ")");
        Check(writer.QueuedFrames <= 4, "queue depth stays within its capacity");
        gate.Set();
        Finish(writer);
        Check(writer.Error == null && writer.WrittenFrames == accepted, "accepted samples are all written after the stall");
    }

    private static void BinaryPrimitiveChecks()
    {
        var memory = new MemoryStream(); var output = new BinaryWriter(memory);
        uint[] unsigned = { 0, 1, 127, 128, 255, 16383, 16384, int.MaxValue, uint.MaxValue };
        int[] signed = { 0, -1, 1, -64, 64, int.MinValue, int.MaxValue };
        foreach (var value in unsigned) ReplayBinary.WriteVarUInt(output, value);
        foreach (var value in signed) ReplayBinary.WriteVarInt(output, value);
        ReplayBinary.WriteBools(output, null); ReplayBinary.WriteBools(output, new bool[0]);
        var flags = new bool[19]; for (int i = 0; i < flags.Length; i++) flags[i] = i % 3 == 0; ReplayBinary.WriteBools(output, flags);
        var strings = new ReplayStringWriter();
        strings.Write(output, "0:Level/0:Room/0:Door"); long first = memory.Length;
        strings.Write(output, "0:Level/0:Room/0:Door"); long second = memory.Length - first;
        strings.Write(output, null); strings.Write(output, ""); strings.Write(output, "ação ✓");
        strings.Reset(); strings.Write(output, "0:Level/0:Room/0:Door");
        output.Flush(); memory.Position = 0; var input = new BinaryReader(memory);
        foreach (var value in unsigned) Check(ReplayBinary.ReadVarUInt(input) == value, "varuint roundtrip " + value);
        foreach (var value in signed) Check(ReplayBinary.ReadVarInt(input) == value, "zigzag varint roundtrip " + value);
        Check(ReplayBinary.ReadBools(input) == null && ReplayBinary.ReadBools(input).Length == 0, "null and empty flag arrays are distinct");
        var decodedFlags = ReplayBinary.ReadBools(input);
        bool same = decodedFlags.Length == flags.Length; for (int i = 0; same && i < flags.Length; i++) same = decodedFlags[i] == flags[i];
        Check(same, "bit-packed renderer flags roundtrip");
        var table = new ReplayStringReader();
        Check(table.Read(input) == "0:Level/0:Room/0:Door" && table.Read(input) == "0:Level/0:Room/0:Door", "interned path roundtrips");
        Check(second <= 2, "repeated path costs one small index, not its characters");
        Check(table.Read(input) == null && table.Read(input) == "" && table.Read(input) == "ação ✓", "null, empty and non-ASCII names roundtrip");
        table.Reset();
        Check(table.Read(input) == "0:Level/0:Room/0:Door" && table.Count == 1, "keyframe reset re-emits strings so keyframes decode independently");
        bool rejected = false;
        try { var bad = new MemoryStream(); var w = new BinaryWriter(bad); ReplayBinary.WriteVarUInt(w, 9); bad.Position = 0; new ReplayStringReader().Read(new BinaryReader(bad)); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "string reference outside the current table is rejected");
        rejected = false;
        try { var bad = new MemoryStream(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x01 }); ReplayBinary.ReadVarUInt(new BinaryReader(bad)); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "overlong varint is rejected");
        rejected = false;
        try { var bad = new MemoryStream(); var w = new BinaryWriter(bad); ReplayBinary.WriteVarUInt(w, (uint)ReplayBinary.MaxCount + 1); bad.Position = 0; ReplayBinary.ReadCount(new BinaryReader(bad)); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "corrupt collection counts cannot allocate unbounded arrays");
    }

    private static bool Near(float a, float b, float epsilon = 1e-4f) => Math.Abs(a - b) <= epsilon;

    private static void InterpolationChecks()
    {
        // Endpoints are exact; linear data stays linear even with uneven spacing.
        Check(Near(ReplayInterpolation.CatmullRom(0, 0, 1, 1, 2, 2, 3, 3, 1), 1) && Near(ReplayInterpolation.CatmullRom(0, 0, 1, 1, 2, 2, 3, 3, 2), 2), "Catmull-Rom passes through interval endpoints");
        for (float t = 1; t <= 2.0001f; t += .125f)
            Check(Near(ReplayInterpolation.CatmullRom(0, 0, 1, 1, 2, 2, 3, 3, t), t), "Catmull-Rom reproduces uniform linear motion at " + t);
        for (float t = .1f; t <= .3f; t += .05f)
            Check(Near(ReplayInterpolation.CatmullRom(0, 0, .1f * 5, .1f, .3f * 5, .3f, .35f * 5, .35f, t), t * 5, 1e-3f), "non-uniform Catmull-Rom reproduces linear motion at " + t);
        // Smoothness: the derivative is continuous across a sample boundary.
        float h = 1e-3f;
        float left = (ReplayInterpolation.CatmullRom(0, 0, 1, 1, 4, 2, 9, 3, 2) - ReplayInterpolation.CatmullRom(0, 0, 1, 1, 4, 2, 9, 3, 2 - h)) / h;
        float right = (ReplayInterpolation.CatmullRom(1, 1, 4, 2, 9, 3, 16, 4, 2 + h) - ReplayInterpolation.CatmullRom(1, 1, 4, 2, 9, 3, 16, 4, 2)) / h;
        Check(Math.Abs(left - right) < .05f, "velocity is continuous across samples (no 20 Hz tick): " + left + " vs " + right);
        // Missing neighbours degrade to the interval itself, never NaN.
        Check(Near(ReplayInterpolation.CatmullRom(1, 1, 1, 1, 3, 2, 3, 2, 1.5f), 2), "missing neighbours fall back to the interval");
        Check(Near(ReplayInterpolation.CatmullRom(5, 1, 5, 1, 9, 1, 9, 1, 1), 9), "degenerate interval returns the later sample");
        // Hermite with recorded velocities: constant velocity is exact.
        Check(Near(ReplayInterpolation.Hermite(10, 2 * .05f, 10.1f, 2 * .05f, .5f), 10.05f), "velocity Hermite reproduces constant motion");
        Check(Near(ReplayInterpolation.Hermite(0, 0, 1, 0, 0), 0) && Near(ReplayInterpolation.Hermite(0, 0, 1, 0, 1), 1), "Hermite hits its endpoints");
        Check(ReplayInterpolation.Clamp01(float.NaN) == 0 && ReplayInterpolation.InverseLerp(1, 1, 5) == 0, "NaN and empty spans are safe");
        // A dash or whiplash at 20 Hz is motion; a portal is not.
        Check(!ReplayInterpolation.IsTeleport(6f * 6f, .05f) && !ReplayInterpolation.IsTeleport(25f * 25f, .05f), "fast movement between samples is interpolated");
        Check(ReplayInterpolation.IsTeleport(30f * 30f, .05f) && ReplayInterpolation.IsTeleport(12f * 12f, 1 / 60f) && ReplayInterpolation.IsTeleport(float.NaN, .05f), "a jump across the map is not");
        var times = new[] { 0f, .05f, .1f, .2f, .5f };
        Check(ReplayInterpolation.FindInterval(times, times.Length, -1) == 0 && ReplayInterpolation.FindInterval(times, times.Length, .1f) == 2 &&
            ReplayInterpolation.FindInterval(times, times.Length, .15f) == 2 && ReplayInterpolation.FindInterval(times, times.Length, 9) == 3, "binary interval search clamps to a valid pair");
    }

    // Capture cadence must not depend on the render frame rate.
    private static void SampleClockChecks()
    {
        foreach (double fps in new[] { 30d, 60d, 144d, 240d, 47.3d })
        {
            var clock = new ReplaySampleClock(20); int samples = 0; double now = 0;
            var random = new Random(7);
            for (int frame = 0; now < 10; frame++) { now += 1 / fps * (.75 + random.NextDouble() * .5); if (clock.Due(now)) samples++; }
            Check(Math.Abs(samples - 200) <= 3, "20 Hz capture yields 200 samples in 10 s at " + fps + " fps (got " + samples + ")");
        }
        var hitch = new ReplaySampleClock(20); int burst = 0;
        hitch.Due(0); for (int i = 0; i < 5; i++) if (hitch.Due(2.0)) burst++;
        Check(burst == 1, "a 2 s hitch produces one sample, not a burst of 40");
        var clamp = new ReplaySampleClock(1000); Check(Math.Abs(clamp.Interval - 1 / 120d) < 1e-9, "capture rate is clamped");
    }

    private static void Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "bloodlink-writer-checks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            ReplayStateChecks.Run(root, Check);
            var path = Path.Combine(root, "frames.blr");
            var caller = Thread.CurrentThread.ManagedThreadId; int frameThread = caller, metadataThread = caller;
            var writer = new ReplayFrameWriter(path, true);
            writer.SetMetadata("initial", value => { metadataThread = Thread.CurrentThread.ManagedThreadId; return (string)value; });
            Check(writer.TryWrite(.1f, "frame-one", value => { frameThread = Thread.CurrentThread.ManagedThreadId; return (string)value; }, true), "first frame accepted");
            for (int i = 0; i <= 100; i++) writer.SetMetadata("metadata-" + i, value => { metadataThread = Thread.CurrentThread.ManagedThreadId; return (string)value; });
            int meshThread = 0;
            Check(writer.TryWriteMesh("0.json", "mesh-payload", value => { meshThread = Thread.CurrentThread.ManagedThreadId; return (string)value; }, 1024), "mesh asset accepted without serializing on caller");
            bool traversalRejected = false;
            try { writer.TryWriteMesh("../escape.json", "bad", value => (string)value, 1); } catch (ArgumentException) { traversalRejected = true; }
            Check(traversalRejected, "mesh filenames cannot escape the replay asset directory");
            Check(!writer.TryWriteMesh("huge.json", "bad", value => (string)value, 65L * 1024 * 1024), "mesh work queue rejects unbounded memory");
            Finish(writer);
            Check(meshThread != caller && meshThread != 0, "mesh serialization runs off the Unity caller thread");
            Check(File.ReadAllText(Path.Combine(root, "meshes", "0.json")) == "mesh-payload", "ready marker waits for pending mesh assets");
            Check(!writer.TryWriteMesh("closed.json", "bad", value => (string)value, 1), "closed recorder cannot accept additional assets");
            Check(writer.Error == null, "worker reports successful completion");
            Check(frameThread != caller && metadataThread != caller, "frame and metadata serialization both run off main thread");
            Check(File.ReadAllText(Path.Combine(root, "info.json")) == "metadata-100", "final metadata flush wins over earlier snapshots");
            Check(File.Exists(path + ".ready"), "completion published after final metadata");
            Check(!File.Exists(Path.Combine(root, "info.json.tmp")), "atomic metadata staging file consumed");
            var bytes = File.ReadAllBytes(Path.Combine(root, "info.json"));
            Check(bytes.Length < 3 || bytes[0] != 0xEF || bytes[1] != 0xBB || bytes[2] != 0xBF, "metadata has no UTF-8 BOM");
            using (var input = new BinaryReader(File.OpenRead(path)))
            {
                Check(input.ReadSingle() == .1f && input.ReadBoolean(), "frame wire header preserved");
                var length = input.ReadInt32(); var compressed = input.ReadBytes(length);
                using var gzip = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
                using var text = new StreamReader(gzip, Encoding.UTF8);
                Check(text.ReadToEnd() == "frame-one", "metadata writes do not alter frame payload");
            }
            var failedDirectory = Path.Combine(root, "failed"); Directory.CreateDirectory(failedDirectory);
            var failedPath = Path.Combine(failedDirectory, "frames.blr");
            var failed = new ReplayFrameWriter(failedPath);
            failed.SetMetadata("failure", value => throw new IOException("deliberate metadata serialization failure"));
            Finish(failed);
            Check(failed.Error != null && !File.Exists(failedPath + ".ready"), "metadata failure never publishes a complete recording");
            BinaryEncoderChecks(root);
            QueueBackpressureChecks(root);
            BinaryPrimitiveChecks();
            InterpolationChecks();
            SampleClockChecks();
            Console.WriteLine("PASS: " + checks + " actual replay disk-worker, binary format, interpolation and capture-clock checks. Unity and Steam were not launched.");
        }
        finally
        {
            var resolved = Path.GetFullPath(root);
            var allowed = Path.Combine(Path.GetFullPath(Path.GetTempPath()), "bloodlink-writer-checks-");
            if (!resolved.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected test cleanup path.");
            Directory.Delete(resolved, true);
        }
    }
}
