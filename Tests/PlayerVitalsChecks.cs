using System;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;

internal static partial class Program
{
    private static void PlayerVitalsPolicyChecks()
    {
        Assert(PlayerVitalsPolicy.Heal(60, 100, 25) == 85, "blood heals by its own amount");
        Assert(PlayerVitalsPolicy.Heal(90, 100, 999) == 100, "a parry heals up to the ordinary limit");
        Assert(PlayerVitalsPolicy.Heal(40, 65, 999) == 65, "hard damage caps every heal");
        Assert(PlayerVitalsPolicy.Heal(180, 100, 30) == 180, "a heal never lowers a super-charged player");
        Assert(PlayerVitalsPolicy.Heal(70, 65, 5) == 70, "health already above the hard damage limit is kept");
        Assert(PlayerVitalsPolicy.Heal(50, 100, 0) == 50 && PlayerVitalsPolicy.Heal(50, 100, -3) == 50, "an empty heal does nothing");
        Assert(PlayerVitalsPolicy.Ceiling(100, 34.6f) == 65 && PlayerVitalsPolicy.Ceiling(200, 0f) == 200, "limit left by hard damage");
        Assert(PlayerVitalsPolicy.Ceiling(100, 300f) == 0 && PlayerVitalsPolicy.Ceiling(100, float.NaN) == 100, "extreme hard damage stays in range");
        Assert(PlayerVitalsPolicy.Commit(100, 200, 100, false) == 100, "nobody passes the ordinary limit by accident");
        Assert(PlayerVitalsPolicy.Commit(100, 200, 100, true) == 200, "a red soul orb grants 200");
        Assert(PlayerVitalsPolicy.Commit(200, 170, 100, false) == 170, "a super-charged player loses health normally");
        Assert(PlayerVitalsPolicy.Commit(150, 180, 100, false) == 150, "overheal cannot grow without a grant");
        Assert(PlayerVitalsPolicy.Commit(100, 900, 100, true) == 200 && PlayerVitalsPolicy.Commit(50, -4, 100, false) == 0, "committed health stays in 0..200");

        var window = new PlayerHurtWindow();
        Assert(window.TryHit(2, 1f, 30) && window.IsImmune(2, 1.49f) && !window.IsImmune(2, 1.5f), "an ordinary hit protects for half a second");
        Assert(!window.TryHit(2, 1.2f, 90), "a second attack cannot hit inside the window");
        Assert(window.TryHit(3, 1.2f, 30), "the window belongs to one player");
        Assert(window.TryHit(2, 2f, 50) && window.IsImmune(2, 2.79f) && !window.IsImmune(2, 2.81f), "a heavy hit protects for longer");
        Assert(!window.TryHit(0, 9f, 10) && !window.TryHit(2, float.NaN, 10) && !window.TryHit(2, 9f, 0), "invalid hits are refused");
        window.Forget(2); Assert(window.TryHit(2, 2.1f, 10), "a player who left does not leave immunity behind");
        window.Clear(); Assert(!window.IsImmune(3, 1.3f), "a restart clears every window");
    }

    private static void PlayerRewardLedgerChecks()
    {
        var ledger = new PlayerRewardLedger();
        Assert(!ledger.Redeem(2, 1f, 80), "a full heal needs the host's proof");
        Assert(ledger.Grant(2, 1.4f, out var ceiling) && ceiling == 80, "proof that arrives after the request still pays");
        Assert(!ledger.Redeem(2, 1.5f, 100), "one proof pays only once");
        ledger.Clear();
        Assert(!ledger.Grant(2, 2f, out _) && ledger.Redeem(2, 2.3f, 100), "proof that arrives first waits for the request");
        ledger.Clear();
        ledger.Grant(2, 1f, out _);
        Assert(!ledger.Redeem(2, 6.1f, 100), "an unused proof expires");
        ledger.Clear();
        ledger.Redeem(2, 1f, 100);
        Assert(!ledger.Grant(2, 2.6f, out _), "an old request is not paid by a later parry");
        ledger.Clear();
        for (int i = 0; i < 8; i++) ledger.Grant(2, 1f + i * .01f, out _);
        int paid = 0; for (int i = 0; i < 8; i++) if (ledger.Redeem(2, 1.2f, 100)) paid++;
        Assert(paid == 3, "proofs do not pile up without limit");
        ledger.Clear(); ledger.Grant(2, 1f, out _); ledger.Forget(2);
        Assert(!ledger.Redeem(2, 1.1f, 100) && !ledger.Redeem(3, 1.1f, 100), "proofs belong to one connected player");
        Assert(!ledger.Grant(0, 1f, out _) && !ledger.Redeem(0, 1f, 1), "no player, no reward");
    }

    private static void PlayerVitalsRequestCodecChecks()
    {
        foreach (var (action, amount) in new[] { (PlayerVitalsAction.Damage, 200), (PlayerVitalsAction.Heal, 999), (PlayerVitalsAction.Respawn, 1),
            (PlayerVitalsAction.SuperCharge, 1), (PlayerVitalsAction.Reduce, 12) })
        {
            var bytes = PlayerVitalsRequestCodec.Encode(7, 90, action, amount, 65, action == PlayerVitalsAction.Damage);
            var read = PlayerVitalsRequestCodec.Decode(bytes);
            Assert(read.Sequence == 7 && read.SnapshotTick == 90 && read.Action == action && read.Amount == amount && read.Ceiling == 65 &&
                read.GrantsImmunity == (action == PlayerVitalsAction.Damage), "vitals request round-trip: " + action);
            for (int length = 0; length < bytes.Length; length++)
            {
                var cut = new byte[length]; Array.Copy(bytes, cut, length);
                AssertRejected(() => PlayerVitalsRequestCodec.Decode(cut), "truncated vitals request is rejected");
            }
        }
        foreach (var (action, amount, ceiling) in new[] { (PlayerVitalsAction.Damage, 201, 100), (PlayerVitalsAction.Damage, 0, 100), (PlayerVitalsAction.Heal, 1001, 100),
            (PlayerVitalsAction.SuperCharge, 2, 100), (PlayerVitalsAction.Respawn, 100, 100), (PlayerVitalsAction.Heal, 5, 201), (PlayerVitalsAction.Heal, 5, -1), ((PlayerVitalsAction)9, 1, 100) })
            AssertRejected(() => PlayerVitalsRequestCodec.Encode(1, 1, action, amount, ceiling), "out-of-range vitals request is refused: " + action + " " + amount);
        foreach (PlayerVitalsCause cause in Enum.GetValues(typeof(PlayerVitalsCause)))
        {
            Assert(PlayerLifecycleCodec.Decode(PlayerLifecycleCodec.Encode(4, 30, false, 77, cause)).Cause == cause, "vitals commit keeps its cause: " + cause);
            var blast = PlayerLifecycleCodec.Decode(PlayerLifecycleCodec.Encode(4, 30, false, 77, cause, 0xFEDCBA98u));
            Assert(blast.Blast == 0xFEDCBA98u && blast.Cause == cause && blast.Health == 30 && blast.SnapshotTick == 77, "vitals commit names the blast behind it: " + cause);
        }
    }

    private static void PlayerCapsuleChecks()
    {
        var body = PlayerCapsule.At(new Vector3(0, 0, 0), Quaternion.identity, false);
        Assert(Mathf.Abs(body.Distance(new Vector3(0, -2f, 0)) - .5f) < .001f && Mathf.Abs(body.Distance(new Vector3(0, 3f, 0)) - 1f) < .001f, "standing body spans the native collider");
        Assert(body.Distance(new Vector3(0, -1.4f, .3f)) < 0f, "a hit at the feet reaches the body");
        Assert(Mathf.Abs(body.Distance(new Vector3(1.5f, .25f, 0)) - 1f) < .001f, "distance to the side is measured from the skin");
        var slide = PlayerCapsule.At(Vector3.zero, Quaternion.identity, true);
        Assert(slide.Distance(new Vector3(0, 1.4f, 0)) > .4f && body.Distance(new Vector3(0, 1.4f, 0)) < 0f, "sliding ducks under a high attack");
        Assert(body.TouchesSegment(new Vector3(-5, 1.5f, 0), new Vector3(5, 1.5f, 0), 0f), "a shot through the head hits even between two frames");
        Assert(!slide.TouchesSegment(new Vector3(-5, 1.5f, 0), new Vector3(5, 1.5f, 0), 0f), "the same shot passes over a slide");
        Assert(!body.TouchesSegment(new Vector3(-5, 0, 0), new Vector3(-2, 0, 0), 0f) && body.TouchesSegment(new Vector3(-5, 0, 0), new Vector3(-2, 0, 0), 1.6f), "a wide shot reaches further");
        Assert(body.TouchesSegment(new Vector3(.6f, 0, 0), new Vector3(.6f, 0, 0), .2f) && !body.TouchesSegment(new Vector3(.9f, 0, 0), new Vector3(.9f, 0, 0), .2f), "a still projectile is a point test");
        Assert(body.TouchesSegment(new Vector3(.7f, -10, 0), new Vector3(.7f, 10, 0), .25f) && !body.TouchesSegment(new Vector3(.8f, -10, 0), new Vector3(.8f, 10, 0), .25f), "a beam parallel to the body is measured correctly");
        var sideways = PlayerCapsule.At(Vector3.zero, new Quaternion(0, 0, .70710678f, .70710678f), false);
        Assert(sideways.Distance(new Vector3(-1.9f, 0, 0)) < 0f && sideways.Distance(new Vector3(0, 1.9f, 0)) > 1f, "changed gravity turns the body with the player");
        // The quick rejection of a swing may keep a miss, never drop a hit: every
        // ball the exact test accepts, still or swept, passes it.
        var random = new System.Random(4); int hits = 0, rejected = 0;
        float Next(float range) => (float)(random.NextDouble() * 2 - 1) * range;
        for (int i = 0; i < 20000; i++)
        {
            var stance = random.Next(3) == 0 ? slide : random.Next(2) == 0 ? body : sideways;
            var center = new Vector3(Next(3f), Next(3f), Next(3f)); var travel = i % 4 == 0 ? Vector3.zero : new Vector3(Next(4f), Next(4f), Next(4f)); float radius = .1f + (float)random.NextDouble();
            bool exact = stance.TouchesSegment(center - travel, center, radius + .1f);
            bool kept = stance.WithinSweep(new Bounds(center, Vector3.one * (radius * 2f)), travel, PlayerCapsule.Radius + .1f);
            if (exact) { hits++; if (!kept) Assert(false, "the box of a swing dropped a real hit: " + center + " " + travel + " " + radius); }
            if (!kept) rejected++;
        }
        Assert(hits > 2000 && rejected > 2000, "the swing box was tried on hits and on misses: " + hits + ", " + rejected);
        Assert(!body.WithinSweep(new Bounds(new Vector3(40, 0, 0), Vector3.one), new Vector3(3, 0, 0), .6f) && body.WithinSweep(new Bounds(new Vector3(40, 0, 0), Vector3.one), new Vector3(40, 0, 0), .6f),
            "a far swing is dismissed unless it came from here");
    }

    private static void JoinBaselineQueueChecks()
    {
        var queue = new JoinBaselineQueue(); var log = new System.Collections.Generic.List<string>(); var here = new System.Collections.Generic.HashSet<uint> { 2, 3 };
        System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<string, Action>> World(string who)
        { foreach (var part in new[] { "a", "b", "c" }) yield return new System.Collections.Generic.KeyValuePair<string, Action>(part, () => log.Add(who + part)); }
        void Pump(int minimum = 1) => queue.Pump(here.Contains, (name, send) => send(), new ULTRAKILL.Bloodlink.Core.FrameWorkBudget(0, 0, minimum));
        string Log() { var text = string.Join(" ", log); log.Clear(); return text; }

        bool wanted = true;
        queue.Add(2, World("2"), () => wanted, () => log.Add("START2")); Pump();
        Assert(Log() == "2a", "a frame without time left still sends one section");
        queue.Add(2, World("again"), () => wanted, () => log.Add("STARTagain"));
        queue.Add(3, World("3"), () => wanted, () => log.Add("START3"));
        Assert(queue.Count == 2, "a repeated READY does not begin the world again");
        for (int i = 0; i < 3; i++) Pump();
        Assert(Log() == "2b 2c START2", "START follows the last section and is sent once");
        Pump(100);
        Assert(Log() == "3a 3b 3c START3" && queue.Count == 0, "a cheap world leaves in one frame, one player after another");

        queue.Add(2, World("2"), () => wanted, () => log.Add("START2")); queue.Add(3, World("3"), () => true, () => log.Add("START3"));
        Pump(); here.Remove(2); Pump(100); Pump(100);
        Assert(Log() == "2a 3a 3b 3c START3", "a player who left gets no START and does not block the next one");
        here.Add(2); queue.Add(2, World("2"), () => wanted, () => log.Add("START2")); Pump(); wanted = false; Pump(100);
        Assert(Log() == "2a" && queue.Count == 0, "a cancelled join ends without START");
        wanted = true; queue.Add(2, World("old"), () => wanted, () => log.Add("STARTold")); wanted = false; bool second = true;
        queue.Add(2, World("new"), () => second, () => log.Add("STARTnew")); Pump(100);
        Assert(Log() == "newa newb newc STARTnew" && queue.Count == 0, "a new level replaces the abandoned join");
    }

    private static void ScreenAndTrailChecks()
    {
        const float width = 1920, height = 1080;
        Assert(ScreenEdgePolicy.Place(400, 300, 5, width, height, 60, 60, out var x, out var y) && x == 400 && y == 300, "a visible teammate keeps the real position");
        foreach (var (px, py, depth) in new[] { (5000f, 540f, 3f), (-900f, 200f, 3f), (960f, 540f, -2f), (300f, 4000f, 8f), (960f, 540f, 0f), (float.NaN, 0f, 1f) })
        {
            Assert(!ScreenEdgePolicy.Place(px, py, depth, width, height, 60, 60, out x, out y), "an off-screen teammate is an edge marker");
            Assert(x >= 59 && x <= width - 59 && y >= 59 && y <= height - 59, "the edge marker stays readable inside the screen: " + px + "," + py + "," + depth);
        }
        Assert(!ScreenEdgePolicy.Place(1200, 540, -4, width, height, 60, 60, out x, out y) && x < 960, "a teammate behind is mirrored to the correct side");

        float shown = 100, trail = 100;
        NativeHealthTrail.Step(ref shown, ref trail, 40, .016f);
        Assert(shown == 40 && trail > 90 && trail < 100, "damage shows at once and leaves the red trail");
        for (int i = 0; i < 400; i++) NativeHealthTrail.Step(ref shown, ref trail, 40, .016f);
        Assert(trail == 40, "the trail reaches the real value");
        NativeHealthTrail.Step(ref shown, ref trail, 90, .016f);
        Assert(shown > 40 && shown < 60 && trail == shown, "healing fills the bar gradually without a trail");
    }

    private static void AuthoredSceneChangeChecks()
    {
        Assert(AuthoredSceneChange.Matches(SceneChangeAuthority.KindAbrupt, "Endless", 0, "AbruptChangeLevel", "Endless", 0), "the authored shop door is accepted");
        Assert(!AuthoredSceneChange.Matches(SceneChangeAuthority.KindAbrupt, "Level P-1", 0, "AbruptChangeLevel", "Endless", 0), "another scene through the same door is refused");
        Assert(!AuthoredSceneChange.Matches(SceneChangeAuthority.KindNormal, "Endless", 0, "AbruptChangeLevel", "Endless", 0), "the kind of door must match");
        Assert(!AuthoredSceneChange.Matches(SceneChangeAuthority.KindNormal, "", 0, "NormalChangeLevel", "", 0), "an empty destination never matches");
        Assert(AuthoredSceneChange.Matches(SceneChangeAuthority.KindMission, "", 5, "GoToLevel", "", 5) && !AuthoredSceneChange.Matches(SceneChangeAuthority.KindMission, "", 6, "GoToLevel", "", 5), "mission doors compare the number");
        Assert(AuthoredSceneChange.Matches(SceneChangeAuthority.KindSaved, null, 0, "GoToSavedLevel", null, 0) && !AuthoredSceneChange.Matches(99, "Endless", 0, null, "Endless", 0), "saved door and unknown kinds");
    }

    private static void AssertRejected(Action action, string label)
    {
        try { action(); }
        catch (Exception error) when (error is ArgumentException || error is System.IO.InvalidDataException) { Assert(true, label); return; }
        Assert(false, label);
    }
}
