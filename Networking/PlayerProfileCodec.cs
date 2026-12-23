using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class PlayerProfileCodec
    {
        internal static byte[] Encode(uint playerId, ulong steamId)
        {
            using (var stream = new MemoryStream(12))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(playerId); writer.Write(steamId); return stream.ToArray();
            }
        }
        internal static void Decode(byte[] payload, out uint playerId, out ulong steamId)
        {
            if (payload == null || payload.Length != 12) throw new InvalidDataException("Invalid player profile length.");
            playerId = BitConverter.ToUInt32(payload, 0);
            steamId = BitConverter.ToUInt64(payload, 4);
            if (playerId == 0) throw new InvalidDataException("Invalid profile owner.");
            if (steamId != 0 && (steamId >> 56 != 1 || (steamId >> 52 & 15) != 1))
                throw new InvalidDataException("Invalid Steam individual account.");
        }
    }
}
