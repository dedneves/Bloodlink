using System;
using System.IO;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

internal static partial class Program
{
    private static void PlayerBloodChecks()
    {
        var encoded = PlayerBloodCodec.Encode("Level 0-1", 2, new Vector3(1f, 2f, 3f), Vector3.forward);
        PlayerBloodCodec.Decode(encoded, out var scene, out var victim, out var position, out var direction);
        Assert(scene == "Level 0-1" && victim == 2 && position == new Vector3(1f, 2f, 3f) && direction == Vector3.forward,
            "blood effect retains its scene, victim, impact point and direction");
        foreach (var bad in new[] { new byte[0], new byte[29], new byte[158], new byte[30] })
        {
            var rejected = false;
            try { PlayerBloodCodec.Decode(bad, out _, out _, out _, out _); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid blood packets cannot produce effects");
        }
        var badPosition = (byte[])encoded.Clone();
        Array.Copy(BitConverter.GetBytes(float.NaN), 0, badPosition, 1 + badPosition[0] + 4, 4);
        var finite = false;
        try { PlayerBloodCodec.Decode(badPosition, out _, out _, out _, out _); } catch (InvalidDataException) { finite = true; }
        Assert(finite, "non-finite impact positions are rejected");
        var badVictim = (byte[])encoded.Clone();
        Array.Clear(badVictim, 1 + badVictim[0], 4);
        var validVictim = false;
        try { PlayerBloodCodec.Decode(badVictim, out _, out _, out _, out _); } catch (InvalidDataException) { validVictim = true; }
        Assert(validVictim, "blood events require an identified player");
    }
}
