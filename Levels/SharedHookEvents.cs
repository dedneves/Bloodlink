using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class SharedHookEvents
    {
        private static uint sequence;
        private static readonly ReliableEventSequenceTracker sequences = new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter rate = new DamageRequestRateLimiter(24, 32);
        internal static void Reset() { sequence = 0; sequences.Clear(); rate.Clear(); }
        internal static void Forget(uint player) { sequences.Remove(player); rate.Remove(player); }
        // Intercept only the authored event, retaining the user's HookArm motion,
        // particles and personal healing. Reached must never heal the host when
        // a remote participant touches a Providence point.
        internal static void Invoke(UltrakillEvent evt, string name, HookPoint point, byte action)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !WorldMechanismSync.Eligible(point)) { evt?.Invoke(); return; }
            if (plugin.IsHost) { Apply(evt, point, (NativeHookAction)action); return; }
            if (!plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation) return;
            if (!SceneObjectIdentity.TryBuild(point, out var scene, out var path, out var index)) return;
            if (++sequence == 0) sequence = 1;
            plugin.Network.SendToHost(MessageType.HookEventRequest, HookEventCodec.Encode(new HookEventRequest
                { Scene = scene, Path = path, Index = index, Sequence = sequence, Action = action }));
        }
        internal static void Receive(uint sender, byte[] payload)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost || !plugin.IsConnected || !plugin.Network.SceneSnapshotSyncReady ||
                SceneLoadPatch.BlocksSharedWorldSimulation || !SceneLoadPatch.CanDriveMechanisms(sender) ||
                !plugin.Network.HasFreshPlayerSnapshot(sender, 1f)) return;
            var value = HookEventCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(value.Scene) || !plugin.Network.Players.TryGetValue(sender, out var player) ||
                player.Health == 0 || (player.MovementFlags & 4) != 0 || !rate.TryAccept(sender, Time.unscaledTime)) return;
            var point = SceneObjectIdentity.Resolve<HookPoint>(value.Scene, value.Path, value.Index);
            if (!WorldMechanismSync.Eligible(point) || !point.gameObject.activeInHierarchy ||
                (point.transform.position - player.Position).sqrMagnitude > (value.Action == 3 ? 12 * 12 : 150 * 150) ||
                !sequences.TryAccept(sender, value.Sequence)) return;
            if (value.Action == 1) Apply(point.onHook, point, NativeHookAction.Hooked);
            else if (value.Action == 2) Apply(point.onUnhook, point, NativeHookAction.Unhooked);
            else if (value.Action == 3) Apply(point.onReach, point, NativeHookAction.Reached);
            else
            {
                // A switch in cooldown cannot execute its progression again.
                if (!point.active || point.timer > 0) return;
                Apply(point.onReach, point, NativeHookAction.SwitchPulled);
                point.Deactivate(); point.timer = point.reactivationTime;
                WorldMechanismSync.Record(point, WorldMechanismKind.HookPoint);
            }
        }
        internal static void Revert(UltrakillEvent evt, HookPoint point)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !WorldMechanismSync.Eligible(point)) { evt?.Revert(); return; }
            // Cooldown completion belongs to the host's scaled clock. A client
            // cannot revert a timed switch early by its local TimerStop callback.
            if (!plugin.IsHost) return;
            ItemSync.BeginScenario();
            try { evt?.Revert(); }
            finally { ItemSync.EndScenario(null); }
            if (evt != null && ReferenceEquals(evt, point.onReach)) NativeEventRelay.HostHookEvent(point, NativeHookAction.ReachReverted);
        }
        // The host is the only peer that executes a shared hook event (clients
        // only request it), so its SetActive results — 8-2's GravityVolume pair,
        // 8-4's self-retiring Providence slingshots — are relayed for replay.
        private static void Apply(UltrakillEvent evt, HookPoint point, NativeHookAction action)
        {
            ItemSync.BeginScenario();
            try { evt?.Invoke(); }
            finally { ItemSync.EndScenario(null); }
            if (evt != null) NativeEventRelay.HostHookEvent(point, action);
        }
    }

    [HarmonyPatch]
    internal static class SharedHookPointEventsPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(HookPoint), nameof(HookPoint.Hooked));
            yield return AccessTools.Method(typeof(HookPoint), nameof(HookPoint.Unhooked));
            yield return AccessTools.Method(typeof(HookPoint), nameof(HookPoint.Reached), new[] { typeof(Vector3) });
            yield return AccessTools.Method(typeof(HookPoint), nameof(HookPoint.SwitchPulled));
            yield return AccessTools.Method(typeof(HookPoint), "TimerStop");
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            byte action = __originalMethod.Name == nameof(HookPoint.Hooked) ? (byte)1 :
                __originalMethod.Name == nameof(HookPoint.Unhooked) ? (byte)2 :
                __originalMethod.Name == nameof(HookPoint.Reached) ? (byte)3 : (byte)4;
            var invoke = AccessTools.Method(typeof(UltrakillEvent), nameof(UltrakillEvent.Invoke));
            var route = AccessTools.Method(typeof(SharedHookEvents), nameof(SharedHookEvents.Invoke));
            var revert = AccessTools.Method(typeof(UltrakillEvent), nameof(UltrakillEvent.Revert));
            var routeRevert = AccessTools.Method(typeof(SharedHookEvents), nameof(SharedHookEvents.Revert));
            return HookEventInstructions.Rewrite(instructions, invoke, route, revert, routeRevert, action);
        }
    }
}
