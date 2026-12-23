using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Replays;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // Recorded particles between the file and the screen: packed while they
    // wait, unpacked for the two samples being shown.
    public sealed partial class BloodlinkPlugin
    {
        // Bounds (six numbers), one byte telling whether sizes are uniform, then
        // per particle: place, size, colour, rotation, two lifetimes and seed.
        private const int ReplayPackHeader = 25, ReplayPackUniform = 22, ReplayPackSized = 26;

        private static byte[] PackReplayParticles(ReplayParticle[] values, int count)
        {
            if (count <= 0) return Array.Empty<byte>();
            // Written so that a value that is not a number stays out of the bounds.
            Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity; bool uniform = true;
            for (int i = 0; i < count; i++)
            {
                ref var value = ref values[i];
                if (value.p.x < low.x) low.x = value.p.x; if (value.p.y < low.y) low.y = value.p.y; if (value.p.z < low.z) low.z = value.p.z;
                if (value.p.x > high.x) high.x = value.p.x; if (value.p.y > high.y) high.y = value.p.y; if (value.p.z > high.z) high.z = value.p.z;
                if (value.size.x != value.size.y || value.size.x != value.size.z) uniform = false;
            }
            Vector3 range; range.x = ReplayPackRange(ref low.x, high.x); range.y = ReplayPackRange(ref low.y, high.y); range.z = ReplayPackRange(ref low.z, high.z);
            var data = new byte[ReplayPackHeader + count * (uniform ? ReplayPackUniform : ReplayPackSized)]; int at = 0;
            ReplayPacking.Write(data, ref at, low.x); ReplayPacking.Write(data, ref at, low.y); ReplayPacking.Write(data, ref at, low.z);
            ReplayPacking.Write(data, ref at, range.x); ReplayPacking.Write(data, ref at, range.y); ReplayPacking.Write(data, ref at, range.z);
            data[at++] = uniform ? (byte)1 : (byte)0;
            for (int i = 0; i < count; i++)
            {
                ref var value = ref values[i];
                ReplayPacking.Write(data, ref at, ReplayPacking.ToStep(value.p.x, low.x, range.x)); ReplayPacking.Write(data, ref at, ReplayPacking.ToStep(value.p.y, low.y, range.y)); ReplayPacking.Write(data, ref at, ReplayPacking.ToStep(value.p.z, low.z, range.z));
                ReplayPacking.Write(data, ref at, ReplayPacking.ToHalf(value.size.x));
                if (!uniform) { ReplayPacking.Write(data, ref at, ReplayPacking.ToHalf(value.size.y)); ReplayPacking.Write(data, ref at, ReplayPacking.ToHalf(value.size.z)); }
                data[at++] = ReplayLevel(value.color.r); data[at++] = ReplayLevel(value.color.g); data[at++] = ReplayLevel(value.color.b); data[at++] = ReplayLevel(value.color.a);
                ReplayPacking.Write(data, ref at, ReplayPacking.ToTurn(value.rotation));
                ReplayPacking.Write(data, ref at, ReplayPacking.ToHalf(value.life)); ReplayPacking.Write(data, ref at, ReplayPacking.ToHalf(value.start));
                ReplayPacking.Write(data, ref at, value.seed);
            }
            return data;
        }
        private static float ReplayPackRange(ref float low, float high)
        {
            float range = high - low;
            if (range >= 0f && range < 1e9f) return range;
            low = 0f; return 0f;
        }
        private static byte ReplayLevel(float value) => (byte)Math.Round(Math.Max(0f, Math.Min(1f, value)) * 255f);

        // The number of particles written to values, never more than limit.
        private static int UnpackReplayParticles(ReplayParticles state, ref ReplayParticle[] values, int limit = int.MaxValue)
        {
            var data = state.packed;
            if (data == null)
            {
                var plain = state.particles ?? Array.Empty<ReplayParticle>(); int all = Math.Min(plain.Length, limit);
                if (values == null || values.Length < all) values = new ReplayParticle[Math.Max(all, 32)];
                Array.Copy(plain, values, all); return all;
            }
            if (data.Length <= ReplayPackHeader) return 0;
            int at = 0;
            Vector3 low, range;
            low.x = ReplayPacking.ReadFloat(data, ref at); low.y = ReplayPacking.ReadFloat(data, ref at); low.z = ReplayPacking.ReadFloat(data, ref at);
            range.x = ReplayPacking.ReadFloat(data, ref at); range.y = ReplayPacking.ReadFloat(data, ref at); range.z = ReplayPacking.ReadFloat(data, ref at);
            bool uniform = data[at++] != 0;
            int count = Math.Min((data.Length - ReplayPackHeader) / (uniform ? ReplayPackUniform : ReplayPackSized), limit);
            if (values == null || values.Length < count) values = new ReplayParticle[Math.Max(count, 32)];
            for (int i = 0; i < count; i++)
            {
                ref var value = ref values[i];
                value.p.x = ReplayPacking.FromStep(ReplayPacking.ReadShort(data, ref at), low.x, range.x); value.p.y = ReplayPacking.FromStep(ReplayPacking.ReadShort(data, ref at), low.y, range.y); value.p.z = ReplayPacking.FromStep(ReplayPacking.ReadShort(data, ref at), low.z, range.z);
                value.size.x = ReplayPacking.FromHalf(ReplayPacking.ReadShort(data, ref at));
                if (uniform) value.size.y = value.size.z = value.size.x;
                else { value.size.y = ReplayPacking.FromHalf(ReplayPacking.ReadShort(data, ref at)); value.size.z = ReplayPacking.FromHalf(ReplayPacking.ReadShort(data, ref at)); }
                value.color = new Color(data[at] / 255f, data[at + 1] / 255f, data[at + 2] / 255f, data[at + 3] / 255f); at += 4;
                value.rotation = ReplayPacking.FromTurn(ReplayPacking.ReadShort(data, ref at));
                value.life = ReplayPacking.FromHalf(ReplayPacking.ReadShort(data, ref at)); value.start = ReplayPacking.FromHalf(ReplayPacking.ReadShort(data, ref at));
                value.seed = ReplayPacking.ReadInt(data, ref at); value.v = default;
            }
            return count;
        }

        // ------------------------------------------------------------ playback

        // One system at the sample on screen, each particle next to itself in
        // the following sample: the search is done once, not in every frame.
        private sealed class ReplayParticlePose { internal ReplayParticles State, Next; internal ReplayParticle[] From, To; internal bool[] Paired; internal int Count; internal bool Followed; }
        private readonly List<ReplayParticlePose> replayParticlePoses = new List<ReplayParticlePose>();
        private readonly Stack<ReplayParticlePose> replayParticlePosePool = new Stack<ReplayParticlePose>();
        private readonly Dictionary<string, ReplayParticles> replayNextParticles = new Dictionary<string, ReplayParticles>(StringComparer.Ordinal);
        private readonly Dictionary<uint, int> replayParticleSeeds = new Dictionary<uint, int>();
        private ReplayParticle[] replayParticleScratch;

        private void PoseReplayParticles(ReplayFrame frame, ReplayFrame next)
        {
            foreach (var pose in replayParticlePoses) { pose.State = pose.Next = null; replayParticlePosePool.Push(pose); }
            replayParticlePoses.Clear(); replayNextParticles.Clear();
            if (!ReferenceEquals(frame, next)) foreach (var state in next.particles ?? Array.Empty<ReplayParticles>()) replayNextParticles[state.path] = state;
            foreach (var state in frame.particles ?? Array.Empty<ReplayParticles>())
            {
                var pose = replayParticlePosePool.Count > 0 ? replayParticlePosePool.Pop() : new ReplayParticlePose();
                pose.State = state; pose.Count = UnpackReplayParticles(state, ref pose.From, replayParticleBuffer.Length); pose.Followed = false;
                replayParticlePoses.Add(pose);
                if (pose.Count == 0 || !replayNextParticles.TryGetValue(state.path, out var after)) continue;
                int count = UnpackReplayParticles(after, ref replayParticleScratch);
                if (count == 0) continue;
                replayParticleSeeds.Clear();
                for (int i = 0; i < count; i++) replayParticleSeeds[replayParticleScratch[i].seed] = i;
                if (pose.To == null || pose.To.Length < pose.Count) { pose.To = new ReplayParticle[pose.From.Length]; pose.Paired = new bool[pose.From.Length]; }
                pose.Followed = true;
                for (int i = 0; i < pose.Count; i++)
                {
                    bool paired = replayParticleSeeds.TryGetValue(pose.From[i].seed, out int index);
                    pose.Paired[i] = paired; if (!paired) continue;
                    pose.To[i] = replayParticleScratch[index];
                    // The same particle in both samples: the emitter really travelled
                    // here and is not a pooled one that started again elsewhere.
                    if (state.space != (int)ParticleSystemSimulationSpace.World && after.space == state.space) pose.Next = after;
                }
            }
        }
        private void ClearReplayParticlePoses()
        { replayParticlePoses.Clear(); replayParticlePosePool.Clear(); replayNextParticles.Clear(); replayParticleSeeds.Clear(); replayParticleScratch = null; }
    }
}
