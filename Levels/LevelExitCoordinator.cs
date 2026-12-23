using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Clients identify an exit, never choose an arbitrary destination scene. The
    // host validates the authored trigger and starts the same native exit for all.
    internal static class LevelExitCoordinator
    {
        private static bool applying;
        private static LevelExitEvent committed;
        private static LevelExitEvent pending;
        private static LevelExitEvent held; // confirmed exit this peer cannot run yet
        private static float retryAt, pendingSince, heldSince, committedAt;
        private static bool continuePending, advanceTried, heldReported;
        private static FinalPit activePit;
        private static bool lastPit; // nothing comes after activePit
        private static string refused;
        internal static bool IsExiting => committed != null || pending != null;
        internal static bool HasCommittedExit => committed != null;

        internal static void Reset()
        {
            committed = pending = held = null; activePit = null;
            continuePending = applying = advanceTried = heldReported = lastPit = false;
            retryAt = heldSince = committedAt = 0f; refused = null;
        }

        internal static bool Enter(FinalPit pit, Collider other)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (applying || plugin == null || !plugin.IsConnected) return true;
            var player = MonoSingleton<NewMovement>.Instance;
            if (pit == null || other == null || player == null || other.gameObject != player.gameObject || player.dead) return true;
            // Fake pits belong to scripted traversal, not level completion.
            if (pit.fakeEnd) return true;
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(pit, out scene, out path, out index) || index != 0 || path.Length > 3000)
            {
                // Without a shared name the place identifies it. Ignoring the
                // contact would leave this player falling with no way on.
                scene = pit.gameObject.scene.name; path = pit.secondPit ? "exit/second" : "exit/first";
                plugin.LogLevelTransition("This level exit has no shared name; using its place.");
            }
            if (!LevelExitPolicy.CanReplace(committed?.Scene, committed?.Path, activePit != null && activePit.secondPit,
                scene, path, pit.secondPit)) return false;
            pendingSince = Time.unscaledTime;
            pending = new LevelExitEvent { Action = LevelExitAction.EnterRequest, Scene = scene, Path = path, Position = player.transform.position };
            if (plugin.IsHost) Commit(pit, pending, plugin);
            else SendPending(plugin);
            return false;
        }

        internal static void Update(BloodlinkPlugin plugin)
        {
            if (plugin == null || !plugin.IsConnected) return;
            if (held != null) TryCommit(held, plugin);
            if (LevelExitPolicy.MustAdvance(plugin.IsHost, committed != null && activePit != null, activePit != null && activePit.secondPit,
                advanceTried, Time.unscaledTime - committedAt)) Advance(plugin);
            if (committed != null && activePit != null && Time.unscaledTime >= resultsDeadline)
            {
                // The native trigger can be entered before Start, or the party
                // can reach an exit while this peer is spectating. Neither case
                // may leave the party falling forever without a result screen.
                EnsureLocalResults(activePit, plugin);
            }
            if (plugin.IsHost || Time.unscaledTime < retryAt) return;
            if (pending != null && Time.unscaledTime - pendingSince > 15f)
            {
                pending = null;
                plugin.SetLevelTransitionStatus("The host did not confirm this exit. Leave the trigger and try again.");
                return;
            }
            if (pending != null) SendPending(plugin);
            else if (continuePending && committed != null) SendContinue(plugin);
        }

        private static void SendPending(BloodlinkPlugin plugin)
        {
            retryAt = Time.unscaledTime + 1f;
            plugin.Network.SendToHost(MessageType.LevelExit, LevelExitCodec.Encode(pending));
        }

        internal static bool Continue()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) return true;
            if (committed != null)
            {
                continuePending = true;
                SendContinue(plugin);
            }
            return false;
        }

        private static void SendContinue(BloodlinkPlugin plugin)
        {
            retryAt = Time.unscaledTime + 1f;
            plugin.Network.SendToHost(MessageType.LevelExit, LevelExitCodec.Encode(new LevelExitEvent {
                Action = LevelExitAction.ContinueRequest, Scene = committed.Scene, Path = committed.Path, Position = committed.Position }));
        }

        internal static void Receive(uint sender, byte[] payload, BloodlinkPlugin plugin)
        {
            var value = LevelExitCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(value.Scene)) return;
            if (!plugin.IsHost)
            {
                if (sender != 1 || value.Action != LevelExitAction.EnterCommit) return;
                held = value; heldSince = 0f; heldReported = false; TryCommit(value, plugin);
                return;
            }
            if (!plugin.Network.Players.ContainsKey(sender) || !plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress) return;
            if (value.Action == LevelExitAction.ContinueRequest)
            {
                if (committed == null || committed.Scene != value.Scene || activePit == null) return;
                // Only the host's native results controller chooses the next map.
                var stats = MonoSingleton<StatsManager>.Instance;
                if (stats == null || stats.fr == null || !stats.infoSent || !stats.fr.complete || !stats.fr.reachedSecondPit || string.IsNullOrWhiteSpace(stats.fr.targetLevelName)) return;
                stats.fr.LevelChange();
                return;
            }
            if (value.Action != LevelExitAction.EnterRequest) return;
            var target = ExitPassage.Find(value.Scene, value.Path, value.Position, true);
            if (committed != null && (target == null || !target.secondPit || activePit == null || activePit.secondPit))
            {
                // Already leaving: whoever asks again missed the answer.
                plugin.Network.SendToPlayer(sender, MessageType.LevelExit, LevelExitCodec.Encode(committed));
                return;
            }
            PlayerSnapshot player; var since = float.PositiveInfinity;
            if (plugin.Network.HasFreshPlayerSnapshot(sender, 1f) && plugin.Network.Players.TryGetValue(sender, out player) &&
                player.Health != 0 && (player.MovementFlags & 4) == 0)
            {
                var fallen = value.Position - player.Position;
                since = LevelExitPolicy.DistanceSinceEntry(fallen.x * fallen.x + fallen.z * fallen.z, fallen.y);
            }
            if (!(since <= 1024f)) { Refuse(sender, "their position or life is not confirmed yet", plugin); return; }
            if (target == null || target.fakeEnd) { Refuse(sender, "no such exit on the host: " + value.Path, plugin); return; }
            // Somebody is standing in it: a pit still switched off here is only late.
            if (!target.isActiveAndEnabled) ExitPassage.Reveal(target, plugin);
            var touches = false;
            foreach (var trigger in target.GetComponents<Collider>())
                if (trigger != null && trigger.enabled && trigger.isTrigger &&
                    LevelExitPolicy.IsReachable(true, true, since,
                        (trigger.ClosestPoint(value.Position) - value.Position).sqrMagnitude)) { touches = true; break; }
            if (touches) Commit(target, value, plugin);
            else Refuse(sender, "not touching the exit trigger: " + value.Path, plugin);
        }

        private static void Refuse(uint sender, string reason, BloodlinkPlugin plugin)
        {
            if (refused == reason) return;
            refused = reason;
            plugin.LogLevelTransition("Exit request of player " + sender + " is waiting: " + reason + ".");
        }

        // Nobody reached the second pit in time: a missed teleporter, or a host who
        // is dead and only watching. The fall has no end without it.
        private static void Advance(BloodlinkPlugin plugin)
        {
            advanceTried = true;
            var second = ExitPassage.Second(activePit);
            if (second == null) return; // EnsureLocalResults closes a single-pit exit.
            ExitPassage.Reveal(second, plugin);
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(second, out scene, out path, out index) || index != 0 || path.Length > 3000)
            { scene = committed.Scene; path = "exit/second"; }
            plugin.LogLevelTransition("Nobody reached the second part of the exit; moving the party there.");
            Commit(second, new LevelExitEvent { Scene = scene, Path = path, Position = ExitPassage.Entry(second) }, plugin);
        }

        // Whoever is still entering the level gets the exit before the pit, the
        // rooms or their own player exist; it waits for them.
        private static void TryCommit(LevelExitEvent value, BloodlinkPlugin plugin)
        {
            if (!SceneObjectIdentity.IsCurrentScene(value.Scene)) { held = null; return; }
            var player = MonoSingleton<NewMovement>.Instance;
            if (!plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress || player == null || player.playerCollider == null) return;
            if (heldSince == 0f) heldSince = Time.unscaledTime;
            var pit = ExitPassage.Find(value.Scene, value.Path, value.Position, LevelExitPolicy.MaySearchByPlace(Time.unscaledTime - heldSince));
            if (pit == null)
            {
                if (heldReported || Time.unscaledTime - heldSince < 2f) return;
                heldReported = true;
                plugin.LogLevelTransition("The party is leaving through an exit this machine does not have: " + value.Path);
                return;
            }
            held = null;
            if (!LevelExitPolicy.CanReplace(committed?.Scene, committed?.Path, activePit != null && activePit.secondPit,
                value.Scene, value.Path, pit.secondPit)) return;
            committed = value; pending = null; activePit = pit; committedAt = Time.unscaledTime;
            plugin.LogLevelTransition("Following the party into the level exit: " + value.Path);
            ApplyLocal(pit, value.Position, plugin);
        }

        internal static void SendCurrent(uint player, BloodlinkPlugin plugin)
        {
            if (plugin.IsHost && committed != null && SceneObjectIdentity.IsCurrentScene(committed.Scene))
                plugin.Network.SendToPlayer(player, MessageType.LevelExit, LevelExitCodec.Encode(committed));
        }

        private static void Commit(FinalPit pit, LevelExitEvent value, BloodlinkPlugin plugin)
        {
            value.Action = LevelExitAction.EnterCommit;
            committed = value; activePit = pit; pending = null; committedAt = Time.unscaledTime; refused = null;
            foreach (var player in plugin.Network.Players.Values) plugin.Network.AllowPlayerReposition(player.PlayerId);
            plugin.Network.BroadcastReliable(MessageType.LevelExit, LevelExitCodec.Encode(value));
            ApplyLocal(pit, value.Position, plugin);
            plugin.LogLevelTransition("Party entered the validated level exit: " + value.Path);
        }

        internal static bool CanRunStay(FinalPit pit, Collider other)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || pit.fakeEnd || (committed != null && activePit == pit)) return true;
            // OnTriggerEnter is not called again while a rejected/timed-out
            // request remains inside the trigger. Retry through the native Stay.
            if (pending == null && Time.unscaledTime >= retryAt)
            {
                retryAt = Time.unscaledTime + .75f;
                Enter(pit, other);
            }
            return committed != null && activePit == pit;
        }

        private static void ApplyLocal(FinalPit pit, Vector3 position, BloodlinkPlugin plugin)
        {
            resultsDeadline = Time.unscaledTime + 6f;
            // The rest of the exit is on from the start, on every machine and with
            // its player dead or not: nobody depends on touching the trigger first.
            ExitPassage.Reveal(pit, plugin);
            var second = ExitPassage.Second(pit);
            lastPit = second == null;
            if (second != null) ExitPassage.Reveal(second, plugin);
            var player = MonoSingleton<NewMovement>.Instance;
            if (player == null || player.playerCollider == null) return;
            ULTRAKILL.Bloodlink.Players.PlatformerSync.LeaveForExit();
            if (player.dead) { EnsureLocalResults(pit, plugin); return; }
            applying = true;
            try
            {
                plugin.PrepareLevelExitPosition();
                // Addressables/room activation may not have executed Start yet.
                if (pit.player != player.gameObject || pit.sm == null) pit.Start();
                // This is an intentional fall into an authored exit, not an arena
                // recovery. A floor search here would return the roof of the pit.
                player.transform.position = position;
                if (player.rb != null) { player.rb.position = position; player.rb.velocity = Vector3.down * 5f; }
                pit.OnTriggerEnter(player.playerCollider);
            }
            finally { applying = false; }
        }

        private static float resultsDeadline;
        private static void EnsureLocalResults(FinalPit pit, BloodlinkPlugin plugin)
        {
            resultsDeadline = Time.unscaledTime + 1f;
            var stats = MonoSingleton<StatsManager>.Instance;
            var player = MonoSingleton<NewMovement>.Instance;
            if (stats == null || stats.fr == null || player == null || pit == null) return;
            if (LevelExitPolicy.ResultsClosed(pit.infoSent, stats.infoSent, lastPit, stats.fr.reachedSecondPit))
            { resultsDeadline = float.PositiveInfinity; return; }
            if (pit.player != player.gameObject || pit.sm == null) pit.Start();
            plugin.PrepareLevelExitPosition();
            if (player.rb != null) player.rb.velocity = Vector3.zero;
            // Finish through the game's own score controller. Dead peers remain
            // dead; reaching the shared exit is not a personal respawn shortcut.
            if (!pit.infoSent) pit.SendInfo();
            if (!stats.infoSent || !lastPit || stats.fr.reachedSecondPit) return;
            stats.fr.finalPitPos = pit.transform.position;
            stats.fr.reachedSecondPit = true;
        }
    }

    [HarmonyPatch(typeof(FinalPit), "OnTriggerEnter")]
    internal static class CooperativeLevelExitPatch
    {
        private static bool Prefix(FinalPit __instance, Collider other) => LevelExitCoordinator.Enter(__instance, other);
    }
    [HarmonyPatch(typeof(FinalPit), "OnTriggerStay")]
    internal static class CooperativeLevelExitStayPatch
    {
        private static bool Prefix(FinalPit __instance, Collider other) => LevelExitCoordinator.CanRunStay(__instance, other);
    }
    [HarmonyPatch(typeof(FinalRank), nameof(FinalRank.LevelChange))]
    internal static class CooperativeContinueLevelPatch
    {
        private static bool Prefix() => LevelExitCoordinator.Continue();
    }
}
