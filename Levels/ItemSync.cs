using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Item transitions travel reliably; poses may never overtake an unapplied
    // transition. Baselines describe the present without replaying puzzle history.
    internal sealed partial class ItemSync
    {
        private sealed class PendingEvent { internal ItemState State; }
        private sealed class DropReceipt { internal uint Actor; internal float At; }
        private readonly Queue<ItemState> bufferedLocal = new Queue<ItemState>();
        private readonly Dictionary<string, ItemState> states = new Dictionary<string, ItemState>();
        private readonly Dictionary<string, string> copySources = new Dictionary<string, string>();
        private readonly Dictionary<string, ItemState> pendingPoses = new Dictionary<string, ItemState>();
        private readonly Dictionary<string, Queue<PendingEvent>> pendingEvents = new Dictionary<string, Queue<PendingEvent>>();
        private readonly Dictionary<string, uint> applied = new Dictionary<string, uint>();
        private readonly Dictionary<string, uint> appliedTransitions = new Dictionary<string, uint>();
        private readonly Dictionary<string, DropReceipt> drops = new Dictionary<string, DropReceipt>();
        private readonly Dictionary<string, float> pendingSince = new Dictionary<string, float>();
        private readonly List<string> workKeys = new List<string>();
        private readonly List<ItemState> workStates = new List<ItemState>();
        private readonly ReliableEventSequenceTracker requests = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter rate = new DamageRequestRateLimiter(24, 12);
        private readonly RequestReceiptJournal receipts = new RequestReceiptJournal(4096);
        private uint sequence, revision, copies;
        private int eventCount, eventCursor, poseCursor, generation, recoveryAttempts;
        private float nextPoseAt, nextPendingAt, nextRecovery;
        private bool needsRecovery, resetting;
        private static int applyDepth, scenarioDepth;
        internal static bool IsApplyingRemote => applyDepth > 0;
        internal static bool IsApplyingScenario => applyDepth > 0 || scenarioDepth > 0;
        internal static void BeginScenario() { scenarioDepth++; }
        internal static Exception EndScenario(Exception error) { scenarioDepth = Math.Max(0, scenarioDepth - 1); return error; }
        public string Diagnostics => "items: tracked=" + states.Count + ", events=" + eventCount + ", poses=" + pendingPoses.Count;
        private static string Key(ItemState s) => s.Scene + "|" + s.Path + "|" + s.ComponentIndex;
        private static bool Newer(uint value, uint previous) => unchecked((int)(value - previous)) > 0;
        private static bool Ready(NetworkService n) => n != null && n.IsConnected && n.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        private uint NextSequence() { unchecked { if (++sequence == 0) sequence = 1; } return sequence; }
        private uint NextRevision() { unchecked { if (++revision == 0) revision = 1; } return revision; }

        public void Reset()
        {
            if (resetting) return;
            resetting = true;
            unchecked { generation++; }
            try { RestoreReplicas(); }
            finally
            {
                bufferedLocal.Clear(); states.Clear(); copySources.Clear(); pendingPoses.Clear(); pendingEvents.Clear();
                applied.Clear(); appliedTransitions.Clear(); pendingSince.Clear(); drops.Clear();
                requests.Clear(); rate.Clear(); receipts.Clear(); workKeys.Clear(); workStates.Clear();
                sequence = revision = copies = 0; eventCount = eventCursor = poseCursor = recoveryAttempts = 0;
                nextPoseAt = nextPendingAt = nextRecovery = 0; needsRecovery = false; resetting = false;
            }
        }

        public void RegisterCopy(ItemIdentifier original, ItemIdentifier copy, NetworkService n)
        {
            if (IsApplyingRemote || resetting || original == null || copy == null || n == null || !n.IsConnected) return;
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(original, out scene, out path, out index)) return;
            unchecked { if (++copies == 0) copies = 1; }
            string copyPath = path + "/bloodlink-copy:" + n.LocalPlayerId + ":" + copies;
            SceneObjectIdentity.AssignPath(copy.transform, scene, copyPath);
            copySources[scene + "|" + copyPath + "|0"] = path;
            createdCopies.Add(scene + "|" + copyPath + "|0");
        }

        private ItemState Capture(ItemIdentifier item, ItemAction action, NetworkService n)
        {
            string scene, path; byte index;
            if (item == null || !SceneObjectIdentity.TryBuild(item, out scene, out path, out index)) return null;
            string parent = "";
            if (action != ItemAction.PickUp && item.transform.parent != null)
                SceneObjectIdentity.TryBuildPath(item.transform.parent, out parent);
            var body = item.GetComponent<Rigidbody>() ?? item.GetComponentInChildren<Rigidbody>(true);
            var s = new ItemState
            {
                Sequence = NextSequence(),
                ActorId = n.LocalPlayerId,
                OwnerId = action == ItemAction.PickUp ? n.LocalPlayerId : 0,
                Action = action,
                Scene = scene,
                Path = path,
                ComponentIndex = index,
                ParentPath = parent,
                Position = item.transform.position,
                Rotation = item.transform.rotation,
                LocalPosition = item.transform.localPosition,
                LocalRotation = item.transform.localRotation,
                Scale = action == ItemAction.PickUp ? item.transform.lossyScale : item.transform.localScale,
                Kinematic = body == null || body.isKinematic,
                Velocity = body != null && !body.isKinematic ? body.velocity : Vector3.zero
            };
            string source; if (copySources.TryGetValue(Key(s), out source)) s.SourcePath = source;
            return s;
        }

        internal sealed class NativeTransition
        {
            internal ItemState State;
            internal int Generation;
        }

        internal NativeTransition PrepareTransition(ItemIdentifier item, ItemAction action, NetworkService n)
        {
            if (resetting || IsApplyingRemote || SceneObjectStateSync.IsApplyingRemote || item == null || n == null || !n.IsConnected || n.LocalPlayerId == 0) return null;
            var state = Capture(item, action, n); if (state == null) return null;
            RegisterRig(item);
            return new NativeTransition { State = state, Generation = generation };
        }

        internal void PublishTransition(NativeTransition capture, NetworkService n)
        {
            if (capture == null || capture.Generation != generation || resetting || IsApplyingRemote || n == null || !n.IsConnected) return;
            var state = capture.State;
            if (n.IsHost) Commit(state, n, false);
            else
            {
                predictedSequences[Key(state)] = state.Sequence;
                SendOrBuffer(state, n);
            }
        }

        public void Notify(ItemIdentifier item, ItemAction action, NetworkService n)
        {
            PublishTransition(PrepareTransition(item, action, n), n);
        }

        internal void NotifyThrow(ItemIdentifier item, NetworkService n)
        {
            if (item == null || n == null || !n.IsConnected || n.IsHost || IsApplyingRemote || resetting) return;
            var request = Capture(item, ItemAction.Throw, n); if (request == null) return;
            SendOrBuffer(request, n);
        }

        private void SendOrBuffer(ItemState state, NetworkService n)
        {
            if (bufferedLocal.Count == 0 && Ready(n) && n.SendToHost(MessageType.ItemRequest, ItemStateCodec.Encode(state))) return;
            if (bufferedLocal.Count >= 64)
            { bufferedLocal.Clear(); needsRecovery = true; return; }
            bufferedLocal.Enqueue(state);
        }

        private void Correct(ItemState request, ItemState previous, ItemIdentifier item, uint sender, NetworkService n)
        {
            var correction = previous != null ? Copy(previous, true) : Capture(item, ItemAction.Pose, n);
            if (correction == null) return;
            correction.Action = ItemAction.Pose; correction.Initial = true;
            CapturePose(item, correction);
            correction.Revision = NextRevision();
            states[Key(correction)] = Copy(correction, false);
            byte[] bytes = ItemStateCodec.Encode(correction);
            receipts.Record(sender, request.Sequence, bytes);
            n.SendToPlayer(sender, MessageType.ItemState, bytes);
        }

        private bool ValidCopyRequest(ItemState s, uint sender, PlayerSnapshot actor)
        {
            if (string.IsNullOrEmpty(s.SourcePath)) return true;
            string prefix = s.SourcePath + "/bloodlink-copy:" + sender + ":";
            uint ordinal;
            if (s.ComponentIndex != 0 || !s.Path.StartsWith(prefix, StringComparison.Ordinal) ||
                !uint.TryParse(s.Path.Substring(prefix.Length), out ordinal) || ordinal == 0) return false;
            var source = SceneObjectIdentity.Resolve<ItemIdentifier>(s.Scene, s.SourcePath, 0);
            return source != null && source.infiniteSource &&
                (actor.Position - source.transform.position).sqrMagnitude <= 12f * 12f;
        }

        public void ReceiveRequest(uint sender, byte[] payload, NetworkService n)
        {
            PlayerSnapshot actor;
            if (!n.IsHost || !Ready(n) || !SceneLoadPatch.CanDriveMechanisms(sender) ||
                !n.Players.TryGetValue(sender, out actor) || actor == null ||
                !n.HasFreshPlayerSnapshot(sender, .75f)) return;
            var state = ItemStateCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene) || state.Revision != 0 || state.TransitionRevision != 0 ||
                state.Initial || state.Action == ItemAction.Pose) return;
            byte[] receipt;
            if (receipts.TryGet(sender, state.Sequence, out receipt)) { n.SendToPlayer(sender, MessageType.ItemState, receipt); return; }
            if (!rate.TryAccept(sender, n.NetworkTimeSeconds) || !requests.TryAccept(sender, state.Sequence)) return;
            if ((actor.Health <= 0 || (actor.MovementFlags & 4) != 0) && state.Action != ItemAction.PutDown) return;
            string key = Key(state);
            ItemState previous;
            states.TryGetValue(key, out previous);
            if (previous != null && previous.OwnerId != 0 && previous.OwnerId != sender)
            {
                var correction = Copy(previous, true);
                var currentItem = Resolve(previous);
                if (currentItem != null) CapturePose(currentItem, correction);
                correction.Revision = NextRevision();
                byte[] corrected = ItemStateCodec.Encode(correction);
                receipts.Record(sender, state.Sequence, corrected);
                n.SendToPlayer(sender, MessageType.ItemState, corrected);
                return;
            }
            if (previous == null)
            {
                if (!ValidCopyRequest(state, sender, actor)) return;
            }
            else if (!string.Equals(previous.SourcePath ?? "", state.SourcePath ?? "", StringComparison.Ordinal)) return;
            // Do not create an infinite-source copy for a forged drop/throw.
            if (previous == null && !string.IsNullOrEmpty(state.SourcePath) && state.Action != ItemAction.PickUp) return;
            var item = Resolve(state); if (item == null) return;
            if (state.Action != ItemAction.PickUp && (previous == null || previous.OwnerId != sender) && state.Action != ItemAction.Throw)
            { Correct(state, previous, item, sender, n); return; }
            if (state.Action == ItemAction.Throw)
            {
                DropReceipt drop;
                if (previous == null || previous.OwnerId != 0 || !drops.TryGetValue(key, out drop) ||
                    drop.Actor != sender || Time.unscaledTime - drop.At > 1f ||
                    (actor.Position - item.transform.position).sqrMagnitude > 12f * 12f) return;
                drops.Remove(key);
                var rig = RegisterRig(item);
                foreach (var body in rig.Bodies) if (body != null && !body.isKinematic)
                    body.AddForce((actor.ViewRotation * Vector3.forward + Vector3.up * .1f) * 5000f);
                receipts.Record(sender, state.Sequence, Projection(previous, false));
                return;
            }
            if (state.Action == ItemAction.PickUp && (actor.Position - item.transform.position).sqrMagnitude > 12f * 12f)
            { Correct(state, previous, item, sender, n); return; }
            if (state.Action == ItemAction.PutDown)
            {
                if ((state.Position - actor.Position).sqrMagnitude > 12f * 12f)
                { Correct(state, previous, item, sender, n); return; }
                if (!string.IsNullOrEmpty(state.ParentPath))
                {
                    var parent = SceneObjectIdentity.Resolve<Transform>(state.Scene, state.ParentPath, 0);
                    if (parent == null || parent.GetComponentInParent<ItemPlaceZone>(true) == null ||
                        (parent.position - actor.Position).sqrMagnitude > 12f * 12f || parent.IsChildOf(item.transform))
                    { Correct(state, previous, item, sender, n); return; }
                    state.LocalPosition = item.reverseTransformSettings ? Vector3.zero : item.putDownPosition;
                    state.LocalRotation = item.reverseTransformSettings ? Quaternion.identity : Quaternion.Euler(item.putDownRotation);
                    state.Position = parent.TransformPoint(state.LocalPosition);
                    state.Rotation = parent.rotation * state.LocalRotation;
                }
                state.Kinematic = !string.IsNullOrEmpty(state.ParentPath);
                state.Scale = item.reverseTransformSettings ? Vector3.one : item.putDownScale;
            }
            if (state.Action == ItemAction.PickUp)
            {
                state.Position = actor.Position + Vector3.up * 1.1f + actor.ViewRotation * Vector3.forward * .7f;
                state.Rotation = actor.ViewRotation;
                state.Scale = item.reverseTransformSettings ? item.putDownScale : Vector3.one;
                state.Kinematic = true; state.Velocity = Vector3.zero;
                state.LocalPosition = Vector3.zero; state.LocalRotation = Quaternion.identity;
            }
            state.OwnerId = state.Action == ItemAction.PickUp ? sender : 0;
            state.ActorId = sender;
            byte[] committed = Commit(state, n, true);
            if (committed != null) receipts.Record(sender, state.Sequence, committed);
        }

        private byte[] Commit(ItemState state, NetworkService n, bool apply)
        {
            state.Revision = state.TransitionRevision = NextRevision();
            state.Initial = false;
            int currentGeneration = generation;
            if (apply && !TryProcess(state, n)) return null;
            if (currentGeneration != generation) return null;
            states[Key(state)] = state;
            if (state.Action == ItemAction.PutDown) drops[Key(state)] = new DropReceipt { Actor = state.ActorId, At = Time.unscaledTime };
            if (state.Action == ItemAction.PickUp) drops.Remove(Key(state));
            var bytes = ItemStateCodec.Encode(state);
            n.BroadcastReliable(MessageType.ItemState, bytes);
            return bytes;
        }

        private static ItemState Copy(ItemState s, bool initial)
        {
            return new ItemState
            {
                Sequence = s.Sequence,
                Revision = s.Revision,
                TransitionRevision = s.TransitionRevision,
                ActorId = s.ActorId,
                OwnerId = s.OwnerId,
                Action = ItemAction.Pose,
                Initial = initial,
                Kinematic = s.Kinematic,
                Scene = s.Scene,
                Path = s.Path,
                ParentPath = s.ParentPath,
                SourcePath = s.SourcePath,
                ComponentIndex = s.ComponentIndex,
                Position = s.Position,
                Rotation = s.Rotation,
                LocalPosition = s.LocalPosition,
                LocalRotation = s.LocalRotation,
                Scale = s.Scale,
                Velocity = s.Velocity
            };
        }
        private static byte[] Projection(ItemState s, bool initial) => ItemStateCodec.Encode(Copy(s, initial));

        public void Receive(byte[] payload, NetworkService n)
        {
            if (n.IsHost) return;
            var state = ItemStateCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene) || state.Revision == 0 || state.Action == ItemAction.Throw) return;
            string key = Key(state);
            if (state.Action == ItemAction.Pose)
            {
                uint previous;
                if (applied.TryGetValue(key, out previous) && !Newer(state.Revision, previous)) return;
                ItemState pending;
                if (pendingPoses.TryGetValue(key, out pending) && !Newer(state.Revision, pending.Revision)) return;
                if (Ready(n) && TryProcess(state, n)) return;
                if (pendingPoses.Count >= 2048 && !pendingPoses.ContainsKey(key)) { needsRecovery = true; return; }
                pendingPoses[key] = state;
            }
            else
            {
                uint transition;
                if (appliedTransitions.TryGetValue(key, out transition) && !Newer(state.TransitionRevision, transition)) return;
                Queue<PendingEvent> queue;
                if (!pendingEvents.TryGetValue(key, out queue))
                {
                    if (Ready(n) && TryProcess(state, n)) return;
                    queue = new Queue<PendingEvent>(); pendingEvents.Add(key, queue);
                }
                foreach (var pending in queue) if (pending.State.TransitionRevision == state.TransitionRevision) return;
                if (eventCount >= 256) { needsRecovery = true; return; }
                queue.Enqueue(new PendingEvent { State = state }); eventCount++;
            }
            if (!pendingSince.ContainsKey(key)) pendingSince[key] = Time.unscaledTime;
        }

        private bool TryProcess(ItemState state, NetworkService n)
        {
            string key = Key(state); uint transition;
            appliedTransitions.TryGetValue(key, out transition);
            if (state.Action != ItemAction.Pose && !Newer(state.TransitionRevision, transition)) return true;
            if (state.Action == ItemAction.Pose && !state.Initial && Newer(state.TransitionRevision, transition)) return false;
            uint pose;
            if (applied.TryGetValue(key, out pose) && !Newer(state.Revision, pose)) return true;
            int currentGeneration = generation;
            try
            {
                if (!ApplyState(state, n)) return false;
                if (currentGeneration != generation) return true;
                applied[key] = state.Revision;
                if (state.Initial || state.Action != ItemAction.Pose) appliedTransitions[key] = state.TransitionRevision;
                ItemState old;
                if (!states.TryGetValue(key, out old) || Newer(state.Revision, old.Revision)) states[key] = state;
                return true;
            }
            catch (Exception error)
            {
                if (currentGeneration != generation) return true;
                // Native callbacks can already have executed part of the event.
                // Consume it, then recover represented state instead of duplicating it.
                applied[key] = state.Revision;
                if (state.Action != ItemAction.Pose) appliedTransitions[key] = state.TransitionRevision;
                needsRecovery = true;
                Debug.LogWarning("Bloodlink item apply failed for " + state.Path + ": " + error.Message);
                return true;
            }
        }

        public void Update(NetworkService n)
        {
            if (n == null || !n.IsConnected)
            {
                if (rigs.Count != 0 || states.Count != 0 || pendingPoses.Count != 0 || pendingEvents.Count != 0 || bufferedLocal.Count != 0) Reset();
                return;
            }
            if (!Ready(n)) return;
            if (n.IsHost && n.Players.Count <= 1) { nextPoseAt = 0f; return; }
            if (!n.IsHost)
                for (int i = 0; i < 8 && bufferedLocal.Count > 0; i++)
                {
                    if (!n.SendToHost(MessageType.ItemRequest, ItemStateCodec.Encode(bufferedLocal.Peek()))) break;
                    bufferedLocal.Dequeue();
                }
            float now = Time.unscaledTime;
            int currentGeneration = generation;
            if (now >= nextPendingAt)
            {
                nextPendingAt = now + .1f;
                workKeys.Clear(); workKeys.AddRange(pendingEvents.Keys);
                int count = workKeys.Count, budget = Math.Min(64, count);
                for (int i = 0; i < budget; i++)
                {
                    string key = workKeys[(eventCursor + i) % count];
                    var queue = pendingEvents[key];
                    if (queue.Count > 0 && TryProcess(queue.Peek().State, n))
                    {
                        if (currentGeneration != generation) return;
                        queue.Dequeue(); eventCount--;
                    }
                    if (queue.Count == 0) { pendingEvents.Remove(key); if (!pendingPoses.ContainsKey(key)) pendingSince.Remove(key); }
                }
                eventCursor = count == 0 ? 0 : (eventCursor + budget) % count;
                workKeys.Clear(); workKeys.AddRange(pendingPoses.Keys);
                count = workKeys.Count; budget = Math.Min(64, count);
                for (int i = 0; i < budget; i++)
                {
                    string key = workKeys[(poseCursor + i) % count];
                    if (TryProcess(pendingPoses[key], n))
                    {
                        if (currentGeneration != generation) return;
                        pendingPoses.Remove(key); if (!pendingEvents.ContainsKey(key)) pendingSince.Remove(key);
                    }
                }
                poseCursor = count == 0 ? 0 : (poseCursor + budget) % count;
                foreach (var since in pendingSince.Values) if (now - since > 20f) { needsRecovery = true; break; }
                if (needsRecovery && now >= nextRecovery)
                {
                    nextRecovery = now + 10f; needsRecovery = false;
                    pendingEvents.Clear(); pendingPoses.Clear(); pendingSince.Clear(); eventCount = 0;
                    if (!n.IsHost && recoveryAttempts++ < 3) n.SendToHost(MessageType.ResyncRequest, Array.Empty<byte>());
                    Debug.LogWarning("Bloodlink unresolved item state: bounded baseline recovery requested or exhausted.");
                }
            }
            bool sendPose = n.IsHost && now >= nextPoseAt;
            if (sendPose) nextPoseAt = now + .1f;
            workStates.Clear(); workStates.AddRange(states.Values);
            foreach (var state in workStates)
            {
                var item = Resolve(state); if (item == null) continue;
                PlayerSnapshot owner;
                if (state.OwnerId != 0 && state.OwnerId != n.LocalPlayerId && n.Players.TryGetValue(state.OwnerId, out owner))
                    item.transform.SetPositionAndRotation(owner.Position + Vector3.up * 1.1f + owner.ViewRotation * Vector3.forward * .7f, owner.ViewRotation);
                if (sendPose && state.OwnerId == 0)
                {
                    var pose = Copy(state, false);
                    CapturePose(item, pose);
                    float lastSent;
                    if (!PoseChanged(state, pose) && lastPoseSent.TryGetValue(Key(state), out lastSent) && now - lastSent < 1f) continue;
                    lastPoseSent[Key(state)] = now;
                    pose.Revision = NextRevision();
                    states[Key(pose)] = pose;
                    n.BroadcastUnreliable(MessageType.ItemState, ItemStateCodec.Encode(pose));
                }
            }
        }

        public void SendCurrent(NetworkService n, uint player)
        {
            if (!n.IsHost) return;
            foreach (var state in new List<ItemState>(states.Values))
            {
                var item = Resolve(state); if (item == null) continue;
                var baseline = Copy(state, true);
                CapturePose(item, baseline);
                baseline.Revision = NextRevision();
                n.SendToPlayer(player, MessageType.ItemState, ItemStateCodec.Encode(baseline));
            }
        }

        public void ForgetPlayer(NetworkService n, uint player)
        {
            requests.Remove(player); rate.Remove(player);
            if (!n.IsHost) return;
            foreach (var old in new List<ItemState>(states.Values))
            {
                if (old.OwnerId != player) continue;
                var item = Resolve(old); if (item == null) continue;
                var drop = Copy(old, false);
                drop.Sequence = NextSequence(); drop.OwnerId = 0; drop.ActorId = n.LocalPlayerId;
                drop.Action = ItemAction.PutDown; drop.ParentPath = ""; drop.Kinematic = false;
                drop.Position = item.transform.position; drop.Rotation = item.transform.rotation; drop.Scale = item.putDownScale;
                Commit(drop, n, true);
            }
        }
    }
}
