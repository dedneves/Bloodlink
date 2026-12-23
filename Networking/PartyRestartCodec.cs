using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum PartyRestartStage : byte
    {
        Prepare = 1,
        Ready = 2,
        Start = 3,
        Abort = 4
    }

    internal sealed class PartyRestartData
    {
        internal uint Epoch;
        internal PartyRestartStage Stage;
        internal string Scene;
        internal string CheckpointPath;
    }

    internal static class PartyRestartCodec
    {
        internal const int MaximumSceneBytes = 128;
        internal const int MaximumCheckpointBytes = 4096;
        private const int HeaderBytes = 9;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static byte[] Encode(uint epoch, PartyRestartStage stage, string scene, string checkpointPath)
        {
            ValidateIdentity(epoch, stage);
            checkpointPath = checkpointPath ?? string.Empty;
            var sceneBytes = EncodeText(scene, MaximumSceneBytes, false);
            var checkpointBytes = EncodeText(checkpointPath, MaximumCheckpointBytes, true);
            using (var stream = new MemoryStream(HeaderBytes + sceneBytes.Length + checkpointBytes.Length))
            using (var writer = new BinaryWriter(stream, Utf8))
            {
                writer.Write(epoch);
                writer.Write((byte)stage);
                writer.Write((ushort)sceneBytes.Length);
                writer.Write(sceneBytes);
                writer.Write((ushort)checkpointBytes.Length);
                writer.Write(checkpointBytes);
                return stream.ToArray();
            }
        }

        internal static PartyRestartData Decode(byte[] payload)
        {
            if (payload == null || payload.Length < HeaderBytes + 1 ||
                payload.Length > HeaderBytes + MaximumSceneBytes + MaximumCheckpointBytes)
                throw new InvalidDataException("Invalid party restart payload length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream, Utf8))
            {
                var epoch = reader.ReadUInt32();
                var stage = (PartyRestartStage)reader.ReadByte();
                ValidateIdentity(epoch, stage);
                int sceneBytes = reader.ReadUInt16();
                if (sceneBytes == 0 || sceneBytes > MaximumSceneBytes ||
                    stream.Length - stream.Position < sceneBytes + 2)
                    throw new InvalidDataException("Invalid party restart scene length.");
                string scene = DecodeText(reader.ReadBytes(sceneBytes), false);
                int checkpointBytes = reader.ReadUInt16();
                if (checkpointBytes > MaximumCheckpointBytes ||
                    stream.Length - stream.Position != checkpointBytes)
                    throw new InvalidDataException("Invalid party restart checkpoint length.");
                string checkpoint = DecodeText(reader.ReadBytes(checkpointBytes), true);
                return new PartyRestartData { Epoch = epoch, Stage = stage, Scene = scene, CheckpointPath = checkpoint };
            }
        }

        private static void ValidateIdentity(uint epoch, PartyRestartStage stage)
        {
            if (epoch == 0 || stage < PartyRestartStage.Prepare || stage > PartyRestartStage.Abort)
                throw new InvalidDataException("Invalid party restart epoch or stage.");
        }

        private static byte[] EncodeText(string value, int maximumBytes, bool allowEmpty)
        {
            ValidateText(value, allowEmpty);
            byte[] bytes;
            try { bytes = Utf8.GetBytes(value); }
            catch (EncoderFallbackException error) { throw new InvalidDataException("Invalid party restart text encoding.", error); }
            if (bytes.Length > maximumBytes)
                throw new InvalidDataException("Party restart text exceeds its byte limit.");
            return bytes;
        }

        private static string DecodeText(byte[] bytes, bool allowEmpty)
        {
            string value;
            try { value = Utf8.GetString(bytes); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid party restart text encoding.", error); }
            ValidateText(value, allowEmpty);
            return value;
        }

        private static void ValidateText(string value, bool allowEmpty)
        {
            if (value == null || (!allowEmpty && string.IsNullOrWhiteSpace(value)))
                throw new InvalidDataException("Party restart scene is required.");
            foreach (char character in value)
                if (char.IsControl(character)) throw new InvalidDataException("Party restart text contains a control character.");
        }
    }
}
