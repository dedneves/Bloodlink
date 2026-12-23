using System;
using System.IO;
using System.Text;
using ULTRAKILL.Bloodlink.Core;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class SessionRulesData
    {
        internal bool FriendlyFire, IsPublic;
        internal byte Difficulty, CooperativeMode, PlayerLimit, GameMode;
        internal int Mission;
        internal string RoomName;
    }
    internal static class SessionRulesCodec
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static byte[] Encode(bool friendlyFire, int difficulty, int cooperativeMode, int playerLimit, bool isPublic, int mission, string roomName, byte gameMode = 0)
        {
            var name = string.IsNullOrWhiteSpace(roomName) ? "Bloodlink Room" : roomName.Trim();
            if (gameMode > 2) throw new InvalidDataException("Invalid game mode.");
            Validate(difficulty, cooperativeMode, playerLimit, mission, name);
            var bytes = Utf8.GetBytes(name);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)(friendlyFire ? 1 : 0)); writer.Write((byte)difficulty);
                writer.Write((byte)cooperativeMode); writer.Write((byte)playerLimit); writer.Write((byte)(isPublic ? 1 : 0));
                writer.Write(mission); writer.Write(gameMode); writer.Write((byte)bytes.Length); writer.Write(bytes); return stream.ToArray();
            }
        }
        internal static SessionRulesData Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 12 || payload.Length > 171) throw new InvalidDataException("Invalid session settings length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var friendly = reader.ReadByte(); var difficulty = reader.ReadByte();
                var profile = reader.ReadByte(); var limit = reader.ReadByte(); var visibility = reader.ReadByte();
                var mission = reader.ReadInt32(); var mode = reader.ReadByte(); var count = reader.ReadByte();
                if (mode > 2 || friendly > 1 || visibility > 1 || count == 0 || count > 160 || count != stream.Length - stream.Position)
                    throw new InvalidDataException("Invalid session settings payload.");
                string name;
                try { name = Utf8.GetString(reader.ReadBytes(count)); }
                catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid room name.", error); }
                Validate(difficulty, profile, limit, mission, name);
                return new SessionRulesData { FriendlyFire = friendly == 1, Difficulty = difficulty, CooperativeMode = profile,
                    PlayerLimit = limit, GameMode = mode, IsPublic = visibility == 1, Mission = mission, RoomName = name };
            }
        }
        private static void Validate(int difficulty, int profile, int limit, int mission, string name)
        {
            if (difficulty < 0 || difficulty > 4 || profile < 0 || profile > 2 || limit < 2 || limit > 4 ||
                !SecretMissionCatalog.IsValid(mission) ||
                string.IsNullOrWhiteSpace(name) || name.Length > 40 || Utf8.GetByteCount(name) > 160)
                throw new InvalidDataException("Invalid host session settings.");
        }
    }
}
