using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class PlayerBloodCodec
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static byte[] Encode(string scene, uint victim, Vector3 position, Vector3 direction)
        {
            var sceneBytes = Utf8.GetBytes(scene ?? "");
            if (sceneBytes.Length == 0 || sceneBytes.Length > 128 || victim == 0 || !Valid(position, 100000f) || !Valid(direction, 2f) || direction.sqrMagnitude < 0.01f)
                throw new InvalidDataException("Invalid player blood effect.");
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)sceneBytes.Length); writer.Write(sceneBytes); writer.Write(victim);
                writer.Write(position.x); writer.Write(position.y); writer.Write(position.z);
                writer.Write(direction.x); writer.Write(direction.y); writer.Write(direction.z);
                return stream.ToArray();
            }
        }
        internal static void Decode(byte[] bytes, out string scene, out uint victim, out Vector3 position, out Vector3 direction)
        {
            if (bytes == null || bytes.Length < 30 || bytes.Length > 157 || bytes[0] == 0 || bytes[0] > 128 || bytes.Length != 29 + bytes[0])
                throw new InvalidDataException("Invalid player blood effect size.");
            using (var stream = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(stream))
            {
                var length = reader.ReadByte();
                try { scene = Utf8.GetString(reader.ReadBytes(length)); }
                catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid blood effect scene.", error); }
                victim = reader.ReadUInt32();
                position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                direction = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                if (victim == 0 || !Valid(position, 100000f) || !Valid(direction, 2f) || direction.sqrMagnitude < 0.01f)
                    throw new InvalidDataException("Invalid player blood effect values.");
            }
        }
        private static bool Valid(Vector3 value, float limit) => Finite(value.x, limit) && Finite(value.y, limit) && Finite(value.z, limit);
        private static bool Finite(float value, float limit) => !float.IsNaN(value) && !float.IsInfinity(value) && Math.Abs(value) <= limit;
    }
}
