using System;
using System.Collections.Generic;
using HarmonyLib;
using Randomness;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Host-authoritative relay for native callbacks that a client never reaches
    // by itself (static atlas reading; not validated in a running session):
    //  - MovingPlatform.onReachPoint runs inside MovingPlatform.FixedUpdate, which
    //    clients skip for host-owned platforms. 8-1 "10 - Stretch Room" Wall
    //    Left/Right enable DoorsOpenable (the room's OpenZones) and disable the
    //    continuous Screenshaker; 8-1 portal movers (2B Quad (2), 18 Quad (1),
    //    19 Portal) and 8-3 "5 - Upside-Down Center" Exits retire quads/shakers.
    //  - Guttertank.onFirstPunch / Geryon.onPhaseChange run from enemy AI that is
    //    disabled on replicas (Animator.fireEvents off): 8-2 "2 - Reception"
    //    mirror break enables "( 2 -> 7 ) Behind Mirror"; 8-4 RotationStarter
    //    enables the Spin on ScrollingPieces.
    //  - RandomSetActive rolls UnityEngine.Random on every peer: 8-3 "False
    //    Starts" enables one of 0-2 / 0-4 / 1-1 / 5-3.
    //  - SharedHookEvents executes hook point events on the host only: 8-2
    //    "8 - Upside-Down Hall" slingshot enables GravityVolume (Upper/Lower) and
    //    GravityVolumesTimer; 8-4 Providence slingshots retire themselves.
    // The host executes natively and publishes the slot; clients replay the same
    // authored UltrakillEvent under the native-mechanism apply scope.
    internal static class NativeEventRelay
    {
        private sealed class Pending { internal NativeEventRelayState State; internal float ExpiresAt; }
        private static readonly Dictionary<string, NativeEventRelayState> latched = new Dictionary<string, NativeEventRelayState>(StringComparer.Ordinal);
        private static readonly Dictionary<string, uint> applied = new Dictionary<string, uint>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Pending> pending = new Dictionary<string, Pending>(StringComparer.Ordinal);
        private static readonly List<string> pendingKeys = new List<string>();
        private static uint revision;
        private static int sceneHandle = -1, applyDepth, pendingCursor;
        private static float nextError;
        internal static bool IsApplying => applyDepth > 0;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        internal static bool HostActive { get { var p = Plugin; return p != null && p.IsHost && p.IsConnected; } }
        private static bool ClientActive { get { var p = Plugin; return p != null && !p.IsHost && p.IsConnected; } }
        private static bool Ready => Plugin != null && Plugin.IsConnected && Plugin.Network.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        internal static string Diagnostics => "native events: latched=" + latched.Count + ", pending=" + pending.Count + ", applied=" + applied.Count;

        internal static void Reset()
        {
            latched.Clear(); applied.Clear(); pending.Clear(); pendingKeys.Clear();
            revision = 0; sceneHandle = -1; applyDepth = 0; pendingCursor = 0;
        }
        private static void CheckScene()
        {
            int current = SceneManager.GetActiveScene().handle;
            if (current == sceneHandle) return;
            latched.Clear(); applied.Clear(); pending.Clear(); sceneHandle = current;
        }
        // A client respawn restores checkpoint room copies. Forget which relayed
        // revisions ran so the resync that follows replays the host's state.
        internal static void OnRoomsReset(List<string> roomPaths)
        {
            foreach (var key in new List<string>(applied.Keys))
            {
                // kind|index|path[|hook revision]
                int start = key.IndexOf('|'); if (start >= 0) start = key.IndexOf('|', start + 1);
                if (start >= 0 && NativeEventRelayPolicy.IsUnderAny(key, start + 1, roomPaths)) applied.Remove(key);
            }
        }

        private static bool Eligible(Component c) => c != null && c.gameObject.scene == SceneManager.GetActiveScene() &&
            SceneObjectIdentity.HasPrimedIdentity(c.transform) && !SceneObjectIdentity.IsCheckpointBackup(c.transform);
        private static string Key(NativeEventKind kind, string path, byte index) => (byte)kind + "|" + index + "|" + path;
        private static bool HasContent(UltrakillEvent e) => e != null &&
            ((e.toActivateObjects != null && e.toActivateObjects.Length > 0) || (e.toDisActivateObjects != null && e.toDisActivateObjects.Length > 0) ||
             (e.onActivate != null && e.onActivate.GetPersistentEventCount() > 0));

        // ---- Host ----
        internal static void HostPlatformReached(MovingPlatform platform, int point)
        {
            if (!HostActive || platform == null || platform.onReachPoint == null || point < 0 || point >= platform.onReachPoint.Length ||
                point > byte.MaxValue || !HasContent(platform.onReachPoint[point])) return;
            // Unowned platforms keep native simulation on every peer, which
            // already invokes the reach callback locally.
            if (!Plugin.NativeMechanisms.OwnsPlatform(platform)) return;
            Publish(platform, NativeEventKind.PlatformReach, (byte)point, 0);
        }
        internal static void HostGuttertankFirstPunch(Guttertank tank)
        {
            if (HostActive && tank != null && HasContent(tank.onFirstPunch)) Publish(tank, NativeEventKind.GuttertankFirstPunch, 0, 0);
        }
        internal static void HostGeryonPhaseChange(Geryon geryon)
        {
            if (HostActive && geryon != null && HasContent(geryon.onPhaseChange)) Publish(geryon, NativeEventKind.GeryonPhaseChange, 0, 0);
        }
        internal static void HostRandomized(RandomSetActive randomizer)
        {
            if (!HostActive || randomizer == null || randomizer.entries == null || !NativeEventRelayPolicy.CanRelaySelection(randomizer.entries.Length)) return;
            var active = new bool[randomizer.entries.Length];
            for (int i = 0; i < active.Length; i++)
            {
                var target = randomizer.entries[i] != null ? randomizer.entries[i].targetObject : null;
                active[i] = target != null && target.activeSelf;
            }
            Publish(randomizer, NativeEventKind.RandomSelection, 0, NativeEventRelayPolicy.SelectionMask(active));
        }
        // Live only: their SetActive results reach late joiners through the
        // scene baseline, and replaying a slingshot on join would restart its
        // timed gravity sequence.
        internal static void HostHookEvent(HookPoint point, NativeHookAction action)
        {
            if (HostActive && point != null) Publish(point, NativeEventKind.HookEvent, (byte)action, 0, false);
        }
        private static void Publish(Component source, NativeEventKind kind, byte slot, uint mask, bool latch = true)
        {
            if (CheckpointIdentityHold.Active && source != null && !SceneObjectIdentity.HasPrimedIdentity(source.transform))
            {
                CheckpointIdentityHold.Defer(() => { if (source != null) Publish(source, kind, slot, mask, latch); });
                return;
            }
            if (!Eligible(source) || !string.IsNullOrEmpty(SceneHelper.PendingScene)) return;
            CheckScene();
            if (!SceneObjectIdentity.TryBuild(source, out var scene, out var path, out var index)) return;
            unchecked { if (++revision == 0) revision = 1; }
            var state = new NativeEventRelayState { Scene = scene, Path = path, Kind = kind, Index = index, Slot = slot, Mask = mask, Revision = revision };
            byte[] payload;
            try { payload = NativeEventRelayCodec.Encode(state); }
            catch (System.IO.InvalidDataException error) { Warn("Bloodlink skipped invalid native event " + kind + " " + path + ": " + error.Message); return; }
            // Late joins and checkpoint resyncs receive the latest slot per source.
            if (latch) latched[Key(kind, path, index)] = state;
            Plugin.Network.BroadcastReliable(MessageType.NativeEventRelay, payload);
        }
        internal static void SendCurrent(uint player)
        {
            if (!HostActive) return;
            CheckScene();
            foreach (var state in latched.Values)
            {
                state.Initial = true;
                try { Plugin.Network.SendToPlayer(player, MessageType.NativeEventRelay, NativeEventRelayCodec.Encode(state)); }
                catch (System.IO.InvalidDataException error) { Warn("Bloodlink skipped invalid native event baseline " + state.Path + ": " + error.Message); }
                finally { state.Initial = false; }
            }
        }

        // ---- Client ----
        internal static bool BeforeRandomize(RandomSetActive randomizer)
        {
            // The host's pick arrives as a RandomSelection; a local roll would
            // enable a different room on this peer.
            if (!ClientActive || randomizer == null || randomizer.entries == null ||
                !NativeEventRelayPolicy.CanRelaySelection(randomizer.entries.Length) || !Eligible(randomizer)) return true;
            return false;
        }
        internal static void Receive(uint sender, byte[] payload)
        {
            var p = Plugin;
            if (p == null || !p.IsConnected || p.IsHost || sender != 1) return;
            var state = NativeEventRelayCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene)) return;
            CheckScene();
            var key = Key(state.Kind, state.Path, state.Index);
            // Hook events are discrete callbacks: hook/unhook/reach of one point
            // must not be collapsed onto a single pending or applied slot.
            if (state.Kind == NativeEventKind.HookEvent) key += "|" + state.Revision;
            if (!NativeEventRelayPolicy.ShouldReplay(applied.TryGetValue(key, out var done), done, state.Revision)) return;
            if (pending.TryGetValue(key, out var waiting) && unchecked((int)(state.Revision - waiting.State.Revision)) <= 0) return;
            if (Ready && TryApply(key, state)) { pending.Remove(key); return; }
            if (pending.Count < 1024 || pending.ContainsKey(key))
                pending[key] = new Pending { State = state, ExpiresAt = Time.unscaledTime + 30f };
        }
        internal static void Update()
        {
            if (pending.Count == 0 || !ClientActive || !Ready) return;
            CheckScene();
            pendingKeys.Clear(); pendingKeys.AddRange(pending.Keys);
            float now = Time.unscaledTime; int total = pendingKeys.Count, budget = Math.Min(32, total);
            // Rotate so an unresolved identity cannot starve later callbacks.
            for (int i = 0; i < budget; i++)
            {
                var key = pendingKeys[(pendingCursor + i) % total];
                if (!pending.TryGetValue(key, out var entry)) continue;
                if (now >= entry.ExpiresAt || TryApply(key, entry.State)) pending.Remove(key);
            }
            pendingCursor = (pendingCursor + budget) % total;
        }
        private static bool TryApply(string key, NativeEventRelayState state)
        {
            try
            {
                if (!Apply(state)) return false;
            }
            catch (Exception error)
            {
                // Partial native side effects must never be replayed.
                Warn("Bloodlink native event failed: " + state.Kind + " " + state.Path + ": " + error.Message);
            }
            applied[key] = state.Revision;
            return true;
        }
        private static bool Apply(NativeEventRelayState state)
        {
            switch (state.Kind)
            {
                case NativeEventKind.PlatformReach:
                {
                    var platform = SceneObjectIdentity.Resolve<MovingPlatform>(state.Scene, state.Path, state.Index);
                    if (platform == null) return false;
                    if (!Plugin.NativeMechanisms.OwnsPlatform(platform) || platform.onReachPoint == null || state.Slot >= platform.onReachPoint.Length) return true;
                    Replay(platform.onReachPoint[state.Slot]);
                    return true;
                }
                case NativeEventKind.GuttertankFirstPunch:
                {
                    var tank = SceneObjectIdentity.Resolve<Guttertank>(state.Scene, state.Path, state.Index);
                    if (tank == null) return false;
                    // Native latch: a locally executed punch already ran it.
                    if (!tank.firstPunch) return true;
                    tank.firstPunch = false;
                    Replay(tank.onFirstPunch);
                    return true;
                }
                case NativeEventKind.GeryonPhaseChange:
                {
                    var geryon = SceneObjectIdentity.Resolve<Geryon>(state.Scene, state.Path, state.Index);
                    if (geryon == null) return false;
                    if (geryon.secondPhase) return true;
                    geryon.secondPhase = true;
                    Replay(geryon.onPhaseChange);
                    return true;
                }
                case NativeEventKind.HookEvent:
                {
                    var point = SceneObjectIdentity.Resolve<HookPoint>(state.Scene, state.Path, state.Index);
                    if (point == null) return false;
                    switch ((NativeHookAction)state.Slot)
                    {
                        case NativeHookAction.Hooked: Replay(point.onHook); break;
                        case NativeHookAction.Unhooked: Replay(point.onUnhook); break;
                        case NativeHookAction.ReachReverted: Replay(point.onReach, true); break;
                        default: Replay(point.onReach); break;
                    }
                    return true;
                }
                case NativeEventKind.RandomSelection:
                {
                    var randomizer = SceneObjectIdentity.Resolve<RandomSetActive>(state.Scene, state.Path, state.Index);
                    if (randomizer == null || randomizer.entries == null) return false;
                    if (!NativeEventRelayPolicy.CanRelaySelection(randomizer.entries.Length)) return true;
                    applyDepth++;
                    try
                    {
                        // Deactivate first, as RandomSetActive.RandomizeWithCount does.
                        for (int pass = 0; pass < 2; pass++)
                            for (int i = 0; i < randomizer.entries.Length; i++)
                            {
                                var target = randomizer.entries[i] != null ? randomizer.entries[i].targetObject : null;
                                bool active = NativeEventRelayPolicy.SelectionActive(state.Mask, i);
                                if (target == null || active != (pass == 1) || target.activeSelf == active) continue;
                                target.SetActive(active);
                                Plugin.AcknowledgeNativeObject(target);
                            }
                    }
                    finally { applyDepth--; }
                    return true;
                }
            }
            return true;
        }
        private static void Replay(UltrakillEvent evt, bool revert = false)
        {
            applyDepth++;
            try { Plugin.NativeMechanisms.ReplayAuthoritative(evt, revert); }
            finally { applyDepth--; }
        }
        private static void Warn(string message)
        {
            if (Time.unscaledTime < nextError) return;
            nextError = Time.unscaledTime + 5f;
            Debug.LogWarning(message);
        }
    }

    internal struct PlatformReachProbe { internal bool Armed; internal int Point; internal Vector3 Target; }

    // Host side: detect the onReachPoint invocation without changing native
    // motion. Clients skip MovingPlatform.FixedUpdate for owned platforms.
    [HarmonyPatch(typeof(MovingPlatform), "FixedUpdate")]
    internal static class PlatformReachRelayPatch
    {
        private static void Prefix(MovingPlatform __instance, out PlatformReachProbe __state)
        {
            __state = default;
            if (!__instance.moving || __instance.onReachPoint == null || __instance.onReachPoint.Length == 0 || !NativeEventRelay.HostActive) return;
            __state = new PlatformReachProbe { Armed = true, Point = __instance.currentPoint, Target = __instance.targetPosition };
        }
        private static void Postfix(MovingPlatform __instance, PlatformReachProbe __state)
        {
            if (!__state.Armed || !NativeEventRelayPolicy.PlatformReached(true, __instance.moving, __instance.targetPosition != __state.Target)) return;
            NativeEventRelay.HostPlatformReached(__instance, __state.Point);
        }
    }

    [HarmonyPatch(typeof(Guttertank), "PunchActive")]
    internal static class GuttertankFirstPunchRelayPatch
    {
        private static void Prefix(Guttertank __instance, out bool __state) => __state = __instance.firstPunch;
        private static void Postfix(Guttertank __instance, bool __state)
        { if (__state && !__instance.firstPunch) NativeEventRelay.HostGuttertankFirstPunch(__instance); }
    }

    // Dying before its first Update: the native Death stops a punch it never had.
    [HarmonyPatch(typeof(Guttertank), "PunchStop")]
    internal static class GuttertankUnstartedPatch
    { private static bool Prefix(Guttertank __instance) => __instance.sc != null; }

    [HarmonyPatch(typeof(Geryon), "Update")]
    internal static class GeryonPhaseRelayPatch
    {
        private static void Prefix(Geryon __instance, out bool __state) => __state = __instance.secondPhase;
        private static void Postfix(Geryon __instance, bool __state)
        { if (!__state && __instance.secondPhase) NativeEventRelay.HostGeryonPhaseChange(__instance); }
    }

    [HarmonyPatch(typeof(RandomSetActive), nameof(RandomSetActive.RandomizeWithCount), new[] { typeof(int) })]
    internal static class RandomSelectionRelayPatch
    {
        private static bool Prefix(RandomSetActive __instance) => NativeEventRelay.BeforeRandomize(__instance);
        // HostRandomized is a no-op on clients, whose prefix skipped the roll.
        private static void Postfix(RandomSetActive __instance) => NativeEventRelay.HostRandomized(__instance);
    }
}
