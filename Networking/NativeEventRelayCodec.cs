using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Native callbacks that only the host's simulation can reach: a client's
    // MovingPlatform simulation is suppressed (snapshots drive it), enemy replicas
    // run with AI scripts disabled and Animator.fireEvents off, an unseeded
    // RandomSetActive would pick a different room on every peer, and shared hook
    // point events execute on the host only. Only typed callback slots travel
    // over the wire; no method names or object lists.
    public enum NativeEventKind : byte
    {
        PlatformReach = 1,
        GuttertankFirstPunch = 2,
        GeryonPhaseChange = 3,
        RandomSelection = 4,
        HookEvent = 5
    }

    // HookEvent slots mirror SharedHookEvents actions plus the timed revert.
    public enum NativeHookAction : byte { Hooked = 1, Unhooked = 2, Reached = 3, SwitchPulled = 4, ReachReverted = 5 }

    public sealed class NativeEventRelayState
    {
        public string Scene, Path;
        public NativeEventKind Kind;
        public byte Index, Slot;
        public uint Mask, Revision;
        public bool Initial;
    }

    public static class NativeEventRelayCodec
    {
        public const int MaximumRandomEntries = 32;

        public static byte[] Encode(NativeEventRelayState value)
        {
            Validate(value);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write(value.Scene); writer.Write(value.Path); writer.Write((byte)value.Kind); writer.Write(value.Index);
                writer.Write(value.Slot); writer.Write(value.Mask); writer.Write(value.Revision); writer.Write(value.Initial);
                if (stream.Length > 4096) throw new InvalidDataException("Native event identity too long.");
                return stream.ToArray();
            }
        }

        public static NativeEventRelayState Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 16 || bytes.Length > 4096) throw new InvalidDataException("Native event size.");
            using (var stream = new MemoryStream(bytes, false)) using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var value = new NativeEventRelayState
                {
                    Scene = reader.ReadString(), Path = reader.ReadString(), Kind = (NativeEventKind)reader.ReadByte(), Index = reader.ReadByte(),
                    Slot = reader.ReadByte(), Mask = reader.ReadUInt32(), Revision = reader.ReadUInt32(), Initial = reader.ReadBoolean()
                };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing native event data.");
                Validate(value); return value;
            }
        }

        private static void Validate(NativeEventRelayState value)
        {
            if (value == null || string.IsNullOrWhiteSpace(value.Scene) || value.Scene.Length > 128 ||
                string.IsNullOrWhiteSpace(value.Path) || value.Path.Length > 3072 || value.Revision == 0 ||
                !Enum.IsDefined(typeof(NativeEventKind), value.Kind))
                throw new InvalidDataException("Invalid native event.");
            // Each kind carries exactly the argument its native slot needs.
            if (value.Kind == NativeEventKind.HookEvent ? !Enum.IsDefined(typeof(NativeHookAction), value.Slot) :
                value.Kind != NativeEventKind.PlatformReach && value.Slot != 0) throw new InvalidDataException("Native event slot.");
            if (value.Kind != NativeEventKind.RandomSelection && value.Mask != 0) throw new InvalidDataException("Native event mask.");
        }
    }
}
