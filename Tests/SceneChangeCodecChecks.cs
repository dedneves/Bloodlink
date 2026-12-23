using System;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;

internal static partial class Program
{
    private static void SceneChangeCodecChecks()
    {
        foreach (var kind in new byte[] { SceneChangeCodec.KindAbrupt, SceneChangeCodec.KindNormal, SceneChangeCodec.KindPosition })
        {
            uint player; uint sequence; byte decodedKind; string scene; int mission;
            Assert(SceneChangeCodec.Decode(SceneChangeCodec.Encode(7, 91, kind, "Level 8-4", 0), out player, out sequence, out decodedKind, out scene, out mission) &&
                player == 7 && sequence == 91 && decodedKind == kind && scene == "Level 8-4" && mission == 0,
                "scene change request round-trips scene names (kind " + kind + ")");
        }
        uint p; uint s; byte k; string sc; int m;
        Assert(SceneChangeCodec.Decode(SceneChangeCodec.Encode(2, 55, SceneChangeCodec.KindMission, null, 668), out p, out s, out k, out sc, out m) &&
            p == 2 && s == 55 && k == SceneChangeCodec.KindMission && m == 668 && sc == string.Empty,
            "scene change request round-trips mission numbers without a scene");
        Assert(SceneChangeCodec.Decode(SceneChangeCodec.Encode(2, 56, SceneChangeCodec.KindSaved, null, 0), out p, out s, out k, out sc, out m) &&
            k == SceneChangeCodec.KindSaved, "saved-level requests need no scene or mission payload");
        foreach (var invalid in new byte[][]
        {
            null, new byte[0], new byte[12],
            SceneChangeCodec.Encode(0, 1, SceneChangeCodec.KindAbrupt, "Level 1-1", 0),          // player 0
            SceneChangeCodec.Encode(1, 0, SceneChangeCodec.KindAbrupt, "Level 1-1", 0),          // sequence 0
            SceneChangeCodec.Encode(1, 1, (byte)9, "Level 1-1", 0),                              // unknown kind
            SceneChangeCodec.Encode(1, 1, SceneChangeCodec.KindAbrupt, "X", 0),                  // no space
            SceneChangeCodec.Encode(1, 1, SceneChangeCodec.KindMission, null, 0),                // mission 0
        })
        {
            var rejected = true;
            if (invalid != null)
                rejected = !SceneChangeCodec.Decode(invalid, out p, out s, out k, out sc, out m);
            Assert(rejected, "invalid scene change request is rejected");
        }
        var truncated = new byte[] { 1, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 3, 1, (byte)'A', (byte)'B', (byte)'C' };
        Assert(!SceneChangeCodec.Decode(truncated, out p, out s, out k, out sc, out m), "truncated scene change payload is rejected");
    }

    private static void ReplayTimingChecks()
    {
        float clock = 0f;
        // A recorded pause/slow-motion interval must still be crossed. These
        // timestamps use unscaled time, irrespective of the poses' timescale.
        for (int i = 0; i < 600; i++) clock = ReplayTiming.Advance(clock, 1f / 60f, 1f, 30f);
        Assert(Math.Abs(clock - 10f) < .001f, "ten real seconds cross hitstop and slow motion without applying them twice");
        Assert(Math.Abs(ReplayTiming.Advance(2f, .5f, .25f, 30f) - 2.125f) < .0001f, "viewer speed controls the unscaled timeline");
        Assert(ReplayTiming.Advance(2f, .5f, 0f, 30f) == 2f, "paused viewer does not advance");
        Assert(ReplayTiming.Advance(29f, 10f, 4f, 30f) == 30f, "clock stops at segment end");
        Assert(ReplayTiming.Advance(2f, float.NaN, 1f, 30f) == 2f && ReplayTiming.Advance(2f, 1f, float.PositiveInfinity, 30f) == 2f,
            "invalid elapsed time and speed cannot poison the timeline");
    }
}
