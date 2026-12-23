using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private ReplayPlaybackFrames replayFrames;
        private bool replayBuffering;

        // Strings shared by the prefetch worker are canonical instances, so the
        // playback caches can hash by reference instead of by 100+ characters.
        private sealed class ReplayReferenceComparer : IEqualityComparer<string>
        {
            internal static readonly ReplayReferenceComparer Instance = new ReplayReferenceComparer();
            public bool Equals(string a, string b) => ReferenceEquals(a, b);
            public int GetHashCode(string value) => RuntimeHelpers.GetHashCode(value);
        }

        // One decoded sample plus the exact state transitions it introduces.
        // Playback applies transitions, so a sample boundary costs O(changes)
        // instead of re-applying every pose and object of the scene.
        private sealed class ReplaySample
        {
            internal ReplayFrame Frame;
            internal ReplayPose[] PoseNext, PosePrev;
            internal ReplayObjectState[] ObjectNext, ObjectPrev;
            internal ReplayLight[] LightNext;
            internal ReplayVisual[] VisualNext;
        }

        // Continuous high-rate track (players, cameras, HUD, projectiles) built
        // over the whole recording for Catmull-Rom evaluation at any time.
        private struct ReplayMotionPose { internal Vector3 p, s; internal Quaternion r; internal float fov; }
        // Samples of one path while the file is read: values, not objects.
        private sealed class ReplayMotionBuilder
        {
            private float[] times = new float[4]; private ReplayMotionPose[] poses = new ReplayMotionPose[4]; private int count; private bool sorted = true;
            internal void Add(ReplayMotion sample)
            {
                if (count == times.Length) { Array.Resize(ref times, count + (count >> 1) + 4); Array.Resize(ref poses, times.Length); }
                if (count > 0 && sample.t < times[count - 1]) sorted = false;
                times[count] = sample.t; poses[count++] = new ReplayMotionPose { p = sample.p, r = sample.r, s = sample.s, fov = sample.fov };
            }
            internal ReplayMotionTrack Complete()
            {
                if (!sorted) Array.Sort(times, poses, 0, count);
                int kept = 0;
                for (int i = 0; i < count; i++)
                    if (kept == 0 || times[i] > times[kept - 1] + 1e-5f) { times[kept] = times[i]; poses[kept++] = poses[i]; }
                Array.Resize(ref times, kept); Array.Resize(ref poses, kept);
                return new ReplayMotionTrack { Times = times, Samples = poses };
            }
        }
        private sealed class ReplayMotionTrack
        {
            internal float[] Times; internal ReplayMotionPose[] Samples;
            internal bool Evaluate(float time, out Vector3 position, out Quaternion rotation, out Vector3 scale, out float fov)
            {
                position = Vector3.zero; rotation = Quaternion.identity; scale = Vector3.one; fov = 90f;
                int count = Times.Length;
                if (count == 0 || time < Times[0] - .1f || time > Times[count - 1] + .1f) return false;
                if (count == 1) { var only = Samples[0]; position = only.p; rotation = only.r; scale = only.s; fov = only.fov; return true; }
                int i = ReplayInterpolation.FindInterval(Times, count, time);
                var a = Samples[i]; var b = Samples[i + 1];
                float t1 = Times[i], t2 = Times[i + 1];
                // A gap means the object was not observed (inactive) in between:
                // hold the edge samples briefly, otherwise report no data.
                if (t2 - t1 > .25f)
                {
                    if (time - t1 > .1f && t2 - time > .1f) return false;
                    var held = time - t1 <= .1f ? a : b; position = held.p; rotation = held.r; scale = held.s; fov = held.fov; return true;
                }
                if (ReplayInterpolation.IsTeleport((b.p - a.p).sqrMagnitude, t2 - t1)) { var held = time < t2 ? a : b; position = held.p; rotation = held.r; scale = held.s; fov = held.fov; return true; }
                bool before = i > 0 && t1 - Times[i - 1] <= .25f && !ReplayInterpolation.IsTeleport((a.p - Samples[i - 1].p).sqrMagnitude, t1 - Times[i - 1]);
                bool after = i + 2 < count && Times[i + 2] - t2 <= .25f && !ReplayInterpolation.IsTeleport((Samples[i + 2].p - b.p).sqrMagnitude, Times[i + 2] - t2);
                var p0 = before ? Samples[i - 1].p : a.p; float t0 = before ? Times[i - 1] : t1;
                var p3 = after ? Samples[i + 2].p : b.p; float t3 = after ? Times[i + 2] : t2;
                position = new Vector3(ReplayInterpolation.CatmullRom(p0.x, t0, a.p.x, t1, b.p.x, t2, p3.x, t3, time),
                    ReplayInterpolation.CatmullRom(p0.y, t0, a.p.y, t1, b.p.y, t2, p3.y, t3, time),
                    ReplayInterpolation.CatmullRom(p0.z, t0, a.p.z, t1, b.p.z, t2, p3.z, t3, time));
                float u = ReplayInterpolation.InverseLerp(t1, t2, time);
                rotation = Quaternion.Slerp(a.r, b.r, u); scale = Vector3.LerpUnclamped(a.s, b.s, u); fov = a.fov + (b.fov - a.fov) * u;
                return true;
            }
            // A part of a first-person rig at rest writes nothing: it stays
            // where it was until the next sample.
            internal bool EvaluateHeld(float time, out Vector3 position, out Quaternion rotation, out Vector3 scale)
            {
                position = Vector3.zero; rotation = Quaternion.identity; scale = Vector3.one;
                int count = Times.Length;
                if (count == 0) return false;
                ReplayMotionPose a;
                if (count == 1 || time <= Times[0]) a = Samples[0];
                else if (time >= Times[count - 1]) a = Samples[count - 1];
                else
                {
                    int i = ReplayInterpolation.FindInterval(Times, count, time);
                    a = Samples[i];
                    if (!ReplayRigTiming.Holds(Times[i], Times[i + 1]))
                    {
                        var b = Samples[i + 1]; float u = ReplayInterpolation.InverseLerp(Times[i], Times[i + 1], time);
                        position = Vector3.LerpUnclamped(a.p, b.p, u); rotation = Quaternion.Slerp(a.r, b.r, u); scale = Vector3.LerpUnclamped(a.s, b.s, u);
                        return true;
                    }
                }
                position = a.p; rotation = a.r; scale = a.s;
                return true;
            }
        }

        // Distinct network views of one player, timed by their arrival.
        private sealed class ReplayViewTrack
        {
            internal float[] Times; internal ReplayView[] Views;
            internal bool Evaluate(float time, out Vector3 position, out Quaternion rotation, out float fov)
            {
                position = Vector3.zero; rotation = Quaternion.identity; fov = 90f;
                int count = Times.Length;
                if (count == 0 || time < Times[0] - .5f || time > Times[count - 1] + .5f) return false;
                if (count == 1) { position = Views[0].position; rotation = Views[0].rotation; fov = Views[0].fov; return true; }
                int i = ReplayInterpolation.FindInterval(Times, count, time);
                var a = Views[i]; var b = Views[i + 1]; float t1 = Times[i], t2 = Times[i + 1];
                if (t2 - t1 > .5f || ReplayInterpolation.IsTeleport((b.position - a.position).sqrMagnitude, t2 - t1)) { var held = time < t2 ? a : b; position = held.position; rotation = held.rotation; fov = held.fov; return true; }
                bool before = i > 0 && t1 - Times[i - 1] <= .5f && !ReplayInterpolation.IsTeleport((a.position - Views[i - 1].position).sqrMagnitude, t1 - Times[i - 1]);
                bool after = i + 2 < count && Times[i + 2] - t2 <= .5f && !ReplayInterpolation.IsTeleport((Views[i + 2].position - b.position).sqrMagnitude, Times[i + 2] - t2);
                var p0 = before ? Views[i - 1].position : a.position; float t0 = before ? Times[i - 1] : t1;
                var p3 = after ? Views[i + 2].position : b.position; float t3 = after ? Times[i + 2] : t2;
                position = new Vector3(ReplayInterpolation.CatmullRom(p0.x, t0, a.position.x, t1, b.position.x, t2, p3.x, t3, time),
                    ReplayInterpolation.CatmullRom(p0.y, t0, a.position.y, t1, b.position.y, t2, p3.y, t3, time),
                    ReplayInterpolation.CatmullRom(p0.z, t0, a.position.z, t1, b.position.z, t2, p3.z, t3, time));
                float u = ReplayInterpolation.InverseLerp(t1, t2, time);
                rotation = Quaternion.Slerp(a.rotation, b.rotation, u); fov = a.fov + (b.fov - a.fov) * u;
                return true;
            }
            // Weapon-HUD sway of a remote POV, interpolated by arrival time.
            internal bool EvaluateHud(float time, out Vector3 position, out Quaternion rotation, out float fov)
            {
                position = Vector3.zero; rotation = Quaternion.identity; fov = 90f;
                int count = Times.Length;
                if (count < 2 || time < Times[0] - .5f || time > Times[count - 1] + .5f) return false;
                int i = ReplayInterpolation.FindInterval(Times, count, time);
                var a = Views[i]; var b = Views[i + 1];
                if (!a.hasNativeHudPose || Times[i + 1] - Times[i] > .5f) return false;
                if (!b.hasNativeHudPose) b = a;
                float u = ReplayInterpolation.InverseLerp(Times[i], Times[i + 1], time);
                position = Vector3.LerpUnclamped(a.nativeHudPosition, b.nativeHudPosition, u);
                rotation = Quaternion.Slerp(a.nativeHudRotation, b.nativeHudRotation, u);
                fov = a.nativeHudFov + (b.nativeHudFov - a.nativeHudFov) * u;
                return true;
            }
        }

        // The worker touches immutable DTOs and file data only. Unity objects,
        // transforms, effects, HUD and scene lifetime remain on the main thread.
        private sealed class ReplayPlaybackFrames : IDisposable
        {
            private readonly ReplayFileReader file;
            private readonly int format;
            private readonly object gate = new object();
            private readonly Dictionary<int, ReplaySample> samples = new Dictionary<int, ReplaySample>();
            private readonly Dictionary<int, ReplayFrame> expanded = new Dictionary<int, ReplayFrame>();
            private readonly Dictionary<string, ReplayPose> canonicalPoses = new Dictionary<string, ReplayPose>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayObjectState> canonicalObjects = new Dictionary<string, ReplayObjectState>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayVisual> canonicalVisuals = new Dictionary<string, ReplayVisual>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayLight> canonicalLights = new Dictionary<string, ReplayLight>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> strings = new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly ReplayStringReader binaryStrings = new ReplayStringReader();
            private readonly List<ReplayPose> scratchPoseNext = new List<ReplayPose>(), scratchPosePrev = new List<ReplayPose>();
            private readonly List<ReplayObjectState> scratchObjectNext = new List<ReplayObjectState>(), scratchObjectPrev = new List<ReplayObjectState>();
            private readonly List<ReplayLight> scratchLights = new List<ReplayLight>();
            private readonly List<ReplayVisual> scratchVisuals = new List<ReplayVisual>();
            internal Dictionary<string, ReplayMotionTrack> MotionTracks { get; private set; }
            internal Dictionary<uint, ReplayViewTrack> ViewTracks { get; private set; }
            internal ReplayStainTimeline Stains { get; private set; }
            // Times at which a recorded player died (timeline markers).
            internal float[] Deaths { get; private set; }
            internal List<ReplayEvent> StainSources { get; private set; }
            // Everything on the recorder's screen that changes now and then.
            internal ReplayStateTracks States { get; private set; } = new ReplayStateTracks();
            internal Dictionary<uint, ReplayHurtTrack> Hurts { get; private set; } = new Dictionary<uint, ReplayHurtTrack>();
            // Every sound, shot and animation of the segment in time order.
            // Playback walks it with a cursor, so nothing is skipped when one
            // rendered frame crosses several samples (fast playback, slow PC).
            internal ReplayEvent[] Events { get; private set; } = Array.Empty<ReplayEvent>();
            // Every particle-system path the recording draws as posed proxies;
            // scene systems absent from it keep their native ambient loop.
            internal HashSet<string> ParticlePaths { get; private set; }
            // 0..1 share of the decode pass plus track building (loading screen).
            internal float PreparationProgress
            {
                get { lock (gate) { if (prepared) return 1f; int total = Math.Max(1, file.Times.Count); return Math.Min(.99f, samples.Count / (float)total * .97f); } }
            }
            private string Share(string value)
            {
                if (value == null) return null;
                if (strings.TryGetValue(value, out var known)) return known;
                strings[value] = value; return value;
            }
            private readonly Dictionary<string, ReplayMotionBuilder> motionBuilders = new Dictionary<string, ReplayMotionBuilder>(StringComparer.Ordinal);
            private readonly HashSet<string> motionSeen = new HashSet<string>(ReplayReferenceComparer.Instance);
            private readonly List<string> motionFound = new List<string>();
            // The samples go straight into their tracks; the frame only keeps
            // which world objects moved in it.
            private string[] TakeMotion(ReplayMotion[] motion)
            {
                motionSeen.Clear(); motionFound.Clear();
                foreach (var sample in motion ?? Array.Empty<ReplayMotion>())
                {
                    if (sample == null || string.IsNullOrEmpty(sample.path) || float.IsNaN(sample.t) || float.IsInfinity(sample.t)) continue;
                    string path = Share(sample.path);
                    if (!motionBuilders.TryGetValue(path, out var builder)) motionBuilders[path] = builder = new ReplayMotionBuilder();
                    builder.Add(sample);
                    if (path[0] != '@' && motionSeen.Add(path)) motionFound.Add(path);
                }
                return motionFound.Count == 0 ? Array.Empty<string>() : motionFound.ToArray();
            }
            private static bool SameArray<T>(T[] a, T[] b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b));
            private static T[] Take<T>(List<T> values) { if (values.Count == 0) return Array.Empty<T>(); var result = values.ToArray(); values.Clear(); return result; }
            private ReplaySample Compact(ReplayFrame frame)
            {
                for (int i = 0; i < frame.poses.Length; i++)
                {
                    var value = frame.poses[i]; value.path = Share(value.path); value.name = Share(value.name); value.parent = Share(value.parent);
                    if (canonicalPoses.TryGetValue(value.path, out var old) && old.name == value.name && old.parent == value.parent && old.active == value.active && old.visible == value.visible && old.p.Equals(value.p) && old.r.Equals(value.r) && old.s.Equals(value.s)) frame.poses[i] = old;
                    else { scratchPoseNext.Add(value); scratchPosePrev.Add(old); canonicalPoses[value.path] = value; }
                }
                for (int i = 0; i < (frame.objects?.Length ?? 0); i++)
                {
                    var value = frame.objects[i]; value.path = Share(value.path);
                    if (canonicalObjects.TryGetValue(value.path, out var old) && old.active == value.active && old.pose == value.pose && old.p.Equals(value.p) && old.r.Equals(value.r) && old.s.Equals(value.s) && SameArray(old.renderers, value.renderers)) frame.objects[i] = old;
                    else { scratchObjectNext.Add(value); scratchObjectPrev.Add(old); canonicalObjects[value.path] = value; }
                }
                for (int i = 0; i < (frame.visuals?.Length ?? 0); i++)
                {
                    var value = frame.visuals[i]; value.path = Share(value.path); value.meshName = Share(value.meshName); value.meshFile = Share(value.meshFile); value.root = Share(value.root);
                    if (value.materials != null) for (int n = 0; n < value.materials.Length; n++) value.materials[n] = Share(value.materials[n]);
                    if (value.bones != null) for (int n = 0; n < value.bones.Length; n++) value.bones[n] = Share(value.bones[n]);
                    if (canonicalVisuals.TryGetValue(value.path, out var old) && old.kind == value.kind && old.meshVertices == value.meshVertices && old.meshSubmeshes == value.meshSubmeshes && old.meshName == value.meshName && old.meshFile == value.meshFile && old.root == value.root && old.color.Equals(value.color) && SameArray(old.materials, value.materials) && SameArray(old.bones, value.bones)) frame.visuals[i] = old;
                    else { scratchVisuals.Add(value); canonicalVisuals[value.path] = value; }
                }
                for (int i = 0; i < (frame.lights?.Length ?? 0); i++)
                {
                    var value = frame.lights[i]; value.path = Share(value.path);
                    if (canonicalLights.TryGetValue(value.path, out var old) && old.enabled == value.enabled && old.color.Equals(value.color) && old.intensity.Equals(value.intensity) && old.range.Equals(value.range) && old.spot.Equals(value.spot) && old.type == value.type) frame.lights[i] = old;
                    else { scratchLights.Add(value); canonicalLights[value.path] = value; }
                }
                foreach (var loop in frame.loops ?? Array.Empty<ReplayLoop>()) { loop.path = Share(loop.path); loop.clip = Share(loop.clip); }
                foreach (var enemy in frame.enemies ?? Array.Empty<ReplayEnemy>()) { enemy.path = Share(enemy.path); enemy.name = Share(enemy.name); }
                frame.motionPaths = TakeMotion(frame.motion); frame.motion = Array.Empty<ReplayMotion>();
                foreach (var line in frame.lines ?? Array.Empty<ReplayLine>()) line.path = Share(line.path);
                foreach (var particle in frame.particles ?? Array.Empty<ReplayParticles>()) { particle.path = Share(particle.path); particle.material = Share(particle.material); particle.mesh = Share(particle.mesh); }
                return new ReplaySample { Frame = frame, PoseNext = Take(scratchPoseNext), PosePrev = Take(scratchPosePrev), ObjectNext = Take(scratchObjectNext), ObjectPrev = Take(scratchObjectPrev),
                    LightNext = Take(scratchLights), VisualNext = Take(scratchVisuals) };
            }

            private readonly Thread worker;

            private volatile bool stopping;
            private Exception failure;

            // A quarter of the computer's memory, between 512 MB and 3 GB.
            internal static long MemoryBudget(int systemMegabytes) => Math.Max(512L, Math.Min(3072L, systemMegabytes / 4L)) * 1024 * 1024;
            private readonly long memoryBudget;
            internal ReplayPlaybackFrames(ReplayFileReader file, int format) : this(file, format, 0) { }
            internal ReplayPlaybackFrames(ReplayFileReader file, int format, int systemMegabytes)
            {
                this.file = file; this.format = format; memoryBudget = MemoryBudget(systemMegabytes);
                worker = new Thread(Run) { IsBackground = true, Name = "Bloodlink replay prefetch", Priority = System.Threading.ThreadPriority.BelowNormal };
                Request(0); worker.Start();
            }
            internal int Format => format;
            internal int Count => file.Times.Count;
            private void Request(int index)
            {
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay decoding failed: " + failure.Message, failure);
                    if (stopping) throw new ObjectDisposedException(nameof(ReplayPlaybackFrames));
                }
            }
            // Compatibility/diagnostic path: fully expanded world snapshots.
            internal bool TryGetPair(int index, out ReplayFrame first, out ReplayFrame second)
            {
                Request(index);
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay data could not be decoded.", failure);
                    second = null;
                    first = null;
                    if (!prepared) return false;
                    first = Expand(index);
                    second = Expand(Math.Min(index + 1, file.Times.Count - 1));
                    return true;
                }
            }
            // O(1): the decoded sample and its transitions. No world expansion.
            internal bool TryGetSample(int index, out ReplaySample sample)
            {
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay data could not be decoded.", failure);
                    sample = null;
                    if (!prepared || index < 0 || index >= file.Times.Count) return false;
                    return samples.TryGetValue(index, out sample);
                }
            }
            // Complete world state at one sample (seek/start only).
            internal ReplayFrame ExpandFull(int index)
            {
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay data could not be decoded.", failure);
                    if (!prepared) throw new InvalidOperationException("Replay sample is not buffered yet.");
                    return Expand(Math.Max(0, Math.Min(index, file.Times.Count - 1)));
                }
            }
            internal bool HasBufferedRange(int index, int sampleCount)
            {
                if (sampleCount <= 0) return true;
                Request(index);
                int end = Math.Min(index + sampleCount - 1, file.Times.Count - 1);
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay data could not be decoded.", failure);
                    for (int sample = index; sample <= end; sample++)
                        if (!samples.ContainsKey(sample)) return false;
                    return true;
                }
            }
            internal ReplayFrame Ready(int index)
            {
                lock (gate)
                {
                    if (failure != null) throw new InvalidDataException("Replay data could not be decoded.", failure);
                    if (!samples.ContainsKey(index)) throw new InvalidOperationException("Replay sample is not buffered yet.");
                    return Expand(index);
                }
            }
            internal bool IsPrepared
            {
                get { lock (gate) { if (failure != null) throw new InvalidDataException("Replay preparation failed: " + failure.Message, failure); return prepared; } }
            }
            private bool prepared;
            private void Run()
            {
                long initialMemory = GC.GetTotalMemory(false);
                try
                {
                    // Decode the entire segment before playback. Timeline seeks and
                    // normal playback then need no disk IO or decompression.
                    for (int index = 0; index < file.Times.Count && !stopping; index++)
                    {
                        var sample = Compact(Decode(index));
                        lock (gate) samples[index] = sample;
                        if ((index & 31) == 0 && GC.GetTotalMemory(false) - initialMemory > memoryBudget)
                        {
                            if (GC.GetTotalMemory(true) - initialMemory > memoryBudget)
                                throw new InvalidDataException("This recording needs more than the " + (memoryBudget >> 20) + " MB this computer can spare for it.");
                        }
                    }
                    if (!stopping) BuildTracks();
                    lock (gate) prepared = !stopping;
                }
                catch (OperationCanceledException) when (stopping) { }
                catch (Exception error) { lock (gate) { failure = error; samples.Clear(); } }
                finally { canonicalPoses.Clear(); canonicalObjects.Clear(); canonicalVisuals.Clear(); canonicalLights.Clear(); strings.Clear(); binaryStrings.Reset(); file.Dispose(); }
            }
            private void BuildTracks()
            {
                var particlePaths = new HashSet<string>(StringComparer.Ordinal);
                var views = new Dictionary<uint, List<KeyValuePair<float, ReplayView>>>();
                var deaths = new List<float>(); var alive = new HashSet<uint>();
                var states = new ReplayStateTracks(); var hurts = new Dictionary<uint, ReplayHurtTrack>();
                var stains = new ReplayStainTimeline(); var stainSources = new List<ReplayEvent>(); var events = new List<ReplayEvent>();
                for (int index = 0; index < file.Times.Count; index++)
                {
                    var frame = samples[index].Frame;
                    foreach (var particles in frame.particles ?? Array.Empty<ReplayParticles>()) if (particles?.path != null) particlePaths.Add(particles.path);
                    foreach (var player in frame.players ?? Array.Empty<PlayerSnapshot>())
                    {
                        if (player == null) continue;
                        if (!hurts.TryGetValue(player.PlayerId, out var hurt)) hurts[player.PlayerId] = hurt = new ReplayHurtTrack();
                        hurt.Observe(frame.t, player.Health, player.Health == 0 || (player.MovementFlags & 4) != 0);
                        if (player.Health > 0 && (player.MovementFlags & 4) == 0) alive.Add(player.PlayerId);
                        else if (alive.Remove(player.PlayerId)) deaths.Add(frame.t);
                    }
                    foreach (var item in frame.events ?? Array.Empty<ReplayEvent>())
                    {
                        if (item == null || float.IsNaN(item.t) || float.IsInfinity(item.t)) continue;
                        if (ReplayStateTracks.IsState(item.kind)) { states.Add(item.kind, item.t, item.payload); continue; }
                        item.clip = Share(item.clip);
                        if (TryReplayStainOp(item.kind, out var op)) { stains.Record(item.t, op, item.clip, stainSources.Count); stainSources.Add(item); }
                        else events.Add(item);
                    }
                    frame.events = Array.Empty<ReplayEvent>();
                    // Arrival time of each network view, on the recording clock.
                    if (format < ReplayFormat.Binary || frame.clock <= 0f) continue;
                    float offset = frame.clock - frame.t;
                    foreach (var view in frame.views ?? Array.Empty<ReplayView>())
                    {
                        if (view == null) continue;
                        float time = view.received - offset;
                        if (float.IsNaN(time) || float.IsInfinity(time)) continue;
                        if (!views.TryGetValue(view.player, out var list)) views[view.player] = list = new List<KeyValuePair<float, ReplayView>>();
                        if (list.Count == 0 || time > list[list.Count - 1].Key + 1e-4f) list.Add(new KeyValuePair<float, ReplayView>(time, view));
                    }
                }
                var motionTracks = new Dictionary<string, ReplayMotionTrack>(StringComparer.Ordinal);
                foreach (var pair in motionBuilders) motionTracks[pair.Key] = pair.Value.Complete();
                motionBuilders.Clear();
                var viewTracks = new Dictionary<uint, ReplayViewTrack>();
                foreach (var pair in views)
                    viewTracks[pair.Key] = new ReplayViewTrack { Times = pair.Value.Select(v => v.Key).ToArray(), Views = pair.Value.Select(v => v.Value).ToArray() };
                var ordered = events.OrderBy(item => item.t).ToArray();
                states.Complete();
                lock (gate) { States = states; Hurts = hurts; MotionTracks = motionTracks; ViewTracks = viewTracks; ParticlePaths = particlePaths; Stains = stains; StainSources = stainSources; Deaths = deaths.ToArray(); Events = ordered; }
            }
            internal string PreparationStatus
            {
                get { lock (gate) return "Preparing replay: " + samples.Count + " / " + file.Times.Count + " samples (" + (100L * samples.Count / Math.Max(1, file.Times.Count)) + "%)"; }
            }
            // Keep sparse saved deltas, not an expanded copy of the world for every
            // timestamp. Only a bounded number of playback snapshots is expanded.
            private readonly ReplaySnapshotMap<ReplayPose> playbackPoses = new ReplaySnapshotMap<ReplayPose>(value => value.path);
            private readonly ReplaySnapshotMap<ReplayVisual> playbackVisuals = new ReplaySnapshotMap<ReplayVisual>(value => value.path);
            private readonly ReplaySnapshotMap<ReplayObjectState> playbackObjects = new ReplaySnapshotMap<ReplayObjectState>(value => value.path);
            private readonly ReplaySnapshotMap<ReplayLight> playbackLights = new ReplaySnapshotMap<ReplayLight>(value => value.path);
            private int expandedThrough = -2;
            private ReplayFrame Expand(int index)
            {
                if (expanded.TryGetValue(index, out var cached)) return cached;
                int start = index;
                if (expandedThrough != index - 1)
                    while (start > 0 && !file.Keyframes[start]) start--;
                for (int sample = start; sample <= index; sample++)
                {
                    var delta = samples[sample].Frame;
                    playbackPoses.Apply(delta.poses, file.Keyframes[sample]);
                    playbackVisuals.Apply(delta.visuals, file.Keyframes[sample]);
                    playbackObjects.Apply(delta.objects, file.Keyframes[sample]);
                    playbackLights.Apply(delta.lights, file.Keyframes[sample]);
                }
                var source = samples[index].Frame;
                var result = new ReplayFrame { t = source.t, clock = source.clock, timescale = source.timescale, players = source.players, enemies = source.enemies,
                    events = source.events, views = source.views, particles = source.particles, lines = source.lines,
                    loops = source.loops, lights = playbackLights.Snapshot(), environment = source.environment, motion = source.motion, motionPaths = source.motionPaths,
                    poses = playbackPoses.Snapshot(), visuals = playbackVisuals.Snapshot(), objects = playbackObjects.Snapshot() };
                expandedThrough = index;
                expanded[index] = result;
                while (expanded.Count > 4)
                {
                    int farthest = index; long distance = -1;
                    foreach (var key in expanded.Keys) { long d = Math.Abs((long)key - index); if (key != index && d > distance) { distance = d; farthest = key; } }
                    expanded.Remove(farthest);
                }
                return result;
            }
            private ReplayFrame Decode(int index)
            {
                ReplayFrame result;
                if (format >= ReplayFormat.Binary) result = DecodeReplayFrame(file.ReadPayloadSegment(index, format), binaryStrings, file.Keyframes[index], true);
                else result = ReplayJson.FromJson<ReplayFrame>(file.ReadJson(index, format));
                if (result == null || result.players == null || result.poses == null || (format >= 9 && result.objects == null))
                    throw new InvalidDataException("Replay sample is missing a required state track.");
                var seen = new HashSet<uint>();
                foreach (var player in result.players)
                    if (player == null || !seen.Add(player.PlayerId)) throw new InvalidDataException("Replay sample contains invalid player identities.");
                result.t = file.Times[index];
                if (stopping) throw new OperationCanceledException();
                return result;
            }
            public void Dispose()
            {
                stopping = true;

                // The worker closes its file after pending decode work ends.
                // No Join or file decompression can block the Unity thread.
            }
        }
        private void DisposeReplayData()
        {
            // Cancelled while the file was still being indexed: close it when that ends.
            replayOpening?.ContinueWith(task => { if (task.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) task.Result.Dispose(); else _ = task.Exception; });
            replayOpening = null;
            if (replayFrames != null) { replayFrames.Dispose(); replayFrames = null; }
            else replayReader?.Dispose();
            replayReader = null; replayBuffering = false;
        }
        private ReplayFrame ReadReplayFrame(int index) => replayFrames.Ready(index);
        private bool ReplayStartFramesReady()
        {
            int index = replayPendingStart >= replayTimes[replayTimes.Count - 1] ? replayTimes.Count - 1 : replayReader.FindInterval(replayPendingStart);

            return replayFrames.IsPrepared && replayFrames.TryGetSample(index, out _);
        }
    }
}
