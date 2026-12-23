using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class HookEventRequest
    {
        public string Scene, Path;
        public byte Index, Action;
        public uint Sequence;
    }
    public static class HookEventCodec
    {
        public static byte[] Encode(HookEventRequest value)
        {
            Validate(value);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write(value.Scene); writer.Write(value.Path); writer.Write(value.Index); writer.Write(value.Action); writer.Write(value.Sequence);
                if (stream.Length > 4096) throw new InvalidDataException("Hook request too large.");
                return stream.ToArray();
            }
        }
        public static HookEventRequest Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 10 || bytes.Length > 4096) throw new InvalidDataException("Hook request size.");
            using (var stream = new MemoryStream(bytes, false)) using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var value = new HookEventRequest { Scene = reader.ReadString(), Path = reader.ReadString(), Index = reader.ReadByte(),
                    Action = reader.ReadByte(), Sequence = reader.ReadUInt32() };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing hook request.");
                Validate(value); return value;
            }
        }
        private static void Validate(HookEventRequest value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.Scene) || value.Scene.Length > 128 ||
                string.IsNullOrWhiteSpace(value.Path) || value.Path.Length > 3072 || value.Sequence == 0 || value.Action < 1 || value.Action > 4)
                throw new InvalidDataException("Invalid hook request.");
        }
    }
}
