using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class PlayerMovementRuleCodec
    {
        internal static bool IsValid(float multiplier) => !float.IsNaN(multiplier) && !float.IsInfinity(multiplier) && multiplier >= 0.5f && multiplier <= 1.5f;
        internal static byte[] Encode(float multiplier)
        {
            if (!IsValid(multiplier)) throw new InvalidDataException("Player speed must be between 50% and 150%.");
            return BitConverter.GetBytes(multiplier);
        }
        internal static float Decode(byte[] payload)
        {
            if (payload == null || payload.Length != 4) throw new InvalidDataException("Invalid movement rule length.");
            var value = BitConverter.ToSingle(payload, 0);
            if (!IsValid(value)) throw new InvalidDataException("Invalid player speed.");
            return value;
        }
    }
}
