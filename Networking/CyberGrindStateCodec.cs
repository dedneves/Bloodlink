using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class CyberGrindStateCodec
    {
        internal static byte[] Encode(int wave, uint pattern, int remaining)
        {
            Validate(wave, pattern, remaining);
            using (var stream = new MemoryStream(12))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(wave);
                writer.Write(pattern);
                writer.Write(remaining);
                return stream.ToArray();
            }
        }

        internal static void Decode(byte[] payload, out int wave, out uint pattern, out int remaining)
        {
            if (payload == null || payload.Length != 12) throw new InvalidDataException("Invalid Cyber Grind packet length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                wave = reader.ReadInt32();
                pattern = reader.ReadUInt32();
                remaining = reader.ReadInt32();
            }
            Validate(wave, pattern, remaining);
        }

        private static void Validate(int wave, uint pattern, int remaining)
        {
            if (wave < 1 || wave > 1000000 || pattern == 0 || remaining < 0 || remaining > 100000)
                throw new InvalidDataException("Invalid Cyber Grind wave values.");
        }
    }
}
