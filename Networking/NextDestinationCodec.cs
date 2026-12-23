using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Host-authoritative "next level" destination for the gameplay HUD. The
    // host resolves the effective progression route (FinalRank target, secret
    // exits, level defaults) and publishes it so clients never display a
    // destination computed from their own local FinalRank/StockMapInfo.
    internal static class NextDestinationCodec
    {
        private const int MaxSceneBytes = 128;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static byte[] Encode(string scene)
        {
            if (string.IsNullOrWhiteSpace(scene)) throw new ArgumentException("Destination scene is required.", nameof(scene));
            var bytes = Utf8.GetBytes(scene);
            if (bytes.Length == 0 || bytes.Length > MaxSceneBytes) throw new ArgumentOutOfRangeException(nameof(scene));
            using (var stream = new MemoryStream(1 + bytes.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)bytes.Length);
                writer.Write(bytes);
                return stream.ToArray();
            }
        }
        internal static string Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 2 || payload.Length > MaxSceneBytes + 1 || payload[0] != payload.Length - 1)
                throw new InvalidDataException("Invalid next-destination payload.");
            string scene;
            try { scene = Utf8.GetString(payload, 1, payload.Length - 1); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid next-destination encoding.", error); }
            foreach (var character in scene) if (char.IsControl(character)) throw new InvalidDataException("Next-destination contains control characters.");
            return scene;
        }
    }
}
