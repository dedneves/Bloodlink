using System;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class EncounterRecoveryState
    {
        public string Scene;
        public Vector3 Position;
        public bool Teleport;
        public uint[] DoorKeys = Array.Empty<uint>();
    }
    internal static class EncounterRecoveryCodec
    {
        internal static byte[] Encode(EncounterRecoveryState state)
        {
            Validate(state);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(state.Scene); writer.Write(state.Position.x); writer.Write(state.Position.y); writer.Write(state.Position.z);
                writer.Write(state.Teleport); writer.Write((byte)state.DoorKeys.Length);
                foreach (var key in state.DoorKeys) writer.Write(key);
                return stream.ToArray();
            }
        }
        internal static EncounterRecoveryState Decode(byte[] payload)
        {
            if (payload == null || payload.Length > 700) throw new InvalidDataException("Invalid recovery packet length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var state = new EncounterRecoveryState { Scene = reader.ReadString(),
                    Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), Teleport = reader.ReadBoolean() };
                var count = reader.ReadByte();
                if (count > 32 || stream.Length - stream.Position != count * 4) throw new InvalidDataException("Invalid recovery doors.");
                state.DoorKeys = new uint[count];
                for (var i = 0; i < count; i++) state.DoorKeys[i] = reader.ReadUInt32();
                Validate(state); return state;
            }
        }
        private static void Validate(EncounterRecoveryState state)
        {
            if (state == null || string.IsNullOrWhiteSpace(state.Scene) || state.Scene.Length > 128 || state.DoorKeys == null ||
                state.DoorKeys.Length > 32 || float.IsNaN(state.Position.sqrMagnitude) || float.IsInfinity(state.Position.sqrMagnitude) ||
                state.Position.sqrMagnitude > 1e10f) throw new InvalidDataException("Invalid recovery state.");
            foreach (var key in state.DoorKeys) if (key == 0) throw new InvalidDataException("Invalid recovery door identity.");
        }
    }
}
