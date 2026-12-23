using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Host-authoritative state for native scene interactions and movable props.
    internal sealed partial class SceneObjectStateSync
    {
        private sealed class TrackedObject { public GameObject Target; public SceneObjectState Last; public int InstanceId; }
        private sealed class DeferredState { public SceneObjectState State; public float ExpiresAt; public float NextAttemptAt; public int Attempts; }
        private readonly Dictionary<string, SceneObjectState> states = new Dictionary<string, SceneObjectState>(StringComparer.Ordinal);
        private readonly Dictionary<string, uint> appliedRevisions = new Dictionary<string, uint>(StringComparer.Ordinal);
        // What was last sent about a loose body, by instance: compared before its
        // path is looked up.
        private struct SentPose { internal Vector3 Position, Velocity, Spin; internal Quaternion Rotation; internal float At; internal byte Repeats; }
        private readonly Dictionary<int, SentPose> sentPoses = new Dictionary<int, SentPose>();
        private readonly HashSet<int> rejectedBodies = new HashSet<int>();
        private readonly Dictionary<string, DeferredState> deferredStates = new Dictionary<string, DeferredState>(StringComparer.Ordinal);
        private readonly List<string> deferredRetryKeys = new List<string>();
        private int deferredRetryCursor;
        private readonly Dictionary<string, TrackedObject> lifecycleByKey = new Dictionary<string, TrackedObject>(StringComparer.Ordinal);
        private readonly List<TrackedObject> lifecycleObjects = new List<TrackedObject>();
        private readonly List<Rigidbody> physicsBodies = new List<Rigidbody>();
        private readonly HashSet<int> knownInstanceIds = new HashSet<int>();
        private readonly HashSet<string> destroyedObjects = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<uint, float> senderLastAction = new Dictionary<uint, float>();
        private readonly ReliableEventSequenceTracker requestSequences = new ReliableEventSequenceTracker();
        private readonly RequestReceiptJournal receipts = new RequestReceiptJournal();
        private uint sequence;
        private uint revision;
        private int poseCursor;
        private int lifecycleCursor = -1;
        private float nextLifecycleScan;
        private float nextPoseUpdate;
        private float nextDiscoveryAt;
        private float nextDeferredRetryAt;
        private static int applyDepth;

        internal static bool IsApplyingRemote => applyDepth > 0;
        public string Diagnostics => "scene objects: states=" + states.Count + ", deferred=" + deferredStates.Count +
            ", tracked=" + lifecycleObjects.Count + ", bodies=" + physicsBodies.Count;

        public void Reset()
        {
            ResetPhysics();
            states.Clear(); appliedRevisions.Clear(); sentPoses.Clear(); rejectedBodies.Clear(); deferredStates.Clear(); deferredRetryKeys.Clear(); deferredRetryCursor = 0; lifecycleByKey.Clear(); lifecycleObjects.Clear();
            physicsBodies.Clear(); knownInstanceIds.Clear(); destroyedObjects.Clear(); senderLastAction.Clear();
            requestSequences.Clear(); receipts.Clear(); sequence = revision = 0; poseCursor = 0;
            lifecycleCursor = -1;
            nextLifecycleScan = nextPoseUpdate = nextDiscoveryAt = nextDeferredRetryAt = 0f; applyDepth = 0;
            PrimeScene();
        }

        internal void OnSceneChanged() { Reset(); }
        internal void InvalidateDiscovery() { nextDiscoveryAt = 0f; rejectedBodies.Clear(); }
        // A respawn rebuilt these rooms from their template on this client. The
        // resync repeats the same revisions, which would be ignored as applied.
        internal void ForgetApplied(List<string> roomPaths)
        {
            foreach (var key in new List<string>(appliedRevisions.Keys))
            {
                int start = key.IndexOf('|');
                if (start >= 0 && NativeEventRelayPolicy.IsUnderAny(key, start + 1, roomPaths)) appliedRevisions.Remove(key);
            }
        }

        internal void PrimeScene()
        {
            lifecycleByKey.Clear(); lifecycleObjects.Clear(); physicsBodies.Clear(); knownInstanceIds.Clear(); rejectedBodies.Clear();
            DiscoverSceneObjects();
        }

        private static bool IsTrackedComponentName(string name)
        {
            return name == "Breakable" || name == "Glass" || name == "ItemIdentifier" || name == "WeaponPickUp" ||
                name == "AltPickUp" || name == "Bonus" || name == "Skull" || name == "Door" || name == "CheckPoint" ||
                name == "ActivateArena" || name == "ActivateNextWave" || name == "ItemPlaceZone" || name == "ItemTrigger" ||
                name == "BreakOnImpact" || name == "DualWieldPickup" || name == "ClashModePickup" || name == "BaitItem" || name == "TeleportItem";
        }

        private enum OwnerKind : byte { Neutral, Interactive, Elsewhere }
        private static readonly Dictionary<Type, OwnerKind> ownerKinds = new Dictionary<Type, OwnerKind>();
        private static readonly List<Component> ownerScratch = new List<Component>();
        private static OwnerKind KindOf(Type type)
        {
            if (ownerKinds.TryGetValue(type, out var kind)) return kind;
            var name = type.Name;
            kind = name == "EnemyIdentifier" || name == "NewMovement" || name == "Canvas" || name == "RemotePlayerVisual" || name == "Coin" || name == "ChessPiece" || name == "ChessManager" ||
                name.IndexOf("Projectile", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Bullet", StringComparison.OrdinalIgnoreCase) >= 0 ? OwnerKind.Elsewhere
                : IsTrackedComponentName(name) ? OwnerKind.Interactive : OwnerKind.Neutral;
            ownerKinds[type] = kind;
            return kind;
        }

        internal static bool ShouldTrack(GameObject target)
        {
            if (target == null || !target.scene.IsValid() || target.scene.name == "DontDestroyOnLoad") return false;
            if (SceneObjectIdentity.IsCheckpointBackup(target.transform)) return false;
            if (LocalViewCulling.OwnsObject(target)) return false;
            if (RoomStreaming.IsRoomRoot(target)) return false;
            // Campaign weapon rewards are per player. Hiding/destroying one
            // player's pickup must not remove everyone else's collectible copy.
            // activateOnPickup and puzzle targets remain separate shared objects.
            if (target.GetComponentInParent<WeaponPickUp>(true) != null || target.GetComponentInParent<AltPickUp>(true) != null) return false;
            // Projectile pooling/destruction is frequent. Dedicated projectile and
            // chess authorities own these objects; reject before costly subtree
            // searches and generic scene identity traversal.
            if (target.GetComponent<Projectile>() != null || target.GetComponent<Nail>() != null ||
                target.GetComponent<Coin>() != null || target.GetComponent<Grenade>() != null ||
                target.GetComponent<Explosion>() != null || target.GetComponent<ChessPiece>() != null ||
                target.GetComponent<ChessManager>() != null) return false;
            // A checkpoint keeps whole room templates far outside the level and
            // replaces their live copies on a solo restart. Never interpret those
            // room containers or gore-distance culling roots as shared props.
            if (target.GetComponentInChildren<GoreZone>(true) != null) return false;
            if (target.GetComponentInChildren<NewMovement>(true) != null ||
                target.GetComponentInChildren<ULTRAKILL.Bloodlink.Players.RemotePlayerVisual>(true) != null) return false;
            var hasPhysicsBody = target.GetComponent<Rigidbody>() != null && !target.GetComponent<Rigidbody>().isKinematic;
            var interactive = false;
            var current = target.transform;
            while (current != null)
            {
                if (current.name.EndsWith("(Clone)", StringComparison.Ordinal) && !SceneObjectIdentity.HasPrimedIdentity(current)) return false;
                current.GetComponents(ownerScratch);
                foreach (var component in ownerScratch)
                {
                    if (component == null) continue;
                    var kind = KindOf(component.GetType());
                    if (kind == OwnerKind.Elsewhere) return false;
                    if (kind == OwnerKind.Interactive) interactive = true;
                }
                current = current.parent;
            }
            // Scene-authored props and their activation parents also participate.
            // Effects, players, UI and enemy replicas have dedicated authorities.
            return interactive || hasPhysicsBody || (SceneObjectIdentity.HasPrimedIdentity(target.transform) &&
                (target.GetComponentInChildren<Collider>(true) != null || target.GetComponentInChildren<Renderer>(true) != null));
        }

        internal SceneObjectState Capture(GameObject target, SceneObjectOperation operation, bool active, float delay = 0f)
        {
            if (IsApplyingRemote || !string.IsNullOrEmpty(SceneHelper.PendingScene) || !ShouldTrack(target)) return null;
            return CaptureKnown(target, operation, active, delay);
        }

        private static SceneObjectState CaptureKnown(GameObject target, SceneObjectOperation operation, bool active, float delay = 0f)
        {
            if (target == null || !target.scene.IsValid()) return null;
            string path;
            if (!SceneObjectIdentity.TryBuildPath(target.transform, out path)) return null;
            var body = target.GetComponent<Rigidbody>();
            return new SceneObjectState
            {
                Operation = operation,
                Scene = target.scene.name,
                Path = path,
                Position = target.transform.position,
                Rotation = target.transform.rotation,
                Velocity = body != null ? body.velocity : Vector3.zero,
                Active = active,
                Delay = delay
            };
        }

        internal SceneObjectState CaptureComponent(Component target, float delay = 0f)
        {
            if (target == null || IsApplyingRemote || !string.IsNullOrEmpty(SceneHelper.PendingScene) || !ShouldTrack(target.gameObject)) return null;
            if (LevelProgressionCoordinator.EndsItself(target.GetType().FullName) && BloodlinkPlugin.Instance != null && !BloodlinkPlugin.Instance.IsHost) return null;
            var components = target.GetComponents(target.GetType());
            var index = Array.IndexOf(components, target);
            string path;
            if (index < 0 || index > byte.MaxValue || !SceneObjectIdentity.TryBuildPath(target.transform, out path)) return null;
            var body = target.GetComponent<Rigidbody>();
            return new SceneObjectState
            {
                Operation = SceneObjectOperation.Destroy,
                Scene = target.gameObject.scene.name,
                Path = path,
                ComponentType = target.GetType().FullName,
                ComponentIndex = (byte)index,
                Position = target.transform.position,
                Rotation = target.transform.rotation,
                Velocity = body != null ? body.velocity : Vector3.zero,
                Delay = delay
            };
        }

        internal void CommitLocal(SceneObjectState state, NetworkService network)
        {
            if (state == null || network == null || !network.IsConnected || IsApplyingRemote) return;
            if (state.Operation == SceneObjectOperation.Destroy) destroyedObjects.Add(Key(state));
            else if (state.Operation == SceneObjectOperation.SetActive) UpdateTrackedLifecycle(state);
            NextSequence(); state.Sequence = sequence; state.OwnerId = network.LocalPlayerId;
            // Runs inside the game's own Destroy and SetActive: an object that
            // cannot be described must not stop the rest of that call.
            if (network.IsHost) Commit(state, network);
            else if (SceneObjectStateCodec.TryEncode(state, out var payload)) network.SendToHost(MessageType.SceneObjectRequest, payload);
        }

        internal void HandleRequest(uint sender, byte[] payload, NetworkService network)
        {
            if (network == null || !network.IsHost || !network.Players.ContainsKey(sender)) return;
            var request = SceneObjectStateCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(request.Scene) || request.Revision != 0 || request.HostPhysics || request.BodyKinematic) return;
            if (request.Operation == SceneObjectOperation.Pose) { HandlePoseRequest(sender, request, network); return; }
            byte[] previous;
            if (receipts.TryGet(sender, request.Sequence, out previous))
            { network.SendToPlayer(sender, MessageType.SceneObjectState, previous); return; }
            if (!requestSequences.TryAccept(sender, request.Sequence)) return;
            var now = Time.unscaledTime; float last;
            if (senderLastAction.TryGetValue(sender, out last) && now - last < 0.015f) return;
            senderLastAction[sender] = now;
            var player = network.Players[sender];
            var target = SceneObjectIdentity.Resolve<Transform>(request.Scene, request.Path, 0);
            if (player == null || target == null || !ShouldTrack(target.gameObject) || (player.MovementFlags & 4) != 0 ||
                (player.Position - target.position).sqrMagnitude > 600f * 600f) return;
            // A guest's copy of an encounter, door or checkpoint can end on its own;
            // that never removes the host's, which still has to run it.
            if (HoldsProgression(target, request)) return;
            request.OwnerId = sender;
            ApplyNative(target.gameObject, request);
            var receipt = Commit(request, network);
            if (receipt != null) receipts.Record(sender, request.Sequence, receipt);
        }

        private static bool HoldsProgression(Transform target, SceneObjectState request)
        {
            if (request.Operation == SceneObjectOperation.SetActive && request.Active) return false;
            if (!string.IsNullOrEmpty(request.ComponentType))
                return request.ComponentType == nameof(Door) || request.ComponentType == nameof(CheckPoint) || request.ComponentType == nameof(FinalPit) ||
                    request.ComponentType == nameof(FinalDoor) || LevelProgressionCoordinator.EndsItself(request.ComponentType);
            return target.GetComponentInChildren<ActivateArena>(true) != null || target.GetComponentInChildren<ActivateNextWave>(true) != null ||
                target.GetComponentInChildren<ActivateNextWaveHP>(true) != null || target.GetComponentInChildren<CheckPoint>(true) != null ||
                target.GetComponentInChildren<FinalPit>(true) != null || target.GetComponentInChildren<FinalDoor>(true) != null ||
                request.Operation == SceneObjectOperation.Destroy && target.GetComponentInChildren<Door>(true) != null;
        }

        private void HandlePoseRequest(uint sender, SceneObjectState request, NetworkService network)
        {
            if (!PhysicsReady(network) || !network.HasFreshPlayerSnapshot(sender, .75f) || !SceneLoadPatch.CanDriveMechanisms(sender) ||
                !requestSequences.TryAccept(sender, request.Sequence)) return;
            var now = Time.unscaledTime; float last;
            if (senderLastAction.TryGetValue(sender | 0x80000000u, out last) && now - last < 0.01f) return;
            senderLastAction[sender | 0x80000000u] = now;
            var player = network.Players[sender];
            var target = SceneObjectIdentity.Resolve<Transform>(request.Scene, request.Path, 0);
            if (player == null || target == null || player.Health == 0 || (player.MovementFlags & 4) != 0 || (player.Position - target.position).sqrMagnitude > 35f * 35f) return;
            var body = target.GetComponent<Rigidbody>();
            if (body != null && SimpleBody(body))
            {
                Claim(body, true);
                SendPhysicsPose(body, network, sender, true);
                return;
            }
            if (body == null || ownedPhysics.ContainsKey(body) || body.GetComponentInParent<Train.Tram>(true) != null ||
                (request.Position - body.position).sqrMagnitude > 35f * 35f || request.Velocity.sqrMagnitude > 1000000f || request.AngularVelocity.sqrMagnitude > 1000000f ||
                BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.ItemSync.OwnsBody(body) || body.GetComponentInParent<MovingPlatform>() != null || body.GetComponentInParent<Elevator>() != null || body.GetComponentInChildren<TerribleTasteBook>(true) != null || !knownInstanceIds.Contains(body.GetInstanceID())) return;
            request.OwnerId = sender; ApplyNative(target.gameObject, request);
            // The party now has this pose: the next scan compares with it, not with an older one.
            sentPoses.Remove(body.GetInstanceID());
            CommitPose(request, network);
        }

        private byte[] Commit(SceneObjectState state, NetworkService network)
        {
            unchecked { if (++revision == 0) revision = 1; }
            state.Revision = revision;
            if (!SceneObjectStateCodec.TryEncode(state, out var payload)) return null;
            states[Key(state)] = state;
            if (state.Operation == SceneObjectOperation.Destroy) destroyedObjects.Add(Key(state));
            else if (state.Operation == SceneObjectOperation.SetActive) UpdateTrackedLifecycle(state);
            if (state.Operation != SceneObjectOperation.Destroy || !LevelProgressionCoordinator.EndsItself(state.ComponentType))
                network.BroadcastReliable(MessageType.SceneObjectState, payload);
            return payload;
        }

        internal void Receive(byte[] payload, NetworkService network)
        {
            if (network == null || network.IsHost) return;
            var state = SceneObjectStateCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene) || state.Revision == 0) return;
            var key = Key(state); uint previous;
            if (appliedRevisions.TryGetValue(key, out previous) && unchecked((int)(state.Revision - previous)) <= 0) return;
            DeferredState queued;
            if (deferredStates.TryGetValue(key, out queued) && unchecked((int)(state.Revision - queued.State.Revision)) < 0) return;
            states[key] = state;
            if (!network.SceneSnapshotSyncReady)
            {
                deferredStates[key] = new DeferredState { State = state, ExpiresAt = Time.unscaledTime + 30f };
                return;
            }
            var target = SceneObjectIdentity.Resolve<Transform>(state.Scene, state.Path, 0);
            if (target == null)
            {
                deferredStates[key] = new DeferredState { State = state, ExpiresAt = Time.unscaledTime + 30f };
                return;
            }
            try
            {
                ApplyNative(target.gameObject, state);
                appliedRevisions[key] = state.Revision;
                deferredStates.Remove(key);
            }
            catch (Exception ex)
            {
                deferredStates[key] = new DeferredState { State = state, ExpiresAt = Time.unscaledTime + 30f };
                UnityEngine.Debug.LogWarning("Bloodlink scene-state apply deferred for " + state.Path + ": " + ex.Message);
            }
        }

        private void CommitPose(SceneObjectState state, NetworkService network)
        {
            unchecked { if (++revision == 0) revision = 1; }
            state.Revision = revision;
            if (!SceneObjectStateCodec.TryEncode(state, out var payload)) return;
            states[Key(state)] = state;
            network.BroadcastUnreliable(MessageType.SceneObjectState, payload);
        }

        internal void Update(NetworkService network)
        {
            UpdatePhysics(network);
            if (network == null || !network.IsConnected) return;
            if (network.IsHost && network.Players.Count <= 1)
            {
                // Nothing can observe these projections while the host is alone.
                // Keep discovery pending so the first client gets a fresh scan.
                nextDiscoveryAt = 0; nextLifecycleScan = 0; nextPoseUpdate = 0;
                return;
            }
            var now = Time.unscaledTime;
            if (network.SceneSnapshotSyncReady && now >= nextDeferredRetryAt && deferredStates.Count > 0)
            {
                // Each failed Resolve walks the hierarchy reading Transform.name
                // (one managed string per child). Retrying every deferred state every
                // 0.2 s made the client spend ~260 ms per frame once ~190 states
                // were waiting (3-4 FPS in 8-1). Retry within a per-frame time budget,
                // rotating through the queue, with per-state exponential back-off.
                nextDeferredRetryAt = now + 0.05f;
                if (deferredRetryCursor >= deferredRetryKeys.Count)
                { deferredRetryKeys.Clear(); deferredRetryKeys.AddRange(deferredStates.Keys); deferredRetryCursor = 0; }
                var budget = System.Diagnostics.Stopwatch.StartNew();
                while (deferredRetryCursor < deferredRetryKeys.Count && budget.Elapsed.TotalMilliseconds < 1.0)
                {
                    var key = deferredRetryKeys[deferredRetryCursor++];
                    DeferredState pending;
                    if (!deferredStates.TryGetValue(key, out pending)) continue;
                    if (now >= pending.ExpiresAt || !SceneObjectIdentity.IsCurrentScene(pending.State.Scene))
                    { deferredStates.Remove(key); continue; }
                    if (now < pending.NextAttemptAt) continue;
                    var target = SceneObjectIdentity.Resolve<Transform>(pending.State.Scene, pending.State.Path, 0);
                    if (target == null)
                    {
                        pending.Attempts++;
                        pending.NextAttemptAt = now + Math.Min(3f, 0.2f * (1 << Math.Min(pending.Attempts, 4)));
                        continue;
                    }
                    try
                    {
                        ApplyNative(target.gameObject, pending.State);
                        appliedRevisions[key] = pending.State.Revision;
                        deferredStates.Remove(key);
                    }
                    catch (Exception ex)
                    {
                        deferredStates.Remove(key);
                        UnityEngine.Debug.LogWarning("Bloodlink deferred scene-state apply failed for " + pending.State.Path + ": " + ex.Message);
                    }
                }
            }
            if (!network.SceneSnapshotSyncReady) return;
            if (now >= nextDiscoveryAt) DiscoverSceneObjects();
            PumpDiscovery();
            if (now >= nextLifecycleScan)
            {
                if (lifecycleCursor < 0) lifecycleCursor = lifecycleObjects.Count - 1;
                ScanLifecycleStates(network);
                nextLifecycleScan = lifecycleCursor < 0 ? now + 0.1f : now;
            }
            if (now < nextPoseUpdate || physicsBodies.Count == 0) return;
            nextPoseUpdate = now + 0.2f;
            var start = poseCursor % physicsBodies.Count;
            var inspected = 0; var sent = 0;
            while (inspected < Math.Min(64, physicsBodies.Count) && sent < 8)
            {
                int at = (start + inspected) % physicsBodies.Count; var body = physicsBodies[at]; inspected++;
                if (body == null)
                {
                    // Checkpoints replace whole rooms: do not carry the old bodies along.
                    physicsBodies[at] = physicsBodies[physicsBodies.Count - 1]; physicsBodies.RemoveAt(physicsBodies.Count - 1);
                    if (physicsBodies.Count == 0) { poseCursor = 0; return; }
                    continue;
                }
                if (!body.gameObject.activeInHierarchy || body.isKinematic || ownedPhysics.ContainsKey(body)) continue;
                int id = body.GetInstanceID();
                // Where it came to rest is told a few times more: the packet may be lost.
                bool repeat = false;
                if (sentPoses.TryGetValue(id, out var sentPose) && !PoseChanged(sentPose, body))
                {
                    if (!network.IsHost || !PropRepairPolicy.Repeats(sentPose.Repeats, now - sentPose.At)) continue;
                    repeat = true;
                }
                if (!body.gameObject.scene.IsValid() || !SceneObjectIdentity.IsCurrentScene(body.gameObject.scene.name) ||
                    body.GetComponentInParent<Train.Tram>(true) != null || BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.ItemSync.OwnsBody(body)) continue;
                if (network.IsHost && PhysicsReady(network) && SimpleBody(body))
                {
                    Claim(body, true);
                    continue;
                }
                var item = body.GetComponent<ItemIdentifier>();
                if (item != null && item.pickedUp) continue;
                if (item == null && OutOfWorldGuard.Lost(body) && SimpleBody(body)) { OutOfWorldGuard.Park(body); continue; }
                if (!SceneObjectStateCodec.CanEncodePose(body.position, body.rotation, body.velocity, body.angularVelocity)) continue;
                string path;
                if (!SceneObjectIdentity.TryBuildPath(body.transform, out path)) continue;
                var key = body.gameObject.scene.name + "|" + path + "|pose";
                var state = new SceneObjectState
                {
                    Operation = SceneObjectOperation.Pose,
                    Scene = body.gameObject.scene.name,
                    Path = path,
                    Position = body.position,
                    Rotation = body.rotation,
                    Velocity = body.velocity,
                    AngularVelocity = body.angularVelocity,
                    Active = true
                };
                if (network.IsHost)
                {
                    if (network.Players.Count <= 1) continue;
                    // A guest may have reported it since: that pose is then the last one.
                    if (!repeat && states.TryGetValue(key, out var previous) && !PoseChanged(previous, state)) { sentPoses[id] = PoseOf(state, now, PropRepairPolicy.Times); continue; }
                    state.OwnerId = network.LocalPlayerId; NextSequence(); state.Sequence = sequence;
                    CommitPose(state, network); sentPoses[id] = PoseOf(state, now, repeat ? (byte)(sentPose.Repeats + 1) : (byte)0); sent++;
                }
                else
                {
                    state.OwnerId = network.LocalPlayerId; NextSequence(); state.Sequence = sequence;
                    if (SceneObjectStateCodec.TryEncode(state, out var payload) && network.SendToHost(MessageType.SceneObjectRequest, payload))
                    { sentPoses[id] = PoseOf(state, now, PropRepairPolicy.Times); sent++; }
                }
            }
            poseCursor = (start + Math.Max(inspected, 1)) % physicsBodies.Count;
        }

        private static SentPose PoseOf(SceneObjectState state, float at, byte repeats) =>
            new SentPose { Position = state.Position, Rotation = state.Rotation, Velocity = state.Velocity, Spin = state.AngularVelocity, At = at, Repeats = repeats };
        private static bool PoseChanged(SentPose a, Rigidbody b) =>
            (a.Position - b.position).sqrMagnitude >= 0.04f || Quaternion.Angle(a.Rotation, b.rotation) >= 7f ||
            (a.Velocity - b.velocity).sqrMagnitude >= 1f || (a.Spin - b.angularVelocity).sqrMagnitude >= 1f;
        private static bool PoseChanged(SceneObjectState a, SceneObjectState b) =>
            a.HostPhysics != b.HostPhysics || a.BodyKinematic != b.BodyKinematic ||
            (a.AngularVelocity - b.AngularVelocity).sqrMagnitude >= 1f ||
            (a.Position - b.Position).sqrMagnitude >= 0.04f || Quaternion.Angle(a.Rotation, b.Rotation) >= 7f ||
            (a.Velocity - b.Velocity).sqrMagnitude >= 1f;

        private void ScanLifecycleStates(NetworkService network)
        {
            // Spread large maps across frames instead of pausing rendering for a
            // complete hierarchy scan; direct glass/wood mutations remain immediate.
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var inspected = 0; lifecycleCursor >= 0 && inspected < 2048 && !DiscoveryBudgetExpired(started, inspected); inspected++)
            {
                var i = lifecycleCursor--;
                var tracked = lifecycleObjects[i];
                if (tracked.Target == null)
                {
                    if (!destroyedObjects.Contains(Key(tracked.Last)))
                    {
                        var prior = tracked.Last;
                        CommitLocal(new SceneObjectState
                        {
                            Operation = SceneObjectOperation.Destroy,
                            Scene = prior.Scene,
                            Path = prior.Path,
                            Position = prior.Position,
                            Rotation = prior.Rotation,
                            Active = false
                        }, network);
                    }
                    lifecycleByKey.Remove(Key(tracked.Last)); knownInstanceIds.Remove(tracked.InstanceId);
                    lifecycleObjects.RemoveAt(i); continue;
                }
                var active = tracked.Target.activeSelf;
                if (RoomStreaming.IsRoomRoot(tracked.Target)) { tracked.Last.Active = active; continue; }
                if (tracked.Last.Active == active) continue;
                var state = CaptureKnown(tracked.Target, SceneObjectOperation.SetActive, active);
                if (state == null) continue;
                tracked.Last = state;
                CommitLocal(state, network);
            }
        }

        private readonly HashSet<GameObject> discoverySeen = new HashSet<GameObject>();
        private readonly Queue<GameObject> discoveryPending = new Queue<GameObject>();
        private Component[] discoveryComponents;
        private int discoveryStage = -1, discoveryCursor;

        private void DiscoverSceneObjects()
        {
            nextDiscoveryAt = Time.unscaledTime + 30f;
            discoverySeen.Clear(); discoveryPending.Clear();
            discoveryComponents = null; discoveryStage = discoveryCursor = 0;
            discoveryPatience = Time.unscaledTime + 5f; WantDiscoveryTypes();
        }
        private float discoveryPatience;

        // The index answers without the 10-20 ms native search per type, once its
        // first walk of the level is over; a slow walk falls back to the search.
        private static Component[] Components<T>(bool wait) where T : Component =>
            SceneIndex.TryGet<T>(true, true, out var known) ? known : wait ? null : SceneQuery.Find<T>(true);
        private static readonly Func<bool, Component[]>[] discoverySources =
        {
            Components<Breakable>,
            Components<Glass>,
            Components<ItemIdentifier>,
            Components<WeaponPickUp>,
            Components<AltPickUp>,
            Components<Bonus>,
            Components<Skull>,
            Components<Door>,
            Components<CheckPoint>,
            Components<ActivateArena>,
            Components<ActivateNextWave>,
            Components<ItemPlaceZone>,
            Components<ItemTrigger>,
            Components<BreakOnImpact>,
            Components<DualWieldPickup>,
            Components<ClashModePickup>,
            Components<BaitItem>,
            Components<TeleportItem>,
            // Always last: loose physics props.
            Components<Rigidbody>
        };
        private static int BodyStage => discoverySources.Length - 1;
        private static void WantDiscoveryTypes()
        {
            SceneIndex.Want<Breakable>(); SceneIndex.Want<Glass>(); SceneIndex.Want<ItemIdentifier>(); SceneIndex.Want<WeaponPickUp>(); SceneIndex.Want<AltPickUp>();
            SceneIndex.Want<Bonus>(); SceneIndex.Want<Skull>(); SceneIndex.Want<Door>(); SceneIndex.Want<CheckPoint>(); SceneIndex.Want<ActivateArena>();
            SceneIndex.Want<ActivateNextWave>(); SceneIndex.Want<ItemPlaceZone>(); SceneIndex.Want<ItemTrigger>(); SceneIndex.Want<BreakOnImpact>(); SceneIndex.Want<DualWieldPickup>();
            SceneIndex.Want<ClashModePickup>(); SceneIndex.Want<BaitItem>(); SceneIndex.Want<TeleportItem>(); SceneIndex.Want<Rigidbody>();
        }

        private static bool DiscoveryBudgetExpired(long started, int work) => work >= 16 &&
            (System.Diagnostics.Stopwatch.GetTimestamp() - started) * (1000d / System.Diagnostics.Stopwatch.Frequency) >= 1.5d;

        private void PumpDiscovery()
        {
            if (discoveryStage < 0) return;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            // At most one native type scan per frame. Native calls themselves
            // are indivisible; hierarchy processing after the call is bounded.
            if (discoveryComponents == null) discoveryComponents = discoverySources[discoveryStage](Time.unscaledTime < discoveryPatience);
            if (discoveryComponents == null) return;
            int work = 0;
            while (discoveryPending.Count > 0 && work < 128 && !DiscoveryBudgetExpired(started, work))
            { AddTrackedObject(discoveryPending.Dequeue()); work++; }
            while (discoveryCursor < discoveryComponents.Length && work < 128 && !DiscoveryBudgetExpired(started, work))
            {
                var component = discoveryComponents[discoveryCursor++]; work++;
                if (component == null || !SceneObjectIdentity.IsCurrentScene(component.gameObject.scene.name)) continue;
                if (discoveryStage == BodyStage)
                {
                    var body = component as Rigidbody;
                    if (body == null) continue;
                    int id = body.GetInstanceID();
                    if (knownInstanceIds.Contains(id) || rejectedBodies.Contains(id)) continue;
                    if (!SceneObjectIdentity.HasPrimedIdentity(body.transform) ||
                        body.GetComponentInParent<MovingPlatform>() != null || body.GetComponentInParent<Elevator>() != null || body.GetComponentInParent<Train.Tram>(true) != null ||
                        body.GetComponentInChildren<TerribleTasteBook>(true) != null || !ShouldTrack(body.gameObject))
                    { rejectedBodies.Add(id); continue; }
                    if (knownInstanceIds.Add(id)) physicsBodies.Add(body);
                    continue;
                }
                for (var target = component.transform; target != null; target = target.parent)
                {
                    if (RoomStreaming.IsRoomRoot(target.gameObject)) break;
                    if (!SceneObjectIdentity.HasPrimedIdentity(target)) continue;
                    if (!discoverySeen.Add(target.gameObject)) break;
                    discoveryPending.Enqueue(target.gameObject);
                }
            }
            if (discoveryCursor == discoveryComponents.Length && discoveryPending.Count == 0)
            {
                discoveryComponents = null; discoveryCursor = 0;
                if (++discoveryStage > BodyStage) { discoveryStage = -1; discoverySeen.Clear(); }
            }
        }

        private void AddTrackedObject(GameObject target)
        {
            if (target == null || !SceneObjectIdentity.HasPrimedIdentity(target.transform)) return;
            var id = target.GetInstanceID();
            if (knownInstanceIds.Contains(id) || !ShouldTrack(target) || !knownInstanceIds.Add(id)) return;
            var state = CaptureKnown(target, SceneObjectOperation.SetActive, target.activeSelf);
            if (state == null) { knownInstanceIds.Remove(id); return; }
            var tracked = new TrackedObject { Target = target, Last = state, InstanceId = id };
            lifecycleObjects.Add(tracked); lifecycleByKey[Key(state)] = tracked;
        }

        private void UpdateTrackedLifecycle(SceneObjectState state)
        {
            TrackedObject tracked;
            if (lifecycleByKey.TryGetValue(Key(state), out tracked) && tracked.Target != null) tracked.Last = state;
        }

        private void ApplyNative(GameObject target, SceneObjectState state)
        {
            if (target == null || LocalViewCulling.OwnsObject(target) || !ShouldTrack(target)) return;
            applyDepth++;
            try
            {
                switch (state.Operation)
                {
                    case SceneObjectOperation.SetActive:
                        if (target.activeSelf != state.Active) target.SetActive(state.Active);
                        UpdateTrackedLifecycle(state);
                        break;
                    case SceneObjectOperation.Destroy:
                        destroyedObjects.Add(Key(state));
                        if (!string.IsNullOrEmpty(state.ComponentType))
                        {
                            var found = 0;
                            foreach (var component in target.GetComponents<Component>())
                            {
                                if (component == null || component.GetType().FullName != state.ComponentType) continue;
                                if (found++ != state.ComponentIndex) continue;
                                // The cork takes itself off once the pond is draining.
                                if (component is Cork cork) CleaningSync.PullCork(cork);
                                else UnityEngine.Object.Destroy(component, state.Delay);
                                break;
                            }
                        }
                        else UnityEngine.Object.Destroy(target, state.Delay);
                        break;
                    case SceneObjectOperation.Pose:
                        // TramSync owns rail distance and pose. Generic body
                        // snapshots (including late baselines) must not fight it.
                        if (target.GetComponentInParent<Train.Tram>(true) != null) break;
                        var ownedBody = target.GetComponent<Rigidbody>();
                        if (ownedBody != null && BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.ItemSync.OwnsBody(ownedBody)) break;
                        var body = target.GetComponent<Rigidbody>();
                        if (body != null) LearnPhysicsState(body, state);
                        if (state.HostPhysics && body != null && (body.position - state.Position).sqrMagnitude < 64f)
                        {
                            body.position = Vector3.Lerp(body.position, state.Position, .65f);
                            body.rotation = Quaternion.Slerp(body.rotation, state.Rotation, .65f);
                        }
                        else target.transform.SetPositionAndRotation(state.Position, state.Rotation);
                        if (body != null && !body.isKinematic) { body.velocity = state.Velocity; body.angularVelocity = state.AngularVelocity; }
                        break;
                }
            }
            finally { applyDepth--; }
        }

        internal void ObserveAuthoritativeLifecycle(GameObject target)
        {
            if (target == null || !SceneObjectIdentity.HasPrimedIdentity(target.transform)) return;
            string path; if (!SceneObjectIdentity.TryBuildPath(target.transform, out path)) return;
            TrackedObject tracked;
            if (lifecycleByKey.TryGetValue(target.scene.name + "|" + path + "|lifecycle", out tracked)) tracked.Last.Active = target.activeSelf;
        }

        private readonly List<Transform> baselineDifferences = new List<Transform>();
        internal void SendCurrentToPlayer(NetworkService network, uint player)
        {
            if (network == null || !network.IsHost) return;
            // Solo hosting can postpone generic discovery. Preserve late joins:
            // compare against the scene's primed activeSelf values, rather than
            // adopting the host's already-mutated world as a new initial state.
            SceneObjectIdentity.CollectActivationDifferences(baselineDifferences);
            // Back at its authored state, but the last published one says otherwise
            // (alone in the room nothing is scanned): the newcomer would obey that.
            foreach (var prior in states.Values)
            {
                if (prior.Operation != SceneObjectOperation.SetActive || !SceneObjectIdentity.IsCurrentScene(prior.Scene)) continue;
                var target = SceneObjectIdentity.Resolve<Transform>(prior.Scene, prior.Path, 0);
                if (target != null && target.gameObject.activeSelf != prior.Active) baselineDifferences.Add(target);
            }
            foreach (var target in baselineDifferences)
            {
                if (target == null || !ShouldTrack(target.gameObject)) continue;
                var state = CaptureKnown(target.gameObject, SceneObjectOperation.SetActive, target.gameObject.activeSelf);
                if (state == null) continue;
                var key = Key(state);
                if (states.TryGetValue(key, out var prior) && prior.Operation == SceneObjectOperation.SetActive && prior.Active == state.Active) continue;
                state.OwnerId = network.LocalPlayerId;
                NextSequence(); state.Sequence = sequence;
                unchecked { if (++revision == 0) revision = 1; }
                state.Revision = revision; states[key] = state;
            }
            baselineDifferences.Clear();
            foreach (var state in states.Values)
            {
                if(SceneObjectStateCodec.TryEncode(state,out var payload)) network.SendToPlayer(player,MessageType.SceneObjectState,payload);
                else if(Time.unscaledTime>=nextBaselineWarning)
                {
                    nextBaselineWarning=Time.unscaledTime+5f;
                    BloodlinkPlugin.Instance?.LogPresentationWarning("Invalid scene baseline entry skipped: "+state.Scene+"/"+state.Path+"; remaining valid entries will still be sent.");
                }
            }
        }
        private float nextBaselineWarning;

        internal void OnPlayerLeft(uint player) { senderLastAction.Remove(player); senderLastAction.Remove(player | 0x80000000u); requestSequences.Remove(player); forceSequences.Remove(player); forceRate.Remove(player); }
        private void NextSequence() { unchecked { if (++sequence == 0) sequence = 1; } }
        private static string Key(SceneObjectState state) => state.Scene + "|" + state.Path +
            (state.Operation == SceneObjectOperation.Pose ? "|pose" : "|lifecycle") +
            (!string.IsNullOrEmpty(state.ComponentType) ? "|" + state.ComponentType + ":" + state.ComponentIndex : string.Empty);
    }
}
