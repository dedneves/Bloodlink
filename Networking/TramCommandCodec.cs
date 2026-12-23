using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class TramCommandData
    {
        internal string Scene, Path;
        internal byte Index;
        internal uint Sequence;
        internal int Direction, Amount;
    }
    internal static class TramCommandCodec
    {
        internal static byte[] Encode(TramCommandData c)
        {
            Validate(c);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write(c.Scene); writer.Write(c.Path); writer.Write(c.Index); writer.Write(c.Sequence);
                writer.Write((sbyte)c.Direction); writer.Write(c.Amount);
                if (stream.Length > 4096) throw new InvalidDataException("Tram command too large.");
                return stream.ToArray();
            }
        }
        internal static TramCommandData Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 12 || payload.Length > 4096) throw new InvalidDataException("Tram command size.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var c = new TramCommandData { Scene = reader.ReadString(), Path = reader.ReadString(), Index = reader.ReadByte(),
                    Sequence = reader.ReadUInt32(), Direction = reader.ReadSByte(), Amount = reader.ReadInt32() };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing tram command.");
                Validate(c); return c;
            }
        }
        private static void Validate(TramCommandData c)
        {
            if (c == null || c.Sequence == 0 || string.IsNullOrWhiteSpace(c.Scene) || c.Scene.Length > 128 ||
                string.IsNullOrWhiteSpace(c.Path) || c.Path.Length > 3072 || c.Direction < -1 || c.Direction > 1 ||
                c.Amount < 1 || c.Amount > 16 || (c.Direction == 0 && c.Amount != 1)) throw new InvalidDataException("Invalid tram command.");
            foreach (char ch in c.Scene) if (char.IsControl(ch)) throw new InvalidDataException("Invalid tram scene.");
            foreach (char ch in c.Path) if (char.IsControl(ch)) throw new InvalidDataException("Invalid tram path.");
        }
    }
}
