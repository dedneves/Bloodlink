using System;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class FraudAttackSnapshot
    {
        // Only caller-owned display buffers may be reused. Received packets and
        // beam-history snapshots remain immutable.
        internal static FraudAttackState Copy(FraudAttackState source, FraudAttackState destination)
        {
            if (ReferenceEquals(source, destination)) throw new ArgumentException("A display buffer cannot alias its source.");
            if (destination == null) destination = new FraudAttackState();
            destination.Id = source.Id; destination.Owner = source.Owner; destination.Revision = source.Revision;
            destination.Kind = source.Kind; destination.Removed = source.Removed; destination.OwnerRelative = source.OwnerRelative; destination.Progress = source.Progress;
            destination.X = source.X; destination.Y = source.Y; destination.Z = source.Z;
            destination.Qx = source.Qx; destination.Qy = source.Qy; destination.Qz = source.Qz; destination.Qw = source.Qw;
            if (destination.Nodes.Length != source.Nodes.Length) destination.Nodes = new FraudAttackNode[source.Nodes.Length];
            for (int i = 0; i < source.Nodes.Length; i++)
            {
                var node = source.Nodes[i]; var copy = destination.Nodes[i] ?? (destination.Nodes[i] = new FraudAttackNode());
                copy.Layer = node.Layer; copy.Flags = node.Flags; copy.VisualKind = node.VisualKind; copy.SpriteVariant = node.SpriteVariant;
                copy.LightIntensity = node.LightIntensity; copy.LightRange = node.LightRange;
                copy.R = node.R; copy.G = node.G; copy.B = node.B; copy.A = node.A;
                copy.Width = node.Width; copy.BeamRadius = node.BeamRadius; copy.BeamDamage = node.BeamDamage;
                copy.HurtDamage = node.HurtDamage; copy.HurtCooldown = node.HurtCooldown; copy.HurtHardDamage = node.HurtHardDamage;
                copy.HurtBounce = node.HurtBounce; copy.HurtFlags = node.HurtFlags;
                copy.X = node.X; copy.Y = node.Y; copy.Z = node.Z; copy.Qx = node.Qx; copy.Qy = node.Qy; copy.Qz = node.Qz; copy.Qw = node.Qw;
                copy.Sx = node.Sx; copy.Sy = node.Sy; copy.Sz = node.Sz;
                if (copy.Segments.Length != node.Segments.Length) copy.Segments = new float[node.Segments.Length];
                Array.Copy(node.Segments, copy.Segments, node.Segments.Length);
            }
            return destination;
        }
    }
}
