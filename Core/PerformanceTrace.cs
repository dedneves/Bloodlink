using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ULTRAKILL.Bloodlink.Core
{
    internal enum PerformanceStage { Transport, RemotePlayers, Enemies, Projectiles, Doors, WorldObjects, SceneObjects, Items, Mechanisms, Arenas, Replay, Hud, Voice, World, SceneIndex, AssetScan, SceneScan, Physics, Engine, FixedScripts, Simulation, Navigation, UpdateScripts, LateScripts, Count }
    // Fixed arrays and value scopes: no per-frame strings, collections or heap
    // allocations. The five-second report measures mod stages, not GPU time.
    internal static class PerformanceTrace
    {
        private static readonly long[] maxima = new long[(int)PerformanceStage.Count];
        private static readonly long[] totals = new long[(int)PerformanceStage.Count];
        private static readonly int[] samples = new int[(int)PerformanceStage.Count];
        private static bool enabled;
        internal static bool Enabled => enabled;
        private static int frames, hitches, generationZero = GC.CollectionCount(0), generationOne = GC.CollectionCount(1), generationTwo = GC.CollectionCount(2);
        private static long allocatedBytes, lastHeap;
        // Everything outside this plugin's own steps, so the next log says which
        // half of a slow frame it was. Physics: from our first fixed step to our
        // Update (all fixed steps, the simulation, scripts ahead of us). Engine:
        // from the end of our LateUpdate to the next frame (rendering, waiting for
        // the graphics card or the frame limit).
        private static long physicsStarted, engineStarted;
        private static int fixedSteps;
        internal static void FixedStep()
        {
            if (!enabled) return;
            fixedSteps++; FrameBegins();
            if (physicsStarted == 0) physicsStarted = Stopwatch.GetTimestamp();
        }
        private static void FrameBegins()
        {
            if (engineStarted == 0) return;
            Record(PerformanceStage.Engine, Stopwatch.GetTimestamp() - engineStarted); engineStarted = 0;
        }
        internal static void FrameEnds() { if (enabled) engineStarted = Stopwatch.GetTimestamp(); }
        // Average cost of one fixed step since the last report.
        internal static double FixedStepMilliseconds => fixedSteps == 0 ? 0d : totals[(int)PerformanceStage.Physics] * 1000d / Stopwatch.Frequency / fixedSteps;
        private static float maximumFrame;
        internal static void Configure(bool value)
        {
            if (enabled == value) return;
            enabled = value; Reset();
        }
        private static void Reset()
        {
            Array.Clear(maxima, 0, maxima.Length); Array.Clear(totals, 0, totals.Length); Array.Clear(samples, 0, samples.Length);
            frames = hitches = 0; maximumFrame = 0;
            generationZero = GC.CollectionCount(0); generationOne = GC.CollectionCount(1); generationTwo = GC.CollectionCount(2);
            allocatedBytes = 0; lastHeap = GC.GetTotalMemory(false); fixedSteps = 0; physicsStarted = engineStarted = 0;
        }
        internal static void Frame(float seconds)
        {
            if (!enabled || float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds < 0) return;
            FrameBegins();
            if (physicsStarted != 0) { Record(PerformanceStage.Physics, Stopwatch.GetTimestamp() - physicsStarted); physicsStarted = 0; }
            // The runtime has no per-thread counter: the heap only shrinks when the
            // collector ran, every other difference is new garbage.
            long heap = GC.GetTotalMemory(false); if (heap > lastHeap) allocatedBytes += heap - lastHeap; lastHeap = heap;
            frames++; maximumFrame = Math.Max(maximumFrame, seconds * 1000f); if (seconds > .05f) hitches++;
        }
        internal static Scope Measure(PerformanceStage stage) => new Scope(stage, enabled ? Stopwatch.GetTimestamp() : 0);
        internal readonly struct Scope : IDisposable
        {
            private readonly PerformanceStage stage;
            private readonly long started;
            internal Scope(PerformanceStage stage, long started) { this.stage = stage; this.started = started; }
            public void Dispose() { if (started != 0) Record(stage, Stopwatch.GetTimestamp() - started); }
        }
        internal static void Record(PerformanceStage stage, long ticks)
        {
            if (!enabled || ticks < 0 || stage < 0 || stage >= PerformanceStage.Count) return;
            int index = (int)stage; maxima[index] = Math.Max(maxima[index], ticks); totals[index] += ticks; samples[index]++;
        }
        private static Networking.MessageType slowestMessage;
        private static long slowestMessageTicks;
        internal static void NoteMessage(Networking.MessageType type, long ticks)
        { if (enabled && ticks > slowestMessageTicks) { slowestMessageTicks = ticks; slowestMessage = type; } }
        internal static string TakeReport()
        {
            if (!enabled) return "";
            var text = new StringBuilder("perf: frames=").Append(frames).Append(", over50ms=").Append(hitches)
                .Append(", maxFrameMs=").Append(maximumFrame.ToString("F1", CultureInfo.InvariantCulture))
                .Append(", gc0=").Append(GC.CollectionCount(0) - generationZero)
                .Append(", gc1=").Append(GC.CollectionCount(1) - generationOne)
                .Append(", gc2=").Append(GC.CollectionCount(2) - generationTwo)
                .Append(", fixedSteps=").Append(fixedSteps)
                .Append(", allocKB=").Append((allocatedBytes / 1024L).ToString(CultureInfo.InvariantCulture))
                .Append(", heapKB=").Append((GC.GetTotalMemory(false) / 1024L).ToString(CultureInfo.InvariantCulture));
            double scale = 1000d / Stopwatch.Frequency;
            for (int i = 0; i < samples.Length; i++) if (samples[i] > 0)
                text.Append(" ").Append((PerformanceStage)i).Append("[max/avg]=")
                    .Append((maxima[i] * scale).ToString("F2", CultureInfo.InvariantCulture)).Append("/")
                    .Append((totals[i] * scale / samples[i]).ToString("F2", CultureInfo.InvariantCulture));
            if (slowestMessageTicks > 0) text.Append(" slowestMessage=").Append(slowestMessage).Append(":")
                .Append((slowestMessageTicks * scale).ToString("F1", CultureInfo.InvariantCulture)).Append("ms");
            slowestMessageTicks = 0;
            Reset(); return text.ToString();
        }
    }
}
