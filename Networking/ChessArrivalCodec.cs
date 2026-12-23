using System;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class ChessArrivalCodec
    {
        internal static byte[] Request(uint token)
        {
            if (token == 0) throw new InvalidDataException("Invalid chess arrival token.");
            return BitConverter.GetBytes(token);
        }
        internal static byte[] Grant(uint token, Vector3 position)
        {
            var payload = new byte[16];
            Array.Copy(Request(token), payload, 4);
            Array.Copy(BitConverter.GetBytes(position.x), 0, payload, 4, 4);
            Array.Copy(BitConverter.GetBytes(position.y), 0, payload, 8, 4);
            Array.Copy(BitConverter.GetBytes(position.z), 0, payload, 12, 4);
            ReadGrant(payload, out _);
            return payload;
        }
        internal static uint ReadRequest(byte[] payload)
        {
            if (payload == null || payload.Length != 4) throw new InvalidDataException("Invalid chess arrival request.");
            var token = BitConverter.ToUInt32(payload, 0);
            if (token == 0) throw new InvalidDataException("Invalid chess arrival token.");
            return token;
        }
        internal static uint ReadGrant(byte[] payload, out Vector3 position)
        {
            if (payload == null || payload.Length != 16) throw new InvalidDataException("Invalid chess arrival grant.");
            var token = BitConverter.ToUInt32(payload, 0);
            position = new Vector3(BitConverter.ToSingle(payload, 4), BitConverter.ToSingle(payload, 8), BitConverter.ToSingle(payload, 12));
            if (token == 0 || !Finite(position.x) || !Finite(position.y) || !Finite(position.z))
                throw new InvalidDataException("Invalid chess arrival position.");
            return token;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) < 100000f;
    }
}
