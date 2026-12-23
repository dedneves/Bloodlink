using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum FireEventKind : byte { Stains = 1, Ignite = 2, Douse = 3, Burn = 4 }

    internal struct GasolineSpot { internal Vector3 Position, Normal; }

    // Gasoline is part of the level: it is slippery, it burns whoever stands on
    // it and any player can set light to another player's puddle.
    internal static class FireCodec
    {
        internal const int StainLength = 18, MaximumStains = 60;

        internal static byte[] EncodeStains(List<GasolineSpot> spots, int first, int count)
        {
            if (spots == null || count < 1 || count > MaximumStains || first < 0 || first + count > spots.Count) throw new ArgumentOutOfRangeException(nameof(count));
            using (var stream = new MemoryStream(2 + count * StainLength)) using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)FireEventKind.Stains); writer.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    var spot = spots[first + i];
                    if (!IsValid(spot)) throw new ArgumentOutOfRangeException(nameof(spots), "Gasoline spot is outside supported bounds.");
                    writer.Write(spot.Position.x); writer.Write(spot.Position.y); writer.Write(spot.Position.z);
                    writer.Write(Pack(spot.Normal.x)); writer.Write(Pack(spot.Normal.y)); writer.Write(Pack(spot.Normal.z));
                }
                return stream.ToArray();
            }
        }

        internal static byte[] EncodeIgnite(Vector3Int voxel, int size)
        {
            if (size < 1 || size > 15) throw new ArgumentOutOfRangeException(nameof(size));
            using (var stream = new MemoryStream(14)) using (var writer = new BinaryWriter(stream))
            { writer.Write((byte)FireEventKind.Ignite); writer.Write(voxel.x); writer.Write(voxel.y); writer.Write(voxel.z); writer.Write((byte)size); return stream.ToArray(); }
        }

        internal static byte[] EncodeEnemy(FireEventKind kind, uint enemy, float amount)
        {
            if ((kind != FireEventKind.Douse && kind != FireEventKind.Burn) || enemy == 0 || !IsAmount(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
            using (var stream = new MemoryStream(9)) using (var writer = new BinaryWriter(stream))
            { writer.Write((byte)kind); writer.Write(enemy); writer.Write(amount); return stream.ToArray(); }
        }

        internal static FireEventKind Kind(byte[] payload)
        {
            if (payload == null || payload.Length < 2) throw new InvalidDataException("Empty fire event.");
            return (FireEventKind)payload[0];
        }

        internal static void DecodeStains(byte[] payload, List<GasolineSpot> spots)
        {
            spots.Clear(); int count = payload[1];
            if (count < 1 || count > MaximumStains || payload.Length != 2 + count * StainLength) throw new InvalidDataException("Invalid gasoline length.");
            using (var stream = new MemoryStream(payload, 2, payload.Length - 2, false)) using (var reader = new BinaryReader(stream))
                for (int i = 0; i < count; i++)
                {
                    var spot = new GasolineSpot { Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                        Normal = new Vector3(Unpack(reader.ReadInt16()), Unpack(reader.ReadInt16()), Unpack(reader.ReadInt16())) };
                    if (!IsValid(spot)) throw new InvalidDataException("Invalid gasoline spot.");
                    spots.Add(spot);
                }
        }

        internal static Vector3Int DecodeIgnite(byte[] payload, out int size)
        {
            if (payload.Length != 14) throw new InvalidDataException("Invalid ignition length.");
            size = payload[13];
            if (size < 1 || size > 15) throw new InvalidDataException("Invalid ignition size.");
            return new Vector3Int(BitConverter.ToInt32(payload, 1), BitConverter.ToInt32(payload, 5), BitConverter.ToInt32(payload, 9));
        }

        internal static uint DecodeEnemy(byte[] payload, out float amount)
        {
            if (payload.Length != 9) throw new InvalidDataException("Invalid enemy fire length.");
            uint enemy = BitConverter.ToUInt32(payload, 1); amount = BitConverter.ToSingle(payload, 5);
            if (enemy == 0 || !IsAmount(amount)) throw new InvalidDataException("Invalid enemy fire.");
            return enemy;
        }

        private static short Pack(float value) => (short)Math.Round(Math.Max(-1f, Math.Min(1f, value)) * 32767f);
        private static float Unpack(short value) => value / 32767f;
        private static bool IsAmount(float value) => value > 0f && value <= 100f;
        private static bool IsValid(GasolineSpot spot)
        {
            var p = spot.Position; var n = spot.Normal; float norm = n.x * n.x + n.y * n.y + n.z * n.z;
            return Math.Abs(p.x) <= 100000f && Math.Abs(p.y) <= 100000f && Math.Abs(p.z) <= 100000f && Math.Abs(norm - 1f) <= .02f;
        }
    }
}
