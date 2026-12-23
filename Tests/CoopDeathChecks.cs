using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static void CoopDeathChecks()
    {
        Assert(CoopDeathPolicy.MustWaitForCheckpoint(0, true, false, true), "Normal revival waits for the committed checkpoint to resolve");
        Assert(!CoopDeathPolicy.MustWaitForCheckpoint(0, true, false, false), "resolved checkpoint releases the waiting revive");
        Assert(!CoopDeathPolicy.MustWaitForCheckpoint(0, true, true, true), "pending checkpoint never delays an authoritative death");
        Assert(!CoopDeathPolicy.MustWaitForCheckpoint(0, false, false, true), "pending checkpoint never delays ordinary health updates");
        Assert(!CoopDeathPolicy.MustWaitForCheckpoint(2, true, false, true), "Chaos manual revival is independent from pending checkpoint commits");
        ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese = false;
        Assert(ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Text("CHAOS") == "CHAOS", "English mode UI initializes without duplicate localization keys");
        ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese = true;
        Assert(ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Text("CHAOS") == "CAOS", "Chaos mode is localized in Portuguese");
        Assert(ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Text("RESTARTING CHECKPOINT") == "REINICIANDO CHECKPOINT", "checkpoint reset status is localized");
        ULTRAKILL.Bloodlink.UI.BloodlinkLocalization.Portuguese = false;
        var barrier = new PartyRestartBarrier();
        Assert(!barrier.AllReady && barrier.Count == 0 && barrier.ReadyCount == 0 && barrier.Epoch == 0,
            "an unused party restart barrier cannot start a reset");
        barrier.Begin(9, new uint[] { 1, 2, 2, 3 }, 1);
        Assert(barrier.Count == 3 && barrier.ReadyCount == 0 && !barrier.AllReady && barrier.Epoch == 9,
            "a new restart barrier deduplicates roster identities but requires fresh readiness");
        Assert(barrier.Contains(1) && !barrier.Contains(4), "restart barrier only knows the captured roster");
        Assert(!barrier.MarkReady(2, 8) && !barrier.MarkReady(2, 10) && barrier.ReadyCount == 0,
            "old and future reset readiness cannot satisfy the current barrier");
        Assert(!barrier.MarkReady(4, 9) && !barrier.MarkReady(0, 9), "nonparticipants cannot acknowledge a reset");
        Assert(barrier.MarkReady(3, 9) && barrier.MarkReady(1, 9) && !barrier.AllReady,
            "readiness may arrive out of roster order without starting early");
        Assert(!barrier.MarkReady(1, 9) && barrier.ReadyCount == 2,
            "duplicate ready packets do not advance the barrier twice");
        Assert(barrier.MarkReady(2, 9) && barrier.AllReady, "all participants must acknowledge the same reset epoch");
        barrier.Begin(10, new uint[] { 1, 2, 3 }, 1);
        Assert(barrier.ReadyCount == 0 && !barrier.AllReady && !barrier.MarkReady(2, 9),
            "a second reset cannot reuse acknowledgements from the first");
        Assert(barrier.MarkReady(1, 10) && barrier.MarkReady(3, 10), "remaining peers acknowledge reset after a disconnect");
        barrier.Prune(new uint[] { 1, 3, 4 });
        Assert(barrier.Count == 2 && barrier.AllReady && !barrier.Contains(2) && !barrier.Contains(4),
            "pruning disconnected peers removes blockers but never admits new peers into an in-flight reset");
        barrier.Prune(new uint[] { 1 });
        Assert(barrier.Count == 1 && barrier.ReadyCount == 1 && barrier.AllReady,
            "disconnecting an already-ready peer also removes their readiness slot");
        barrier.Prune(Array.Empty<uint>());
        Assert(barrier.Count == 0 && barrier.ReadyCount == 0 && !barrier.AllReady,
            "an emptied restart roster never satisfies the barrier vacuously");
        barrier.Reset();
        Assert(barrier.Epoch == 0 && !barrier.MarkReady(1, 10) && !barrier.AllReady,
            "session cleanup invalidates delayed restart acknowledgements");
        Assert(!CoopDeathPolicy.AllowsManualRespawn(0), "Normal denies manual revival at the policy boundary");
        Assert(CoopDeathPolicy.AllowsManualRespawn(2), "Chaos permits manual revival");
        Assert(CoopDeathPolicy.AllowsManualRespawn(1), "Chess keeps its existing revival behavior");
        Assert(!CoopDeathPolicy.AllowsManualRespawn(-1) && !CoopDeathPolicy.AllowsManualRespawn(3), "unknown modes fail closed");
        for (int count = 1; count <= 4; count++)
        {
            Assert(CoopDeathPolicy.CanTeamWipe(0, count, 0, true, false), "Normal restarts a confirmed wipe for roster " + count);
            Assert(!CoopDeathPolicy.CanTeamWipe(0, count, 1, true, false), "a living participant prevents a team restart");
            Assert(!CoopDeathPolicy.CanTeamWipe(0, count, 0, false, false), "stale snapshots cannot authorize a team restart");
            Assert(!CoopDeathPolicy.CanTeamWipe(0, count, 0, true, true), "an existing transition blocks another reset");
            Assert(!CoopDeathPolicy.CanTeamWipe(2, count, 0, true, false), "Chaos does not impose a normal-mode wipe reset");
        }
        Assert(!CoopDeathPolicy.CanTeamWipe(0, 0, 0, true, false), "an empty room cannot wipe");
        Assert(!CoopDeathPolicy.CanTeamWipe(0, -1, 0, true, false), "an invalid roster cannot wipe");
        Assert(!CoopDeathPolicy.CanTeamWipe(0, 2, -1, true, false), "invalid living counts cannot authorize a wipe");
        foreach (var stage in new[] { PartyRestartStage.Prepare, PartyRestartStage.Ready, PartyRestartStage.Start, PartyRestartStage.Abort })
            foreach (var checkpoint in new[] { "", "FirstRoom:0/Checkpoint:1", "Sala:0/Checkpoint çã:3" })
            {
                byte[] encoded = PartyRestartCodec.Encode(19, stage, "Level P-2", checkpoint);
                var decoded = PartyRestartCodec.Decode(encoded);
                Assert(decoded.Epoch == 19 && decoded.Stage == stage && decoded.Scene == "Level P-2" && decoded.CheckpointPath == checkpoint,
                    "party reset preserves epoch/stage and scene-local checkpoint: " + stage);
                var duplicate = PartyRestartCodec.Decode(encoded);
                Assert(duplicate.Epoch == decoded.Epoch && duplicate.CheckpointPath == decoded.CheckpointPath,
                    "duplicate packets preserve identity for coordinator deduplication");
            }
        var boundary = PartyRestartCodec.Decode(PartyRestartCodec.Encode(uint.MaxValue, PartyRestartStage.Prepare,
            new string('A', 128), new string('B', 4096)));
        Assert(boundary.Scene.Length == 128 && boundary.CheckpointPath.Length == 4096 && boundary.Epoch == uint.MaxValue,
            "party reset supports the exact scene/path byte boundaries and final epoch value");
        var emptyCheckpoint = PartyRestartCodec.Decode(PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level 0-1", null));
        Assert(emptyCheckpoint.CheckpointPath == "", "missing checkpoint encodes the native scene-start reset");

        void Reject(Action action, string reason)
        {
            bool rejected = false;
            try { action(); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, reason);
        }
        Reject(() => PartyRestartCodec.Encode(0, PartyRestartStage.Prepare, "Level 0-1", ""), "zero reset epoch is rejected");
        Reject(() => PartyRestartCodec.Encode(1, (PartyRestartStage)0, "Level 0-1", ""), "zero stage is rejected");
        Reject(() => PartyRestartCodec.Encode(1, (PartyRestartStage)5, "Level 0-1", ""), "unknown stage is rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, " ", ""), "blank scene is rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level\n0-1", ""), "scene control characters are rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level 0-1", "checkpoint\0"), "path control characters are rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, new string('A', 129), ""), "oversized scene is rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level 0-1", new string('B', 4097)), "oversized checkpoint is rejected");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, new string('é', 65), ""), "scene limit is UTF-8 bytes, not character count");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level 0-1", new string('é', 2049)), "checkpoint limit is UTF-8 bytes");
        Reject(() => PartyRestartCodec.Encode(1, PartyRestartStage.Prepare, "Level 0-1", "\ud800"), "invalid UTF-16 cannot be encoded as replacement text");
        Reject(() => PartyRestartCodec.Decode(null), "null reset payload is rejected");
        byte[] good = PartyRestartCodec.Encode(42, PartyRestartStage.Prepare, "Level 8-4", "root:0/checkpoint:1");
        for (int length = 0; length < good.Length; length++)
        {
            int prefixLength = length;
            Reject(() => PartyRestartCodec.Decode(good.Take(prefixLength).ToArray()), "truncated reset payload is rejected at byte " + length);
        }
        Reject(() => PartyRestartCodec.Decode(good.Concat(new byte[] { 0 }).ToArray()), "trailing reset bytes are rejected");
        var badUtf8 = (byte[])good.Clone(); badUtf8[7] = 0xFF;
        Reject(() => PartyRestartCodec.Decode(badUtf8), "malformed UTF-8 scene is rejected");
        var badStage = (byte[])good.Clone(); badStage[4] = 5;
        Reject(() => PartyRestartCodec.Decode(badStage), "unknown wire stage is rejected");
        var zeroEpoch = (byte[])good.Clone(); Array.Clear(zeroEpoch, 0, 4);
        Reject(() => PartyRestartCodec.Decode(zeroEpoch), "zero wire epoch is rejected");
    }
}
