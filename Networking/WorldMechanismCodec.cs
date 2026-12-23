using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public enum WorldMechanismKind : byte { HookPoint = 1, ActivationCheck = 2, Materials = 3, PortalFlipper = 4, Piston = 5 }
    public sealed class WorldMechanismState
    {
        public string Scene, Path;
        public WorldMechanismKind Kind;
        public byte Index;
        public uint Revision;
        public bool Active;
        public float Timer;
        // Piston: 0 at rest, 1 on its way down, 2 on its way back, 3 already down.
        public byte Phase;
    }
    public static class WorldMechanismCodec
    {
        public static byte[] Encode(WorldMechanismState value)
        {
            Validate(value);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write(value.Scene); writer.Write(value.Path); writer.Write((byte)value.Kind); writer.Write(value.Index);
                writer.Write(value.Revision); writer.Write(value.Active); writer.Write(value.Timer); writer.Write(value.Phase);
                if (stream.Length > 4096) throw new InvalidDataException("World mechanism identity too long.");
                return stream.ToArray();
            }
        }
        public static WorldMechanismState Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 14 || bytes.Length > 4096) throw new InvalidDataException("World mechanism size.");
            using (var stream = new MemoryStream(bytes, false)) using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var value = new WorldMechanismState { Scene = reader.ReadString(), Path = reader.ReadString(),
                    Kind = (WorldMechanismKind)reader.ReadByte(), Index = reader.ReadByte(), Revision = reader.ReadUInt32(),
                    Active = reader.ReadBoolean(), Timer = reader.ReadSingle(), Phase = reader.ReadByte() };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing world mechanism data.");
                Validate(value); return value;
            }
        }
        private static void Validate(WorldMechanismState value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.Scene) || value.Scene.Length > 128 ||
                string.IsNullOrWhiteSpace(value.Path) || value.Path.Length > 3072 || value.Revision == 0 ||
                !Enum.IsDefined(typeof(WorldMechanismKind), value.Kind) || float.IsNaN(value.Timer) || float.IsInfinity(value.Timer) ||
                value.Timer < 0 || value.Timer > 3600 || value.Kind != WorldMechanismKind.HookPoint && value.Kind != WorldMechanismKind.Piston && value.Timer != 0 ||
                value.Phase > (value.Kind == WorldMechanismKind.Piston ? 3 : 0))
                throw new InvalidDataException("Invalid world mechanism state.");
        }
    }
}
