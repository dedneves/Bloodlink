using System;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Small numbers for the particles kept in memory: a minute of fighting holds
    // hundreds of thousands of them, and only two samples are on screen.
    internal static class ReplayPacking
    {
        internal const float MaxHalf = 65504f;
        // IEEE half precision: 11 significant bits. Out of range stays at the end.
        internal static ushort ToHalf(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value), sign = (bits >> 16) & 0x8000, size = bits & 0x7fffffff;
            if (size > 0x7f800000) return 0;
            if (size >= 0x477ff000) return (ushort)(sign | 0x7bff);
            if (size < 0x38800000) return (ushort)(sign | (int)Math.Round(Math.Abs(value) * 16777216f));
            return (ushort)(sign | ((size - 0x38000000 + 0x1000) >> 13));
        }
        internal static float FromHalf(ushort value)
        {
            int exponent = (value >> 10) & 31, rest = value & 1023; bool negative = (value & 0x8000) != 0;
            if (exponent == 0) { float small = rest / 16777216f; return negative ? -small : small; }
            return BitConverter.Int32BitsToSingle((negative ? int.MinValue : 0) | ((exponent + 112) << 23) | (rest << 13));
        }
        // A place between two bounds in 65536 steps.
        internal static ushort ToStep(float value, float low, float range) =>
            !(range > 0f) || float.IsNaN(value) ? (ushort)0 : (ushort)Math.Round(Math.Max(0f, Math.Min(1f, (value - low) / range)) * 65535f);
        internal static float FromStep(ushort value, float low, float range) => low + range * (value / 65535f);
        internal static ushort ToTurn(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees)) return 0;
            double turns = degrees / 360.0; turns -= Math.Floor(turns);
            return (ushort)((int)Math.Round(turns * 65536.0) & 65535);
        }
        internal static float FromTurn(ushort value) => value * (360f / 65536f);

        internal static void Write(byte[] data, ref int at, ushort value) { data[at++] = (byte)value; data[at++] = (byte)(value >> 8); }
        internal static ushort ReadShort(byte[] data, ref int at) { int value = data[at] | data[at + 1] << 8; at += 2; return (ushort)value; }
        internal static void Write(byte[] data, ref int at, uint value) { data[at++] = (byte)value; data[at++] = (byte)(value >> 8); data[at++] = (byte)(value >> 16); data[at++] = (byte)(value >> 24); }
        internal static uint ReadInt(byte[] data, ref int at) { uint value = data[at] | (uint)data[at + 1] << 8 | (uint)data[at + 2] << 16 | (uint)data[at + 3] << 24; at += 4; return value; }
        internal static void Write(byte[] data, ref int at, float value) => Write(data, ref at, unchecked((uint)BitConverter.SingleToInt32Bits(value)));
        internal static float ReadFloat(byte[] data, ref int at) => BitConverter.Int32BitsToSingle(unchecked((int)ReadInt(data, ref at)));
    }
}
