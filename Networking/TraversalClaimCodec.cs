using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public enum TraversalClaimKind : byte
    {
        Portal = 1,
        Teleport = 2,
        Pit = 3
    }

    // A client that already executed an authored native traversal reports the
    // exact stable source and the post-traversal root/camera positions. The host
    // can then accept the authoritative result instead of guessing from a
    // clamped network displacement.
    public sealed class TraversalClaim
    {
        public uint Sequence;
        public string Scene;
        public TraversalClaimKind Kind;
        public string Path;
        public byte Index;
        public float BeforeX, BeforeY, BeforeZ;
        public float AfterX, AfterY, AfterZ;
        public float AfterQx, AfterQy, AfterQz, AfterQw = 1f;
        public bool HasCamera;
        public float CameraBeforeX, CameraBeforeY, CameraBeforeZ;
        public float CameraAfterX, CameraAfterY, CameraAfterZ;
        public float VelocityX, VelocityY, VelocityZ;
        // Authored portal chain: stable component paths plus the native side.
        // Fraud hallways can traverse several portals in one frame, so a single
        // entry/exit pair cannot describe the final result.
        public byte ChainCount;
        public string[] ChainPaths = Array.Empty<string>();
        public byte[] ChainIndexes = Array.Empty<byte>();
        public byte[] ChainSides = Array.Empty<byte>();
    }

    public static class TraversalClaimCodec
    {
        private const int MaximumSceneBytes = 128;
        private const int MaximumPathBytes = 3072;

        public static byte[] Encode(TraversalClaim claim)
        {
            Validate(claim, false);
            using (var stream = new MemoryStream(96))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(claim.Sequence);
                writer.Write(claim.Scene);
                writer.Write((byte)claim.Kind);
                writer.Write(claim.Path ?? string.Empty);
                writer.Write(claim.Index);
                writer.Write(claim.ChainCount);
                for (int i = 0; i < claim.ChainCount; i++)
                {
                    writer.Write(claim.ChainPaths[i] ?? string.Empty);
                    writer.Write(claim.ChainIndexes[i]);
                    writer.Write(claim.ChainSides[i]);
                }
                writer.Write(claim.BeforeX); writer.Write(claim.BeforeY); writer.Write(claim.BeforeZ);
                writer.Write(claim.AfterX); writer.Write(claim.AfterY); writer.Write(claim.AfterZ);
                writer.Write(claim.AfterQx); writer.Write(claim.AfterQy); writer.Write(claim.AfterQz); writer.Write(claim.AfterQw);
                writer.Write(claim.HasCamera);
                if (claim.HasCamera)
                {
                    writer.Write(claim.CameraBeforeX); writer.Write(claim.CameraBeforeY); writer.Write(claim.CameraBeforeZ);
                    writer.Write(claim.CameraAfterX); writer.Write(claim.CameraAfterY); writer.Write(claim.CameraAfterZ);
                }
                writer.Write(claim.VelocityX); writer.Write(claim.VelocityY); writer.Write(claim.VelocityZ);
                return stream.ToArray();
            }
        }

        public static TraversalClaim Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 40 || payload.Length > 65536)
                throw new InvalidDataException("Invalid traversal claim size.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var claim = new TraversalClaim
                {
                    Sequence = reader.ReadUInt32(),
                    Scene = ReadBoundedString(reader, stream, MaximumSceneBytes),
                    Kind = (TraversalClaimKind)reader.ReadByte(),
                    Path = ReadBoundedString(reader, stream, MaximumPathBytes),
                    Index = reader.ReadByte()
                };
                claim.ChainCount = reader.ReadByte();
                if (claim.ChainCount > 8) throw new InvalidDataException("Invalid traversal claim chain count.");
                claim.ChainPaths = new string[claim.ChainCount];
                claim.ChainIndexes = new byte[claim.ChainCount];
                claim.ChainSides = new byte[claim.ChainCount];
                for (int i = 0; i < claim.ChainCount; i++)
                {
                    claim.ChainPaths[i] = ReadBoundedString(reader, stream, MaximumPathBytes);
                    claim.ChainIndexes[i] = reader.ReadByte();
                    claim.ChainSides[i] = reader.ReadByte();
                }
                claim.BeforeX = reader.ReadSingle(); claim.BeforeY = reader.ReadSingle(); claim.BeforeZ = reader.ReadSingle();
                claim.AfterX = reader.ReadSingle(); claim.AfterY = reader.ReadSingle(); claim.AfterZ = reader.ReadSingle();
                claim.AfterQx = reader.ReadSingle(); claim.AfterQy = reader.ReadSingle(); claim.AfterQz = reader.ReadSingle(); claim.AfterQw = reader.ReadSingle();
                claim.HasCamera = reader.ReadBoolean();
                if (claim.HasCamera)
                {
                    claim.CameraBeforeX = reader.ReadSingle(); claim.CameraBeforeY = reader.ReadSingle(); claim.CameraBeforeZ = reader.ReadSingle();
                    claim.CameraAfterX = reader.ReadSingle(); claim.CameraAfterY = reader.ReadSingle(); claim.CameraAfterZ = reader.ReadSingle();
                }
                claim.VelocityX = reader.ReadSingle(); claim.VelocityY = reader.ReadSingle(); claim.VelocityZ = reader.ReadSingle();
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing traversal claim data.");
                Validate(claim, true);
                return claim;
            }
        }

        private static string ReadBoundedString(BinaryReader reader, MemoryStream stream, int maximumBytes)
        {
            int length = 0, shift = 0;
            byte value;
            do
            {
                if (shift > 28) throw new InvalidDataException("Invalid traversal claim string length.");
                value = reader.ReadByte();
                length |= (value & 0x7F) << shift;
                shift += 7;
            } while ((value & 0x80) != 0);
            if (length < 0 || length > maximumBytes || stream.Length - stream.Position < length)
                throw new InvalidDataException("Traversal claim string exceeds its budget.");
            return Encoding.UTF8.GetString(reader.ReadBytes(length));
        }

        private static void Validate(TraversalClaim claim, bool fromWire)
        {
            if (claim == null || claim.Sequence == 0 || string.IsNullOrEmpty(claim.Scene) ||
                claim.Scene.Length > MaximumSceneBytes || (claim.Path != null && claim.Path.Length > MaximumPathBytes) ||
                claim.Kind < TraversalClaimKind.Portal || claim.Kind > TraversalClaimKind.Pit)
                throw new InvalidDataException("Invalid traversal claim values.");
            if (!Finite(claim.BeforeX) || !Finite(claim.BeforeY) || !Finite(claim.BeforeZ) ||
                !Finite(claim.AfterX) || !Finite(claim.AfterY) || !Finite(claim.AfterZ) ||
                !Finite(claim.VelocityX) || !Finite(claim.VelocityY) || !Finite(claim.VelocityZ) ||
                Math.Abs(claim.BeforeX) > 100000 || Math.Abs(claim.BeforeY) > 100000 || Math.Abs(claim.BeforeZ) > 100000 ||
                Math.Abs(claim.AfterX) > 100000 || Math.Abs(claim.AfterY) > 100000 || Math.Abs(claim.AfterZ) > 100000 ||
                claim.VelocityX * claim.VelocityX + claim.VelocityY * claim.VelocityY + claim.VelocityZ * claim.VelocityZ > 10000f * 10000f ||
                !Finite(claim.AfterQx) || !Finite(claim.AfterQy) || !Finite(claim.AfterQz) || !Finite(claim.AfterQw) ||
                claim.AfterQx * claim.AfterQx + claim.AfterQy * claim.AfterQy + claim.AfterQz * claim.AfterQz + claim.AfterQw * claim.AfterQw < .25f ||
                claim.AfterQx * claim.AfterQx + claim.AfterQy * claim.AfterQy + claim.AfterQz * claim.AfterQz + claim.AfterQw * claim.AfterQw > 4f)
                throw new InvalidDataException("Invalid traversal claim vector.");
            if (claim.HasCamera &&
                (!Finite(claim.CameraBeforeX) || !Finite(claim.CameraBeforeY) || !Finite(claim.CameraBeforeZ) ||
                 !Finite(claim.CameraAfterX) || !Finite(claim.CameraAfterY) || !Finite(claim.CameraAfterZ) ||
                 Math.Abs(claim.CameraBeforeX) > 100000 || Math.Abs(claim.CameraBeforeY) > 100000 || Math.Abs(claim.CameraBeforeZ) > 100000 ||
                 Math.Abs(claim.CameraAfterX) > 100000 || Math.Abs(claim.CameraAfterY) > 100000 || Math.Abs(claim.CameraAfterZ) > 100000))
                throw new InvalidDataException("Invalid traversal claim camera.");
            if (claim.ChainCount > 8 || (claim.ChainCount > 0 &&
                (claim.ChainPaths == null || claim.ChainIndexes == null || claim.ChainSides == null ||
                 claim.ChainPaths.Length < claim.ChainCount || claim.ChainIndexes.Length < claim.ChainCount || claim.ChainSides.Length < claim.ChainCount)))
                throw new InvalidDataException("Invalid traversal claim chain.");
            for (int i = 0; i < claim.ChainCount; i++)
                if (string.IsNullOrEmpty(claim.ChainPaths[i]) || claim.ChainPaths[i].Length > MaximumPathBytes ||
                    claim.ChainSides[i] != 1 && claim.ChainSides[i] != 2)
                    throw new InvalidDataException("Invalid traversal claim chain entry.");
            if (claim.Kind != TraversalClaimKind.Portal && string.IsNullOrEmpty(claim.Path) && fromWire)
                throw new InvalidDataException("Authored traversal claim without identity.");
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
