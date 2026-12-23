using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
namespace ULTRAKILL.Bloodlink.Levels
{
    // Sends the identity of an authored world input. No method names, arguments
    // or arbitrary UnityEvents arrive from the network.
    internal static class WorldInputSync
    {
        private sealed class Command { internal uint Player, Sequence; internal string Scene, Path; internal byte Kind, Index; }
        private static readonly ReliableEventSequenceTracker sequences = new ReliableEventSequenceTracker();
        private static readonly RequestReceiptJournal receipts = new RequestReceiptJournal();
        private static readonly DamageRequestRateLimiter rate = new DamageRequestRateLimiter(8, 6);
        private static uint sequence;
        private static int applying;
        internal static bool IsApplying => applying > 0;
        internal static void Reset() { sequences.Clear(); receipts.Clear(); rate.Clear(); sequence = 0; applying = 0; }
        internal static void Forget(uint id) { sequences.Remove(id); receipts.Remove(id); rate.Remove(id); }
        private static bool Allowed(UnityEngine.Object target, string method)
        {
            var component = target as Component;
            var go = target as GameObject;
            if (go == null && component != null) go = component.gameObject;
            if (go == null || !SceneObjectIdentity.IsCurrentScene(go.scene.name) || !SceneObjectIdentity.HasPrimedIdentity(go.transform) ||
                go.GetComponentInParent<NewMovement>(true) != null || go.GetComponentInParent<Players.RemotePlayerVisual>(true) != null) return false;
            if (target is GameObject) return method == "SetActive";
            if (target is Door) return method == "Unlock" || method == "Lock" || method == "Open" || method == "Close" || method == "SimpleOpenOverride" || method == "ForceStartOpen";
            if (target is ObjectActivationCheck) return method == nameof(ObjectActivationCheck.StateChange);
            if (target is ChangeMaterials) return method == nameof(ChangeMaterials.Activate) || method == nameof(ChangeMaterials.Reverse);
            if (target is HookPoint) return method == nameof(HookPoint.Activate) || method == nameof(HookPoint.Deactivate);
            if (target is PortalFlipper) return method == nameof(PortalFlipper.SetInvert);
            if (target is SecretCode) return method == "Input" || method == "Reset";
            if (target is LimboSwitch) return method == nameof(LimboSwitch.Pressed);
            if (target is UnlockableFound) return method == nameof(UnlockableFound.Unlock);
            if (target is ObjectActivator) return method == "Activate" || method == "Deactivate";
            if (target is MovingPlatform) return method == "StartMoving" || method == "StopMoving" || method == "SkipWait" || method == "TeleportToPoint" || method == "MoveFastTo";
            if (target is Elevator) return method == "MoveToFloor" || method == "TeleportToFloor";
            if (target is TerribleTasteBook) return method == "Spin";
            // Cosmetic listeners in the same authored world input are safe to replay.
            if (target is AudioSource) return method == "Play" || method == "Stop" || method == "PlayDelayed";
            if (target is Animator) return method == "SetTrigger" || method == "Play";
            return false;
        }
        private static bool Eligible(Component source, UnityEvent evt)
        {
            if (source == null || evt == null || !SceneObjectIdentity.IsCurrentScene(source.gameObject.scene.name) ||
                !SceneObjectIdentity.HasPrimedIdentity(source.transform) || source.GetComponentInParent<NewMovement>(true) != null) return false;
            var canvas = source.GetComponentInParent<Canvas>(true);
            if (canvas == null || canvas.renderMode != RenderMode.WorldSpace) return false;
            int count = evt.GetPersistentEventCount(); if (count == 0 || count > 32) return false;
            var plugin = BloodlinkPlugin.Instance;
            bool world = false, typedMechanism = false, secretKey = false;
            for (int i = 0; i < count; i++)
            {
                var target = evt.GetPersistentTarget(i); var method = evt.GetPersistentMethodName(i);
                if (!Allowed(target, method)) return false;
                if (target is SecretCode) secretKey = true;
                if (plugin != null && target is Component typed && plugin.NativeMechanisms.HandlesTarget(typed)) typedMechanism = true;
                if (!(target is Animator || target is AudioSource)) world = true;
            }
            // Fraud keypad buttons mix native Elevator and SecretCode calls.
            // Host runs the exact authored key, then each typed result updates
            // replicas. Client-side replay is guarded by ItemSync's scope.
            return world && (!typedMechanism || secretKey);
        }
        private static byte[] Encode(Command c)
        {
            using (var s = new MemoryStream()) using (var w = new BinaryWriter(s, new UTF8Encoding(false, true)))
            { w.Write(c.Player); w.Write(c.Sequence); w.Write(c.Scene); w.Write(c.Path); w.Write(c.Kind); w.Write(c.Index); if (s.Length > 4096) throw new InvalidDataException("World input identity too long."); return s.ToArray(); }
        }
        private static Command Decode(byte[] data)
        {
            if (data == null || data.Length < 13 || data.Length > 4096) throw new InvalidDataException("World input size.");
            using (var s = new MemoryStream(data, false)) using (var r = new BinaryReader(s, new UTF8Encoding(false, true)))
            {
                var c = new Command { Player = r.ReadUInt32(), Sequence = r.ReadUInt32(), Scene = r.ReadString(), Path = r.ReadString(), Kind = r.ReadByte(), Index = r.ReadByte() };
                if (s.Position != s.Length || c.Player == 0 || c.Sequence == 0 || string.IsNullOrWhiteSpace(c.Scene) || c.Scene.Length > 96 ||
                    string.IsNullOrWhiteSpace(c.Path) || c.Path.Length > 3072 || c.Kind < 1 || c.Kind > 3) throw new InvalidDataException("Invalid world input.");
                return c;
            }
        }
        private static bool Ready(NetworkService n) => n != null && n.IsConnected && n.SceneSnapshotSyncReady && !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        internal static bool Route(Component source, UnityEvent evt, byte kind)
        {
            var p = BloodlinkPlugin.Instance;
            if (applying > 0 || p == null || !p.IsConnected || !Eligible(source, evt)) return false;
            var n = p.Network;
            if (!Ready(n)) return true;
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(source, out scene, out path, out index)) return true;
            unchecked { if (++sequence == 0) sequence = 1; }
            var c = new Command { Player = n.LocalPlayerId, Sequence = sequence, Scene = scene, Path = path, Index = index, Kind = kind };
            byte[] payload = Encode(c);
            if (n.IsHost) Commit(source, evt, c, payload, n);
            else n.SendToHost(MessageType.WorldInputRequest, payload);
            return true;
        }
        private static Component Resolve(Command c, out UnityEvent evt)
        {
            evt = null;
            if (c.Kind == 1) { var b = SceneObjectIdentity.Resolve<Button>(c.Scene, c.Path, c.Index); if (b != null && b.IsActive() && b.IsInteractable()) { evt = b.onClick; return b; } }
            else { var pointer = SceneObjectIdentity.Resolve<ControllerPointer>(c.Scene, c.Path, c.Index); if (pointer != null && pointer.isActiveAndEnabled) { evt = c.Kind == 2 ? pointer.OnPressed : pointer.OnReleased; return pointer; } }
            return null;
        }
        internal static void Receive(uint sender, byte[] payload, NetworkService n)
        {
            if (!Ready(n)) return;
            var c = Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(c.Scene)) return;
            if (!n.IsHost)
            {
                if (sender != 1 || !n.Players.ContainsKey(c.Player) || !sequences.TryAccept(c.Player, c.Sequence)) return;
                UnityEvent evt; var target = Resolve(c, out evt);
                if (Eligible(target, evt)) Apply(evt);
                return;
            }
            PlayerSnapshot player;
            if (sender != c.Player || !n.HasFreshPlayerSnapshot(sender, .75f) || !SceneLoadPatch.CanDriveMechanisms(sender) ||
                !n.Players.TryGetValue(sender, out player) || player.Health == 0 || (player.MovementFlags & 4) != 0) return;
            byte[] receipt;
            if (receipts.TryGet(sender, c.Sequence, out receipt)) { n.SendToPlayer(sender, MessageType.WorldInputCommit, receipt); return; }
            if (!rate.TryAccept(sender, Time.unscaledTime) || !sequences.TryAccept(sender, c.Sequence)) return;
            UnityEvent action; var source = Resolve(c, out action);
            if (!Eligible(source, action) || (player.Position - source.transform.position).sqrMagnitude > 20 * 20) return;
            Commit(source, action, c, payload, n);
        }
        private static void Commit(Component source, UnityEvent evt, Command c, byte[] payload, NetworkService n)
        {
            Apply(evt); receipts.Record(c.Player, c.Sequence, payload); n.BroadcastReliable(MessageType.WorldInputCommit, payload);
        }
        private static void Apply(UnityEvent evt)
        {
            applying++; ItemSync.BeginScenario();
            try { evt.Invoke(); }
            finally { ItemSync.EndScenario(null); applying--; }
        }
        internal static void PointerEvent(UnityEvent evt, ControllerPointer pointer)
        {
            byte kind = ReferenceEquals(evt, pointer.OnPressed) ? (byte)2 : ReferenceEquals(evt, pointer.OnReleased) ? (byte)3 : (byte)0;
            if (kind == 0 || !Route(pointer, evt, kind)) evt?.Invoke();
        }
    }
    [HarmonyPatch(typeof(Button), "Press")]
    internal static class WorldButtonInputPatch
    {
        private static bool Prefix(Button __instance) => !__instance.IsActive() || !__instance.IsInteractable() || !WorldInputSync.Route(__instance, __instance.onClick, 1);
    }
    [HarmonyPatch(typeof(ControllerPointer), "Update")]
    internal static class WorldPointerInputPatch
    {
        private static bool Prefix(ControllerPointer __instance)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsUiInputLocked) return true;
            __instance.scrollState = false;
            __instance.pointerDown = false;
            __instance.dragging = false;
            __instance.dragPoint = null;
            return false;
        }
    }
    [HarmonyPatch(typeof(ControllerPointer), "UpdateEvents")]
    internal static class WorldPointerEventsPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var invoke = AccessTools.Method(typeof(UnityEvent), nameof(UnityEvent.Invoke));
            var route = AccessTools.Method(typeof(WorldInputSync), nameof(WorldInputSync.PointerEvent));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(invoke))
                {
                    var load = new CodeInstruction(instruction) { opcode = OpCodes.Ldarg_0, operand = null };
                    yield return load;
                    yield return new CodeInstruction(OpCodes.Call, route);
                    continue;
                }
                yield return instruction;
            }
        }
    }
}
