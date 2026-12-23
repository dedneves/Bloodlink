using System.Collections.Generic;
using System.Linq;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class EncounterRecovery
    {
        private static Door[] doors = new Door[0];
        private sealed class Gate { internal Door Door; internal Bounds ClosedBounds; }
        private static readonly List<Gate> gates = new List<Gate>();
        private static GameObject room;
        private static V2 encounterV2;
        private static ActivateArena pendingArena;
        private static V2[] v2Cache;
        private static EnemyIdentifier[] bossCache;
        private static float nextV2Scan, nextBossPresenceScan;
        private static Vector3? v2ChaseExit;
        internal static void MarkV2ChaseExit(Vector3 position)
        {
            v2ChaseExit = position;
            if (hasPendingTeleport && IsRetiredV2Arena(pendingTeleport)) hasPendingTeleport = false;
        }
        private static bool IsRetiredV2Arena(Vector3 destination) =>
            v2ChaseExit.HasValue && (destination - v2ChaseExit.Value).sqrMagnitude < 125f * 125f;
        private static bool HasLiveBossNearAnchor()
        {
            if (!hasAnchor || IsRetiredV2Arena(anchor)) return false;
            // A deferred refresh (SceneScanGate) keeps the previous array a frame longer.
            if (bossCache == null) { nextBossPresenceScan = Time.unscaledTime + 2f; bossCache = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>(); }
            else if (Time.unscaledTime >= nextBossPresenceScan && ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic<EnemyIdentifier>(false, out var bosses))
            { nextBossPresenceScan = Time.unscaledTime + 2f; bossCache = bosses; }
            foreach (var boss in bossCache)
                if (boss != null && boss.isBoss && !boss.dead && boss.gameObject.activeInHierarchy &&
                    (boss.transform.position - anchor).sqrMagnitude < 120f * 120f) return true;
            return false;
        }
        private static bool ScriptedChase(V2 v) => v != null && v.secondEncounter && (!v.firstPhase || v.escaping || v.slideOnly || v.dead);
        internal static bool IsScriptedV2Traversal()
        {
            if (ScriptedChase(encounterV2)) return true;
            if (v2Cache == null) { nextV2Scan = Time.unscaledTime + 2f; v2Cache = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<V2>(); }
            else if (Time.unscaledTime >= nextV2Scan && ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic<V2>(false, out var v2s))
            { nextV2Scan = Time.unscaledTime + 2f; v2Cache = v2s; }
            foreach (var v in v2Cache)
                if (v != null && v.secondEncounter && (!v.firstPhase || v.escaping || v.slideOnly || v.inIntro || v.dead)) return true;
            return false;
        }
        internal static bool TryGetAnchor(out Vector3 position)
        {
            position = anchor;
            return hasAnchor;
        }
        // Decided four times a second in ObserveBoss, for this player.
        internal static bool IsOutsideEncounter => hasAnchor && localOutside;
        private static bool localOutside, wasLocked;
        private static readonly EncounterPresence presence = new EncounterPresence();
        private static Transform anchorRoom;
        internal static void NoteLocalRecovery(BloodlinkPlugin plugin)
        { localOutside = false; presence.Recovered(plugin.Network.LocalPlayerId); }

        // True when this player is locked out, or behind while a boss fight runs in
        // another room, and has not been part of the encounter yet.
        private static bool ShouldBringIn(uint player, Vector3 position, bool locked)
        {
            if (presence.IsInside(player)) return false;
            var floor = EncounterRoom.Compare(position, anchorRoom);
            if (!locked && floor == EncounterFloor.Unknown) return false;
            bool behind = locked
                ? EncounterPresence.Behind(floor, floor != EncounterFloor.Same && CrossesLockedDoor(position, anchor), EncounterRoom.HasPortals)
                : floor == EncounterFloor.Other && (position - anchor).sqrMagnitude > 90f * 90f;
            return presence.Observe(player, floor, behind, Time.unscaledTime);
        }

        // The same room again (its next wave, or a restart of it) keeps what is known.
        private static void AnchorChanged()
        {
            var next = EncounterRoom.At(anchor);
            if (next == null || next != anchorRoom) { presence.Clear(); localOutside = false; }
            anchorRoom = next;
        }
        private static Vector3 anchor;
        private static bool hasAnchor;
        private static float nextCheck, nextBossScan, pendingCaptureUntil;
        private static Vector3 pendingTeleport;
        private static bool hasPendingTeleport;
        private static float pendingTeleportUntil, nextTeleportAttempt;
        private static readonly HashSet<int> observedBosses = new HashSet<int>();
        private static GameObject[] pendingSpawns;
        private static Door[] pendingDoors;
        private static readonly Dictionary<uint, float> nextManual = new Dictionary<uint, float>();
        private static readonly Dictionary<uint, float> nextRecovery = new Dictionary<uint, float>();
        private static readonly Vector3[] offsets = { Vector3.right * 2f, Vector3.left * 2f, Vector3.forward * 2f, Vector3.back * 2f };
        internal static bool IsLocked => hasAnchor && !IsRetiredV2Arena(anchor) && !ScriptedChase(encounterV2) && doors.Any(door => door != null && door.locked);

        internal static void Reset()
        {
            v2ChaseExit = null;
            observedBosses.Clear(); gates.Clear(); doors = new Door[0]; room = null; encounterV2 = null; pendingArena = null; v2Cache = null; bossCache = null; nextV2Scan = nextBossPresenceScan = 0f; hasAnchor = false;
            nextCheck = nextBossScan = pendingCaptureUntil = 0f; nextRecovery.Clear(); nextManual.Clear();
            pendingSpawns = null; pendingDoors = null; pendingArena = null;
            hasPendingTeleport = false; pendingTeleportUntil = nextTeleportAttempt = 0f;
            presence.Clear(); localOutside = wasLocked = false; anchorRoom = null; EncounterRoom.Clear();
        }

        internal static void ObserveBoss(BloodlinkPlugin plugin)
        {
            if (!plugin.IsConnected || !plugin.Network.SceneSnapshotSyncReady || LevelExitCoordinator.IsExiting || SceneLoadPatch.IsTransitionInProgress) return;
            if (plugin.IsHost && plugin.Network.Players.Count <= 1) { localOutside = false; return; }
            TryPendingTeleport(plugin);
            if (plugin.IsHost && Time.unscaledTime >= nextBossScan)
            {
                nextBossScan = Time.unscaledTime + 1.5f;
                TryPendingCapture(plugin);
                foreach (var enemy in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>())
                {
                    if (enemy == null || !enemy.isBoss || enemy.dead || !enemy.gameObject.activeInHierarchy) continue;
                    if (observedBosses.Contains(enemy.GetInstanceID()) || !plugin.Network.Players.Values.Any(player => player.Health > 0 &&
                        (player.Position - enemy.transform.position).sqrMagnitude < 120f * 120f)) continue;
                    var bossV2 = enemy.GetComponent<V2>();
                    if (ScriptedChase(bossV2)) continue;
                    var candidates = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<Door>();
                    var locked = candidates.Where(door => door != null && door.locked &&
                        (door.transform.position - enemy.transform.position).sqrMagnitude <= 60f * 60f).ToArray();
                    if (TryAnchor(enemy.transform.position, plugin, out var safe))
                    { encounterV2 = bossV2; SetAnchor(locked, safe, enemy.GetComponentInParent<GoreZone>(), plugin); observedBosses.Add(enemy.GetInstanceID()); break; }
                    if (TryFloorAtPartyHeight(enemy.transform.position, plugin, out safe))
                    { encounterV2 = bossV2; SetAnchor(locked, safe, enemy.GetComponentInParent<GoreZone>(), plugin); observedBosses.Add(enemy.GetInstanceID()); break; }
                }
            }
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 0.25f;
            // Doors that were open let anybody walk out again: ask anew once they close.
            bool closed = IsLocked;
            if (closed && !wasLocked) presence.Clear();
            wasLocked = closed;
            if (!closed)
            {
                var own = MonoSingleton<NewMovement>.Instance;
                localOutside = own != null && !own.dead && HasLiveBossNearAnchor() && ShouldBringIn(plugin.Network.LocalPlayerId, own.transform.position, false);
                return;
            }
            CaptureGates();
            VerifyLocalPlayer(plugin);
            if (!plugin.IsHost) return;
            foreach (var player in plugin.Network.Players.Values)
            {
                // Who comes back to life may do so outside: ask again.
                if (player.Health == 0 || (player.MovementFlags & 4) != 0) presence.Forget(player.PlayerId);
                if (plugin.HasSlashTraversal(player.PlayerId) || player.PlayerId == plugin.Network.LocalPlayerId || player.Health == 0 || (player.MovementFlags & 4) != 0 ||
                    !plugin.Network.HasFreshPlayerSnapshot(player.PlayerId, 1f) || NativeTraversalAuthority.ApproachingExit(player.Position) || !ShouldBringIn(player.PlayerId, player.Position, true)) continue;
                float until;
                if (nextRecovery.TryGetValue(player.PlayerId, out until) && Time.unscaledTime < until) continue;
                nextRecovery[player.PlayerId] = Time.unscaledTime + 1.5f;
                if (!TryGetSpawn(plugin, out var destination)) continue;
                presence.Recovered(player.PlayerId);
                plugin.Network.AllowPlayerReposition(player.PlayerId);
                plugin.Network.SendToPlayer(player.PlayerId, MessageType.EncounterRecovery, EncodeDestination(destination));
            }
        }

        internal static void Capture(ActivateArena arena, BloodlinkPlugin plugin)
        {
            if (!plugin.IsHost || arena == null || arena.forEnemy) return;
            pendingCaptureUntil = Time.unscaledTime + 5f;
            pendingArena = arena;
            pendingSpawns = arena.enemies;
            pendingDoors = arena.doors ?? new Door[0];
            TryPendingCapture(plugin);
        }

        private static void TryPendingCapture(BloodlinkPlugin plugin)
        {
            if (pendingDoors == null && pendingArena == null) return;
            var captured = false;
            if (pendingSpawns != null)
                foreach (var source in pendingSpawns)
                {
                    if (source == null) continue;
                    var enemy = source.GetComponentInChildren<EnemyIdentifier>(true);
                    if (enemy != null && TryAnchor(enemy.transform.position, plugin, out var safe))
                    { encounterV2 = enemy.GetComponent<V2>(); if (ScriptedChase(encounterV2)) continue; SetAnchor(pendingDoors ?? new Door[0], safe, enemy.GetComponentInParent<GoreZone>(), plugin); captured = true; break; }
                    if (enemy != null && TryFloorAtPartyHeight(enemy.transform.position, plugin, out safe))
                    { encounterV2 = enemy.GetComponent<V2>(); if (ScriptedChase(encounterV2)) continue; SetAnchor(pendingDoors ?? new Door[0], safe, enemy.GetComponentInParent<GoreZone>(), plugin); captured = true; break; }
                }
            if (!captured && pendingArena != null &&
                (TryAnchor(pendingArena.transform.position, plugin, out var arenaSafe) ||
                 TryFloorAtPartyHeight(pendingArena.transform.position, plugin, out arenaSafe)))
            {
                encounterV2 = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<V2>().FirstOrDefault(v => v != null && v.secondEncounter &&
                    (v.transform.position - arenaSafe).sqrMagnitude < 120f * 120f);
                if (!ScriptedChase(encounterV2))
                {
                    SetAnchor(pendingDoors ?? new Door[0], arenaSafe, pendingArena.GetComponentInParent<GoreZone>(), plugin);
                    captured = true;
                }
            }
            if (!captured && Time.unscaledTime >= pendingCaptureUntil)
            { pendingDoors = null; pendingSpawns = null; pendingArena = null; }
        }

        private static bool TryFloorAtPartyHeight(Vector3 authoredPosition, BloodlinkPlugin plugin, out Vector3 safe)
        {
            foreach (var player in plugin.Network.Players.Values)
            {
                if (player.Health == 0 || (player.MovementFlags & 4) != 0 ||
                    (player.Position - authoredPosition).sqrMagnitude > 90f * 90f) continue;
                var probe = new Vector3(authoredPosition.x, player.Position.y, authoredPosition.z);
                if (TryAnchor(probe, plugin, out safe)) return true;
            }
            safe = default; return false;
        }

        private static bool TryAnchor(Vector3 near, BloodlinkPlugin plugin, out Vector3 safe)
        {
            foreach (var offset in offsets)
                if (plugin.TryFindStandingPosition(near + offset + Vector3.up * 1.25f, out safe)) return true;
            return plugin.TryFindStandingPosition(near, out safe);
        }
        private static void SetAnchor(Door[] source, Vector3 safe, GoreZone zone, BloodlinkPlugin plugin)
        {
            doors = source.Where(door => door != null).Take(32).ToArray();
            anchor = safe; hasAnchor = true; room = zone != null ? zone.gameObject : null; AnchorChanged();
            plugin.AddSystemChat("encounter-active", "Encounter active. Stranded players will be brought inside.", "Combate iniciado. Players presos do lado de fora serao trazidos para dentro.", 10f);
            CaptureGates();
            pendingSpawns = null; pendingDoors = null; pendingArena = null;
            plugin.Network.BroadcastReliable(MessageType.EncounterRecovery, Encode(false));
        }
        private static byte[] Encode(bool teleport) => EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
            Scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Position = anchor, Teleport = teleport,
            DoorKeys = doors.Select(DoorStateSync.GetStableKey).Where(key => key != 0).ToArray() });

        private static byte[] EncodeDestination(Vector3 destination) => EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
            Scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, Position = destination, Teleport = true,
            DoorKeys = doors.Select(DoorStateSync.GetStableKey).Where(key => key != 0).ToArray() });
        internal static void Receive(byte[] payload, BloodlinkPlugin plugin)
        {
            var state = EncounterRecoveryCodec.Decode(payload);
            if (plugin.IsHost || !SceneObjectIdentity.IsCurrentScene(state.Scene) || LevelExitCoordinator.IsExiting) return;
            if (IsRetiredV2Arena(state.Position)) return;
            var keys = new HashSet<uint>(state.DoorKeys);
            doors = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<Door>(true).Where(door => door != null &&
                SceneObjectIdentity.IsCurrentScene(door.gameObject.scene.name) && keys.Contains(DoorStateSync.GetStableKey(door))).ToArray();
            anchor = state.Position; hasAnchor = state.Position.sqrMagnitude > .01f;
            // Being brought in is not a new encounter: what is known about it stays.
            if (state.Teleport) anchorRoom = EncounterRoom.At(anchor); else AnchorChanged();
            encounterV2 = FindEncounterV2(anchor);
            CaptureGates();
            if (state.Teleport)
            {
                pendingTeleport = anchor; hasPendingTeleport = true;
                pendingTeleportUntil = Time.unscaledTime + 2f; nextTeleportAttempt = 0f;
                TryPendingTeleport(plugin);
            }
            else if (IsLocked) plugin.AddSystemChat("encounter-active", "Encounter active. Stranded players will be brought inside.", "Combate iniciado. Players presos do lado de fora serao trazidos para dentro.", 10f);
        }
        private static void TryPendingTeleport(BloodlinkPlugin plugin)
        {
            if (plugin.HasSlashTraversal(plugin.Network.LocalPlayerId)) { hasPendingTeleport = false; return; }
            if (!hasPendingTeleport) return;
            if (Time.unscaledTime > pendingTeleportUntil || !plugin.IsConnected || plugin.IsHost ||
                !plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress || LevelExitCoordinator.IsExiting)
            { hasPendingTeleport = false; return; }
            if (Time.unscaledTime < nextTeleportAttempt) return;
            nextTeleportAttempt = Time.unscaledTime + .1f;
            var local = MonoSingleton<NewMovement>.Instance;
            if (local == null || local.dead || local.levelOver ||
                !plugin.TryFindStandingPosition(pendingTeleport, out var verified)) return;
            hasPendingTeleport = false; NoteLocalRecovery(plugin);
            plugin.RecoverToEncounterPosition(verified);
        }
        private static V2 FindEncounterV2(Vector3 at)
        {
            V2 nearest = null; float distance = 120f * 120f;
            foreach (var v in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<V2>())
                if (v.secondEncounter && (v.transform.position - at).sqrMagnitude < distance)
                { nearest = v; distance = (v.transform.position - at).sqrMagnitude; }
            return nearest;
        }
        internal static void SendCurrent(BloodlinkPlugin plugin, uint playerId)
        {
            if (plugin.IsHost && hasAnchor) plugin.Network.SendToPlayer(playerId, MessageType.EncounterRecovery, Encode(false));
        }
        internal static void VerifyLocalPlayer(BloodlinkPlugin plugin)
        {
            var local = MonoSingleton<NewMovement>.Instance;
            localOutside = false;
            if (local == null || local.dead) presence.Forget(plugin.Network.LocalPlayerId);
            if (plugin.HasSlashTraversal(plugin.Network.LocalPlayerId) || ULTRAKILL.Bloodlink.Players.PlatformerSync.Active || !IsLocked || local == null || NativeTraversalAuthority.LocalTraversalActive || NativeTraversalAuthority.ApproachingExit(local.transform.position) || local.dead || local.levelOver || LevelExitCoordinator.IsExiting ||
                !plugin.Network.SceneSnapshotSyncReady || !ShouldBringIn(plugin.Network.LocalPlayerId, local.transform.position, true)) return;
            localOutside = true;
            // A guest is brought in by the host, who asks the same question.
            if (!plugin.IsHost) return;
            float until;
            if (nextRecovery.TryGetValue(plugin.Network.LocalPlayerId, out until) && Time.unscaledTime < until) return;
            nextRecovery[plugin.Network.LocalPlayerId] = Time.unscaledTime + 1.5f;
            NoteLocalRecovery(plugin);
            plugin.Network.AllowPlayerReposition(plugin.Network.LocalPlayerId);
            plugin.RecoverToEncounterPosition(anchor);
        }
        private static UnityEngine.AI.NavMeshPath route;
        private static readonly Vector3[] routeCorners = new Vector3[128];
        private static bool CrossesLockedDoor(Vector3 position, Vector3 destination)
        {
            // Check the authored walkable route as well as the direct segment:
            // adjacent corridors can bend around the closed entrance.
            bool locked = false;
            foreach (var gate in gates)
            {
                if (gate.Door == null || !gate.Door.locked) continue;
                locked = true;
                if (EncounterRecoveryPolicy.OutsideGate(position, destination, gate.ClosedBounds.min, gate.ClosedBounds.max)) return true;
            }
            if (!locked) return false;
            if (route == null) route = new UnityEngine.AI.NavMeshPath();
            bool hasPath = UnityEngine.AI.NavMesh.SamplePosition(position, out var from, 3f, UnityEngine.AI.NavMesh.AllAreas) &&
                UnityEngine.AI.NavMesh.SamplePosition(destination, out var to, 3f, UnityEngine.AI.NavMesh.AllAreas) &&
                UnityEngine.AI.NavMesh.CalculatePath(from.position, to.position, UnityEngine.AI.NavMesh.AllAreas, route);
            int corners = hasPath ? route.GetCornersNonAlloc(routeCorners) : 0;
            foreach (var gate in gates)
            {
                if (gate.Door == null || !gate.Door.locked) continue;
                for (int i = 1; i < corners; i++)
                    if (EncounterRecoveryPolicy.CrossesGate(routeCorners[i-1], routeCorners[i], gate.ClosedBounds.min, gate.ClosedBounds.max)) return true;
            }
            return false;
        }
        private static void CaptureGates()
        {
            gates.Clear();
            foreach (var door in doors)
            {
                if (door == null) continue;
                var source = door.noPass != null ? door.noPass : door.gameObject;
                var found = false; var bounds = new Bounds();
                foreach (var collider in source.GetComponentsInChildren<Collider>(true))
                {
                    if (collider == null || collider.isTrigger || !collider.enabled) continue;
                    var candidate = collider.bounds;
                    if (candidate.size.sqrMagnitude < 0.001f) continue;
                    if (!found) { bounds = candidate; found = true; } else bounds.Encapsulate(candidate);
                }
                if (!found)
                {
                    // The blocker may use a NavMeshObstacle instead of a collider.
                    var obstacle = source.GetComponent<UnityEngine.AI.NavMeshObstacle>();
                    if (obstacle == null) obstacle = door.GetComponent<UnityEngine.AI.NavMeshObstacle>();
                    if (obstacle != null)
                    {
                        var size = Vector3.Scale(obstacle.size, obstacle.transform.lossyScale);
                        bounds = new Bounds(obstacle.transform.TransformPoint(obstacle.center), new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)));
                        found = true;
                    }
                    else
                    {
                        // Some authored doors disable their blocker while moving.
                        // Their mesh still provides the closed doorway footprint.
                        foreach (var renderer in door.GetComponentsInChildren<Renderer>(true))
                        {
                            if (renderer == null || renderer is ParticleSystemRenderer || renderer.bounds.size.sqrMagnitude < .001f) continue;
                            if (!found) { bounds = renderer.bounds; found = true; } else bounds.Encapsulate(renderer.bounds);
                        }
                    }
                    if (!found) continue;
                }
                // closedPos is local to the moving door, whereas noPass may be a
                // stationary sibling. Only translate geometry carried by the door.
                if (door.gotPos && source.transform.IsChildOf(door.transform))
                {
                    var closed = door.transform.parent != null ? door.transform.parent.TransformPoint(door.closedPos) : door.closedPos;
                    bounds.center += closed - door.transform.position;
                }
                bounds.Expand(new Vector3(0.4f, 8f, 0.4f));
                gates.Add(new Gate { Door = door, ClosedBounds = bounds });
            }
        }
        internal static void RequestManual(BloodlinkPlugin plugin)
        {
            plugin.Network.SendToHost(MessageType.ManualRecoveryRequest, EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
                Scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name }));
        }
        internal static void ReceiveManualRequest(uint sender, byte[] payload, BloodlinkPlugin plugin)
        {
            if (!plugin.IsHost || !plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress || LevelExitCoordinator.IsExiting ||
                !plugin.Network.Players.TryGetValue(sender, out var player) || player.Health == 0 || (player.MovementFlags & 4) != 0 ||
                !plugin.Network.HasFreshPlayerSnapshot(sender, 2f)) return;
            var request = EncounterRecoveryCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(request.Scene) || request.Teleport || request.DoorKeys.Length != 0) return;
            if (nextManual.TryGetValue(sender, out var until) && Time.unscaledTime < until) return;
            nextManual[sender] = Time.unscaledTime + 1f;
            Vector3 destination;
            if (TryGetSpawn(plugin, out destination))
            {
                plugin.Network.AllowPlayerReposition(sender);
                plugin.Network.SendToPlayer(sender, MessageType.EncounterRecovery, EncodeDestination(destination));
                return;
            }
            var checkpoint = CheckpointCoordinator.GetCurrentCheckpoint(SceneHelper.CurrentScene);
            var near = checkpoint != null ? checkpoint.transform.position + Vector3.up * 1.25f : plugin.Network.Players[plugin.Network.LocalPlayerId].Position + Vector3.right * 2f;
            if (!plugin.TryFindStandingPosition(near, out destination)) return;
            plugin.Network.AllowPlayerReposition(sender);
            plugin.Network.SendToPlayer(sender, MessageType.EncounterRecovery, EncounterRecoveryCodec.Encode(new EncounterRecoveryState {
                Scene = request.Scene, Position = destination, Teleport = true }));
        }
        internal static bool TryGetSpawn(BloodlinkPlugin plugin, out Vector3 position)
        {
            position = anchor;
            if (!hasAnchor || (!IsLocked && !HasLiveBossNearAnchor())) return false;
            if (room != null && !room.activeSelf) room.SetActive(true);
            return plugin.TryFindStandingPosition(anchor, out position);
        }
    }
}

