using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;

// The protocol checker runs without the game assemblies. SecretMissionCatalog
// only needs the static label helpers; secret ids are handled before these are
// reached, while the stub keeps the catalog compilable in isolation.
public static class GetMissionName
{
    public static string GetSceneName(int mission) => "Level " + mission;
    public static string GetMissionNumberOnly(int mission) => mission.ToString();
    public static string GetMissionNameOnly(int mission) => "MISSION " + mission;
}

internal static partial class Program
{
    private static void SecretMissionChecks()
    {
        var location = new SecretMissionLocation("Level 7-S", "0:Root/0:Pit/0:Cube (1)", 0, 7,
            SecretMissionLocation.HalfUnlock | SecretMissionLocation.PrimeMission);
        var request = SecretMissionCodec.DecodeRequest(SecretMissionCodec.EncodeRequest(9, location));
        Assert(request.Sequence == 9 && request.Location.SceneName == "Level 7-S" &&
            request.Location.ObjectPath == "0:Root/0:Pit/0:Cube (1)" && request.Location.MissionNumber == 7 &&
            request.Location.Flags == (SecretMissionLocation.HalfUnlock | SecretMissionLocation.PrimeMission),
            "secret mission request preserves scene, stable path, mission and flags");
        var unlock = SecretMissionCodec.DecodeUnlock(SecretMissionCodec.EncodeUnlock(location));
        Assert(unlock.SceneName == location.SceneName && unlock.ObjectPath == location.ObjectPath &&
            unlock.ComponentIndex == location.ComponentIndex && unlock.MissionNumber == location.MissionNumber &&
            unlock.Flags == location.Flags, "secret mission unlock round-trips identity");

        // Prime Sanctum pits use mission numbers 666-668. A byte-sized field
        // truncated them (666 -> 154) and the host silently discarded unlocks.
        foreach (var prime in new[] { 666, 667, 668 })
        {
            var primeLocation = new SecretMissionLocation("Level P-" + (prime - 665), "0:Root/0:Pit", 0, prime, SecretMissionLocation.PrimeMission);
            var decoded = SecretMissionCodec.DecodeUnlock(SecretMissionCodec.EncodeUnlock(primeLocation));
            Assert(decoded.MissionNumber == prime, "Prime Sanctum mission " + prime + " survives the wire format untruncated");
        }

        foreach (var bad in new[]
        {
            new SecretMissionLocation("", "0:Root", 0, 0, 0),
            new SecretMissionLocation("Level 0-1", "Root", 0, 0, 0),
            new SecretMissionLocation("Level 0-1", "0:Root", 0, 0, 4),
            new SecretMissionLocation("Level 0-1", "0:Root/", 0, 0, 0),
            new SecretMissionLocation("Level 0-1", "0:Root", 0, 5000, 0)
        })
        {
            var rejected = false;
            try { SecretMissionCodec.EncodeUnlock(bad); } catch (ArgumentException) { rejected = true; }
            Assert(rejected, "invalid secret mission identity is rejected");
        }
        var truncated = false;
        try { SecretMissionCodec.DecodeUnlock(new byte[] { 0, 0, 0, 0, 1 }); } catch (System.IO.InvalidDataException) { truncated = true; }
        Assert(truncated, "truncated secret mission payload is rejected");

        var rules = SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 36, "SECRET"));
        Assert(rules.Mission == 36, "session rules carry secret level 0-S without a host-local rewrite");
        var invalidRules = false;
        try { SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 42, "SECRET")); }
        catch (System.IO.InvalidDataException) { invalidRules = true; }
        Assert(invalidRules, "a mission outside the installed catalog is still rejected");

        foreach (var (mission, scene) in new[] { (SecretMissionCatalog.Sandbox, "uk_construct"), (SecretMissionCatalog.CyberGrind, "Endless") })
        {
            var activityRules = SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, mission, "ACTIVITY"));
            Assert(activityRules.Mission == mission && SecretMissionCatalog.SceneName(activityRules.Mission) == scene,
                "standalone activity survives the lobby wire format and resolves to its native scene");
        }

        var arenaState = CyberGrindStateCodec.Encode(25, 0xE0123456u, 6);
        CyberGrindStateCodec.Decode(arenaState, out int wave, out uint pattern, out int remaining);
        Assert(wave == 25 && pattern == 0xE0123456u && remaining == 6, "Cyber Grind preserves wave, pattern identity and remaining enemies");
        CyberGrindStateCodec.Decode(CyberGrindStateCodec.Encode(1, 1, 0), out _, out _, out remaining);
        Assert(remaining == 0, "Cyber Grind accepts a cleared wave");
        Assert(!WorldEpochPolicy.Accept(MessageType.CyberGrindState, 1, 2),
            "Cyber Grind state from before a scene change cannot affect the new scene");

        var missingPatternIdentity = (byte[])arenaState.Clone();
        Array.Clear(missingPatternIdentity, 4, 4);
        foreach (var badState in new[] { arenaState.Take(11).ToArray(), arenaState.Concat(new byte[1]).ToArray(), missingPatternIdentity })
        {
            bool rejected = false;
            try { CyberGrindStateCodec.Decode(badState, out _, out _, out _); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid Cyber Grind state is rejected before it can change the arena");
        }
    }
}
