using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    public enum ItemAction : byte { PickUp = 1, PutDown = 2, Pose = 3, Throw = 4 }
    public sealed class ItemState
    {
        public uint Sequence, Revision, OwnerId, ActorId, TransitionRevision;
        public bool Initial, Kinematic;
        public string Scene, Path, ParentPath, SourcePath;
        public byte ComponentIndex;
        public ItemAction Action;
        public Vector3 Position, Velocity;
        public Vector3 Scale = Vector3.one;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation = Quaternion.identity;
        public Quaternion Rotation = Quaternion.identity;
    }
    public static class ItemStateCodec
    {
        public static byte[] Encode(ItemState state)
        {
            Validate(state);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(state.Sequence); writer.Write(state.Revision); writer.Write(state.OwnerId);
                writer.Write(state.ActorId); writer.Write(state.TransitionRevision);
                writer.Write(state.Initial); writer.Write(state.Kinematic);
                writer.Write((byte)state.Action); writer.Write(state.ComponentIndex);
                WriteString(writer, state.Scene); WriteString(writer, state.Path); WriteString(writer, state.ParentPath); WriteString(writer, state.SourcePath);
                Vector(writer, state.Position); Vector(writer, state.Velocity); Vector(writer, state.Scale);
                writer.Write(state.Rotation.x); writer.Write(state.Rotation.y); writer.Write(state.Rotation.z); writer.Write(state.Rotation.w);
                Vector(writer, state.LocalPosition);
                writer.Write(state.LocalRotation.x); writer.Write(state.LocalRotation.y); writer.Write(state.LocalRotation.z); writer.Write(state.LocalRotation.w);
                return stream.ToArray();
            }
        }
        public static ItemState Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 114 || payload.Length > 16384) throw new InvalidDataException("Invalid item state size.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var state = new ItemState
                {
                    Sequence = reader.ReadUInt32(),
                    Revision = reader.ReadUInt32(),
                    OwnerId = reader.ReadUInt32(),
                    ActorId = reader.ReadUInt32(),
                    TransitionRevision = reader.ReadUInt32(),
                    Initial = reader.ReadBoolean(),
                    Kinematic = reader.ReadBoolean(),
                    Action = (ItemAction)reader.ReadByte(),
                    ComponentIndex = reader.ReadByte(),
                    Scene = ReadString(reader),
                    Path = ReadString(reader),
                    ParentPath = ReadString(reader),
                    SourcePath = ReadString(reader),
                    Position = Vector(reader),
                    Velocity = Vector(reader),
                    Scale = Vector(reader),
                    Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    LocalPosition = Vector(reader),
                    LocalRotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())
                };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing item bytes."); Validate(state); return state;
            }
        }
        private static void Validate(ItemState state)
        {
            if (state == null || string.IsNullOrEmpty(state.Scene) || string.IsNullOrEmpty(state.Path) ||
                state.Sequence == 0 || state.Action < ItemAction.PickUp || state.Action > ItemAction.Throw || !Finite(state.Position.sqrMagnitude) ||
                !Finite(state.LocalPosition.sqrMagnitude) || state.LocalPosition.sqrMagnitude > 1e10f || !ValidRotation(state.LocalRotation) || !Finite(state.Scale.sqrMagnitude) || state.Scale.sqrMagnitude > 10000f || !Finite(state.Velocity.sqrMagnitude) || state.Position.sqrMagnitude > 1e10f || state.Velocity.sqrMagnitude > 1e8f ||
                !ValidRotation(state.Rotation) ||
                state.Initial && (state.Action != ItemAction.Pose || state.Revision == 0) ||
                state.Revision == 0 && state.TransitionRevision != 0 ||
                state.OwnerId != 0 && !string.IsNullOrEmpty(state.ParentPath) ||
                state.Action == ItemAction.PickUp && state.OwnerId == 0 ||
                (state.Action == ItemAction.PutDown || state.Action == ItemAction.Throw) && state.OwnerId != 0 ||
                state.Revision != 0 && (state.Action == ItemAction.Throw || state.TransitionRevision != state.Revision && state.Action != ItemAction.Pose || unchecked((int)(state.TransitionRevision - state.Revision)) > 0))
                throw new InvalidDataException("Invalid item state values.");
        }
        private static bool ValidRotation(Quaternion q)
        {
            float norm = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return Finite(norm) && norm >= .5f && norm <= 1.5f;
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static void WriteString(BinaryWriter writer, string value) { var bytes = Utf8.GetBytes(value ?? ""); if (bytes.Length > 3072) throw new InvalidDataException("Item identity too long."); writer.Write((ushort)bytes.Length); writer.Write(bytes); }
        private static string ReadString(BinaryReader reader) { var size = reader.ReadUInt16(); if (size > 3072) throw new InvalidDataException("Item identity too long."); var bytes = reader.ReadBytes(size); if (bytes.Length != size) throw new EndOfStreamException(); return Utf8.GetString(bytes); }
        private static void Vector(BinaryWriter writer, Vector3 value) { writer.Write(value.x); writer.Write(value.y); writer.Write(value.z); }
        private static Vector3 Vector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
    }
}
