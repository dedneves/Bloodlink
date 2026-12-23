using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class SecretMissionLocation
    {
        public const byte HalfUnlock = 1;
        public const byte PrimeMission = 2;
        public string SceneName { get; }
        public string ObjectPath { get; }
        public byte ComponentIndex { get; }
        public ushort MissionNumber { get; }
        public byte Flags { get; }
        public SecretMissionLocation(string sceneName, string objectPath, byte componentIndex, int missionNumber, byte flags)
        {
            SceneName = sceneName;
            ObjectPath = objectPath;
            ComponentIndex = componentIndex;
            // Prime Sanctum pits use mission numbers 666-668; a byte here
            // truncated them (666 -> 154) and the host silently discarded the
            // unlock because Matches compared against the untruncated value.
            MissionNumber = (ushort)missionNumber;
            Flags = flags;
        }
    }
    public sealed class SecretMissionRequest
    {
        public uint Sequence { get; }
        public SecretMissionLocation Location { get; }
        internal SecretMissionRequest(uint sequence, SecretMissionLocation location) { Sequence = sequence; Location = location; }
    }
    public static class SecretMissionCodec
    {
        private const int MaxSceneBytes = 128;
        private const int MaxPathBytes = 3072;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        public static byte[] EncodeRequest(uint sequence, SecretMissionLocation location)
        {
            if (sequence == 0) throw new ArgumentOutOfRangeException(nameof(sequence));
            Validate(location);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(sequence);
                WriteLocation(writer, location);
                return stream.ToArray();
            }
        }
        public static byte[] EncodeUnlock(SecretMissionLocation location)
        {
            Validate(location);
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                WriteLocation(writer, location);
                return stream.ToArray();
            }
        }
        public static SecretMissionRequest DecodeRequest(byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 5) throw new InvalidDataException("Secret mission request is too short.");
                var sequence = reader.ReadUInt32();
                if (sequence == 0) throw new InvalidDataException("Secret mission request sequence is invalid.");
                return new SecretMissionRequest(sequence, ReadLocation(reader, stream));
            }
        }
        public static SecretMissionLocation DecodeUnlock(byte[] payload)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
                return ReadLocation(reader, stream);
        }
        private static void WriteLocation(BinaryWriter writer, SecretMissionLocation location)
        {
            var scene = Utf8.GetBytes(location.SceneName);
            var path = Utf8.GetBytes(location.ObjectPath);
            if (scene.Length > MaxSceneBytes || path.Length > MaxPathBytes)
                throw new ArgumentOutOfRangeException(scene.Length > MaxSceneBytes ? nameof(location.SceneName) : nameof(location.ObjectPath));
            writer.Write(location.ComponentIndex);
            writer.Write(location.MissionNumber);
            writer.Write(location.Flags);
            writer.Write((byte)scene.Length);
            writer.Write((ushort)path.Length);
            writer.Write(scene);
            writer.Write(path);
        }
        private static SecretMissionLocation ReadLocation(BinaryReader reader, MemoryStream stream)
        {
            if (stream.Length - stream.Position < 9) throw new InvalidDataException("Secret mission payload is too short.");
            var componentIndex = reader.ReadByte();
            var missionNumber = reader.ReadUInt16();
            var flags = reader.ReadByte();
            var sceneLength = reader.ReadByte();
            var pathLength = reader.ReadUInt16();
            if (sceneLength == 0 || sceneLength > MaxSceneBytes || pathLength == 0 || pathLength > MaxPathBytes ||
                stream.Length - stream.Position != sceneLength + pathLength)
                throw new InvalidDataException("Invalid secret mission lengths.");
            string scene, path;
            try
            {
                scene = Utf8.GetString(reader.ReadBytes(sceneLength));
                path = Utf8.GetString(reader.ReadBytes(pathLength));
            }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid secret mission encoding.", error); }
            var location = new SecretMissionLocation(scene, path, componentIndex, missionNumber, flags);
            try { Validate(location); }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid secret mission identity.", error); }
            return location;
        }
        private static void Validate(SecretMissionLocation location)
        {
            if (location == null) throw new ArgumentNullException(nameof(location));
            if (string.IsNullOrWhiteSpace(location.SceneName) || location.SceneName.Length > MaxSceneBytes || Utf8.GetByteCount(location.SceneName) > MaxSceneBytes)
                throw new ArgumentException("Secret mission scene name is empty or too long.", nameof(location));
            foreach (var character in location.SceneName)
                if (char.IsControl(character)) throw new ArgumentException("Secret mission scene contains control characters.", nameof(location));
            if (string.IsNullOrEmpty(location.ObjectPath) || location.ObjectPath.Length > MaxPathBytes || Utf8.GetByteCount(location.ObjectPath) > MaxPathBytes)
                throw new ArgumentException("Secret mission path is empty or too long.", nameof(location));
            if (!StableHierarchyPath.IsAddressablePath(location.ObjectPath))
                throw new ArgumentException("Secret mission path must contain stable named segments.", nameof(location));
            if ((location.Flags & ~(SecretMissionLocation.HalfUnlock | SecretMissionLocation.PrimeMission)) != 0)
                throw new ArgumentException("Invalid secret mission flags.", nameof(location));
            if (location.MissionNumber > 4095)
                throw new ArgumentException("Secret mission number is out of range.", nameof(location));
        }
    }
}
