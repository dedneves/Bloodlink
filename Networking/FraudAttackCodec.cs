using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class FraudAttackNode
    {
        public byte Flags, VisualKind, Layer, SpriteVariant;
        public float LightIntensity, LightRange;
        public float R=1, G=1, B=1, A=1, Width, BeamRadius;
        public int BeamDamage;
        public float HurtDamage, HurtCooldown, HurtHardDamage, HurtBounce;
        public byte HurtFlags;
        // Flattened world-space segment endpoints (six floats per segment).
        public float[] Segments = Array.Empty<float>();
        public float X, Y, Z, Qx, Qy, Qz, Qw = 1f, Sx = 1f, Sy = 1f, Sz = 1f;
    }
    public sealed class FraudAttackState
    {
        public uint Id, Owner, Revision;
        // 1/2 Geryon native arrows; 3/4 launch FX; 5 clap; 6 dust;
        // 7 Deathcatcher respawn FX; 8 model/charge; 9 Providence Pincer.
        public byte Kind;
        public bool Removed;
        // Root pose and beam segments are expressed in the owner enemy's
        // local space (a Pincer still parented to its Providence). Clients
        // re-project them onto their own replica every frame, so the effect
        // stays on the body instead of trailing it by a packet interval.
        public bool OwnerRelative;
        public float X, Y, Z, Qx, Qy, Qz, Qw = 1f, Progress;
        public FraudAttackNode[] Nodes = Array.Empty<FraudAttackNode>();
    }
    public static class FraudAttackCodec
    {
        public const int MaximumNodes = 128;
        // A live Pincer is short and highly visible. Keep the last authoritative
        // geometry briefly through packet loss, then remove it instead of
        // freezing a beam for the generic 1.5 s effect lifetime.
        // Removal is sent reliably; this timeout only covers a lost removal. At .75 s
        // a host frame hitch (500-1000 ms in Fraud) retired a live Pincer on the
        // client, which then rebuilt it mid-attack.
        public static float PresentationTimeout(byte kind) => kind == 9 ? 2f : 1.5f;
        public static byte[] Encode(FraudAttackState state)
        {
            Validate(state);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream))
            {
                writer.Write(state.Id); writer.Write(state.Owner); writer.Write(state.Revision); writer.Write(state.Kind); writer.Write((byte)((state.Removed ? 1 : 0) | (state.OwnerRelative ? 2 : 0)));
                writer.Write(state.X); writer.Write(state.Y); writer.Write(state.Z); writer.Write(state.Qx); writer.Write(state.Qy); writer.Write(state.Qz); writer.Write(state.Qw); writer.Write(state.Progress);
                writer.Write((byte)state.Nodes.Length);
                foreach (var node in state.Nodes)
                {
                    writer.Write(node.Flags); writer.Write(node.Layer); writer.Write(node.LightIntensity); writer.Write(node.LightRange); writer.Write(node.X); writer.Write(node.Y); writer.Write(node.Z);
                    writer.Write(node.Qx); writer.Write(node.Qy); writer.Write(node.Qz); writer.Write(node.Qw);
                    writer.Write(node.Sx); writer.Write(node.Sy); writer.Write(node.Sz); writer.Write(node.VisualKind);
                    writer.Write(node.HurtFlags);
                    if (node.HurtFlags != 0) { writer.Write(node.HurtDamage); writer.Write(node.HurtCooldown); writer.Write(node.HurtHardDamage); writer.Write(node.HurtBounce); }
                    if(node.VisualKind != 0) { writer.Write(node.R);writer.Write(node.G);writer.Write(node.B);writer.Write(node.A); }
                    if(node.VisualKind == 1) writer.Write(node.SpriteVariant);
                    if(node.VisualKind == 2)
                    { writer.Write(node.Width);writer.Write(node.BeamRadius);writer.Write(node.BeamDamage);writer.Write((byte)(node.Segments.Length/6));foreach(float point in node.Segments)writer.Write(point); }
                }
                return stream.ToArray();
            }
        }
        public static FraudAttackState Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 47 || payload.Length > 65536) throw new InvalidDataException("Fraud attack size.");
            using (var stream = new MemoryStream(payload, false)) using (var reader = new BinaryReader(stream))
            {
                var state = new FraudAttackState { Id = reader.ReadUInt32(), Owner = reader.ReadUInt32(), Revision = reader.ReadUInt32(), Kind = reader.ReadByte() };
                byte flags = reader.ReadByte();
                state.X = reader.ReadSingle(); state.Y = reader.ReadSingle(); state.Z = reader.ReadSingle(); state.Qx = reader.ReadSingle(); state.Qy = reader.ReadSingle(); state.Qz = reader.ReadSingle(); state.Qw = reader.ReadSingle(); state.Progress = reader.ReadSingle();
                int count = reader.ReadByte();
                if (flags > 3) throw new InvalidDataException("Fraud attack flags.");
                state.Removed = (flags & 1) != 0; state.OwnerRelative = (flags & 2) != 0;
                if (count > MaximumNodes || stream.Length - stream.Position < 47 * count) throw new InvalidDataException("Fraud node count.");
                state.Nodes = new FraudAttackNode[count];
                for (int i = 0; i < count; i++)
                {
                    var node = new FraudAttackNode { Flags = reader.ReadByte(), Layer=reader.ReadByte(), LightIntensity=reader.ReadSingle(), LightRange=reader.ReadSingle(), X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
                    Qx = reader.ReadSingle(), Qy = reader.ReadSingle(), Qz = reader.ReadSingle(), Qw = reader.ReadSingle(), Sx = reader.ReadSingle(), Sy = reader.ReadSingle(), Sz = reader.ReadSingle(), VisualKind=reader.ReadByte() };
                    node.HurtFlags = reader.ReadByte();
                    if (node.HurtFlags != 0) { node.HurtDamage = reader.ReadSingle(); node.HurtCooldown = reader.ReadSingle(); node.HurtHardDamage = reader.ReadSingle(); node.HurtBounce = reader.ReadSingle(); }
                    if(node.VisualKind!=0){node.R=reader.ReadSingle();node.G=reader.ReadSingle();node.B=reader.ReadSingle();node.A=reader.ReadSingle();}
                    if(node.VisualKind==1)node.SpriteVariant=reader.ReadByte();
                    if(node.VisualKind==2)
                    {
                        node.Width=reader.ReadSingle();node.BeamRadius=reader.ReadSingle();node.BeamDamage=reader.ReadInt32();int segments=reader.ReadByte();
                        if(segments>16)throw new InvalidDataException("Fraud beam segment count.");
                        node.Segments=new float[segments*6];for(int j=0;j<node.Segments.Length;j++)node.Segments[j]=reader.ReadSingle();
                    }
                    state.Nodes[i]=node;
                }
                if(stream.Position!=stream.Length)throw new InvalidDataException("Trailing Fraud attack data.");
                Validate(state); return state;
            }
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Vector(float x, float y, float z) => Finite(x) && Finite(y) && Finite(z) && Math.Abs(x) <= 100000 && Math.Abs(y) <= 100000 && Math.Abs(z) <= 100000;
        private static bool Rotation(float x, float y, float z, float w)
        {
            float length = x * x + y * y + z * z + w * w;
            return Finite(x) && Finite(y) && Finite(z) && Finite(w) && length >= .25f && length <= 4f;
        }
        private static void Validate(FraudAttackState state)
        {
            if (state == null || state.Id == 0 || state.Owner == 0 || state.Revision == 0 || state.Kind < 1 ||
                state.Kind > 16 && (state.Kind < 32 || state.Kind > (byte)NativeEnemyEffectKind.Last) ||
                !Vector(state.X, state.Y, state.Z) || !Rotation(state.Qx, state.Qy, state.Qz, state.Qw) || !Finite(state.Progress) || state.Progress < 0 || state.Progress > 1 ||
                state.Nodes == null || state.Nodes.Length > MaximumNodes || (state.Removed ? state.Nodes.Length != 0 : state.Nodes.Length == 0)) throw new InvalidDataException("Fraud attack state.");
            foreach (var node in state.Nodes)
                if (node == null || node.Layer>31 || !Finite(node.LightRange) || node.LightRange < 0 || node.LightRange > 100000 || !Finite(node.LightIntensity) || node.LightIntensity<0 || node.LightIntensity>100000 || node.Flags > 127 || !Vector(node.X, node.Y, node.Z) || !Vector(node.Sx, node.Sy, node.Sz) ||
                    !Rotation(node.Qx, node.Qy, node.Qz, node.Qw) || node.VisualKind>4 || node.SpriteVariant>2 || (node.VisualKind!=1 && node.SpriteVariant!=0) || !Finite(node.R)||!Finite(node.G)||!Finite(node.B)||!Finite(node.A)||
                    Math.Abs(node.R)>100||Math.Abs(node.G)>100||Math.Abs(node.B)>100||Math.Abs(node.A)>100||
                    !Finite(node.Width)||node.Width<0||node.Width>1000||!Finite(node.BeamRadius)||node.BeamRadius<0||node.BeamRadius>100||
                    node.BeamDamage<0||node.BeamDamage>10000||node.Segments==null||node.Segments.Length>96||node.Segments.Length%6!=0||
                    node.HurtFlags>15 || node.HurtFlags!=0&&(node.HurtFlags&1)==0 ||
                    !Finite(node.HurtDamage)||node.HurtDamage<0||node.HurtDamage>10000||!Finite(node.HurtCooldown)||node.HurtCooldown<0||node.HurtCooldown>3600||
                    !Finite(node.HurtHardDamage)||node.HurtHardDamage<0||node.HurtHardDamage>1||!Finite(node.HurtBounce)||Math.Abs(node.HurtBounce)>100000) throw new InvalidDataException("Fraud attack node.");
            foreach(var node in state.Nodes)foreach(var point in node.Segments)if(!Finite(point)||Math.Abs(point)>100000)throw new InvalidDataException("Fraud segment point.");
        }
    }
}
