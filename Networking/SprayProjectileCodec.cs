using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum SprayProjectileKind : byte { Nail = 0, HeatedNail = 1, Gasoline = 2, EnemyNail = 3 }

    internal struct SprayProjectile
    {
        internal SprayProjectileKind Kind;
        internal byte Variation;
        internal bool Falls;
        internal Vector3 Position, Velocity;
    }

    // Nails and gasoline are too many and too short-lived to follow one by one.
    // Each is a launch that every viewer flies on its own; a burst shares one
    // packet and the gravity of the room it was fired in.
    internal static class SprayProjectileCodec
    {
        internal const int HeaderLength = 17, RecordLength = 25, MaximumLaunches = 40;
        private const byte FallsBit = 128;

        internal static byte[] Encode(uint owner, Vector3 gravity, List<SprayProjectile> launches, int first, int count)
        {
            if (owner == 0 || !IsGravity(gravity) || launches == null || count < 1 || count > MaximumLaunches || first < 0 || first + count > launches.Count)
                throw new ArgumentOutOfRangeException(nameof(count));
            using (var stream = new MemoryStream(HeaderLength + count * RecordLength)) using (var writer = new BinaryWriter(stream))
            {
                writer.Write(owner); writer.Write((byte)count); Write(writer, gravity);
                for (int i = 0; i < count; i++)
                {
                    var launch = launches[first + i];
                    if (!IsValid(launch)) throw new ArgumentOutOfRangeException(nameof(launches), "Spray projectile is outside supported bounds.");
                    writer.Write((byte)((byte)launch.Kind | launch.Variation << 2 | (launch.Falls ? FallsBit : 0)));
                    Write(writer, launch.Position); Write(writer, launch.Velocity);
                }
                return stream.ToArray();
            }
        }

        internal static void Decode(byte[] payload, out uint owner, out Vector3 gravity, List<SprayProjectile> launches)
        {
            launches.Clear();
            if (payload == null || payload.Length < HeaderLength + RecordLength) throw new InvalidDataException("Invalid spray projectile length.");
            using (var stream = new MemoryStream(payload, false)) using (var reader = new BinaryReader(stream))
            {
                owner = reader.ReadUInt32(); int count = reader.ReadByte(); gravity = Read(reader);
                if (owner == 0 || count < 1 || count > MaximumLaunches || !IsGravity(gravity) || payload.Length != HeaderLength + count * RecordLength)
                    throw new InvalidDataException("Invalid spray projectile header.");
                for (int i = 0; i < count; i++)
                {
                    byte type = reader.ReadByte();
                    var launch = new SprayProjectile { Kind = (SprayProjectileKind)(type & 3), Variation = (byte)(type >> 2 & 7),
                        Falls = (type & FallsBit) != 0, Position = Read(reader), Velocity = Read(reader) };
                    if ((type & 96) != 0 || !IsValid(launch)) throw new InvalidDataException("Invalid spray projectile.");
                    launches.Add(launch);
                }
            }
        }

        private static void Write(BinaryWriter writer, Vector3 value) { writer.Write(value.x); writer.Write(value.y); writer.Write(value.z); }
        private static Vector3 Read(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        private static bool Finite(Vector3 value) => !float.IsNaN(value.x) && !float.IsInfinity(value.x) && !float.IsNaN(value.y) &&
            !float.IsInfinity(value.y) && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        private static float Square(Vector3 value) => value.x * value.x + value.y * value.y + value.z * value.z;
        private static bool IsGravity(Vector3 value) => Finite(value) && Square(value) <= 200f * 200f;
        // An enemy's nail has two looks and no weapon variation of a player.
        internal static bool IsValid(SprayProjectile launch) => launch.Kind <= SprayProjectileKind.EnemyNail &&
            launch.Variation <= (launch.Kind == SprayProjectileKind.EnemyNail ? 1 : 7) &&
            Finite(launch.Position) && Square(launch.Position) <= 1e10f && Finite(launch.Velocity) &&
            Square(launch.Velocity) >= 1f && Square(launch.Velocity) <= 600f * 600f;
    }
}
