using System;
using System.IO;
namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class VoiceFragment
    {
        internal uint Player, Sequence;
        internal byte Flags, Part, Parts;
        internal ushort Total;
        internal byte[] Data;
    }
    internal static class VoiceCodec
    {
        internal const int Chunk = 960, MaxCompressed = 16384;
        private static void PutUInt(byte[] data, int at, uint value)
        { for (int i = 0; i < 4; i++) data[at + i] = (byte)(value >> (i * 8)); }
        private static uint GetUInt(byte[] data, int at) =>
            (uint)(data[at] | data[at + 1] << 8 | data[at + 2] << 16 | data[at + 3] << 24);
        internal static byte[] Encode(VoiceFragment f)
        {
            Validate(f);
            var data = new byte[13 + f.Data.Length];
            PutUInt(data, 0, f.Player); PutUInt(data, 4, f.Sequence);
            data[8] = f.Flags; data[9] = f.Part; data[10] = f.Parts;
            data[11] = (byte)f.Total; data[12] = (byte)(f.Total >> 8);
            Buffer.BlockCopy(f.Data, 0, data, 13, f.Data.Length);
            return data;
        }
        internal static VoiceFragment Decode(byte[] data)
        {
            if (data == null || data.Length < 14 || data.Length > Chunk + 13) throw new InvalidDataException("Voice fragment size.");
            var f = new VoiceFragment
            {
                Player = GetUInt(data, 0),
                Sequence = GetUInt(data, 4),
                Flags = data[8],
                Part = data[9],
                Parts = data[10],
                Total = (ushort)(data[11] | data[12] << 8),
                Data = new byte[data.Length - 13]
            };
            Buffer.BlockCopy(data, 13, f.Data, 0, f.Data.Length);
            Validate(f); return f;
        }
        private static void Validate(VoiceFragment f)
        {
            // Flags bits: 1 underwater, 2 ADPCM, 4 raw PCM16. Accept 0-7 so the
            // Windows microphone path (PCM, flags 4/5) is a legal fragment;
            // rejecting it silently forced every Windows capture into the Steam
            // fallback codec.
            if (f == null || f.Player == 0 || f.Sequence == 0 || f.Flags > 7 || f.Total == 0 || f.Total > MaxCompressed ||
                f.Parts != (f.Total + Chunk - 1) / Chunk || f.Part >= f.Parts || f.Data == null ||
                f.Data.Length != Math.Min(Chunk, f.Total - f.Part * Chunk)) throw new InvalidDataException("Invalid voice fragment.");
        }
    }
}
