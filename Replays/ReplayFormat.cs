using System.IO;
namespace ULTRAKILL.Bloodlink.Replays
{
    // File serialization and live transport are distinct versioned contracts.
    // Replay frames are JSON DTOs; the saved network protocol is provenance,
    // not a handshake requirement for offline playback.
    internal static class ReplayFormat
    {
        internal const int Current = 12;
        // First format with the binary, delta-only frame layout.
        internal const int Binary = 10;
        // Format 11: binary tag 11 adds the recorder's extended native HUD
        // block (arm/punch, style feed, freshness). Tag 10 still decodes.
        internal const int ExtendedHud = 11;
        // Format 12: binary tag 12 adds the recorded parent of re-parented
        // objects (detached limbs, gibs, debris) to poses and the colour of
        // sprite/trail visuals. Tags 10 and 11 still decode.
        internal const int Reparenting = 12;
        internal static bool IsBinaryTag(int tag) => tag >= 10 && tag <= 12;
        internal static void Validate(int format, int recordedNetworkProtocol)
        {
            if (format < 2 || format > Current)
                throw new InvalidDataException("Unsupported replay file format " + format + ". This build reads formats 2 through " + Current + ".");
            if (recordedNetworkProtocol < 0 || recordedNetworkProtocol > byte.MaxValue)
                throw new InvalidDataException("Invalid network-protocol metadata in replay file.");
        }
    }
}
