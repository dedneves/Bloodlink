using System;
using System.Collections.Generic;
using Sandbox;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal sealed partial class SceneObjectStateSync
    {
        private sealed class PhysicsEntry
        {
            internal Rigidbody Body;
            internal string Scene, Path;
            internal byte Index;
            internal bool Confirmed, OriginalKinematic, KinematicApplied, InvalidWarned;
            internal float FirstClaim, LastSent, CheckAt, MovedAt;
            internal SceneObjectState Last;
        }
        private readonly Dictionary<Rigidbody, PhysicsEntry> ownedPhysics = new Dictionary<Rigidbody, PhysicsEntry>();
        private readonly List<PhysicsEntry> physicsWork = new List<PhysicsEntry>();
        private readonly ReliableEventSequenceTracker forceSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter forceRate = new DamageRequestRateLimiter(128, 240);
        private uint forceSequence;
        private int physicsBudgetCursor;
        private float nextPhysicsTick;
        private static bool PhysicsReady(NetworkService n) => n != null && n.IsConnected && n.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);

        private readonly Dictionary<Rigidbody, BodyEligibility> bodyEligibility = new Dictionary<Rigidbody, BodyEligibility>();
        private struct BodyEligibility { internal bool Eligible; internal float Until; }
        private bool SimpleBody(Rigidbody body)
        {
            if (body == null) return false;
            BodyEligibility cached;
            if (bodyEligibility.TryGetValue(body, out cached) && Time.unscaledTime < cached.Until) return cached.Eligible;
            bool eligible = InspectSimpleBody(body);
            if (bodyEligibility.Count >= 4096) bodyEligibility.Clear();
            bodyEligibility[body] = new BodyEligibility { Eligible = eligible,
                // Walking parents, children and scripts of a body costs more than all
                // the rest of its synchronisation, and the answer hardly ever changes.
                Until = Time.unscaledTime + 10f + (body.GetInstanceID() & 7) };
            return eligible;
        }
        private static bool InspectSimpleBody(Rigidbody body)
        {
            if (body == null || !body.gameObject.scene.IsValid() || !SceneObjectIdentity.IsCurrentScene(body.gameObject.scene.name) ||
                !SceneObjectIdentity.HasPrimedIdentity(body.transform) || !ShouldTrack(body.gameObject) ||
                body.GetComponentInParent<MovingPlatform>(true) != null || body.GetComponentInParent<Elevator>(true) != null ||
                body.GetComponentInParent<Train.Tram>(true) != null ||
                body.GetComponentInChildren<TerribleTasteBook>(true) != null || body.GetComponentInParent<ItemIdentifier>(true) != null) return false;
            if (body.transform.parent != null && body.transform.parent.GetComponentInParent<Rigidbody>(true) != null) return false;
            foreach (var child in body.GetComponentsInChildren<Rigidbody>(true)) if (child != body) return false;
            if (body.GetComponentInChildren<Joint>(true) != null) return false;
            foreach (var behaviour in body.GetComponentsInChildren<MonoBehaviour>(true))
                if (!(behaviour is Breakable || behaviour is Glass || behaviour is BreakOnImpact ||
                    behaviour is OutdoorsChecker || behaviour is SandboxProp)) return false;
            return true;
        }
        private PhysicsEntry Claim(Rigidbody body, bool confirmed)
        {
            PhysicsEntry entry;
            if (!ownedPhysics.TryGetValue(body, out entry))
            {
                string scene, path; byte index;
                if (!SceneObjectIdentity.TryBuild(body, out scene, out path, out index)) return null;
                entry = new PhysicsEntry
                {
                    Body = body,
                    Scene = scene,
                    Path = path,
                    Index = index,
                    OriginalKinematic = body.isKinematic,
                    FirstClaim = Time.unscaledTime
                };
                ownedPhysics.Add(body, entry);
            }
            entry.Confirmed |= confirmed;
            return entry;
        }
        internal bool RouteForce(Rigidbody body, Vector3 value, Vector3 point, ForceMode mode, PropForceAction action, NetworkService n)
        {
            if (body == null || !PhysicsReady(n) || IsApplyingRemote ||
                !n.IsHost && (ItemSync.IsApplyingScenario || WorldObjectSync.IsApplyingRemote ||
                    ULTRAKILL.Bloodlink.Enemies.EnemySyncRegistry.IsReplayingAuthoritativeDamage) || !PropForceCodec.ValidVector(value, 100000f) || !PropForceCodec.ValidVector(point, 100000f)) return false;
            var plugin = BloodlinkPlugin.Instance;
            bool item = plugin != null && plugin.ItemSync.AllowsExternalForce(body);
            PhysicsEntry existing;
            if (!item && (!SimpleBody(body) || body.isKinematic && !ownedPhysics.TryGetValue(body, out existing))) return false;
            if (n.IsHost)
            {
                if (!body.isKinematic && !item) Claim(body, true);
                return false; // Keep the native host force exactly once.
            }
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(body, out scene, out path, out index)) return false;
            unchecked { if (++forceSequence == 0) forceSequence = 1; }
            var request = new PropForceRequest
            {
                Sequence = forceSequence,
                Scene = scene,
                Path = path,
                Index = index,
                Action = action,
                Mode = mode,
                Value = value,
                Point = point
            };
            byte[] payload;
            try { payload = PropForceCodec.Encode(request); }
            catch (System.IO.InvalidDataException) { return false; }
            catch (System.Text.EncoderFallbackException) { return false; }
            if (!n.SendToHost(MessageType.PropForceRequest, payload)) return false;
            if (!item) Claim(body, false);
            return true;
        }
        internal void ReceiveForce(uint sender, byte[] payload, NetworkService n)
        {
            PlayerSnapshot actor;
            if (!n.IsHost || !PhysicsReady(n) || !SceneLoadPatch.CanDriveMechanisms(sender) || !n.HasFreshPlayerSnapshot(sender, .75f) ||
                !n.Players.TryGetValue(sender, out actor) || actor == null || actor.Health == 0 || (actor.MovementFlags & 4) != 0) return;
            var request = PropForceCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(request.Scene) || !forceRate.TryAccept(sender, n.NetworkTimeSeconds) ||
                !forceSequences.TryAccept(sender, request.Sequence)) return;
            var body = SceneObjectIdentity.Resolve<Rigidbody>(request.Scene, request.Path, request.Index);
            if (body == null || !body.gameObject.activeInHierarchy) return;
            var plugin = BloodlinkPlugin.Instance;
            bool item = plugin != null && plugin.ItemSync.AllowsExternalForce(body);
            if (!item && !SimpleBody(body)) return;
            bool allowed = !body.isKinematic && AcceptableForce(body, request) && (actor.Position - body.worldCenterOfMass).sqrMagnitude <= 600f * 600f;
            if (request.Action == PropForceAction.AtPoint && (body.ClosestPointOnBounds(request.Point) - request.Point).sqrMagnitude > 64f) allowed = false;
            if (!allowed)
            {
                if (!item) SendPhysicsPose(body, n, sender, ownedPhysics.ContainsKey(body));
                return;
            }
            if (!item) Claim(body, true);
            switch (request.Action)
            {
                case PropForceAction.Add: body.AddForce(request.Value, request.Mode); break;
                case PropForceAction.AtPoint: body.AddForceAtPosition(request.Value, request.Point, request.Mode); break;
                case PropForceAction.Velocity: body.velocity = request.Value; break;
            }
        }
        // Bound the resulting linear speed, not just the raw value: Impulse and
        // Force depend on mass, while VelocityChange and Acceleration do not.
        private static bool AcceptableForce(Rigidbody body, PropForceRequest request)
        {
            Vector3 change = request.Value;
            if (request.Action == PropForceAction.Velocity) return PropForceCodec.ValidVector(change, 1000f);
            if (request.Mode == ForceMode.Force || request.Mode == ForceMode.Impulse)
            {
                float mass = body.mass;
                if (float.IsNaN(mass) || float.IsInfinity(mass) || mass <= 0f) return false;
                change /= mass;
            }
            if (request.Mode == ForceMode.Force || request.Mode == ForceMode.Acceleration) change *= Time.fixedDeltaTime;
            return PropForceCodec.ValidVector(body.velocity + change, 1000f);
        }
        private void ResetPhysics()
        {
            foreach (var entry in ownedPhysics.Values)
                if (entry.Body != null && entry.KinematicApplied) entry.Body.isKinematic = entry.OriginalKinematic;
            ownedPhysics.Clear(); bodyEligibility.Clear(); physicsWork.Clear(); forceSequences.Clear(); forceRate.Clear();
            forceSequence = 0; physicsBudgetCursor = 0; nextPhysicsTick = 0;
        }
        private SceneObjectState PhysicsPose(Rigidbody body, bool controlled)
        {
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(body, out scene, out path, out index)) return null;
            NextSequence();
            return new SceneObjectState
            {
                Sequence = sequence,
                OwnerId = 1,
                Operation = SceneObjectOperation.Pose,
                Scene = scene,
                Path = path,
                Position = body.position,
                Rotation = body.rotation,
                Velocity = body.isKinematic ? Vector3.zero : body.velocity,
                AngularVelocity = body.isKinematic ? Vector3.zero : body.angularVelocity,
                Active = body.gameObject.activeSelf,
                HostPhysics = controlled,
                BodyKinematic = controlled && body.isKinematic
            };
        }
        private void SendPhysicsPose(Rigidbody body, NetworkService n, uint recipient, bool controlled)
        {
            var state = PhysicsPose(body, controlled); if (state == null) return;
            unchecked { if (++revision == 0) revision = 1; }
            state.Revision = revision;
            try { n.SendToPlayer(recipient, MessageType.SceneObjectState, SceneObjectStateCodec.Encode(state)); }
            catch (System.IO.InvalidDataException error)
            {
                PhysicsEntry entry;
                if (ownedPhysics.TryGetValue(body, out entry)) WarnInvalidPose(entry, error);
            }
        }
        private void LearnPhysicsState(Rigidbody body, SceneObjectState state)
        {
            if (!state.HostPhysics)
            {
                PhysicsEntry old;
                if (ownedPhysics.TryGetValue(body, out old))
                { if (old.KinematicApplied) body.isKinematic = old.OriginalKinematic; ownedPhysics.Remove(body); }
                return;
            }
            var entry = Claim(body, true); if (entry == null) return;
            entry.KinematicApplied = true;
            body.isKinematic = state.BodyKinematic;
        }
        private void UpdatePhysics(NetworkService n)
        {
            if (n == null || !n.IsConnected) { if (ownedPhysics.Count > 0 || bodyEligibility.Count > 0) ResetPhysics(); return; }
            if (!PhysicsReady(n) || Time.unscaledTime < nextPhysicsTick) return;
            nextPhysicsTick = Time.unscaledTime + .05f;
            physicsWork.Clear(); physicsWork.AddRange(ownedPhysics.Values);
            if (physicsWork.Count == 0) return;
            int count = physicsWork.Count, budget = Math.Min(32, count);
            for (int i = 0; i < budget; i++)
            {
                var entry = physicsWork[(physicsBudgetCursor + i) % count]; var body = entry.Body;
                if (body == null) { ownedPhysics.Remove(body); continue; }
                if (!n.IsHost)
                {
                    if (!entry.Confirmed && Time.unscaledTime - entry.FirstClaim > 1f) ownedPhysics.Remove(body);
                    continue;
                }
                if (!body.gameObject.activeInHierarchy) continue;
                // Stopped here, and with it on every guest.
                if (OutOfWorldGuard.Lost(body)) OutOfWorldGuard.Park(body);
                float now = Time.unscaledTime;
                bool valid = true;
                if (now >= entry.CheckAt) { entry.CheckAt = now + 5f; valid = SimpleBody(body); }
                if (!valid)
                {
                    var released = PhysicsPose(body, false);
                    if (released != null)
                    {
                        try { Commit(released, n); }
                        catch (System.IO.InvalidDataException error) { WarnInvalidPose(entry, error); }
                    }
                    ownedPhysics.Remove(body); continue;
                }
                // Most props lie still: decided on the body itself, before a path is
                // looked up or a message built. The repeat only covers a lost packet.
                bool moved = entry.Last == null || PhysicsPoseChanged(entry.Last, body);
                if (moved) entry.MovedAt = now;
                else if (now - entry.LastSent < PropRepairPolicy.Interval(now - entry.MovedAt, body.IsSleeping())) continue;
                var state = PhysicsPose(body, true);
                if (state == null) continue;
                try
                {
                    if (entry.Last == null) Commit(state, n); else CommitPose(state, n);
                    entry.Last = state; entry.LastSent = Time.unscaledTime;
                }
                catch (System.IO.InvalidDataException error)
                { WarnInvalidPose(entry, error); }
            }
            physicsBudgetCursor = (physicsBudgetCursor + budget) % count;
        }
        private static void WarnInvalidPose(PhysicsEntry entry, System.IO.InvalidDataException error)
        {
            if (entry.InvalidWarned) return;
            entry.InvalidWarned = true;
            Debug.LogWarning("Bloodlink invalid prop pose: " + entry.Path + ": " + error.Message);
        }
        private static bool PhysicsPoseChanged(SceneObjectState a, Rigidbody b)
        {
            bool kinematic = b.isKinematic;
            return a.BodyKinematic != kinematic || (a.Position - b.position).sqrMagnitude > .0004f || Quaternion.Angle(a.Rotation, b.rotation) > 1f ||
                (a.Velocity - (kinematic ? Vector3.zero : b.velocity)).sqrMagnitude > .01f ||
                (a.AngularVelocity - (kinematic ? Vector3.zero : b.angularVelocity)).sqrMagnitude > .01f;
        }
    }
}
