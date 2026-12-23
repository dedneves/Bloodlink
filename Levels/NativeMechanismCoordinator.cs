using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace ULTRAKILL.Bloodlink.Levels
{
    // Typed native adapters: no arbitrary method names, reflection dispatch or
    // permanent changes to shared prefabs. Every binding is scene-scoped.
    internal sealed partial class NativeMechanismCoordinator
    {
        private struct BoundInput { internal Transform Transform; internal MechanismAction Action; }
        private sealed class Entry
        {
            internal Component Component;
            internal MechanismKind Kind;
            internal string Scene, Path, Key;
            internal byte Index;
            internal Collider Trigger;
            internal Collider[] Triggers;
            internal readonly List<BoundInput> Inputs = new List<BoundInput>();
            internal Rigidbody Body;
            internal Renderer Renderer;
            internal MeshCollider MeshCollider;
            internal MechanismState Last, Remote, PollSnapshot;
            internal Vector3 Velocity;
            internal float ReceivedAt;
            internal uint AppliedRevision;
            internal bool LocalInside, BodyCaptured, OriginalKinematic, BookApplied;
            internal bool V2ChaseExit, EnemyTrigger, SecretSolved;
            internal bool CampaignGateOpened;
            internal Vector3 ChaseExitPosition;
            internal Quaternion BookDestination = Quaternion.identity;
            internal UltrakillEvent ActivationEvents;
            internal float TombstoneUntil, NextError;
        }
        private readonly Dictionary<Component, Entry> entries = new Dictionary<Component, Entry>();
        private readonly Dictionary<string, Entry> byKey = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Queue<MechanismState> pendingEvents = new Queue<MechanismState>();
        private readonly Dictionary<string, MechanismState> pendingStates = new Dictionary<string, MechanismState>(StringComparer.Ordinal);
        private readonly List<Entry> iteration = new List<Entry>();
        private readonly Dictionary<string, Queue<MechanismState>> pendingEventQueues = new Dictionary<string, Queue<MechanismState>>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> pendingSince = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<string> projectionKeys = new List<string>();
        private readonly HashSet<Transform> movedBookshelves = new HashSet<Transform>();
        private int projectionCursor, resyncAttempts, sceneGeneration;
        private bool resyncNeeded, resetting;
        private float nextResync;
        private readonly List<Component> removed = new List<Component>();
        private readonly ReliableEventSequenceTracker requests = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter requestRate = new DamageRequestRateLimiter(32, 24);
        private float nextDiscovery, nextCapture;
        private int discoveryStage;
        private Component[] discoveryComponents;
        private int discoveryCursor;
        private static readonly MechanismKind[] DiscoveryKinds = { MechanismKind.Activator, MechanismKind.Platform,
            MechanismKind.Elevator, MechanismKind.SecretCode, MechanismKind.Bookshelf, MechanismKind.CampaignSwitch, MechanismKind.CampaignGate };
        private uint revision, requestSequence;
        private int applyDepth;
        internal bool IsApplying => applyDepth > 0 || resetting;
        internal void InvalidateDiscovery() { nextDiscovery = 0f; discoveryStage = 0; discoveryComponents = null; discoveryCursor = 0; rejected.Clear(); ResetDiscoveryWalk(); }
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static string Key(MechanismKind kind, string scene, string path, byte index) => scene + "|" + (byte)kind + "|" + index + "|" + path;
        private static bool SessionReady(NetworkService n) => n != null && n.IsConnected && n.SceneSnapshotSyncReady &&
            !SceneLoadPatch.BlocksSharedWorldSimulation && !LevelExitCoordinator.IsExiting && string.IsNullOrEmpty(SceneHelper.PendingScene);
        internal static bool Eligible(Component c)
        {
            var p = Plugin;
            if (p == null || p.NativeMechanisms.resetting || !p.IsConnected || !string.IsNullOrEmpty(SceneHelper.PendingScene) ||
                c == null || c.gameObject.scene != SceneManager.GetActiveScene() || !SceneObjectIdentity.HasPrimedIdentity(c.transform) ||
                SceneObjectIdentity.IsCheckpointBackup(c.transform) || c.GetComponentInParent<Canvas>() != null ||
                c.GetComponentInParent<NewMovement>() != null) return false;
            var enemy = c.GetComponentInParent<EnemyIdentifier>(true);
            return enemy == null || V2ChasePassage.IsExit(c as ObjectActivator);
        }
        // ObjectActivator.Update, trigger and MovingPlatform/Elevator FixedUpdate
        // prefixes ask for ownership every frame on clients. Fraud has 90-280
        // activators per level; re-running the parent walks (RoomStreaming,
        // checkpoint backup, Canvas/NewMovement/Enemy) and path building for each
        // of them every frame was a steady client cost. Owned entries resolve
        // first; rejections are remembered briefly and cleared on rediscovery.
        private const float RejectionSeconds = 2f;
        private readonly Dictionary<Component, float> rejected = new Dictionary<Component, float>();
        private Entry Get(Component c, MechanismKind kind)
        {
            if (c == null || resetting) return null;
            Entry e; if (entries.TryGetValue(c, out e)) return e;
            var p = Plugin;
            // Transient session conditions are never cached as a rejection.
            if (p == null || !p.IsConnected || !string.IsNullOrEmpty(SceneHelper.PendingScene)) return null;
            float now = Time.unscaledTime, until;
            if (rejected.TryGetValue(c, out until) && now < until) return null;
            e = Create(c, kind);
            if (e == null)
            {
                if (rejected.Count >= 16384) rejected.Clear();
                rejected[c] = now + RejectionSeconds;
            }
            return e;
        }
        private Entry Create(Component c, MechanismKind kind)
        {
            bool exitCandidate = kind == MechanismKind.Activator && V2ChasePassage.IsExit(c as ObjectActivator);
            if (kind == MechanismKind.Activator && (RoomStreaming.Owns(c as ObjectActivator) || LocalViewCulling.OwnsActivator(c as ObjectActivator)))
            { if (exitCandidate) V2ChasePassage.Trace("exit trigger rejected: owned by room streaming/local view"); return null; }
            // Per-player Fraud portal movers run natively on each peer.
            if (kind == MechanismKind.Platform && LocalViewCulling.IsLocalPortalMover(c as MovingPlatform)) return null;
            Entry e;
            if (!Eligible(c)) { if (exitCandidate) V2ChasePassage.Trace("exit trigger rejected: not eligible (identity not primed, checkpoint backup or enemy parent)"); return null; }
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(c, out scene, out path, out index) || !MechanismCodec.CanAddress(scene, path))
            { if (exitCandidate) V2ChasePassage.Trace("exit trigger rejected: no addressable identity"); return null; }
            e = new Entry { Component = c, Kind = kind, Scene = scene, Path = path, Index = index, Key = Key(kind, scene, path, index) };
            e.Body = c.GetComponent<Rigidbody>();
            if (kind == MechanismKind.Activator)
            {
                var a = (ObjectActivator)c; e.ActivationEvents = a.events; e.Triggers = a.GetComponents<Collider>();
                e.V2ChaseExit = V2ChasePassage.IsExit(a);
                if (e.V2ChaseExit) e.ChaseExitPosition = a.transform.position;
                foreach (var collider in e.Triggers) if (collider != null && collider.isTrigger) { e.Trigger = collider; break; }
                e.EnemyTrigger = V2ChasePassage.IsHostOwnedEnemyTrigger(a);
                if ((a.forEnemies && !e.V2ChaseExit && !e.EnemyTrigger) || e.Trigger == null)
                { if (exitCandidate) V2ChasePassage.Trace("exit trigger rejected: no trigger collider"); return null; }
                if (exitCandidate) V2ChasePassage.Trace("exit trigger registered: " + path);
                if (a.ignoreColliders != null) foreach (var collider in a.ignoreColliders)
                    if (collider != null && collider.GetComponent<NewMovement>() != null) return null;
                if (ExitPassage.OpensSecondPit(a)) return null;
            }
            if (kind == MechanismKind.Bookshelf)
            {
                e.Renderer = c.GetComponent<Renderer>(); e.MeshCollider = c.GetComponent<MeshCollider>();
                if (c.transform.parent == null || c.transform.childCount == 0 || e.Renderer == null || e.MeshCollider == null) return null;
                e.BookDestination = c.transform.parent.rotation;
            }
            entries.Add(c, e); byKey[e.Key] = e; return e;
        }
        internal bool OwnsActivator(ObjectActivator a)
        {
            var p = Plugin;
            if (p != null && SharedMechanismPolicy.KeepNativeAuthority(p.IsHost, p.IsConnected, p.Network.Players.Count)) return false;
            return Get(a, MechanismKind.Activator) != null;
        }
        internal bool OwnsPlatform(MovingPlatform p) => Get(p, MechanismKind.Platform) != null;
        internal bool OwnsElevator(Elevator e) => Get(e, MechanismKind.Elevator) != null;
        // Authored world buttons can point at mechanisms as well as at doors,
        // audio and animators. Those mechanism calls are already intercepted by
        // the typed adapters; routing the whole UnityEvent through
        // WorldInputSync as well would execute SecretCode.Input or
        // Elevator.MoveToFloor twice (once from the commit and once from the
        // mechanism request generated while the commit is applied).
        internal bool HandlesTarget(Component target)
        {
            if (target == null || !Plugin.IsConnected) return false;
            if (target is SecretCode) return Get((SecretCode)target, MechanismKind.SecretCode) != null;
            if (target is TerribleTasteBook) return Get((TerribleTasteBook)target, MechanismKind.Bookshelf) != null;
            if (target is Elevator) return OwnsElevator((Elevator)target);
            if (target is MovingPlatform) return OwnsPlatform((MovingPlatform)target);
            if (target is ObjectActivator)
            {
                var activator = (ObjectActivator)target;
                return RoomStreaming.Owns(activator) || OwnsActivator(activator);
            }
            return false;
        }
        // One incremental walk of the active scene collects every mechanism type
        // (and keypad pointers) within a per-frame budget. The previous seven
        // FindInActiveScene passes each walked the whole hierarchy in one frame:
        // 15-28 ms client/host spikes every rediscovery in 4-4 and Fraud.
        private const double DiscoveryWalkMs = .5;
        private Core.IncrementalTreeWalk<Transform> discoveryWalk;
        private bool discoveryWalkStarted, discoveryWalkDone;
        private readonly List<Component>[] discoveredByKind = { new List<Component>(), new List<Component>(), new List<Component>(),
            new List<Component>(), new List<Component>(), new List<Component>(), new List<Component>() };
        private readonly List<ControllerPointer> discoveredPointers = new List<ControllerPointer>();
        private readonly List<GameObject> discoveryRoots = new List<GameObject>();
        private void VisitDiscovery(Transform t)
        {
            if (t.TryGetComponent<ObjectActivator>(out var a)) discoveredByKind[0].Add(a);
            if (t.TryGetComponent<MovingPlatform>(out var p)) discoveredByKind[1].Add(p);
            if (t.TryGetComponent<Elevator>(out var e)) discoveredByKind[2].Add(e);
            if (t.TryGetComponent<SecretCode>(out var c)) discoveredByKind[3].Add(c);
            if (t.TryGetComponent<TerribleTasteBook>(out var b)) discoveredByKind[4].Add(b);
            if (t.TryGetComponent<LimboSwitch>(out var sw)) discoveredByKind[5].Add(sw);
            if (t.TryGetComponent<LimboSwitchLock>(out var lk)) discoveredByKind[6].Add(lk);
            if (t.TryGetComponent<ControllerPointer>(out var cp)) discoveredPointers.Add(cp);
        }
        // Returns true once the walk over the current scene has completed.
        private bool AdvanceDiscoveryWalk()
        {
            if (discoveryWalkDone) return true;
            if (discoveryWalk == null)
                discoveryWalk = new Core.IncrementalTreeWalk<Transform>(t => t != null, t => t.childCount, (t, i) => t.GetChild(i), VisitDiscovery);
            if (!discoveryWalkStarted)
            {
                foreach (var list in discoveredByKind) list.Clear();
                discoveredPointers.Clear(); discoveryRoots.Clear();
                var scene = SceneManager.GetActiveScene();
                if (!scene.IsValid() || !scene.isLoaded) return false;
                scene.GetRootGameObjects(discoveryRoots);
                var roots = new List<Transform>(discoveryRoots.Count);
                foreach (var root in discoveryRoots) if (root != null) roots.Add(root.transform);
                discoveryWalk.Begin(roots);
                discoveryWalkStarted = true;
            }
            discoveryWalkDone = discoveryWalk.Advance(8192, FrameWorkBudget.Start(DiscoveryWalkMs, 32));
            return discoveryWalkDone;
        }
        private void ResetDiscoveryWalk() { discoveryWalkStarted = discoveryWalkDone = false; discoveryWalk?.Clear(); }
        private Component[] DiscoverComponents(int stage)
        {
            return stage >= 0 && stage < discoveredByKind.Length ? discoveredByKind[stage].ToArray() : Array.Empty<Component>();
        }
        private void ProcessDiscoveryChunk()
        {
            if (discoveryComponents == null) discoveryComponents = DiscoverComponents(discoveryStage);
            int budget = Math.Min(96, discoveryComponents.Length - discoveryCursor);
            var work=FrameWorkBudget.Start(1,4);
            for (int i = 0; i < budget; i++)
            {
                if(!work.Allows(i))break;
                var c = discoveryComponents[discoveryCursor++];
                if (c == null || !c.gameObject.activeInHierarchy) continue;
                Get(c, DiscoveryKinds[discoveryStage]);
            }
            if (discoveryCursor < discoveryComponents.Length) return;
            discoveryStage++; discoveryComponents = null; discoveryCursor = 0;
        }
        private void RebindInputs()
        {
            foreach (var e in entries.Values) e.Inputs.Clear();
            foreach (var pointer in discoveredPointers)
            {
                if (pointer == null || pointer.gameObject.scene != SceneManager.GetActiveScene() || !SceneObjectIdentity.HasPrimedIdentity(pointer.transform)) continue;
                var events = pointer.OnPressed; if (events == null) continue;
                for (int i = 0; i < events.GetPersistentEventCount(); i++)
                {
                    var target = events.GetPersistentTarget(i) as Component; if (target == null) continue;
                    var action = BoundAction(target, events.GetPersistentMethodName(i)); if (action == MechanismAction.Snapshot) continue;
                    var kind = target is SecretCode ? MechanismKind.SecretCode : target is Elevator ? MechanismKind.Elevator : MechanismKind.Platform;
                    var e = Get(target, kind); if (e != null) e.Inputs.Add(new BoundInput { Transform = pointer.transform, Action = action });
                }
            }
        }
        // On-demand (join/resync SendCurrent): needs a complete list now.
        private static Component[] DiscoverComponentsNow(int stage)
        {
            switch (stage)
            {
                case 0: return SceneQuery.FindInActiveScene<ObjectActivator>(true);
                case 1: return SceneQuery.FindInActiveScene<MovingPlatform>(true);
                case 2: return SceneQuery.FindInActiveScene<Elevator>(true);
                case 3: return SceneQuery.FindInActiveScene<SecretCode>(true);
                case 4: return SceneQuery.FindInActiveScene<TerribleTasteBook>(true);
                case 5: return SceneQuery.FindInActiveScene<LimboSwitch>(true);
                case 6: return SceneQuery.FindInActiveScene<LimboSwitchLock>(true);
                default: return Array.Empty<Component>();
            }
        }
        private void DiscoverAll()
        {
            discoveredPointers.Clear(); discoveredPointers.AddRange(SceneQuery.FindInActiveScene<ControllerPointer>(true));
            for (int stage = 0; stage < DiscoveryKinds.Length; stage++)
            {
                var components = DiscoverComponentsNow(stage);
                for (int i = 0; i < components.Length; i++)
                {
                    var c = components[i]; if (c == null || !c.gameObject.activeInHierarchy) continue;
                    Get(c, DiscoveryKinds[stage]);
                }
            }
            RebindInputs();
        }
        internal void Update(NetworkService network)
        {
            if (network == null || !network.IsConnected)
            {
                if (entries.Count != 0 || pendingStates.Count != 0 || pendingEvents.Count != 0) Reset();
                return;
            }
            if (network.IsHost && network.Players.Count <= 1)
            {
                nextDiscovery = 0; discoveryStage = 0; discoveryComponents = null; discoveryCursor = 0; ResetDiscoveryWalk();
                return;
            }
            float now = Time.unscaledTime;
            // Bind scene-authored callbacks before baselines can destroy their
            // source triggers, even while the client is waiting at readiness.
            if (string.IsNullOrEmpty(SceneHelper.PendingScene) && now >= nextDiscovery)
            {
                // One component type per frame avoids a full multi-type scene
                // scan spike every discovery cycle.
                if (!AdvanceDiscoveryWalk()) { /* keep walking next frame */ }
                else if (discoveryStage < DiscoveryKinds.Length)
                {
                    ProcessDiscoveryChunk();
                    nextDiscovery = now + .01f;
                }
                if (discoveryStage >= DiscoveryKinds.Length)
                {
                    Prune();
                    RebindInputs();
                    discoveryStage = 0; discoveryComponents = null; discoveryCursor = 0; ResetDiscoveryWalk();
                    // Checkpoint/room activation calls InvalidateDiscovery() for
                    // immediate rebinding. The periodic pass is only a fallback;
                    // at 2 s its full-scene walks were a regular host/client spike
                    // in the large Fraud and 4-4 hierarchies.
                    nextDiscovery = now + 8f;
                }
            }
            if (!SessionReady(network)) return;
            if (network.IsHost)
            {
                if (now < nextCapture) return; nextCapture = now + .1f;
                iteration.Clear(); iteration.AddRange(entries.Values);
                int generation = sceneGeneration;
                for (int i = 0; i < iteration.Count; i++)
                {
                    var e = iteration[i];
                    if (e.Kind == MechanismKind.Activator && e.Component != null && !e.V2ChaseExit && !e.EnemyTrigger) UpdateOccupants(e, network);
                    // Native callbacks can disconnect or replace a scene.
                    if (generation != sceneGeneration) return;
                }
                foreach (var e in iteration)
                {
                    if (e.Component == null || !e.Component.gameObject.activeInHierarchy) continue;
                    var s = Capture(e, true); if (s == null || Same(e.Last, s)) continue;
                    Publish(e, s.Clone(), network);
                }
            }
            else
            {
                int generation = sceneGeneration;
                int count = Math.Min(64, pendingEvents.Count);
                for (int i = 0; i < count; i++)
                {
                    var state = pendingEvents.Dequeue(); var key = Key(state.Kind, state.Scene, state.Path, state.Index);
                    var ordered = pendingEventQueues[key];
                    bool canApply = ReferenceEquals(ordered.Peek(), state);
                    bool applied = canApply && TryApply(state);
                    if (generation != sceneGeneration) return;
                    if (applied)
                    {
                        ordered.Dequeue();
                        if (ordered.Count == 0) pendingEventQueues.Remove(key);
                        if (!pendingEventQueues.ContainsKey(key) && !pendingStates.ContainsKey(key)) pendingSince.Remove(key);
                    }
                    else pendingEvents.Enqueue(state);
                }
                // Rotate the budget: unresolved early keys must not starve later objects.
                projectionKeys.Clear(); projectionKeys.AddRange(pendingStates.Keys);
                int total = projectionKeys.Count, budget = Math.Min(64, total);
                for (int i = 0; i < budget; i++)
                {
                    var key = projectionKeys[(projectionCursor + i) % total];
                    if (pendingEventQueues.ContainsKey(key)) continue;
                    bool applied = TryApply(pendingStates[key]);
                    if (generation != sceneGeneration) return;
                    if (applied) { pendingStates.Remove(key); pendingSince.Remove(key); }
                }
                projectionCursor = total == 0 ? 0 : (projectionCursor + budget) % total;
                foreach (var since in pendingSince.Values) if (now - since >= 12f) { resyncNeeded = true; break; }
                if (resyncNeeded) RecoverPending(network, now);

            }
        }
        private void Prune()
        {
            removed.Clear();
            foreach (var pair in entries)
            {
                var e = pair.Value;
                if (!SceneObjectIdentity.IsCurrentScene(e.Scene)) { removed.Add(pair.Key); continue; }
                if (pair.Key != null) continue;
                if (e.Kind == MechanismKind.Activator && e.ActivationEvents != null)
                { if (e.TombstoneUntil == 0) e.TombstoneUntil = Time.unscaledTime + 30; if (Time.unscaledTime < e.TombstoneUntil) continue; }
                removed.Add(pair.Key);
            }
            foreach (var c in removed) { var e = entries[c]; Restore(e); byKey.Remove(e.Key); entries.Remove(c); }
            removed.Clear();
        }
        private MechanismState Capture(Entry e, bool polling = false)
        {
            var s = polling ? e.PollSnapshot : null;
            if (s == null)
            {
                s = new MechanismState { Kind = e.Kind, Scene = e.Scene, Path = e.Path, Index = e.Index };
                if (polling) e.PollSnapshot = s;
            }
            s.Action = MechanismAction.Snapshot; s.Revision = 0; s.Initial = false;
            switch (e.Kind)
            {
                case MechanismKind.Activator:
                    var a = (ObjectActivator)e.Component; s.Flags = (byte)((a.activated ? 1 : 0) | (a.activating ? 2 : 0)); break;
                case MechanismKind.Elevator:
                    var lift = (Elevator)e.Component; if (lift.stops == null || lift.targetStop < 0 || lift.targetStop >= lift.stops.Length) return null;
                    s.Position = lift.transform.position; s.Rotation = lift.transform.rotation; s.Point = lift.targetStop; s.Speed = lift.speed; s.Progress = lift.currentSpeed; s.AudioPitch = lift.moveAud != null ? lift.moveAud.pitch : 1;
                    s.Flags = (byte)((lift.activated ? 1 : 0) | (lift.waitingForDoors ? 2 : 0) | (lift.enabled ? 4 : 0) | (lift.moveAud != null && lift.moveAud.isPlaying ? 8 : 0)); break;
                case MechanismKind.SecretCode:
                    s.Point = ((SecretCode)e.Component).currentPoint;
                    s.Flags = e.SecretSolved ? (byte)1 : (byte)0;
                    break;
                case MechanismKind.CampaignSwitch:
                    s.Flags = ((LimboSwitch)e.Component).beenPressed ? (byte)1 : (byte)0;
                    break;
                case MechanismKind.CampaignGate:
                    if (!CampaignGateAuthority.Capture((LimboSwitchLock)e.Component, s)) return null;
                    break;
                case MechanismKind.Platform:
                    var p = (MovingPlatform)e.Component; if (!p.infoSet || p.relativePoints == null || p.relativePoints.Length == 0) return null;
                    s.Position = p.transform.position; s.Rotation = p.transform.rotation; s.Original = p.originalPosition; s.From = p.currentPosition; s.Target = p.targetPosition; s.Point = p.currentPoint; s.Speed = p.speed; s.AudioPitch = p.aud != null ? p.aud.pitch : 1;
                    s.Flags = (byte)((p.moving ? 1 : 0) | (p.waiting ? 2 : 0) | (p.forward ? 4 : 0) | (p.onFirstMove ? 8 : 0) | (p.quickStartCurrentMove ? 16 : 0) | (p.enabled ? 32 : 0)); break;
                case MechanismKind.Bookshelf:
                    var b = (TerribleTasteBook)e.Component;
                    if (b.transform.parent == null || b.transform.childCount == 0 || e.Renderer == null || e.MeshCollider == null) return null;
                    s.Position = b.transform.parent.position; s.Rotation = b.transform.parent.rotation;
                    bool spinning = b.crt != null || (b.otherSideBook != null && b.otherSideBook.crt != null);
                    s.TargetRotation = spinning ? e.BookDestination : s.Rotation;
                    s.Flags = (byte)((spinning ? 16 : 0) | (b.enabled ? 1 : 0) | (e.Renderer.enabled ? 2 : 0) | (e.MeshCollider.enabled ? 4 : 0) | (b.transform.GetChild(0).gameObject.activeSelf ? 8 : 0)); break;
            }
            return s;
        }
        private static bool Same(MechanismState a, MechanismState b)
        {
            return a != null && a.Flags == b.Flags && a.Point == b.Point && a.Speed == b.Speed && Mathf.Abs(a.Progress - b.Progress) < .01f && Mathf.Abs(a.AudioPitch - b.AudioPitch) < .01f && Quaternion.Angle(a.TargetRotation, b.TargetRotation) < .1f &&
                (a.Position - b.Position).sqrMagnitude < .0001f && Quaternion.Angle(a.Rotation, b.Rotation) < .1f &&
                a.Original == b.Original && a.From == b.From && a.Target == b.Target;
        }
        private void Publish(Entry e, MechanismState state, NetworkService n)
        {
            unchecked { if (++revision == 0) revision = 1; }
            state.Revision = revision; e.Last = state;
            try { n.BroadcastReliable(MessageType.MechanismState, MechanismCodec.Encode(state)); }
            catch (System.IO.InvalidDataException error)
            {
                e.Last = null; LogInvalid(e, error);
            }
        }
        private static void LogInvalid(Entry e, Exception error)
        {
            if (Time.unscaledTime < e.NextError) return;
            e.NextError = Time.unscaledTime + 5;
            Debug.LogWarning("Bloodlink invalid native mechanism state: " + e.Kind + " " + e.Path + ": " + error.Message);
        }
        private void RecoverPending(NetworkService n, float now)
        {
            if (now < nextResync) return;
            nextResync = now + 10; resyncNeeded = false;
            pendingEvents.Clear(); pendingEventQueues.Clear(); pendingStates.Clear(); pendingSince.Clear();
            // Bound recovery per scene: incompatible native state must not flood
            // the host with world baselines indefinitely.
            if (resyncAttempts++ < 3)
            {
                n.SendToHost(MessageType.ResyncRequest, Array.Empty<byte>());
                Debug.LogWarning("Bloodlink unresolved mechanism state: requesting authoritative world baseline.");
            }
            else Debug.LogWarning("Bloodlink mechanism recovery exhausted for this scene; unresolved states discarded.");
        }
        private bool TryApply(MechanismState state)
        {
            try { return Apply(state); }
            catch (Exception error)
            {
                // A native UnityEvent can fail after partial side effects. Never
                // replay that revision, since doing so duplicates earlier callbacks.
                Entry e;
                if (byKey.TryGetValue(Key(state.Kind, state.Scene, state.Path, state.Index), out e))
                { e.AppliedRevision = state.Revision; LogInvalid(e, error); }
                resyncNeeded = true; return true;
            }
        }
        internal void SendCurrent(NetworkService n, uint player)
        {
            if (!n.IsHost) return; DiscoverAll();
            foreach (var e in entries.Values)
            {
                if (e.Component == null) continue;
                var state = Capture(e); if (state == null) continue;
                unchecked { if (++revision == 0) revision = 1; }
                state.Revision = revision; state.Initial = true;
                try { n.SendToPlayer(player, MessageType.MechanismState, MechanismCodec.Encode(state)); }
                catch (System.IO.InvalidDataException error) { LogInvalid(e, error); }
            }
        }
        internal void Receive(uint sender, byte[] payload, NetworkService n)
        {
            if (n.IsHost || sender != 1) return;
            var state = MechanismCodec.DecodeState(payload); if (!SceneObjectIdentity.IsCurrentScene(state.Scene)) return;
            var key = Key(state.Kind, state.Scene, state.Path, state.Index);
            if (state.Kind == MechanismKind.Activator && state.Path != null && state.Path.EndsWith("ExitTrigger", StringComparison.Ordinal) && SceneObjectIdentity.IsCurrentScene("Level 4-4"))
                V2ChasePassage.Trace("client received exit rev=" + state.Revision + " action=" + state.Action + " initial=" + state.Initial + " flags=" + state.Flags +
                    " sessionReady=" + SessionReady(n) + " queued=" + pendingEventQueues.ContainsKey(key) + " resolved=" + (Resolve(state) != null));
            if (SessionReady(n) && !pendingEventQueues.ContainsKey(key) && TryApply(state)) return;
            if (!pendingSince.ContainsKey(key)) pendingSince[key] = Time.unscaledTime;
            if (state.Action == MechanismAction.Snapshot || state.Initial)
            {
                MechanismState old; if (pendingStates.TryGetValue(key, out old) && unchecked((int)(state.Revision - old.Revision)) <= 0) return;
                if (pendingStates.Count < 4096 || pendingStates.ContainsKey(key)) pendingStates[key] = state;
                else { if (!pendingEventQueues.ContainsKey(key) && !pendingStates.ContainsKey(key)) pendingSince.Remove(key); resyncNeeded = true; }
            }
            else if (pendingEvents.Count < 512)
            {
                pendingEvents.Enqueue(state);
                Queue<MechanismState> ordered;
                if (!pendingEventQueues.TryGetValue(key, out ordered))
                { ordered = new Queue<MechanismState>(); pendingEventQueues.Add(key, ordered); }
                ordered.Enqueue(state);
            }
            else { if (!pendingEventQueues.ContainsKey(key) && !pendingStates.ContainsKey(key)) pendingSince.Remove(key); resyncNeeded = true; }
        }
        private Component Resolve(MechanismState s)
        {
            switch (s.Kind)
            {
                case MechanismKind.Activator: return SceneObjectIdentity.Resolve<ObjectActivator>(s.Scene, s.Path, s.Index);
                case MechanismKind.Elevator: return SceneObjectIdentity.Resolve<Elevator>(s.Scene, s.Path, s.Index);
                case MechanismKind.Platform: return SceneObjectIdentity.Resolve<MovingPlatform>(s.Scene, s.Path, s.Index);
                case MechanismKind.SecretCode: return SceneObjectIdentity.Resolve<SecretCode>(s.Scene, s.Path, s.Index);
                case MechanismKind.CampaignSwitch: return SceneObjectIdentity.Resolve<LimboSwitch>(s.Scene, s.Path, s.Index);
                case MechanismKind.CampaignGate: return SceneObjectIdentity.Resolve<LimboSwitchLock>(s.Scene, s.Path, s.Index);
                case MechanismKind.Bookshelf: return SceneObjectIdentity.Resolve<TerribleTasteBook>(s.Scene, s.Path, s.Index);
                default: return null;
            }
        }
        private bool Apply(MechanismState s)
        {
            var c = Resolve(s); Entry e;
            if (c == null)
            {
                if (!byKey.TryGetValue(Key(s.Kind, s.Scene, s.Path, s.Index), out e) || e.Kind != MechanismKind.Activator || e.ActivationEvents == null) return false;
            }
            else e = Get(c, s.Kind);
            if (e == null) return false;
            if (unchecked((int)(s.Revision - e.AppliedRevision)) <= 0 && e.AppliedRevision != 0) return true;
            applyDepth++; ItemSync.BeginScenario();
            try
            {
                switch (s.Kind)
                {
                    case MechanismKind.Activator:
                        var a = c as ObjectActivator;
                        if (a != null) { a.CancelInvoke("Activate"); a.activated = (s.Flags & 1) != 0; a.activating = (s.Flags & 2) != 0; }
                        if (e.V2ChaseExit && (s.Flags & 1) != 0)
                        {
                            V2ChasePassage.Trace("client applying exit rev=" + s.Revision + " action=" + s.Action + " initial=" + s.Initial + " flags=" + s.Flags + " before " + V2ChasePassage.DescribeGeometry(e.ActivationEvents));
                            EncounterRecovery.MarkV2ChaseExit(e.ChaseExitPosition);
                            // 4-4: the exit swaps "Wall" for "Wall (Broken)", which holds the
                            // checkpoint activator. Apply the swap from any state that says the
                            // exit fired (snapshot, resync, late join), not only from the live
                            // Activate event; otherwise the wall stays solid on the client.
                            // SetActive-only, so applying it again is harmless.
                            V2ChasePassage.ApplyGeometry(e.ActivationEvents);
                            Plugin.AcknowledgeNativeMechanism(e.ActivationEvents);
                            V2ChasePassage.Trace("client applied exit: " + V2ChasePassage.DescribeGeometry(e.ActivationEvents));
                        }
                        if (!s.Initial && (s.Flags & 4) != 0)
                        {
                            if (s.Action == MechanismAction.Activate)
                            {
                                // The V2 snapshot carries teleport, slide animation
                                // and hitboxes. Replaying the native callbacks here
                                // would mutate the client's suppressed boss AI.
                                if (e.V2ChaseExit) V2ChasePassage.ApplyGeometry(e.ActivationEvents);
                                else if (e.EnemyTrigger) V2ChasePassage.ApplyEnemyTrigger(e.ActivationEvents);
                                else e.ActivationEvents?.Invoke();
                            }
                            else if (s.Action == MechanismAction.Deactivate) e.ActivationEvents?.Revert();
                            Plugin.AcknowledgeNativeMechanism(e.ActivationEvents);
                        }
                        break;
                    case MechanismKind.SecretCode:
                        var code = (SecretCode)c;
                        if (string.IsNullOrEmpty(code.code) || s.Point > code.code.Length || s.BeforePoint > code.code.Length) return false;
                        bool solved = (s.Flags & 1) != 0;
                        if (e.SecretSolved != solved)
                        {
                            e.SecretSolved = solved;
                            if (solved) code.onSuccess?.Invoke();
                            else if (code.revertEventOnFailure) code.onSuccess?.Revert();
                        }
                        code.currentPoint = s.Point; Plugin.AcknowledgeNativeMechanism(code.onSuccess); break;
                    case MechanismKind.CampaignSwitch:
                        var campaignSwitch = (LimboSwitch)c;
                        if ((s.Flags & 1) != 0 && !campaignSwitch.beenPressed && !CampaignSwitchAuthority.Apply(campaignSwitch)) return false;
                        break;
                    case MechanismKind.CampaignGate:
                        if (!CampaignGateAuthority.Apply((LimboSwitchLock)c, s, ref e.CampaignGateOpened)) return false;
                        break;
                    case MechanismKind.Bookshelf:
                        var b = (TerribleTasteBook)c; if (b.transform.parent == null) return false;
                        if (b.crt != null) { b.StopCoroutine(b.crt); b.crt = null; }
                        if (b.otherSideBook != null && b.otherSideBook.crt != null) { b.otherSideBook.StopCoroutine(b.otherSideBook.crt); b.otherSideBook.crt = null; }
                        if (e.AppliedRevision == 0) b.transform.parent.SetPositionAndRotation(s.Position, s.Rotation);
                        e.Remote = s; e.ReceivedAt = Time.unscaledTime; b.enabled = (s.Flags & 1) != 0;
                        e.Renderer.enabled = (s.Flags & 2) != 0; e.MeshCollider.enabled = (s.Flags & 4) != 0;
                        b.transform.GetChild(0).gameObject.SetActive((s.Flags & 8) != 0); Plugin.AcknowledgeNativeObject(b.transform.GetChild(0).gameObject); e.BookApplied = true; break;
                    case MechanismKind.Elevator:
                        var lift = (Elevator)c;
                        if (lift.stops == null || s.Point >= lift.stops.Length) return false;
                        lift.targetStop = s.Point; lift.speed = s.Speed; lift.currentSpeed = s.Progress; lift.activated = (s.Flags & 1) != 0; lift.waitingForDoors = (s.Flags & 2) != 0; lift.enabled = (s.Flags & 4) != 0;
                        lift.UpdateButtons(s.Point);
                        if (lift.buttons != null) foreach (var button in lift.buttons) Plugin.AcknowledgeNativeObject(button);
                        UpdateReplicaMotion(e, s);
                        if (lift.moveAud != null)
                        {
                            lift.moveAud.pitch = s.AudioPitch;
                            if ((s.Flags & 8) != 0 && !lift.moveAud.isPlaying) lift.moveAud.Play();
                            else if ((s.Flags & 8) == 0) lift.moveAud.Stop();
                        }
                        break;
                    case MechanismKind.Platform:
                        var p = (MovingPlatform)c; if (!p.infoSet) p.SetInfo();
                        if (p.relativePoints == null || s.Point >= p.relativePoints.Length) return false;
                        p.CancelInvoke("NextPoint"); p.originalPosition = s.Original; p.currentPosition = s.From; p.targetPosition = s.Target; p.currentPoint = s.Point; p.speed = s.Speed;
                        p.moving = (s.Flags & 1) != 0; p.waiting = (s.Flags & 2) != 0; p.forward = (s.Flags & 4) != 0; p.onFirstMove = (s.Flags & 8) != 0; p.quickStartCurrentMove = (s.Flags & 16) != 0; p.enabled = (s.Flags & 32) != 0; p.CancelInvoke("NextPoint");
                        if (e.Remote != null)
                        {
                            float elapsed = Mathf.Max(.02f, Time.unscaledTime - e.ReceivedAt);
                            e.Velocity = (s.Position - e.Remote.Position) / elapsed;
                            if (e.Velocity.magnitude > Mathf.Max(1, s.Speed * 2)) e.Velocity = Vector3.zero;
                        }
                        e.ReceivedAt = Time.unscaledTime; e.Remote = s;
                        if (e.Body != null && !e.BodyCaptured) { e.BodyCaptured = true; e.OriginalKinematic = e.Body.isKinematic; e.Body.isKinematic = true; }
                        if (p.aud != null)
                        {
                            p.aud.pitch = s.AudioPitch;
                            if (p.moving && p.moveSound != null && !p.aud.isPlaying) { p.aud.clip = p.moveSound; p.aud.loop = true; p.aud.Play(); }
                            else if (!p.moving && p.aud.clip == p.moveSound) p.aud.Stop();
                        }
                        if (e.AppliedRevision == 0) { p.transform.SetPositionAndRotation(s.Position, s.Rotation); if (e.Body != null) e.Body.position = s.Position; }
                        break;
                }
                e.AppliedRevision = s.Revision; return true;
            }
            finally { ItemSync.EndScenario(null); applyDepth--; }
        }
        // Replays an authored callback the host already executed (NativeEventRelay)
        // under the same scope as Apply: nested owned activators, platforms,
        // elevators and codes are suppressed without sending requests, and the
        // lifecycle scanner treats the resulting SetActive calls as authoritative.
        internal void ReplayAuthoritative(UltrakillEvent evt, bool revert = false)
        {
            if (evt == null) return;
            applyDepth++; ItemSync.BeginScenario();
            var previous = PortalPresentationGuard.BeginAuthoredRetirement(revert ? null : evt);
            try { if (revert) evt.Revert(); else evt.Invoke(); }
            finally { PortalPresentationGuard.EndAuthoredRetirement(previous); ItemSync.EndScenario(null); applyDepth--; }
            Plugin.AcknowledgeNativeMechanism(evt);
        }
        private void UpdateReplicaMotion(Entry e, MechanismState s)
        {
            if (e.Remote != null)
            {
                float elapsed = Mathf.Max(.02f, Time.unscaledTime - e.ReceivedAt);
                e.Velocity = (s.Position - e.Remote.Position) / elapsed;
                if (e.Velocity.magnitude > Mathf.Max(1, Mathf.Abs(s.Speed) * 2)) e.Velocity = Vector3.zero;
            }
            e.ReceivedAt = Time.unscaledTime; e.Remote = s;
            if (e.Body != null && !e.BodyCaptured) { e.BodyCaptured = true; e.OriginalKinematic = e.Body.isKinematic; e.Body.isKinematic = true; }
            if (e.AppliedRevision == 0) { e.Component.transform.SetPositionAndRotation(s.Position, s.Rotation); if (e.Body != null) e.Body.position = s.Position; }
        }
        internal void FixedUpdate(NetworkService n, float dt)
        {
            if (!SessionReady(n) || n.IsHost) return;
            movedBookshelves.Clear();
            foreach (var e in entries.Values)
            {
                if (e.Component == null || e.Remote == null || !e.Component.gameObject.activeInHierarchy) continue;
                if (e.Kind == MechanismKind.Bookshelf)
                {
                    var parent = e.Component.transform.parent; if (parent != null && movedBookshelves.Add(parent))
                        parent.SetPositionAndRotation(e.Remote.Position, Quaternion.RotateTowards(parent.rotation, e.Remote.Rotation, Mathf.Max(1, 180 * dt)));
                    continue;
                }
                if (e.Kind != MechanismKind.Platform && e.Kind != MechanismKind.Elevator) continue;
                var p = e.Component as MovingPlatform; var s = e.Remote;
                var target = s.Position + e.Velocity * Mathf.Clamp(Time.unscaledTime - e.ReceivedAt, 0, .12f);
                var current = e.Body != null ? e.Body.position : e.Component.transform.position;
                var position = (target - current).sqrMagnitude > 64 ? target : Vector3.MoveTowards(current, target, Mathf.Max(20, Mathf.Abs(s.Speed) * 2) * dt);
                if (e.Body != null && (p == null || p.useRigidbody)) { e.Body.MovePosition(position); e.Body.MoveRotation(s.Rotation); } else e.Component.transform.SetPositionAndRotation(position, s.Rotation);
            }
        }
        private void Restore(Entry e)
        {
            if (e.Component == null) return;
            if (e.Kind == MechanismKind.Activator)
            {
                NewMovement local;
                bool inside = MonoSingleton<NewMovement>.TryGetInstance(out local) && local != null && local.gameObject.scene == e.Component.gameObject.scene ? Touching(e, local.transform.position) : e.LocalInside;
                ((ObjectActivator)e.Component).playerIn = inside ? 1 : 0;
            }
            if (e.Kind == MechanismKind.Bookshelf && e.BookApplied && e.Remote != null && (e.Remote.Flags & 16) != 0)
            {
                var book = (TerribleTasteBook)e.Component;
                if (book.transform.parent != null) book.transform.parent.rotation = e.Remote.TargetRotation;
                book.enabled = true; if (e.Renderer != null) e.Renderer.enabled = true; if (e.MeshCollider != null) e.MeshCollider.enabled = true;
                if (book.transform.childCount > 0) book.transform.GetChild(0).gameObject.SetActive(false);
                if (book.otherSideBook != null) book.otherSideBook.enabled = true;
            }
            if ((e.Kind == MechanismKind.Platform || e.Kind == MechanismKind.Elevator) && e.BodyCaptured)
            {
                if (e.Body != null) e.Body.isKinematic = e.OriginalKinematic;
                var lift = e.Component as Elevator; if (lift != null) lift.doorsFailsafe = 0f;
                var p = e.Component as MovingPlatform; if (p != null && p.waiting && p.isActiveAndEnabled) { p.CancelInvoke("NextPoint"); p.Invoke("NextPoint", Mathf.Max(0, p.moveDelay)); }
            }
        }
        internal void Reset()
        {
            LocalViewCulling.Reset();
            if (resetting) return;
            resetting = true;
            unchecked { sceneGeneration++; }
            try
            {
                foreach (var e in new List<Entry>(entries.Values))
                    try { Restore(e); }
                    catch (Exception error) { LogInvalid(e, error); }
            }
            finally { resetting = false; }
            entries.Clear(); rejected.Clear(); byKey.Clear(); pendingEvents.Clear(); pendingEventQueues.Clear(); pendingStates.Clear(); iteration.Clear(); requests.Clear(); requestRate.Clear(); removed.Clear();
            pendingSince.Clear(); projectionKeys.Clear(); movedBookshelves.Clear(); projectionCursor = resyncAttempts = 0; resyncNeeded = false;
            nextDiscovery = nextCapture = nextResync = 0; revision = requestSequence = 0; discoveryStage = 0; discoveryComponents = null; discoveryCursor = 0; ResetDiscoveryWalk();
        }
        internal void Forget(uint player) { requests.Remove(player); requestRate.Remove(player); }
    }
}
