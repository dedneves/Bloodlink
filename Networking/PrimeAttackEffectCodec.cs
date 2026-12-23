using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class PrimeAttackEffectData
    {
        public uint Enemy, Sequence;
        public byte Kind;
        public int Limb;
        public float X, Y, Z, FromX, FromY, FromZ, Duration;
    }

    public static class PrimeAttackEffectCodec
    {
        public static byte[] Encode(PrimeAttackEffectData value)
        {
            Validate(value);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream))
            {
                writer.Write(value.Sequence); writer.Write(value.Enemy); writer.Write(value.Kind); writer.Write(value.Limb);
                writer.Write(value.X); writer.Write(value.Y); writer.Write(value.Z);
                writer.Write(value.FromX); writer.Write(value.FromY); writer.Write(value.FromZ); writer.Write(value.Duration);
                return stream.ToArray();
            }
        }

        public static PrimeAttackEffectData Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length != 41) throw new InvalidDataException("Prime effect size.");
            using (var stream = new MemoryStream(bytes, false)) using (var reader = new BinaryReader(stream))
            {
                var value = new PrimeAttackEffectData
                {
                    Sequence = reader.ReadUInt32(), Enemy = reader.ReadUInt32(), Kind = reader.ReadByte(), Limb = reader.ReadInt32(),
                    X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
                    FromX = reader.ReadSingle(), FromY = reader.ReadSingle(), FromZ = reader.ReadSingle(), Duration = reader.ReadSingle()
                };
                Validate(value); return value;
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Point(float x, float y, float z) => Finite(x) && Finite(y) && Finite(z) &&
            (double)x * x + (double)y * y + (double)z * z <= 1e10;
        private static void Validate(PrimeAttackEffectData value)
        {
            if (value == null || value.Sequence == 0 || value.Enemy == 0 || value.Kind < 1 || value.Kind > 15 ||
                value.Limb < 0 || value.Limb > 32 || !Point(value.X, value.Y, value.Z) || !Point(value.FromX, value.FromY, value.FromZ) ||
                !Finite(value.Duration) || value.Duration < 0 || value.Duration > 15)
                throw new InvalidDataException("Invalid Prime attack effect.");
        }
    }
}
