using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using ULTRAKILL.Bloodlink.Enemies;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

internal static partial class Program
{
    private static void ProgressionIntegrityChecks()
    {
        Assert(!EnemyStateOrderPolicy.CanReplayImpact(true, false), "old fatal effects cannot dismantle a newer living boss phase");
        Assert(EnemyStateOrderPolicy.CanReplayImpact(true, true), "late fatal gore can replay on an already dead replica");
        Assert(EnemyStateOrderPolicy.CanReplayImpact(false, false), "nonlethal blood effects survive newer living snapshots");
        var impacts = new EnemyImpactQueue<EnemyDamageState>();
        var fatalImpact = EnemyDamageStateCodec.Decode(EnemyDamageStateCodec.Encode(new EnemyDamageState {
            Scene = "map", NetworkId = 7, Frame = 10, EnemyType = 2, Rotation = Quaternion.identity,
            Dead = true, HealthBefore = 5f, ImpactPayload = new byte[] { 3, 9, 4 } }));
        impacts.Enqueue(fatalImpact);
        Assert(EnemyStateOrderPolicy.IsDead(12, true, true, fatalImpact.Frame, fatalImpact.Dead), "newer death snapshot remains authoritative while fatal impact is pending");
        Assert(impacts.TryDequeue(out var effect) && effect.Frame == 10 && effect.ImpactPayload[1] == 9 && effect.HealthBefore == 5f,
            "fatal impact survives a newer snapshot with pre-hit health and native hit payload intact");
        Assert(!impacts.TryDequeue(out _), "a consumed gore event cannot replay on the next snapshot");
        var backlog = new EnemyImpactQueue<int>();
        for (var i = 0; i < 80; i++) backlog.Enqueue(i);
        var retained = 0; var expected = 16;
        while (backlog.TryDequeue(out var shot)) { Assert(shot == expected++, "unresolved impact backlog retains recent shots in order"); retained++; }
        Assert(retained == EnemyImpactQueue<int>.Capacity, "unresolved gore backlog is bounded per enemy");
        Assert(EnemyStateOrderPolicy.NeedsDeathCompletion(true, true, true, false), "dead identity with a live body still needs native death completion");
        Assert(EnemyStateOrderPolicy.NeedsDeathCompletion(true, false, true, false), "host death commits a living replica");
        Assert(!EnemyStateOrderPolicy.NeedsDeathCompletion(true, true, true, true), "a completed corpse does not replay death callbacks");
        Assert(!EnemyStateOrderPolicy.NeedsDeathCompletion(false, true, true, false), "a living host phase never authorizes killing the body");
        Assert(!EnemyStateOrderPolicy.NeedsDeathCompletion(true, true, false, false), "bodyless completed deaths do not repeat instant kill");
        Assert(LevelSceneReadinessPolicy.MatchesTransition(8, "map", 8, "map"), "matching READY/START belongs to the current load");
        Assert(!LevelSceneReadinessPolicy.MatchesTransition(8, "map", 7, "map"), "a previous same-map READY cannot release the current barrier");
        Assert(!LevelSceneReadinessPolicy.MatchesTransition(8, "map", 8, "other"), "a START from another map cannot authorize play");
        Assert(!LevelSceneReadinessPolicy.MatchesTransition(0, "map", 0, "map"), "an uninitialized barrier cannot accept acknowledgements");
        Assert(EnemyStateOrderPolicy.IsDead(10, false, true, 11, true), "a reliable death overrides an older alive snapshot");
        Assert(!EnemyStateOrderPolicy.IsDead(12, false, true, 11, true), "an old death cannot override a newer host phase");
        Assert(EnemyStateOrderPolicy.IsDead(12, true, true, 11, false), "an old nonlethal hit cannot resurrect a confirmed death");
        Assert(EnemyStateOrderPolicy.IsDead(uint.MaxValue, false, true, 1, true), "enemy death ordering handles frame wrap");
        Assert(!EnemyStateOrderPolicy.IsDead(1, false, true, uint.MaxValue, true), "pre-wrap death cannot override a current phase");

        Assert(!EncounterRecoveryPolicy.CanRecover(true, true, false, false, true), "native end-of-level falling never triggers recovery");
        Assert(!EncounterRecoveryPolicy.CanRecover(true, false, true, false, true), "pending client exit is protected before host confirmation");
        Assert(!EncounterRecoveryPolicy.CanRecover(true, false, false, true, true), "scene transitions cannot reuse old floor anchors");
        Assert(!EncounterRecoveryPolicy.CanRecover(true, false, false, false, false), "suspended scene snapshots cannot trigger recovery");
        Assert(EncounterRecoveryPolicy.CanRecover(true, false, false, false, true), "ordinary play retains fall recovery");
        var minimum = new Vector3(-2, -2, -0.5f); var maximum = new Vector3(2, 4, 0.5f);
        Assert(EncounterRecoveryPolicy.CrossesGate(new Vector3(0, 1, -10), new Vector3(0, 1, 10), minimum, maximum),
            "a player across a closed arena gate is outside");
        Assert(!EncounterRecoveryPolicy.CrossesGate(new Vector3(0, 1, 4), new Vector3(0, 1, 10), minimum, maximum),
            "players already inside are not pulled back to the entrance trigger");
        Assert(!EncounterRecoveryPolicy.CrossesGate(new Vector3(10, 1, -10), new Vector3(10, 1, 10), minimum, maximum),
            "a distant unrelated gate does not authorize teleportation");
        Assert(!EncounterRecoveryPolicy.CrossesGate(new Vector3(0, 20, -10), new Vector3(0, 20, 10), minimum, maximum),
            "passing above a gate is not treated as being trapped behind it");
        Assert(!EncounterRecoveryPolicy.CrossesGate(new Vector3(0, 1, -1000), new Vector3(0, 1, 10), minimum, maximum),
            "encounter recovery does not pull a distant player across the whole map");
        Assert(LevelExitPolicy.CanReplace(null, null, false, "map", "first", false), "first pit can start an exit");
        Assert(LevelExitPolicy.CanReplace("map", "first", false, "map", "second", true), "second pit advances the results sequence");
        Assert(!LevelExitPolicy.CanReplace("map", "first", false, "map", "first", false), "duplicate entrance commits do not replay native exit events");
        Assert(!LevelExitPolicy.CanReplace("map", "second", true, "map", "first", false), "delayed first-pit commit cannot rewind the elevator");
        Assert(!LevelExitPolicy.CanReplace("old", "first", false, "new", "second", true), "exit commits never cross scene boundaries");
        Assert(LevelExitPolicy.IsReachable(true, true, 900f, 0f), "a fast player can enter a nearby authored exit despite snapshot delay");
        Assert(!LevelExitPolicy.IsReachable(true, true, 1025f, 0f), "a client cannot select a remote exit");
        Assert(!LevelExitPolicy.IsReachable(true, true, 0f, 10f), "a client must reach the actual exit trigger");
        Assert(!LevelExitPolicy.IsReachable(false, true, 0f, 0f) && !LevelExitPolicy.IsReachable(true, false, 0f, 0f),
            "stale or dead players cannot finish a level");
        Assert(!LevelExitPolicy.IsReachable(true, true, float.NaN, 0f), "non-finite exit geometry is rejected");
        // 4-4 and 8-1: the second pit never turned on and the party fell forever.
        Assert(!LevelExitPolicy.MustAdvance(true, true, false, false, 2f) && LevelExitPolicy.MustAdvance(true, true, false, false, 5f),
            "a party that misses the second pit is moved there by the host");
        Assert(!LevelExitPolicy.MustAdvance(false, true, false, false, 60f) && !LevelExitPolicy.MustAdvance(true, false, false, false, 60f) &&
            !LevelExitPolicy.MustAdvance(true, true, true, false, 60f) && !LevelExitPolicy.MustAdvance(true, true, false, true, 60f),
            "only the host advances a confirmed first pit, and only once");
        Assert(LevelExitPolicy.IsSamePlace(72.25f, -60f) && !LevelExitPolicy.IsSamePlace(400f, 2f) && !LevelExitPolicy.IsSamePlace(float.NaN, 0f),
            "a pit is found by its place without taking the other pit of the same exit");
        Assert(!LevelExitPolicy.MaySearchByPlace(0f) && LevelExitPolicy.MaySearchByPlace(.5f), "the shared name is tried before the place");
        Assert(LevelExitPolicy.DistanceSinceEntry(4f, 90f) <= 1024f && LevelExitPolicy.DistanceSinceEntry(4f, -90f) > 1024f &&
            LevelExitPolicy.DistanceSinceEntry(1100f, 0f) > 1024f && !(LevelExitPolicy.DistanceSinceEntry(float.NaN, 0f) <= 1024f),
            "a guest who keeps falling while waiting is still accepted, one elsewhere is not");
        Assert(!LevelExitPolicy.ResultsClosed(true, true, true, false) && LevelExitPolicy.ResultsClosed(true, true, true, true) &&
            LevelExitPolicy.ResultsClosed(true, true, false, false) && !LevelExitPolicy.ResultsClosed(true, false, false, false),
            "the results of the last pit always allow the next level");
        Assert(CheckpointSessionState.MustStillRun(true, false) && !CheckpointSessionState.MustStillRun(true, true) &&
            !CheckpointSessionState.MustStillRun(false, false), "a checkpoint that starts out taken still makes its room copies, once");
        foreach (LevelExitAction action in Enum.GetValues(typeof(LevelExitAction)))
        {
            var decoded = LevelExitCodec.Decode(LevelExitCodec.Encode(new LevelExitEvent {
                Action = action, Scene = "map", Path = "0:World/0:Exit", Position = new Vector3(4, -12, 9) }));
            Assert(decoded.Action == action && decoded.Path == "0:World/0:Exit" && decoded.Position.y == -12,
                "exit request/commit/continue packets retain the authored identity");
        }
        var recovery = EncounterRecoveryCodec.Decode(EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
            Scene = "map", Position = new Vector3(1, 2, 3), Teleport = true, DoorKeys = new uint[] { 12, 41 } }));
        Assert(recovery.Teleport && recovery.DoorKeys.Length == 2 && recovery.DoorKeys[1] == 41 && recovery.Position.x == 1,
            "host recovery carries the actual gate identities and verified floor position");
        foreach (var invalid in new[] { new byte[0], new byte[800] })
        {
            var rejected = false;
            try { EncounterRecoveryCodec.Decode(invalid); }
            catch (Exception error) when (error is InvalidDataException || error is EndOfStreamException) { rejected = true; }
            Assert(rejected, "malformed recovery packets cannot become teleports");
        }
        var scopedDeath = EnemyDamageStateCodec.Decode(EnemyDamageStateCodec.Encode(new EnemyDamageState {
            Scene = "Level 1-1", NetworkId = 7, Frame = 3, EnemyType = 2, Rotation = Quaternion.identity, Dead = true }));
        Assert(scopedDeath.Scene == "Level 1-1", "reliable enemy deaths retain the source map so a late packet cannot kill another map's enemy");
        Assert(typeof(global::Enemy).GetMethod("GoLimp", new[] { typeof(bool) }) != null,
            "ragdoll authority targets the actual bool overload instead of an ambiguous Harmony method");
        ProgressionTransportChecks();
    }

    private static void ProgressionTransportChecks()
    {
        var port = SessionLink.FreePort();
        using (var host = new NetworkService())
        using (var client = new NetworkService())
        {
            host.StartHost(port, 2, "ProgressionHost", bindAddress: "127.0.0.1");
            client.StartClient("127.0.0.1", port, "ProgressionClient");
            Action<Func<bool>> until = condition => {
                for (var i = 0; i < 500 && !condition(); i++)
                {
                    host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                    client.Update(0.01f, Vector3.one, Quaternion.identity, Vector3.zero);
                    Thread.Sleep(5);
                }
                Assert(condition(), "progression packet reaches its recipient before deadline");
            };
            until(() => client.IsConnected && host.HasFreshPlayerSnapshot(client.LocalPlayerId, 1f));
            bool entered = false, committed = false, continued = false, recovered = false;
            host.MessageReceived += (sender, type, payload) => {
                if (sender != client.LocalPlayerId || type != MessageType.LevelExit) return;
                var value = LevelExitCodec.Decode(payload);
                if (value.Action == LevelExitAction.EnterRequest)
                {
                    entered = true; value.Action = LevelExitAction.EnterCommit;
                    host.BroadcastReliable(type, LevelExitCodec.Encode(value));
                }
                else if (value.Action == LevelExitAction.ContinueRequest) continued = true;
            };
            client.MessageReceived += (sender, type, payload) => {
                if (sender != 1) return;
                if (type == MessageType.LevelExit) committed = LevelExitCodec.Decode(payload).Action == LevelExitAction.EnterCommit;
                if (type == MessageType.EncounterRecovery) recovered = EncounterRecoveryCodec.Decode(payload).Teleport;
            };
            var request = new LevelExitEvent { Action = LevelExitAction.EnterRequest, Scene = "map", Path = "0:World/0:Exit", Position = Vector3.one };
            Assert(client.SendToHost(MessageType.LevelExit, LevelExitCodec.Encode(request)), "client can request campaign progression");
            until(() => entered && committed);
            request.Action = LevelExitAction.ContinueRequest;
            client.SendToHost(MessageType.LevelExit, LevelExitCodec.Encode(request));
            until(() => continued);
            host.SendToPlayer(client.LocalPlayerId, MessageType.EncounterRecovery, EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
                Scene = "map", Position = Vector3.one, Teleport = true, DoorKeys = new uint[] { 12 } }));
            until(() => recovered);
            client.Stop();
            Assert(!client.SendToHost(MessageType.LevelExit, LevelExitCodec.Encode(request)), "a stopped transport does not falsely acknowledge an exit request");
        }
    }
}
