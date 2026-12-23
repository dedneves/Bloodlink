using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace ULTRAKILL.Bloodlink.Levels
{
    // Native geometry streaming is player interest, not one global puzzle latch.
    // Only trigger activators made exclusively of authored room toggles qualify.
    internal static class RoomStreaming
    {
        private sealed class Resident
        {
            internal GameObject Room;
            internal string Scene, Path;
            internal bool LastActive, StreamingControlled, HasBounds, Unloaded;
            internal Bounds Bounds;
            internal Matrix4x4 BoundsMatrix;
            internal float PredictedUntil;
            internal float ReleaseAt, RetryBoundsAt;
            internal uint Applied;
            // Participants who passed a door that unloads this room for them.
            internal readonly HashSet<uint> Released = new HashSet<uint>();
            // This player's own game would have it off: loaded for others only.
            internal bool LeftHere;
            // Last time each other participant could reach or see it.
            internal readonly Dictionary<uint, float> InRangeAt = new Dictionary<uint, float>();
        }
        private static readonly List<Collider> boundsDiscoveryScratch = new List<Collider>();
        private static readonly Dictionary<GameObject, Resident> rooms = new Dictionary<GameObject, Resident>();
        private static readonly List<Resident> residentScratch = new List<Resident>();
        private static readonly Dictionary<uint, float> joiningReservations = new Dictionary<uint, float>();
        private static readonly Dictionary<ObjectActivator, bool> streamers = new Dictionary<ObjectActivator, bool>();
        private static readonly HashSet<GameObject> authoredRooms = new HashSet<GameObject>();
        // Far ends of the portals that lead into a room from somewhere else.
        private static readonly Dictionary<GameObject, List<Transform>> portalViews = new Dictionary<GameObject, List<Transform>>();
        private static readonly ReliableEventSequenceTracker requests = new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter rate = new DamageRequestRateLimiter(16, 12);
        private const float UnloadGraceSeconds = 1.5f;
        private static uint sequence, revision, doorActor;
        private static bool rootsKnown;
        private static int lastDoorCheckFrame = -1;
        private static bool doorInMotion;
        private static bool applying;
        internal static bool IsApplying => applying;
        // The room this class is unloading right now. The portal guard keeps other
        // remote state from removing passages; here their use was already checked.
        private static GameObject unloading;
        internal static bool IsUnloading(GameObject room) => !ReferenceEquals(unloading, null) && ReferenceEquals(unloading, room);
        private static float tickAt;
        private static int receivedRoomRequests;
        internal static string Diagnostics => "rooms: roots=" + authoredRooms.Count + ", tracked=" + rooms.Count + ", activators=" + streamers.Count + ", requests=" + receivedRoomRequests + ", notDrawn=" + RoomView.HiddenRooms;
        // The party no longer decides: rooms unloaded for it that the local player
        // never left through a door return, or the floor behind them stays gone.
        internal static void RestoreOwnRooms()
        {
            if (rooms.Count == 0) return;
            uint self = Network != null ? Network.LocalPlayerId : 0;
            var scene = SceneManager.GetActiveScene();
            foreach (var r in rooms.Values)
            {
                if (r.Room == null || !r.Unloaded || r.Released.Contains(self) || r.Released.Contains(ownId) || r.Room.scene != scene) continue;
                r.Unloaded = false; r.LastActive = true; r.StreamingControlled = false;
                if (!r.Room.activeSelf) r.Room.SetActive(true);
            }
        }
        // The network forgets the local id before the session teardown reaches us.
        private static uint ownId;
        internal static void Reset()
        { boundsDiscoveryScratch.Clear(); waitingRooms.Clear(); waitingRetryAt = 0f; rooms.Clear(); joiningReservations.Clear(); streamers.Clear(); authoredRooms.Clear(); portalViews.Clear(); roomDoors.Clear(); RoomView.Reset(); unloading = null; requests.Clear(); rate.Clear(); rootsKnown = applying = false; sequence = revision = doorActor = 0; tickAt = 0; receivedRoomRequests = 0; lastDoorCheckFrame = -1; }
        private static NetworkService Network => BloodlinkPlugin.Instance?.Network;
        private static bool Ready => Network != null && Network.IsConnected && Network.SceneSnapshotSyncReady && !SceneLoadPatch.BlocksSharedWorldSimulation && string.IsNullOrEmpty(SceneHelper.PendingScene);
        private static bool Authored(GameObject go) => go != null && go.scene == SceneManager.GetActiveScene() && SceneObjectIdentity.HasPrimedIdentity(go.transform) &&
            !SceneObjectIdentity.IsCheckpointBackup(go.transform) &&
            go.GetComponentInParent<NewMovement>(true) == null && go.GetComponentInParent<EnemyIdentifier>(true) == null;
        private static void Roots()
        {
            if (rootsKnown || !string.IsNullOrEmpty(SceneHelper.PendingScene)) return;
            rootsKnown = true;
            authoredRooms.Clear(); roomDoors.Clear();
            foreach (var door in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<Door>(true))
            {
                if (door == null || door.gameObject.scene != SceneManager.GetActiveScene()) continue;
                if (door.activatedRooms != null) foreach (var room in door.activatedRooms) if (Authored(room))
                {
                    authoredRooms.Add(room);
                    if (!roomDoors.TryGetValue(room, out var doors)) roomDoors[room] = doors = new List<Door>(2);
                    doors.Add(door);
                }
                if (door.deactivatedRooms != null) foreach (var room in door.deactivatedRooms) if (Authored(room)) authoredRooms.Add(room);
            }
            foreach (var zone in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<GoreZone>(true))
                if (zone != null && Authored(zone.gameObject)) authoredRooms.Add(zone.gameObject);
            // A room is also in view from the far end of any portal leading into it.
            portalViews.Clear();
            foreach (var portal in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<ULTRAKILL.Portal.Portal>(true))
            {
                if (portal == null || portal.gameObject.scene != SceneManager.GetActiveScene() || portal.entry == null || portal.exit == null) continue;
                AddPortalView(portal.entry, portal.exit);
                AddPortalView(portal.exit, portal.entry);
            }
        }
        private static void AddPortalView(Transform inside, Transform far)
        {
            for (var room = inside; room != null; room = room.parent)
            {
                if (!authoredRooms.Contains(room.gameObject) || far.IsChildOf(room)) continue;
                if (!portalViews.TryGetValue(room.gameObject, out var views)) portalViews[room.gameObject] = views = new List<Transform>(2);
                views.Add(far);
            }
        }
        // The doors that open onto a room.
        private static readonly Dictionary<GameObject, List<Door>> roomDoors = new Dictionary<GameObject, List<Door>>();
        // Whether this player's own game would show the room right now.
        private static bool ShownHere(Resident r, Camera view, bool watchingSomebodyElse)
        {
            if (!r.LeftHere || !r.HasBounds || watchingSomebodyElse || view == null || LevelExitCoordinator.IsExiting) return true;
            var at = view.transform.position;
            bool doorOpen = false, passage = FraudTvPassage.Holds(r.Room);
            if (roomDoors.TryGetValue(r.Room, out var doors))
                foreach (var door in doors) if (door != null && (door.open || door.gotPos && !door.inPos)) { doorOpen = true; break; }
            if (!passage && portalViews.TryGetValue(r.Room, out var far))
                foreach (var end in far)
                    if (end != null && (end.position - at).sqrMagnitude <= RoomStreamingPolicy.PortalRange * RoomStreamingPolicy.PortalRange) { passage = true; break; }
            var b = r.Bounds; b.Expand(12f);
            return RoomStreamingPolicy.Shows(true, true, InsideRoom(b, at), doorOpen, passage, false);
        }
        // The level itself turning a room on shows it to everybody again.
        internal static void ShownByLevel(GameObject room)
        {
            // A door opening for a teammate says nothing about this player: DoorOpened
            // shows the room while the door is open.
            if (doorActor != 0 && (Network == null || doorActor != Network.LocalPlayerId) || !RoomView.IsHidden(room)) return;
            if (rooms.TryGetValue(room, out var entry)) entry.LeftHere = false;
            RoomView.Show(room);
        }
        private static void UpdateViews()
        {
            RoomView.PruneDestroyed();
            bool hides = false;
            foreach (var r in residentScratch) if (r.Room != null && r.LeftHere) { hides = true; break; }
            if (!hides && RoomView.HiddenRooms == 0) return;
            bool alive = MonoSingleton<NewMovement>.TryGetInstance(out NewMovement local) && local != null && !local.dead && local.gameObject.activeInHierarchy;
            var camera = alive && local.cc != null ? local.cc.cam : null;
            bool elsewhere = !alive || camera == null || !camera.isActiveAndEnabled || BloodlinkPlugin.Instance.WatchingSomebodyElse;
            foreach (var r in residentScratch)
                if (r.Room != null && r.Room.activeSelf) RoomView.Wants(r.Room, ShownHere(r, camera, elsewhere));
        }
        // Player whose own room list still has this room, and who is close enough
        // to walk in or see it.
        private static bool InRange(Resident r, Vector3 p)
        {
            const float range = RoomStreamingPolicy.HoldRange;
            if (!r.HasBounds) return true;
            var b = r.Bounds;
            if (p.x >= b.min.x - range && p.x <= b.max.x + range && p.z >= b.min.z - range && p.z <= b.max.z + range &&
                p.y >= b.min.y - range && p.y <= b.max.y + 60f) return true;
            if (portalViews.TryGetValue(r.Room, out var views))
                foreach (var view in views)
                    if (view != null && (view.position - p).sqrMagnitude <= RoomStreamingPolicy.PortalRange * RoomStreamingPolicy.PortalRange) return true;
            return false;
        }
        private static bool HeldBy(Resident r, uint player, Vector3 position, out bool inRange)
        {
            inRange = false;
            if (r.Released.Contains(player)) return false;
            inRange = InRange(r, position);
            float now = Time.unscaledTime;
            if (inRange || !r.InRangeAt.TryGetValue(player, out float last)) r.InRangeAt[player] = last = now;
            return RoomStreamingPolicy.Holds(false, inRange, now, last);
        }
        private static bool Held(Resident r, bool onlyInRange = false)
        {
            if (Network == null) return false;
            bool host = Network.IsHost;
            if (MonoSingleton<NewMovement>.TryGetInstance(out NewMovement local) && local != null && !local.dead &&
                HeldBy(r, Network.LocalPlayerId, local.transform.position, out bool near) && (near || !onlyInRange)) return true;
            // A guest answers for itself; the host already spoke for everyone else.
            if (!host) return false;
            foreach (var player in Network.Players.Values)
            {
                if (player.PlayerId == Network.LocalPlayerId || player.Health == 0 || (player.MovementFlags & 4) != 0 ||
                    !Network.HasFreshPlayerSnapshot(player.PlayerId, 1)) continue;
                if (HeldBy(r, player.PlayerId, player.Position, out near) && (near || !onlyInRange)) return true;
            }
            return false;
        }
        // Bounds first: InRange needs them.
        private static bool Keep(Resident r) =>
            RoomStreamingPolicy.KeepActive(false, PhysicallyOccupied(r), false) || RoomStreamingPolicy.KeepActive(Held(r), false, FraudTvPassage.Holds(r.Room));
        private static bool Unload(Resident r)
        {
            // The pit of the exit is a room too. Nothing goes away while the party
            // is falling through it.
            if (LevelExitCoordinator.IsExiting) { r.ReleaseAt = Time.unscaledTime + UnloadGraceSeconds; return false; }
            var previous = unloading; unloading = r.Room;
            try { r.Room.SetActive(false); }
            finally { unloading = previous; }
            r.Unloaded = !r.Room.activeSelf;
            // Something else still protects it: ask again later, not every tick.
            if (!r.Unloaded) r.ReleaseAt = Time.unscaledTime + UnloadGraceSeconds;
            return r.Unloaded;
        }
        internal static bool IsRoomRoot(GameObject go)
        { if (Network == null || !Network.IsConnected || go == null) return false; Roots(); return authoredRooms.Contains(go); }
        internal static void InvalidateDiscovery() { rootsKnown = false; streamers.Clear(); lastDoorCheckFrame = -1; }
        private static bool RoomList(GameObject[] targets, ref bool any)
        {
            if (targets == null) return true;
            foreach (var target in targets)
            {
                if (target == null) continue;
                if (!Authored(target) || (!authoredRooms.Contains(target) && target.GetComponentInChildren<GoreZone>(true) == null)) return false;
                authoredRooms.Add(target); any = true;
            }
            return true;
        }
        internal static bool Owns(ObjectActivator a)
        {
            if (Network == null || !Network.IsConnected || !string.IsNullOrEmpty(SceneHelper.PendingScene) || a == null || a.forEnemies) return false;
            bool result;
            // Activate/Deactivate prefixes reach this for every activator call.
            // Authored() walks the parents three times; a cached result was
            // already computed for an authored activator, and checkpoint
            // template conversion clears this cache (InvalidateDiscovery).
            if (streamers.TryGetValue(a, out result)) return result;
            if (!Authored(a.gameObject)) return false;
            Roots(); bool any = false, trigger = false;
            foreach (var c in a.GetComponents<Collider>()) if (c.isTrigger) trigger = true;
            result = trigger && a.events != null && (a.events.onActivate == null || a.events.onActivate.GetPersistentEventCount() == 0) &&
                (a.events.onDisActivate == null || a.events.onDisActivate.GetPersistentEventCount() == 0) &&
                RoomList(a.events.toActivateObjects, ref any) && RoomList(a.events.toDisActivateObjects, ref any) && any;
            streamers[a] = result; return result;
        }
        private static Resident Get(GameObject go)
        {
            Resident entry; if (rooms.TryGetValue(go, out entry)) return entry;
            string path; if (!Authored(go) || !SceneObjectIdentity.TryBuildPath(go.transform, out path)) return null;
            entry = new Resident { Room = go, Path = path, Scene = go.scene.name, LastActive = go.activeSelf };
            rooms[go] = entry; return entry;
        }
        private static void Interest(GameObject[] list, uint actor, bool enabled)
        {
            if (list == null) return;
            Roots();
            foreach (var room in list)
            {
                if (room == null) continue;
                var entry = Get(room); if (entry == null) continue;
                if (actor == Network.LocalPlayerId) { entry.LeftHere = !enabled; if (enabled) RoomView.Show(room); }
                if (Network.IsHost)
                {
                    if (enabled) { entry.Released.Remove(actor); entry.InRangeAt[actor] = Time.unscaledTime; entry.ReleaseAt = 0f; }
                    else entry.Released.Add(actor);
                    entry.StreamingControlled = true;
                    // The entry is new to us when a door asks for the first time:
                    // the room's own state is what everybody has seen so far.
                    if (enabled || (room.activeSelf && Keep(entry)))
                    {
                        entry.ReleaseAt = 0f;
                        if (enabled) entry.Unloaded = false;
                        if (!room.activeSelf) room.SetActive(true);
                    }
                    else if (room.activeSelf)
                    {
                        if (entry.ReleaseAt == 0f) entry.ReleaseAt = Time.unscaledTime + UnloadGraceSeconds;
                        if (Time.unscaledTime >= entry.ReleaseAt && !DoorTransitioning()) Unload(entry);
                    }
                    Publish(entry);
                }
                else if (enabled)
                {
                    entry.Released.Remove(actor); entry.InRangeAt[actor] = Time.unscaledTime;
                    entry.PredictedUntil = Time.unscaledTime + Mathf.Max(2, Network.PingMilliseconds * .004f);
                    entry.ReleaseAt = 0f;
                    if (!room.activeSelf) room.SetActive(true);
                } // Predict loading only, never unload another player's floor.
                else entry.Released.Add(actor);
            }
        }
        // Room bounds end at the highest collider (+6 m). Rocket jumps, whiplash and
        // dashes in open arenas leave that box upwards; the room then streamed out
        // under an airborne player, who fell into the void. Test horizontally, with
        // a generous vertical band.
        private static bool InsideRoom(Bounds b, Vector3 p) =>
            p.x >= b.min.x && p.x <= b.max.x && p.z >= b.min.z && p.z <= b.max.z && p.y >= b.min.y - 10f && p.y <= b.max.y + 60f;
        private static bool PhysicallyOccupied(Resident r)
        {
            if (!r.HasBounds && Time.unscaledTime < r.RetryBoundsAt) return true;
            // A room root that moves is measured again at most every two seconds:
            // the walk covers every collider under it.
            if (!r.HasBounds || (Time.unscaledTime >= r.RetryBoundsAt && r.BoundsMatrix != r.Room.transform.localToWorldMatrix))
            {
                r.RetryBoundsAt = Time.unscaledTime + 2f;
                bool found = false; Bounds bounds = default;
                r.Room.GetComponentsInChildren(true, boundsDiscoveryScratch);
                foreach (var c in boundsDiscoveryScratch)
                {
                    if (c == null || c.isTrigger) continue;
                    // Limbs, corpses, gibs and enemy hit volumes are not the room.
                    int layer = c.gameObject.layer; if (layer == 10 || layer == 11 || layer == 12) continue;
                    Bounds local;
                    if (c is BoxCollider box) local = new Bounds(box.center, box.size);
                    else if (c is MeshCollider mesh && mesh.sharedMesh != null) local = mesh.sharedMesh.bounds;
                    else continue;
                    var matrix = c.transform.localToWorldMatrix; var e = local.extents;
                    var extents = new Vector3(Mathf.Abs(matrix.m00) * e.x + Mathf.Abs(matrix.m01) * e.y + Mathf.Abs(matrix.m02) * e.z,
                        Mathf.Abs(matrix.m10) * e.x + Mathf.Abs(matrix.m11) * e.y + Mathf.Abs(matrix.m12) * e.z,
                        Mathf.Abs(matrix.m20) * e.x + Mathf.Abs(matrix.m21) * e.y + Mathf.Abs(matrix.m22) * e.z);
                    var world = new Bounds(matrix.MultiplyPoint3x4(local.center), extents * 2);
                    if (world.size.sqrMagnitude > 1000000) continue;
                    if (!found) { bounds = world; found = true; } else bounds.Encapsulate(world);
                }
                if (!found)
                {
                    // Retain unknown rooms conservatively, without repeatedly
                    // allocating/scanning an empty geometry tree each tick.
                    return true;
                }
                bounds.Expand(6); r.Bounds = bounds; r.BoundsMatrix = r.Room.transform.localToWorldMatrix; r.HasBounds = true;
            }
            if (!Network.IsHost)
            {
                NewMovement local;
                if (MonoSingleton<NewMovement>.TryGetInstance(out local) && local != null && !local.dead && InsideRoom(r.Bounds, local.transform.position)) return true;
            }
            foreach (var pending in joiningReservations)
                if (Time.unscaledTime < pending.Value && Network.Players.ContainsKey(pending.Key) && !Network.HasFreshPlayerSnapshot(pending.Key, 1)) return true;
            foreach (var player in Network.Players.Values)
                if (player.Health > 0 && (player.MovementFlags & 4) == 0 &&
                    (player.PlayerId == Network.LocalPlayerId || Network.HasFreshPlayerSnapshot(player.PlayerId, 1)) && InsideRoom(r.Bounds, player.Position)) return true;
            return false;
        }
        private static bool DoorTransitioning()
        {
            if (lastDoorCheckFrame == Time.frameCount) return doorInMotion;
            lastDoorCheckFrame = Time.frameCount;
            if (!SceneQuery.TryFindInActiveScenePeriodic<Door>(false, out var all)) return doorInMotion;
            for (var i = 0; i < all.Length; i++)
            {
                var door = all[i];
                if (door == null || !door.gameObject.scene.IsValid() || door.gameObject.scene != SceneManager.GetActiveScene()) continue;
                if (door.gotPos && !door.inPos) return doorInMotion = true;
            }
            return doorInMotion = false;
        }
        private static void Apply(ObjectActivator a, uint actor, bool active)
        {
            applying = true;
            try { Interest(a.events.toActivateObjects, actor, active); Interest(a.events.toDisActivateObjects, actor, !active); }
            finally { applying = false; }
        }
        internal static bool Route(ObjectActivator a, bool active, bool ignoreDisabled = false)
        {
            if (applying || !Owns(a) || !Ready ||
                SharedMechanismPolicy.KeepNativeAuthority(Network.IsHost, Network.IsConnected, Network.Players.Count)) return false;
            if (active && ((!a.gameObject.activeSelf && !ignoreDisabled) || (a.oneTime && a.activated) || (a.obac != null && !a.obac.readyToActivate))) return true;
            if (active) { a.activated = true; a.activating = false; }
            else { if (!a.oneTime) a.activated = false; a.activating = false; a.CancelInvoke("Activate"); }
            Apply(a, Network.LocalPlayerId, active);
            if (!Network.IsHost)
            {
                string scene, path; byte index;
                if (SceneObjectIdentity.TryBuild(a, out scene, out path, out index))
                {
                    unchecked { if (++sequence == 0) sequence = 1; }
                    Network.SendToHost(MessageType.RoomStreamRequest, SceneObjectStateCodec.Encode(new SceneObjectState
                    {
                        Sequence = sequence,
                        OwnerId = Network.LocalPlayerId,
                        ComponentIndex = index,
                        Scene = scene,
                        Path = path,
                        Operation = SceneObjectOperation.SetActive,
                        Rotation = Quaternion.identity,
                        Position = CaptureLocalPosition(),
                        Active = active
                    }));
                }
            }
            return true;
        }
        private static Vector3 CaptureLocalPosition()
        {
            NewMovement local;
            return MonoSingleton<NewMovement>.TryGetInstance(out local) && local != null ? local.transform.position : Vector3.zero;
        }
        internal static void OpenForPlayer(Door door, uint actor, bool enemy, bool skull)
        { uint old = doorActor; doorActor = actor; try { door.Open(enemy, skull); } finally { doorActor = old; } }
        internal static void DoorOpened(Door door)
        {
            if (!Ready || door == null || (!door.open && !door.startOpen) || door.activatedRooms == null ||
                SharedMechanismPolicy.KeepNativeAuthority(Network.IsHost, Network.IsConnected, Network.Players.Count)) return;
            if (RoomView.HiddenRooms != 0) foreach (var room in door.activatedRooms) RoomView.Show(room);
            Interest(door.activatedRooms, doorActor != 0 ? doorActor : Network.LocalPlayerId, true);
        }
        internal static bool Optimize(Door door)
        {
            if (Network == null || !Network.IsConnected || door == null) return false;
            if (SharedMechanismPolicy.KeepNativeAuthority(Network.IsHost, Network.IsConnected, Network.Players.Count)) return false;
            if (!Ready) return true;
            Interest(door.deactivatedRooms, Network.LocalPlayerId, false);
            if (!Network.IsHost)
            {
                string scene, path; byte index;
                if (SceneObjectIdentity.TryBuild(door, out scene, out path, out index))
                {
                    unchecked { if (++sequence == 0) sequence = 1; }
                    Network.SendToHost(MessageType.RoomStreamRequest, SceneObjectStateCodec.Encode(new SceneObjectState
                    {
                        Sequence = sequence,
                        OwnerId = Network.LocalPlayerId,
                        ComponentIndex = index,
                        Scene = scene,
                        Path = path,
                        Operation = SceneObjectOperation.Pose,
                        Rotation = Quaternion.identity,
                        Position = CaptureLocalPosition()
                    }));
                }
            }
            return true;
        }
        private static bool Touching(ObjectActivator a, Vector3 p)
        {
            foreach (var c in a.GetComponents<Collider>())
            {
                if (c == null || !c.enabled || !c.isTrigger) continue;
                if (c is BoxCollider box)
                {
                    var local = box.transform.InverseTransformPoint(p) - box.center;
                    var size = box.size * .5f;
                    var scale = box.transform.lossyScale;
                    if (Mathf.Abs(local.x) <= size.x + 3 / Mathf.Max(.01f, Mathf.Abs(scale.x)) && Mathf.Abs(local.y) <= size.y + 3 / Mathf.Max(.01f, Mathf.Abs(scale.y)) &&
                        Mathf.Abs(local.z) <= size.z + 3 / Mathf.Max(.01f, Mathf.Abs(scale.z))) return true;
                }
                else if (c.gameObject.activeInHierarchy && (c.ClosestPoint(p) - p).sqrMagnitude <= 9) return true;
            }
            return false;
        }
        internal static void ReceiveRequest(uint sender, byte[] bytes)
        {
            if (!Ready || !Network.IsHost || !Network.HasFreshPlayerSnapshot(sender, .75f) || !SceneLoadPatch.CanDriveMechanisms(sender)) return;
            PlayerSnapshot actor;
            if (!Network.Players.TryGetValue(sender, out actor) || actor.Health == 0 || (actor.MovementFlags & 4) != 0) return;
            var s = SceneObjectStateCodec.Decode(bytes);
            if (s.OwnerId != sender || s.Revision != 0 || (s.Operation != SceneObjectOperation.SetActive && s.Operation != SceneObjectOperation.Pose) || !SceneObjectIdentity.IsCurrentScene(s.Scene) ||
                !rate.TryAccept(sender, Time.unscaledTime) || !requests.TryAccept(sender, s.Sequence)) return;
            if (s.Operation == SceneObjectOperation.Pose)
            {
                var door = SceneObjectIdentity.Resolve<Door>(s.Scene, s.Path, s.ComponentIndex);
                if (door == null || (s.Position - actor.Position).sqrMagnitude > 35f * 35f) return;
                bool near = (door.transform.position - actor.Position).sqrMagnitude < 20f * 20f;
                if (near)
                {
                    Interest(door.deactivatedRooms, sender, false);
                    Interest(door.activatedRooms, sender, true);
                }
                return;
            }
            var source = SceneObjectIdentity.Resolve<ObjectActivator>(s.Scene, s.Path, s.ComponentIndex);
            if (!Owns(source) || (s.Position - actor.Position).sqrMagnitude > 35f * 35f ||
                (!Touching(source, actor.Position) && !Touching(source, s.Position))) return;
            receivedRoomRequests++;
            Apply(source, sender, s.Active);
        }
        private static SceneObjectState State(Resident r)
        {
            unchecked { if (++revision == 0) revision = 1; }
            return new SceneObjectState
            {
                Sequence = revision,
                Revision = revision,
                OwnerId = 1,
                Operation = SceneObjectOperation.SetActive,
                Scene = r.Scene,
                Path = r.Path,
                Rotation = Quaternion.identity,
                Active = r.Room.activeSelf
            };
        }
        private static void Publish(Resident r)
        { if (r.Room == null) return; r.LastActive = r.Room.activeSelf; Network.BroadcastReliable(MessageType.RoomStreamState, SceneObjectStateCodec.Encode(State(r))); }
        // A late joiner receives room states before the checkpoint has created the
        // rooms they describe: keep the newest one per path until it resolves.
        private sealed class WaitingRoom { internal byte[] Payload; internal uint Revision; internal float ExpiresAt; }
        private static readonly Dictionary<string, WaitingRoom> waitingRooms = new Dictionary<string, WaitingRoom>();
        private static readonly List<string> waitingScratch = new List<string>();
        private static float waitingRetryAt;
        private static void RetryWaitingRooms()
        {
            if (waitingRooms.Count == 0 || Time.unscaledTime < waitingRetryAt) return;
            waitingRetryAt = Time.unscaledTime + 1f;
            waitingScratch.Clear(); waitingScratch.AddRange(waitingRooms.Keys);
            foreach (var path in waitingScratch)
            {
                var waiting = waitingRooms[path];
                if (Time.unscaledTime >= waiting.ExpiresAt) waitingRooms.Remove(path);
                else ReceiveState(waiting.Payload);
            }
        }
        internal static void ReceiveState(byte[] bytes)
        {
            if (Network == null || Network.IsHost) return;
            var s = SceneObjectStateCodec.Decode(bytes);
            if (s.Operation != SceneObjectOperation.SetActive || s.Revision == 0 || !SceneObjectIdentity.IsCurrentScene(s.Scene)) return;
            var target = SceneObjectIdentity.Resolve<Transform>(s.Scene, s.Path, 0);
            waitingRooms.TryGetValue(s.Path, out var held);
            if (target == null)
            {
                if (held != null && unchecked((int)(s.Revision - held.Revision)) <= 0) return;
                if (held != null || waitingRooms.Count < 512)
                    waitingRooms[s.Path] = new WaitingRoom { Payload = bytes, Revision = s.Revision, ExpiresAt = Time.unscaledTime + 30f };
                return;
            }
            if (held != null) waitingRooms.Remove(s.Path);
            var r = Get(target.gameObject); if (r == null || r.Applied != 0 && unchecked((int)(s.Revision - r.Applied)) <= 0) return;
            r.Applied = s.Revision; r.LastActive = s.Active;
            if (s.Active)
            {
                r.PredictedUntil = 0; r.ReleaseAt = 0;
                // Coming back for whatever reason, it starts out visible.
                if (!target.gameObject.activeSelf) r.LeftHere = false;
            }
            else if (r.ReleaseAt == 0f) r.ReleaseAt = Time.unscaledTime + UnloadGraceSeconds;
            applying = true;
            try
            {
                if (s.Active) { if (!target.gameObject.activeSelf) target.gameObject.SetActive(true); }
                else if (target.gameObject.activeSelf && Time.unscaledTime >= r.PredictedUntil && Time.unscaledTime >= r.ReleaseAt &&
                    !Keep(r) && !DoorTransitioning()) Unload(r);
            }
            finally { applying = false; }
        }
        internal static void SendCurrent(uint player)
        {
            if (Network == null || !Network.IsHost) return;
            if (!Network.HasFreshPlayerSnapshot(player, 1)) joiningReservations[player] = Time.unscaledTime + 3;
            Roots(); foreach (var room in authoredRooms) if (room != null) Get(room);
            foreach (var r in new List<Resident>(rooms.Values))
            { if (r.Room == null) continue; Network.SendToPlayer(player, MessageType.RoomStreamState, SceneObjectStateCodec.Encode(State(r))); }
        }
        internal static void Forget(uint player)
        { requests.Remove(player); rate.Remove(player); joiningReservations.Remove(player); foreach (var r in rooms.Values) { r.Released.Remove(player); r.InRangeAt.Remove(player); } }
        internal static void Update()
        {
            if (Network == null || !Network.IsConnected) { if (rooms.Count > 0 || streamers.Count > 0 || RoomView.HiddenRooms != 0) { RestoreOwnRooms(); Reset(); } return; }
            RoomView.Update();
            if (!Ready || Time.unscaledTime < tickAt) return;
            ownId = Network.LocalPlayerId;
            if (Network.IsHost && Network.Players.Count <= 1) { tickAt = Time.unscaledTime + .5f; RestoreOwnRooms(); RoomView.Reset(); return; }
            if (!Network.IsHost)
            {
                tickAt = Time.unscaledTime + .25f;
                RetryWaitingRooms();
                residentScratch.Clear(); residentScratch.AddRange(rooms.Values);
                foreach (var r in residentScratch)
                    if (r.Room != null && r.Applied != 0 && !r.LastActive && r.Room.activeSelf &&
                        Time.unscaledTime >= r.PredictedUntil && Time.unscaledTime >= r.ReleaseAt &&
                        !Keep(r) && !DoorTransitioning())
                    { applying = true; try { Unload(r); } finally { applying = false; } }
                UpdateViews();
                return;
            }
            tickAt = Time.unscaledTime + .25f;
            // Publish/SetActive can re-enter room bookkeeping: iterate a copy,
            // reused instead of allocated four times a second.
            residentScratch.Clear(); residentScratch.AddRange(rooms.Values);
            foreach (var r in residentScratch)
            {
                if (r.Room == null) continue;
                if (r.LastActive != r.Room.activeSelf)
                {
                    // The level switched it for everybody (puzzle, checkpoint, boss).
                    r.StreamingControlled = r.Unloaded = r.LeftHere = false; r.ReleaseAt = 0f; r.Released.Clear(); r.InRangeAt.Clear();
                    Publish(r); continue;
                }
                if (!r.StreamingControlled) continue;
                if (!r.Room.activeSelf)
                {
                    if (r.Unloaded && RoomStreamingPolicy.MayReload(r.Unloaded, Held(r, true)))
                    { r.Room.SetActive(true); r.Unloaded = false; r.ReleaseAt = 0f; Publish(r); }
                    continue;
                }
                // Until somebody leaves it through a door it is simply the level.
                if (r.Released.Count == 0 || Keep(r)) { r.ReleaseAt = 0f; continue; }
                if (r.ReleaseAt == 0f) r.ReleaseAt = Time.unscaledTime + UnloadGraceSeconds;
                if (Time.unscaledTime >= r.ReleaseAt && !DoorTransitioning() && Unload(r)) Publish(r);
            }
            UpdateViews();
        }
    }
    [HarmonyPatch(typeof(Door), nameof(Door.Open))]
    internal static class TrackDoorRoomInterestPatch
    { private static void Postfix(Door __instance) { RoomStreaming.DoorOpened(__instance); } }
    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Activate), new[] { typeof(bool) })]
    internal static class RoomActivatePatch
    { private static bool Prefix(ObjectActivator __instance, bool ignoreDisabled) => !RoomStreaming.Route(__instance, true, ignoreDisabled); }
    [HarmonyPatch(typeof(ObjectActivator), nameof(ObjectActivator.Deactivate))]
    internal static class RoomDeactivatePatch
    { private static bool Prefix(ObjectActivator __instance) => !RoomStreaming.Route(__instance, false); }
}
