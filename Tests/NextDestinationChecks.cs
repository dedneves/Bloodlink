using System;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static void NextDestinationChecks()
    {
        foreach (var scene in new[] { "Level 8-4", "Level P-2", "Level 1-S", "Main Menu", "Level 0-E" })
        {
            var decoded = NextDestinationCodec.Decode(NextDestinationCodec.Encode(scene));
            Assert(decoded == scene, "next-destination scene round-trips (" + scene + ")");
        }
        foreach (var invalid in new byte[][]
        {
            null, new byte[0], new byte[1], new byte[] { 5, (byte)'A' }, new byte[] { 1, 0, 0 },
        })
        {
            var rejected = false;
            try { NextDestinationCodec.Decode(invalid); } catch { rejected = true; }
            Assert(rejected, "invalid next-destination payload is rejected");
        }
        var tooLong = new string('L', 200);
        var overflow = false;
        try { NextDestinationCodec.Encode(tooLong); } catch (ArgumentOutOfRangeException) { overflow = true; }
        Assert(overflow, "next-destination scene names are length bounded");
    }
}
