using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal sealed partial class ItemSync
    {
        private sealed class ItemRig
        {
            internal ItemIdentifier Item;
            internal string Key;
            internal Rigidbody[] Bodies;
            internal Collider[] Colliders;
            internal Transform[] Transforms;
            internal bool AppliedReplica, Kinematic;
            internal ItemState RemotePose;
            internal float ReceivedAt;
        }
        private static int restoringHandDepth;
        internal static bool IsRestoringHand => restoringHandDepth > 0;
        private readonly Dictionary<string, ItemRig> rigsByKey = new Dictionary<string, ItemRig>(StringComparer.Ordinal);
        private readonly Dictionary<ItemIdentifier, ItemRig> rigs = new Dictionary<ItemIdentifier, ItemRig>();
        private readonly Dictionary<ItemIdentifier, ItemPlaceZone[]> priorLocalZones = new Dictionary<ItemIdentifier, ItemPlaceZone[]>();
        private readonly Dictionary<string, uint> predictedSequences = new Dictionary<string, uint>();
        private readonly Dictionary<string, float> lastPoseSent = new Dictionary<string, float>();
        private readonly HashSet<string> createdCopies = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<ItemPlaceZone> eventZones = new HashSet<ItemPlaceZone>();

        private ItemRig RegisterRig(ItemIdentifier item)
        {
            ItemRig rig;
            if (rigs.TryGetValue(item, out rig)) return rig;
            var bodies = new List<Rigidbody>();
            foreach (var body in item.GetComponentsInChildren<Rigidbody>(true))
                if (body.GetComponentInParent<ItemIdentifier>(true) == item) bodies.Add(body);
            var colliders = new List<Collider>();
            foreach (var collider in item.GetComponentsInChildren<Collider>(true))
                if (collider.GetComponentInParent<ItemIdentifier>(true) == item) colliders.Add(collider);
            var transforms = new List<Transform>();
            foreach (var target in item.GetComponentsInChildren<Transform>(true))
                if (target.GetComponentInParent<ItemIdentifier>(true) == item) transforms.Add(target);
            rig = new ItemRig { Item = item, Bodies = bodies.ToArray(), Colliders = colliders.ToArray(), Transforms = transforms.ToArray() };
            rigs.Add(item, rig);
            string scene, path; byte index;
            if (SceneObjectIdentity.TryBuild(item, out scene, out path, out index))
            {
                rig.Key = scene + "|" + path + "|" + index;
                rigsByKey[rig.Key] = rig;
            }
            return rig;
        }

        internal bool OwnsBody(Rigidbody body)
        {
            if (body == null) return false;
            var item = body.GetComponentInParent<ItemIdentifier>(true);
            ItemRig rig;
            return item != null && rigs.TryGetValue(item, out rig) && rig.Key != null &&
                (states.ContainsKey(rig.Key) || predictedSequences.ContainsKey(rig.Key));
        }

        internal bool AllowsExternalForce(Rigidbody body)
        {
            if (!OwnsBody(body)) return false;
            var item = body.GetComponentInParent<ItemIdentifier>(true);
            ItemRig rig; ItemState state;
            return item != null && rigs.TryGetValue(item, out rig) && states.TryGetValue(rig.Key, out state) &&
                state.OwnerId == 0 && !state.Kinematic && !item.pickedUp;
        }

        internal void RememberPriorZones(ItemIdentifier item)
        {
            if (item != null && !IsApplyingRemote && !resetting)
                priorLocalZones[item] = item.GetComponentsInParent<ItemPlaceZone>(true);
        }

        private ItemIdentifier Resolve(ItemState state)
        {
            ItemRig cached;
            // Includes a destroyed-reference tombstone. A destroyed copy must
            // never be reconstructed repeatedly by the per-frame update.
            if (rigsByKey.TryGetValue(Key(state), out cached)) return cached.Item != null ? cached.Item : null;
            var item = SceneObjectIdentity.Resolve<ItemIdentifier>(state.Scene, state.Path, state.ComponentIndex);
            if (item == null && !string.IsNullOrEmpty(state.SourcePath) && !createdCopies.Contains(Key(state)))
            {
                var source = SceneObjectIdentity.Resolve<ItemIdentifier>(state.Scene, state.SourcePath, 0);
                if (source != null && source.infiniteSource)
                {
                    applyDepth++;
                    try
                    {
                        item = source.CreateCopy();
                        if (item != null)
                        {
                            SceneObjectIdentity.AssignPath(item.transform, state.Scene, state.Path);
                            createdCopies.Add(Key(state));
                        }
                    }
                    finally { applyDepth--; }
                    copySources[Key(state)] = state.SourcePath;
                }
            }
            if (item != null) RegisterRig(item);
            return item;
        }

        private static void CapturePose(ItemIdentifier item, ItemState state)
        {
            state.Position = item.transform.position;
            state.Rotation = item.transform.rotation;
            state.LocalPosition = item.transform.localPosition; state.LocalRotation = item.transform.localRotation;
            state.Scale = state.OwnerId != 0 ? item.transform.lossyScale : item.transform.localScale;
            var body = item.GetComponent<Rigidbody>() ?? item.GetComponentInChildren<Rigidbody>(true);
            state.Kinematic = body == null || body.isKinematic;
            state.Velocity = body != null && !body.isKinematic ? body.velocity : Vector3.zero;
            if (state.OwnerId == 0)
            {
                state.ParentPath = "";
                if (item.transform.parent != null) SceneObjectIdentity.TryBuildPath(item.transform.parent, out state.ParentPath);
            }
        }

        private static bool PoseChanged(ItemState a, ItemState b)
        {
            bool anchored = !string.IsNullOrEmpty(a.ParentPath) && a.ParentPath == b.ParentPath;
            bool moved = anchored
                ? (a.LocalPosition - b.LocalPosition).sqrMagnitude > .0004f || Quaternion.Angle(a.LocalRotation, b.LocalRotation) > 1f
                : (a.Position - b.Position).sqrMagnitude > .0004f || Quaternion.Angle(a.Rotation, b.Rotation) > 1f;
            return moved || (a.Scale - b.Scale).sqrMagnitude > .0001f ||
                (a.Velocity - b.Velocity).sqrMagnitude > .01f || a.ParentPath != b.ParentPath || a.Kinematic != b.Kinematic;
        }

        private bool ApplyState(ItemState state, NetworkService n)
        {
            var item = Resolve(state); if (item == null) return false;
            Transform parent = null;
            if (state.OwnerId == 0 && !string.IsNullOrEmpty(state.ParentPath))
            {
                parent = SceneObjectIdentity.Resolve<Transform>(state.Scene, state.ParentPath, 0);
                if (parent == null || parent == item.transform || parent.IsChildOf(item.transform)) return false;
            }
            var rig = RegisterRig(item);
            bool invoke = !state.Initial && state.Action != ItemAction.Pose;
            FistControl fist;
            bool hasFist = MonoSingleton<FistControl>.TryGetInstance(out fist) && fist != null;
            bool heldLocally = hasFist && fist.heldObject == item;
            uint predicted;
            bool preservePrediction = !state.Initial && state.ActorId == n.LocalPlayerId &&
                predictedSequences.TryGetValue(Key(state), out predicted) && Newer(predicted, state.Sequence);
            bool preserveHand = heldLocally && state.OwnerId == n.LocalPlayerId;
            bool restoreHand = !preservePrediction && !preserveHand && state.OwnerId == n.LocalPlayerId;
            if (restoreHand && (!hasFist || fist.currentPunch == null)) return false;
            var oldZones = item.GetComponentsInParent<ItemPlaceZone>(true);
            ItemPlaceZone[] previousLocal;
            if (invoke && priorLocalZones.TryGetValue(item, out previousLocal)) oldZones = previousLocal;
            applyDepth++;
            BeginScenario();
            try
            {
                if (!preservePrediction && !preserveHand)
                {
                    if (heldLocally && state.OwnerId != n.LocalPlayerId)
                    {
                        ReleasePersonalPresentation(item);
                        if (fist.currentPunch != null) { fist.currentPunch.ResetHeldState(); fist.currentPunch.heldItem = null; }
                        fist.heldObject = null;
                    }
                    bool smooth = !n.IsHost && !state.Initial && state.Action == ItemAction.Pose && state.OwnerId == 0 &&
                        !state.Kinematic && parent == null && rig.Bodies.Length == 1 && rig.Bodies[0] != null &&
                        rig.Bodies[0].gameObject == item.gameObject && rig.RemotePose != null &&
                        rig.RemotePose.TransitionRevision == state.TransitionRevision;
                    item.transform.SetParent(parent, true);
                    if (parent != null)
                    {
                        // Keep altar offsets in the parent's frame. World-space
                        // snapshots would otherwise fight a moving platform's interpolation.
                        item.transform.localPosition = state.LocalPosition;
                        item.transform.localRotation = state.LocalRotation;
                    }
                    else if (!smooth) item.transform.SetPositionAndRotation(state.Position, state.Rotation);
                    item.transform.localScale = state.Scale;
                    item.pickedUp = state.OwnerId != 0;
                    if (item.pickedUp || parent == null) item.ipz = null;
                    if (item.pickedUp) item.beenPickedUp = true;
                    foreach (var target in rig.Transforms) if (target != null) target.gameObject.layer = item.pickedUp ? 13 : 22;
                    foreach (var collider in rig.Colliders) if (collider != null) collider.enabled = !item.pickedUp;
                    foreach (var body in rig.Bodies)
                    {
                        if (body == null) continue;
                        body.isKinematic = item.pickedUp || state.Kinematic || !n.IsHost;
                        if (!body.isKinematic) body.velocity = state.Velocity;
                    }
                    if (restoreHand)
                    {
                        // Recover a lost predicted attachment without replaying
                        // the shared ItemIdentifier.onPickUp callback.
                        restoringHandDepth++;
                        try { fist.currentPunch.ForceHold(item); }
                        finally { restoringHandDepth--; }
                    }
                    rig.AppliedReplica = !n.IsHost;
                    rig.Kinematic = state.Kinematic;
                    rig.RemotePose = state; rig.ReceivedAt = Time.unscaledTime;
                }
                if (state.Initial || predictedSequences.TryGetValue(Key(state), out predicted) && predicted == state.Sequence)
                    predictedSequences.Remove(Key(state));
                if (invoke)
                {
                    // Consume before invoking: a partially failing UnityEvent must
                    // not duplicate its earlier side effects on the next retry.
                    appliedTransitions[Key(state)] = state.TransitionRevision;
                    priorLocalZones.Remove(item);
                    if (state.Action == ItemAction.PickUp)
                    {
                        item.onPickUp?.Invoke();
                        var skull = item != null ? item.GetComponent<Skull>() : null;
                        if (skull != null) skull.OffCorrectUse();
                    }
                    else
                    {
                        item.onPutDown?.Invoke();
                        var skull = item != null ? item.GetComponent<Skull>() : null;
                        if (skull != null) skull.PutDown();
                    }
                    // Readable/ReadableFlipper are personal UI, and Torch.Update
                    // follows the local singleton. Native local input already ran
                    // those components; never broadcast SendMessage to them again.
                    eventZones.Clear();
                    foreach (var zone in oldZones) if (zone != null) eventZones.Add(zone);
                    if (item != null) foreach (var zone in item.GetComponentsInParent<ItemPlaceZone>(true)) if (zone != null) eventZones.Add(zone);
                    foreach (var zone in eventZones) zone.CheckItem();
                    AcknowledgeZones();
                    if (item != null)
                        BloodlinkPlugin.Instance?.AcknowledgeNativeMechanism(state.Action == ItemAction.PickUp ? item.onPickUp : item.onPutDown);
                }
                else if (state.Initial)
                {
                    // Reconcile zone latches/collider without replaying OnCorrectUse,
                    // arena counters, spawned altar effects or pickup history.
                    eventZones.Clear();
                    foreach (var zone in oldZones) if (zone != null) eventZones.Add(zone);
                    foreach (var zone in item.GetComponentsInParent<ItemPlaceZone>(true)) if (zone != null) eventZones.Add(zone);
                    foreach (var zone in eventZones)
                    {
                        var placed = zone.GetComponentInChildren<ItemIdentifier>();
                        zone.acceptedItemPlaced = placed != null && placed.itemType == zone.acceptedItemType;
                        if (zone.col != null) zone.col.enabled = placed == null;
                        if (placed != null && zone.acceptedItemPlaced) placed.ipz = zone;
                    }
                    var skull = item.GetComponent<Skull>();
                    if (skull != null)
                    {
                        if (item.ipz != null && item.ipz.acceptedItemPlaced && state.OwnerId == 0) skull.OnCorrectUse();
                        else skull.OffCorrectUse();
                    }
                }
                return true;
            }
            finally { eventZones.Clear(); EndScenario(null); applyDepth--; }
        }

        internal void FixedUpdate(NetworkService n, float dt)
        {
            if (n == null || n.IsHost || !Ready(n)) return;
            foreach (var rig in rigs.Values)
            {
                var state = rig.RemotePose;
                if (rig.Item == null || state == null || state.OwnerId != 0 || state.Kinematic ||
                    !string.IsNullOrEmpty(state.ParentPath) || !rig.Item.gameObject.activeInHierarchy ||
                    rig.Bodies.Length != 1 || predictedSequences.ContainsKey(Key(state))) continue;
                var body = rig.Bodies[0];
                if (body == null || !body.isKinematic || body.gameObject != rig.Item.gameObject) continue;
                var target = state.Position + state.Velocity * Mathf.Clamp(Time.unscaledTime - rig.ReceivedAt, 0f, .1f);
                if ((target - body.position).sqrMagnitude > 36f) body.position = target;
                else body.MovePosition(Vector3.MoveTowards(body.position, target, Mathf.Max(20f, state.Velocity.magnitude + 10f) * dt));
                body.MoveRotation(Quaternion.Slerp(body.rotation, state.Rotation, 1f - Mathf.Exp(-20f * dt)));
            }
        }

        private static void ReleasePersonalPresentation(ItemIdentifier item)
        {
            // These callbacks are local UI, not shared world events. They need
            // cleanup when host arbitration removes a locally predicted item.
            var readable = item.GetComponent<Readable>();
            if (readable != null) readable.PutDown();
            var flipper = item.GetComponent<ReadableFlipper>();
            if (flipper != null) flipper.PutDown();
            var torch = item.GetComponent<Torch>();
            if (torch != null && torch.torchLight != null) torch.PutDown();
        }

        private void AcknowledgeZones()
        {
            var plugin = BloodlinkPlugin.Instance; if (plugin == null) return;
            foreach (var zone in eventZones)
            {
                if (zone == null) continue;
                if (zone.activateOnSuccess != null) foreach (var obj in zone.activateOnSuccess) plugin.AcknowledgeNativeObject(obj);
                if (zone.deactivateOnSuccess != null) foreach (var obj in zone.deactivateOnSuccess) plugin.AcknowledgeNativeObject(obj);
                if (zone.activateOnFailure != null) foreach (var obj in zone.activateOnFailure) plugin.AcknowledgeNativeObject(obj);
            }
        }

        private void RestoreReplicas()
        {
            FistControl fist;
            MonoSingleton<FistControl>.TryGetInstance(out fist);
            foreach (var rig in new List<ItemRig>(rigs.Values))
            {
                if (rig.Item == null || !rig.AppliedReplica || fist != null && fist.heldObject == rig.Item) continue;
                bool wasHeld = rig.Item.pickedUp;
                if (wasHeld)
                {
                    // A remote hand ceases to exist on disconnect. Drop only its
                    // representation; do not replay puzzle events during cleanup.
                    rig.Item.pickedUp = false;
                    rig.Item.transform.SetParent(null, true);
                    rig.Item.transform.localScale = rig.Item.reverseTransformSettings ? Vector3.one : rig.Item.putDownScale;
                    foreach (var target in rig.Transforms) if (target != null) target.gameObject.layer = 22;
                    foreach (var collider in rig.Colliders) if (collider != null) collider.enabled = true;
                }
                bool kinematic = !wasHeld && rig.Kinematic;
                foreach (var body in rig.Bodies) if (body != null) body.isKinematic = kinematic;
            }
            rigs.Clear(); rigsByKey.Clear(); priorLocalZones.Clear(); predictedSequences.Clear(); lastPoseSent.Clear(); createdCopies.Clear(); eventZones.Clear();
        }
    }
}
