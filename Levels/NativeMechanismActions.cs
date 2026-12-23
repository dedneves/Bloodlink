using System;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Levels
{
    internal sealed partial class NativeMechanismCoordinator
    {
        private static bool Living(PlayerSnapshot p) => p != null && p.Health > 0 && (p.MovementFlags & 4) == 0;
        private static bool Fresh(NetworkService n, PlayerSnapshot p) => SceneLoadPatch.CanDriveMechanisms(p.PlayerId) && (p.PlayerId == n.LocalPlayerId || n.HasFreshPlayerSnapshot(p.PlayerId, 1f));
        private static bool Touching(Collider trigger, Vector3 position, float radius = .6f)
        {
            if (trigger == null || !trigger.enabled || !trigger.gameObject.activeInHierarchy) return false;
            // Conservative broad phase: the capsule's vertical offsets are all
            // within one metre. Never call the expensive native ClosestPoint for
            // every remote player on every distant trigger in the entire level.
            if (trigger.bounds.SqrDistance(position) > (radius + 1f) * (radius + 1f)) return false;
            // Native V1 collider is a vertical capsule. Include its upper/lower
            // segment so thin floor switches do not require the center inside.
            foreach (float y in ContactOffsets)
            { var point = position + Vector3.up * y; if ((trigger.ClosestPoint(point) - point).sqrMagnitude <= radius * radius) return true; }
            return false;
        }
        private static bool Touching(Entry e, Vector3 position, float radius = .6f)
        { foreach (var collider in e.Triggers) if (collider != null && collider.isTrigger && Touching(collider, position, radius)) return true; return false; }
        private static readonly float[] ContactOffsets = { -1f, 0f, 1f };
        private void UpdateOccupants(Entry e, NetworkService n)
        {
            var a = (ObjectActivator)e.Component;
            if (!a.isActiveAndEnabled) { e.LocalInside = false; return; }
            int count = 0; bool local = false;
            foreach (var player in n.Players.Values)
            {
                if (!Living(player) || !Fresh(n, player) || !Touching(e, player.Position)) continue;
                count++; if (player.PlayerId == n.LocalPlayerId) local = true;
            }
            bool orphaned = a.activating && !a.activated && !a.IsInvoking("Activate");
            if (orphaned) a.activating = false;
            int previous = a.playerIn; a.playerIn = count; e.LocalInside = local;
            if ((previous == 0 || orphaned) && count > 0 && (!a.oneTime || (!a.activating && !a.activated)) &&
                (a.obac == null || a.obac.readyToActivate) && (!a.onlyIfPlayerIsAlive || PartyAlive(n)))
            {
                // Native scaled Invoke preserves the authored activation delay.
                // Mark pending for repeatable switches too, avoiding a second
                // schedule from ObjectActivator.Update in the same frame.
                a.activating = true; a.ActivateDelayed(Mathf.Max(0, a.delay));
            }
            if (previous > 0 && count == 0 && a.disableOnExit && (a.activating || a.activated) && (!a.onlyIfPlayerIsAlive || PartyAlive(n))) a.Deactivate();
        }
        internal static bool PartyAlive(NetworkService n)
        {
            foreach (var p in n.Players.Values) if (Living(p) && Fresh(n, p)) return true; return false;
        }
        internal bool BeforeActivator(ObjectActivator a, bool activate, bool ignoreDisabled, out bool capture)
        {
            capture = false;
            var p = Plugin;
            if (p != null && SharedMechanismPolicy.KeepNativeAuthority(p.IsHost, p.IsConnected, p.Network.Players.Count)) return true;
            var e = Get(a, MechanismKind.Activator); if (e == null) return true;
            var n = p.Network;
            if (!n.IsHost)
            {
                if (!e.V2ChaseExit && !e.EnemyTrigger && !IsApplying && !ItemSync.IsApplyingScenario && !SceneObjectStateSync.IsApplyingRemote)
                    Request(e, activate ? MechanismAction.Activate : MechanismAction.Deactivate, 0, n);
                return false;
            }
            capture = !activate || ((a.gameObject.activeSelf || ignoreDisabled) && (!a.activated || !a.oneTime) &&
                (!a.onlyIfPlayerIsAlive || PartyAlive(n)) && (!a.notIfEnemiesDisabled || !ULTRAKILL.Cheats.DisableEnemySpawns.DisableArenaTriggers) &&
                (a.obac == null || a.obac.readyToActivate));
            if (capture) ItemSync.BeginScenario();
            else if (e.V2ChaseExit && activate) V2ChasePassage.Trace("host exit activation NOT captured: activeSelf=" + a.gameObject.activeSelf + " activated=" + a.activated + " oneTime=" + a.oneTime + " partyAlive=" + PartyAlive(n));
            return true;
        }
        internal void AfterActivator(ObjectActivator a, bool activate, bool capture)
        {
            if (!capture || Plugin == null || !Plugin.IsHost || !Eligible(a)) return;
            var e = Get(a, MechanismKind.Activator); if (e == null) return;
            if (!activate && a.oneTime && !a.activated && !a.IsInvoking("Activate")) a.activating = false;
            var state = Capture(e); state.Action = activate ? MechanismAction.Activate : MechanismAction.Deactivate;
            if (a.canUseEvents) state.Flags |= 4;
            if (e.V2ChaseExit && activate && (state.Flags & 5) == 5)
                EncounterRecovery.MarkV2ChaseExit(e.ChaseExitPosition);
            Publish(e, state, Plugin.Network);
            if (e.V2ChaseExit) V2ChasePassage.Trace("host published exit rev=" + state.Revision + " activate=" + activate + " flags=" + state.Flags + " " + V2ChasePassage.DescribeGeometry(e.ActivationEvents));
        }
        internal bool BeforeCode(SecretCode code, MechanismAction action, int argument, out int before, out bool scope)
        {
            scope = false; before = code != null ? code.currentPoint : 0;
            if (IsApplying) return false;
            var e = Get(code, MechanismKind.SecretCode); if (e == null) return true;
            if (Plugin.IsHost) { scope = true; ItemSync.BeginScenario(); return true; }
            if (!ItemSync.IsApplyingScenario && !SceneObjectStateSync.IsApplyingRemote) Request(e, action, argument, Plugin.Network);
            return false;
        }
        internal void AfterCode(SecretCode code, MechanismAction action, int argument, int before)
        {
            if (IsApplying || Plugin == null || !Plugin.IsHost || !Eligible(code)) return;
            var e = Get(code, MechanismKind.SecretCode); if (e == null) return;
            if (!string.IsNullOrEmpty(code.code))
            {
                bool matched = action == MechanismAction.Input && before >= 0 && before < code.code.Length &&
                    code.code[before] == (char)argument;
                if (matched && before == code.code.Length - 1) e.SecretSolved = true;
                else if (!matched && code.revertEventOnFailure) e.SecretSolved = false;
            }
            var state = Capture(e); state.Action = action; state.Argument = argument; state.BeforePoint = before;
            Publish(e, state, Plugin.Network);
        }
        internal bool BeforeBook(TerribleTasteBook book)
        {
            var e = Get(book, MechanismKind.Bookshelf); if (e == null) return true;
            if (Plugin.IsHost)
            {
                if (book.otherSideBook != null && book.crt == null && book.otherSideBook.crt == null)
                {
                    e.BookDestination = book.transform.parent.rotation * Quaternion.AngleAxis(180, Vector3.forward);
                    var other = Get(book.otherSideBook, MechanismKind.Bookshelf); if (other != null) other.BookDestination = e.BookDestination;
                }
                return true;
            }
            if (!IsApplying && !ItemSync.IsApplyingScenario && !SceneObjectStateSync.IsApplyingRemote) Request(e, MechanismAction.Spin, 0, Plugin.Network);
            return false;
        }
        private static MechanismAction BoundAction(Component target, string method)
        {
            if (target is SecretCode) return method == "Input" ? MechanismAction.Input : method == "Reset" ? MechanismAction.Reset : MechanismAction.Snapshot;
            if (target is Elevator) return method == nameof(Elevator.MoveToFloor) ? MechanismAction.ElevatorMove : method == nameof(Elevator.TeleportToFloor) ? MechanismAction.ElevatorTeleport : MechanismAction.Snapshot;
            if (!(target is MovingPlatform)) return MechanismAction.Snapshot;
            switch (method)
            {
                case nameof(MovingPlatform.StartMoving): return MechanismAction.PlatformStart;
                case nameof(MovingPlatform.StopMoving): return MechanismAction.PlatformStop;
                case nameof(MovingPlatform.SkipWait): return MechanismAction.PlatformSkip;
                case nameof(MovingPlatform.TeleportToPoint): return MechanismAction.PlatformTeleport;
                case nameof(MovingPlatform.MoveFastTo): return MechanismAction.PlatformMove;
                default: return MechanismAction.Snapshot;
            }
        }
        internal bool BeforePlatformCommand(MovingPlatform platform, MechanismAction action, int argument)
        {
            var e = Get(platform, MechanismKind.Platform); if (e == null || Plugin.IsHost) return true;
            if (!IsApplying && !ItemSync.IsApplyingScenario && !SceneObjectStateSync.IsApplyingRemote) Request(e, action, argument, Plugin.Network);
            return false;
        }
        internal bool BeforeElevatorCommand(Elevator elevator, MechanismAction action, int argument)
        {
            var e = Get(elevator, MechanismKind.Elevator); if (e == null || Plugin.IsHost) return true;
            if (!IsApplying && !ItemSync.IsApplyingScenario && !SceneObjectStateSync.IsApplyingRemote) Request(e, action, argument, Plugin.Network);
            return false;
        }
        private void Request(Entry e, MechanismAction action, int arg, NetworkService n)
        {
            unchecked { if (++requestSequence == 0) requestSequence = 1; }
            n.SendToHost(MessageType.MechanismRequest, MechanismCodec.Encode(new MechanismRequest { Kind = e.Kind, Scene = e.Scene, Path = e.Path, Index = e.Index, Action = action, Argument = arg, Sequence = requestSequence }));
        }
        internal void ReceiveRequest(uint sender, byte[] payload, NetworkService n)
        {
            if (!n.IsHost || !SessionReady(n) || !SceneLoadPatch.CanDriveMechanisms(sender) || !n.HasFreshPlayerSnapshot(sender, .75f)) return;
            var q = MechanismCodec.DecodeRequest(payload);
            PlayerSnapshot actor; if (!n.Players.TryGetValue(sender, out actor) || !Living(actor) || !SceneObjectIdentity.IsCurrentScene(q.Scene) ||
                !requestRate.TryAccept(sender, n.NetworkTimeSeconds) || !requests.TryAccept(sender, q.Sequence)) return;
            Component c;
            switch (q.Kind)
            {
                case MechanismKind.Activator: c = SceneObjectIdentity.Resolve<ObjectActivator>(q.Scene, q.Path, q.Index); break;
                case MechanismKind.SecretCode: c = SceneObjectIdentity.Resolve<SecretCode>(q.Scene, q.Path, q.Index); break;
                case MechanismKind.Bookshelf: c = SceneObjectIdentity.Resolve<TerribleTasteBook>(q.Scene, q.Path, q.Index); break;
                case MechanismKind.Elevator: c = SceneObjectIdentity.Resolve<Elevator>(q.Scene, q.Path, q.Index); break;
                case MechanismKind.Platform: c = SceneObjectIdentity.Resolve<MovingPlatform>(q.Scene, q.Path, q.Index); break;
                default: return;
            }
            if (c == null || !c.gameObject.activeInHierarchy || !Eligible(c)) return;
            var entry = Get(c, q.Kind); if (entry == null) return;
            if (q.Kind == MechanismKind.Platform || q.Kind == MechanismKind.SecretCode || q.Kind == MechanismKind.Elevator)
            {
                bool nearInput = false;
                foreach (var input in entry.Inputs)
                    if (input.Action == q.Action && input.Transform != null && input.Transform.gameObject.activeInHierarchy &&
                        (actor.Position - input.Transform.position).sqrMagnitude <= 8 * 8) { nearInput = true; break; }
                // A keypad can be used before the two-second discovery pass has
                // bound its ControllerPointer (or when the pointer was authored
                // after scene load). Falling back to the mechanism position
                // keeps the typed request usable without accepting a free action.
                if (!nearInput && entry.Inputs.Count == 0)
                    nearInput = (actor.Position - c.transform.position).sqrMagnitude <= 8 * 8;
                if (!nearInput) return;
            }
            else if (q.Kind == MechanismKind.Bookshelf && (actor.Position - c.transform.position).sqrMagnitude > 8 * 8) return;
            switch (q.Kind)
            {
                case MechanismKind.Activator:
                    if (entry.V2ChaseExit || entry.EnemyTrigger) return;
                    var a = (ObjectActivator)c;
                    if (q.Action == MechanismAction.Activate)
                    { if (Touching(entry, actor.Position, 1.5f)) a.Activate(); }
                    else
                    {
                        if (a.disableOnExit)
                            foreach (var p in n.Players.Values) if (Living(p) && Fresh(n, p) && Touching(entry, p.Position)) return;
                        a.Deactivate();
                    }
                    break;
                case MechanismKind.SecretCode:
                    var code = (SecretCode)c; if (string.IsNullOrEmpty(code.code) || code.currentPoint < 0 || code.currentPoint > code.code.Length) return;
                    if (q.Action == MechanismAction.Input) code.Input((char)q.Argument); else code.Reset(); break;
                case MechanismKind.Elevator:
                    var lift = (Elevator)c; if (lift.stops == null || q.Argument >= lift.stops.Length || lift.stops[q.Argument] == null) return;
                    if (q.Action == MechanismAction.ElevatorMove) lift.MoveToFloor(q.Argument); else lift.TeleportToFloor(q.Argument); break;
                case MechanismKind.Platform:
                    var platform = (MovingPlatform)c;
                    if (!platform.infoSet) platform.SetInfo();
                    if (q.Action == MechanismAction.PlatformStart) platform.StartMoving();
                    else if (q.Action == MechanismAction.PlatformStop) platform.StopMoving();
                    else if (q.Action == MechanismAction.PlatformSkip) platform.SkipWait();
                    else if (platform.relativePoints != null && q.Argument < platform.relativePoints.Length)
                    { if (q.Action == MechanismAction.PlatformTeleport) platform.TeleportToPoint(q.Argument); else platform.MoveFastTo(q.Argument); }
                    break;
                case MechanismKind.Bookshelf:
                    var book = (TerribleTasteBook)c; if (book.otherSideBook != null && book.crt == null && book.otherSideBook.crt == null) book.ActivateBookShelf(); break;
            }
        }
    }
}
