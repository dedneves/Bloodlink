using System;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum LevelExitAction : byte { EnterRequest = 1, EnterCommit = 2, ContinueRequest = 3 }
    internal sealed class LevelExitEvent
    {
        public LevelExitAction Action;
        public string Scene, Path;
        public Vector3 Position;
    }

    internal static class LevelExitCodec
    {
        internal static byte[] Encode(LevelExitEvent value)
        {
            Validate(value);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)value.Action); writer.Write(value.Scene); writer.Write(value.Path);
                writer.Write(value.Position.x); writer.Write(value.Position.y); writer.Write(value.Position.z);
                var bytes = stream.ToArray();
                if (bytes.Length > 4096) throw new InvalidDataException("Exit identity exceeds packet limit.");
                return bytes;
            }
        }
        internal static LevelExitEvent Decode(byte[] payload)
        {
            if (payload == null || payload.Length > 4096) throw new InvalidDataException("Invalid exit packet length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var value = new LevelExitEvent { Action = (LevelExitAction)reader.ReadByte(), Scene = reader.ReadString(),
                    Path = reader.ReadString(), Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()) };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing exit packet data.");
                Validate(value); return value;
            }
        }
        private static void Validate(LevelExitEvent value)
        {
            if (value == null || value.Action < LevelExitAction.EnterRequest || value.Action > LevelExitAction.ContinueRequest ||
                string.IsNullOrWhiteSpace(value.Scene) || value.Scene.Length > 128 || string.IsNullOrWhiteSpace(value.Path) ||
                value.Path.Length > 3072 || float.IsNaN(value.Position.sqrMagnitude) || float.IsInfinity(value.Position.sqrMagnitude) ||
                value.Position.sqrMagnitude > 1e10f) throw new InvalidDataException("Invalid exit state.");
        }
    }
}
