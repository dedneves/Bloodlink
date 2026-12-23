using System;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Retains actual transmitted host poses, never a widened hitbox or a
    // client-provided segment. Six slots span at most 250 ms of gameplay.
    internal sealed class FraudBeamHistory
    {
        private sealed class Sample { internal float Time; internal FraudAttackState State; }
        private readonly Sample[] samples = new Sample[6];
        private int next, count;
        internal FraudBeamHistory() { for (int i = 0; i < samples.Length; i++) samples[i] = new Sample(); }
        internal void Add(FraudAttackState state, float now)
        {
            if (state == null || state.Removed) return;
            bool beam = false;
            foreach (var node in state.Nodes) if (node.VisualKind == 2 && node.BeamDamage > 0) { beam = true; break; }
            if (!beam) return;
            int index = count == 0 ? next : (next + samples.Length - 1) % samples.Length;
            if (count != 0 && now - samples[index].Time < .04f)
            { samples[index].State = state; samples[index].Time = now; return; }
            samples[next].State = state; samples[next].Time = now;
            next = (next + 1) % samples.Length; count = Math.Min(count + 1, samples.Length);
        }
        internal int Authorize(int nodeIndex, bool currentlyActive, float now, float x, float y, float z)
        {
            if (!currentlyActive) return 0;
            int damage = 0;
            for (int i = 0; i < count; i++)
            {
                var sample = samples[i]; var state = sample.State;
                if (state == null || now - sample.Time < 0 || now - sample.Time > .25f || nodeIndex < 0 || nodeIndex >= state.Nodes.Length) continue;
                var node = state.Nodes[nodeIndex];
                if (node.VisualKind != 2 || node.BeamDamage <= 0 || (node.Flags & 1) == 0 || node.Width <= .0001f) continue;
                double radius = Math.Max(.75, Math.Min(3, node.BeamRadius + .72));
                var segments = node.Segments;
                for (int j = 0; j + 5 < segments.Length; j += 6)
                {
                    double dx = segments[j + 3] - segments[j], dy = segments[j + 4] - segments[j + 1], dz = segments[j + 5] - segments[j + 2];
                    double px = x - segments[j], py = y - segments[j + 1], pz = z - segments[j + 2];
                    double length = dx * dx + dy * dy + dz * dz;
                    double t = length > .00001 ? Math.Max(0, Math.Min(1, (px * dx + py * dy + pz * dz) / length)) : 0;
                    px -= dx * t; py -= dy * t; pz -= dz * t;
                    if (px * px + py * py + pz * pz <= radius * radius) damage = Math.Max(damage, Math.Min(200, node.BeamDamage));
                }
            }
            return damage;
        }
    }
}
