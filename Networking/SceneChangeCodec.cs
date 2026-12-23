using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Wire contract for client-requested scene changes (AbruptLevelChanger and
    // OptionsManager level changes). Scene names travel as bounded UTF-8; mission
    // numbers are resolved on the host against its own catalog.
    internal static class SceneChangeCodec
    {
        internal const byte KindAbrupt = 0, KindNormal = 1, KindPosition = 2, KindMission = 3, KindSaved = 4;
        private const int MaxSceneBytes = 128;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static byte[] Encode(uint player, uint sequence, byte kind, string scene, int mission)
        {
            var bytes = Utf8.GetBytes(scene ?? string.Empty);
            if (bytes.Length > MaxSceneBytes) throw new InvalidDataException("Scene change scene is too long.");
            using (var stream = new MemoryStream(16 + bytes.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(player); writer.Write(sequence); writer.Write(kind); writer.Write((ushort)mission);
                writer.Write((byte)bytes.Length); writer.Write(bytes);
                return stream.ToArray();
            }
        }
        internal static bool Decode(byte[] payload, out uint player, out uint sequence, out byte kind, out string scene, out int mission)
        {
            player = 0; sequence = 0; kind = 0; scene = null; mission = 0;
            if (payload == null || payload.Length < 12 || payload.Length > 16 + MaxSceneBytes) return false;
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream, Utf8))
            {
                if (stream.Length - stream.Position < 12) return false;
                player = reader.ReadUInt32(); sequence = reader.ReadUInt32(); kind = reader.ReadByte(); mission = reader.ReadUInt16();
                int length = reader.ReadByte();
                if (stream.Length - stream.Position != length) return false;
                if (player == 0 || sequence == 0 || kind > KindSaved) return false;
                bool needsScene = kind == KindAbrupt || kind == KindNormal || kind == KindPosition;
                if (needsScene && length < 2) return false;
                if (length > 0)
                {
                    try { scene = Utf8.GetString(reader.ReadBytes(length)); }
                    catch (DecoderFallbackException) { return false; }
                    foreach (var character in scene) if (char.IsControl(character)) return false;
                }
                else scene = string.Empty;
                if (needsScene && !scene.Contains(' ')) return false;
                if (kind == KindMission && mission == 0) return false;
                return true;
            }
        }
    }
}
