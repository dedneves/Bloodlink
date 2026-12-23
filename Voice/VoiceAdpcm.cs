using System;
using System.IO;
namespace ULTRAKILL.Bloodlink.Voice
{
    // Independently decodable IMA ADPCM frames, 24 kHz mono. No external codec
    // DLL and no dependence on Steam's system-selected capture device.
    internal static class VoiceAdpcm
    {
        private static readonly int[] Steps = { 7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767 };
        private static readonly int[] Indices = { -1, -1, -1, -1, 2, 4, 6, 8 };
        private static int Clamp(int value, int min, int max) => value < min ? min : value > max ? max : value;
        private static int Sample(float value) => float.IsNaN(value) || float.IsInfinity(value) ? 0 : Clamp((int)(value * 32767), -32768, 32767);
        private static void Advance(int code, ref int predictor, ref int index)
        {
            int step = Steps[index], difference = step >> 3;
            if ((code & 1) != 0) difference += step >> 2;
            if ((code & 2) != 0) difference += step >> 1;
            if ((code & 4) != 0) difference += step;
            predictor = Clamp(predictor + ((code & 8) != 0 ? -difference : difference), -32768, 32767);
            index = Clamp(index + Indices[code & 7], 0, 88);
        }
        internal static byte[] Encode(float[] samples)
        {
            if (samples == null || samples.Length < 1 || samples.Length > 4800) throw new InvalidDataException("Voice PCM frame limit.");
            int predictor = Sample(samples[0]), index = 0;
            var data = new byte[6 + samples.Length / 2];
            data[0] = (byte)samples.Length; data[1] = (byte)(samples.Length >> 8);
            data[2] = (byte)predictor; data[3] = (byte)(predictor >> 8);
            for (int i = 1; i < samples.Length; i++)
            {
                int difference = Sample(samples[i]) - predictor, code = difference < 0 ? 8 : 0, step = Steps[index];
                if (difference < 0) difference = -difference;
                if (difference >= step) { code |= 4; difference -= step; }
                if (difference >= (step >> 1)) { code |= 2; difference -= step >> 1; }
                if (difference >= (step >> 2)) code |= 1;
                Advance(code, ref predictor, ref index);
                data[6 + (i - 1) / 2] |= (byte)(code << (((i - 1) & 1) * 4));
            }
            return data;
        }
        internal static int Decode(byte[] data, Stream output)
        {
            if (data == null || data.Length < 6) throw new InvalidDataException("Voice ADPCM header.");
            int count = data[0] | data[1] << 8, predictor = (short)(data[2] | data[3] << 8), index = data[4];
            if (count < 1 || count > 4800 || index > 88 || data[5] != 0 || data.Length != 6 + count / 2) throw new InvalidDataException("Voice ADPCM frame.");
            for (int i = 0; i < count; i++)
            {
                if (i != 0) Advance((data[6 + (i - 1) / 2] >> (((i - 1) & 1) * 4)) & 15, ref predictor, ref index);
                output.WriteByte((byte)predictor); output.WriteByte((byte)(predictor >> 8));
            }
            return count * 2;
        }
    }
}
