using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Room chat over the mod's own connection. Steam sessions use the Steam
    // lobby chat; sessions without a lobby (LocalTest) use this channel.
    // Wire: uint owner (0 in a client request; the host fills the sender),
    // ushort UTF-8 length, UTF-8 text. 1..240 characters, no control characters.
    public static class ChatMessageCodec
    {
        public const int MaximumCharacters = 240;
        private const int MaximumBytes = MaximumCharacters * 4;

        public static string Sanitize(string text)
        {
            if (text == null) return null;
            var builder = new StringBuilder(Math.Min(text.Length, MaximumCharacters));
            foreach (var ch in text)
            {
                if (builder.Length >= MaximumCharacters) break;
                builder.Append(char.IsControl(ch) ? ' ' : ch);
            }
            var result = builder.ToString().Trim();
            return result.Length == 0 ? null : result;
        }

        public static byte[] Encode(uint owner, string text)
        {
            text = Sanitize(text);
            if (text == null) throw new ArgumentException("Chat text is empty.", nameof(text));
            var bytes = Encoding.UTF8.GetBytes(text);
            using (var stream = new MemoryStream(6 + bytes.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(owner);
                writer.Write((ushort)bytes.Length);
                writer.Write(bytes);
                return stream.ToArray();
            }
        }

        public static void Decode(byte[] payload, out uint owner, out string text)
        {
            if (payload == null || payload.Length < 7 || payload.Length > 6 + MaximumBytes)
                throw new InvalidDataException("Invalid chat payload size.");
            using (var reader = new BinaryReader(new MemoryStream(payload, false)))
            {
                owner = reader.ReadUInt32();
                int length = reader.ReadUInt16();
                if (length == 0 || length != payload.Length - 6) throw new InvalidDataException("Invalid chat text length.");
                string decoded;
                try { decoded = new UTF8Encoding(false, true).GetString(reader.ReadBytes(length)); }
                catch (ArgumentException) { throw new InvalidDataException("Chat text is not valid UTF-8."); }
                if (decoded.Length > MaximumCharacters) throw new InvalidDataException("Chat text is too long.");
                text = Sanitize(decoded);
                if (text == null || text != decoded.Trim()) throw new InvalidDataException("Chat text contains control characters.");
            }
        }
    }
}
