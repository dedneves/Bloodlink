using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Portal;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class EnemyProjectileState
    {
        public uint Id;
        public uint Frame;
        public int SafeEnemyType;
        public string PrefabName;
        public string BulletType;
        public string WeaponType;
        public int Damage;
        public float CollisionRadius;
        public bool Explosive;
        public bool Parried;
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
    }

    internal static class EnemyProjectileCodec
    {
        private const int MaximumBatchCount = 8;
        // Host-retired IDs ride on the next snapshots (repeated for UDP loss).
        // Without them a client kept every projectile visual (and its light)
        // for RemoteExpiration after the host's projectile had already hit.
        internal const int MaximumRemovedIds = 32;
        private const int MaximumPrefabNameBytes = 32;
        private const int MaximumTypeNameBytes = 16;

        public static byte[] EncodeBatch(uint frame, IList<EnemyProjectileState> states, int start, int count, IList<uint> removed = null)
        {
            int removedCount = removed != null ? removed.Count : 0;
            if (frame == 0 || states == null || start < 0 || count < 0 || count > MaximumBatchCount || start + count > states.Count ||
                removedCount > MaximumRemovedIds || count == 0 && removedCount == 0)
                throw new ArgumentOutOfRangeException();
            using (var stream = new MemoryStream(6 + count * 120 + removedCount * 4))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(frame);
                writer.Write((byte)count);
                for (var i = 0; i < count; i++) WriteState(writer, states[start + i], frame);
                writer.Write((byte)removedCount);
                for (var i = 0; i < removedCount; i++)
                {
                    if (removed[i] == 0) throw new InvalidDataException("Invalid retired enemy projectile id.");
                    writer.Write(removed[i]);
                }
                return stream.ToArray();
            }
        }

        public static List<EnemyProjectileState> DecodeBatch(byte[] payload, List<uint> removed = null)
        {
            if (payload == null || payload.Length < 6) throw new InvalidDataException("Enemy projectile batch is too short.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var frame = reader.ReadUInt32();
                var count = reader.ReadByte();
                if (frame == 0 || count > MaximumBatchCount) throw new InvalidDataException("Invalid enemy projectile batch header.");
                var result = new List<EnemyProjectileState>(count);
                for (var i = 0; i < count; i++) result.Add(ReadState(reader, frame));
                var removedCount = reader.ReadByte();
                if (removedCount > MaximumRemovedIds || count == 0 && removedCount == 0) throw new InvalidDataException("Invalid enemy projectile retirement list.");
                removed?.Clear();
                for (var i = 0; i < removedCount; i++)
                {
                    var id = reader.ReadUInt32();
                    if (id == 0) throw new InvalidDataException("Invalid retired enemy projectile id.");
                    removed?.Add(id);
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing bytes in enemy projectile batch.");
                return result;
            }
        }

        private static void WriteState(BinaryWriter writer, EnemyProjectileState state, uint frame)
        {
            if (state == null || state.Id == 0 || !Finite(state.Position) || !Finite(state.Rotation) || !Finite(state.Velocity))
                throw new InvalidDataException("Invalid enemy projectile state.");
            writer.Write(state.Id);
            writer.Write(state.SafeEnemyType);
            WriteString(writer, state.PrefabName, MaximumPrefabNameBytes);
            WriteString(writer, state.BulletType, MaximumTypeNameBytes);
            WriteString(writer, state.WeaponType, MaximumTypeNameBytes);
            writer.Write(state.Damage);
            writer.Write(state.CollisionRadius);
            writer.Write(state.Explosive);
            writer.Write(state.Parried);
            WriteVector(writer, state.Position);
            writer.Write(state.Rotation.x); writer.Write(state.Rotation.y); writer.Write(state.Rotation.z); writer.Write(state.Rotation.w);
            WriteVector(writer, state.Velocity);
        }

        private static EnemyProjectileState ReadState(BinaryReader reader, uint frame)
        {
            var state = new EnemyProjectileState
            {
                Id = reader.ReadUInt32(),
                Frame = frame,
                SafeEnemyType = reader.ReadInt32(),
                PrefabName = ReadString(reader, MaximumPrefabNameBytes),
                BulletType = ReadString(reader, MaximumTypeNameBytes),
                WeaponType = ReadString(reader, MaximumTypeNameBytes),
                Damage = reader.ReadInt32(),
                CollisionRadius = reader.ReadSingle(),
                Explosive = reader.ReadBoolean(),
                Parried = reader.ReadBoolean(),
                Position = ReadVector(reader),
                Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                Velocity = ReadVector(reader)
            };
            var rotationMagnitude = state.Rotation.x * state.Rotation.x + state.Rotation.y * state.Rotation.y +
                state.Rotation.z * state.Rotation.z + state.Rotation.w * state.Rotation.w;
            if (state.Id == 0 || string.IsNullOrEmpty(state.PrefabName) || !Enum.IsDefined(typeof(EnemyType), state.SafeEnemyType) ||
                state.Damage < 0 || state.Damage > 10000 || !Finite(state.CollisionRadius) ||
                state.CollisionRadius < 0f || state.CollisionRadius > 4f ||
                !Finite(state.Position) || state.Position.sqrMagnitude > 100000f * 100000f ||
                !Finite(state.Rotation) || rotationMagnitude < 0.01f || rotationMagnitude > 4f ||
                !Finite(state.Velocity) || state.Velocity.sqrMagnitude > 100000000f)
                throw new InvalidDataException("Invalid enemy projectile state values.");
            return state;
        }

        private static void WriteString(BinaryWriter writer, string value, int maximumBytes)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > maximumBytes) throw new InvalidDataException("Enemy projectile identifier is too long.");
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadString(BinaryReader reader, int maximumBytes)
        {
            var length = reader.ReadByte();
            if (length > maximumBytes) throw new InvalidDataException("Enemy projectile identifier is too long.");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid enemy projectile identifier encoding.", ex); }
        }

        private static void WriteVector(BinaryWriter writer, Vector3 value)
        {
            writer.Write(value.x); writer.Write(value.y); writer.Write(value.z);
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }

        private static bool Finite(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z);
        }

        private static bool Finite(Quaternion value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w);
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    internal sealed class RemoteEnemyProjectile : MonoBehaviour
    {
        private Vector3 targetPosition;
        private Quaternion targetRotation = Quaternion.identity;
        private Vector3 targetVelocity;
        private float stateReceivedAt;
        private float originalSpeed;
        private HomingType originalHomingType;
        private bool originalStateCaptured;
        private bool parryMotion;
        private Vector3 parryVelocity;
        private bool placed;
        private TrailRenderer[] trails = Array.Empty<TrailRenderer>();
        private ContinuousBeam[] beams = Array.Empty<ContinuousBeam>();
        internal void SetBeams(ContinuousBeam[] running)
        { beams = running; trails = GetComponentsInChildren<TrailRenderer>(true); }
        public uint NetworkId { get; private set; }

        public void SetNetworkId(uint id) { NetworkId = id; }

        public void SetState(EnemyProjectileState state)
        {
            // A confirmed parry is final. A snapshot sent before the host saw it
            // can still arrive afterwards and would send the shot back.
            if (parryMotion && !state.Parried) return;
            var projectile = GetComponent<Projectile>();
            if (!originalStateCaptured && projectile != null)
            {
                originalSpeed = projectile.speed;
                originalHomingType = projectile.homingType;
                originalStateCaptured = true;
            }
            if (projectile != null)
            {
                projectile.hittingPlayer = false;
                if (state.Parried)
                {
                    projectile.friendly = true;
                    projectile.playerBullet = false;
                    projectile.parried = true;
                    projectile.homingType = HomingType.None;
                    projectile.explosive = false;
                }
                else
                {
                    projectile.friendly = false;
                    projectile.playerBullet = false;
                    projectile.parried = false;
                    projectile.speed = originalSpeed;
                    projectile.homingType = originalHomingType;
                    projectile.explosive = state.Explosive;
                }
            }
            targetPosition = state.Position;
            targetRotation = state.Rotation;
            targetVelocity = state.Velocity;
            if (state.Parried && !parryMotion) RemoteProjectileBeams.Disarm(beams);
            parryMotion = state.Parried;
            if (state.Parried) parryVelocity = state.Velocity;
            if (placed && EnemyProjectileBeamPolicy.IsPortalStep(Vector3.Distance(transform.position, state.Position), state.Velocity.magnitude))
            {
                transform.SetPositionAndRotation(state.Position, state.Rotation);
                foreach (var trail in trails) if (trail != null) trail.Clear();
                RemoteProjectileBeams.Jumped(beams);
            }
            placed = true;
            if (state.Parried && state.Velocity.sqrMagnitude > 0.001f)
                transform.rotation = Quaternion.LookRotation(state.Velocity);
            stateReceivedAt = Time.unscaledTime;
        }

        public void ApplyParry(EnemyProjectileParryResult result)
        {
            if (result == null || result.ProjectileId != NetworkId) return;
            targetPosition = result.Position;
            parryVelocity = result.Velocity;
            parryMotion = true;
            RemoteProjectileBeams.Disarm(beams);
            transform.position = targetPosition;
            if (parryVelocity.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(parryVelocity);
            var projectile = GetComponent<Projectile>();
            if (projectile != null)
            {
                projectile.friendly = true;
                projectile.parried = true;
                projectile.hittingPlayer = false;
                projectile.homingType = HomingType.None;
                projectile.explosive = false;
                if (projectile.speed > 0f) projectile.speed = Mathf.Max(100f, projectile.speed * 2f);
            }
        }

        private void Update()
        {
            if (parryMotion)
            {
                transform.position += parryVelocity * Time.unscaledDeltaTime;
                if (parryVelocity.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(parryVelocity);
                return;
            }
            var extrapolation = Mathf.Clamp(Time.unscaledTime - stateReceivedAt, 0f, 0.1f);
            var desiredPosition = targetPosition + targetVelocity * extrapolation;
            var blend = 1f - Mathf.Exp(-22f * Time.unscaledDeltaTime);
            var previousPosition = transform.position;
            transform.position = Vector3.Lerp(transform.position, desiredPosition, blend);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, blend);
        }
    }

    public sealed class EnemyProjectileSync
    {
        private sealed class RemoteEntry
        {
            public RemoteEnemyProjectile Visual;
            public uint LastFrame;
            public float LastReceivedAt;
        }

        private const int StatesPerBatch = 8;
        private const float SnapshotInterval = 1f / 20f;
        private const float RemoteExpiration = 0.45f;
        private readonly Dictionary<Projectile, uint> idsByProjectile = new Dictionary<Projectile, uint>();
        private readonly Dictionary<uint, Projectile> projectilesById = new Dictionary<uint, Projectile>();
        private readonly Dictionary<uint, Vector3> previousPositionsById = new Dictionary<uint, Vector3>();
        private readonly Dictionary<uint, HashSet<uint>> playersHitByProjectile = new Dictionary<uint, HashSet<uint>>();
        private readonly HashSet<Projectile> presentProjectiles = new HashSet<Projectile>();
        private readonly List<uint> expiredRemoteIds = new List<uint>();
        private readonly List<EnemyProjectileState> stateScratch = new List<EnemyProjectileState>(64);
        private readonly Dictionary<uint, RemoteEntry> remoteById = new Dictionary<uint, RemoteEntry>();
        private readonly Dictionary<string, GameObject> prefabCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly ReliableEventSequenceTracker parryRequestSequences = new ReliableEventSequenceTracker();
        private readonly DamageRequestRateLimiter parryRequestRateLimiter = new DamageRequestRateLimiter(4f, 8f);
        private readonly Dictionary<string, float> prefabMisses = new Dictionary<string, float>(StringComparer.Ordinal);
        private Projectile[] prefabCandidates = Array.Empty<Projectile>();
        private float nextPrefabDiscovery;
        private uint nextId = 1;
        private uint nextParrySequence;
        private uint frame;
        private float timer;
        private sealed class HostEntry
        {
            internal EnemyProjectileState State;
            internal Rigidbody Body;
            internal Collider Collider;
        }
        private readonly Dictionary<Projectile, HostEntry> hostEntries = new Dictionary<Projectile, HostEntry>();
        private bool seededProjectiles;
        private readonly HashSet<Projectile> activeProjectiles = new HashSet<Projectile>();
        private readonly List<Projectile> staleProjectiles = new List<Projectile>();
        private sealed class Retired { internal uint Id; internal int Repeats; }
        private readonly List<Retired> retiredProjectiles = new List<Retired>();
        private const int MaximumRetiredPerPacket = 32;
        private readonly List<uint> retiredScratch = new List<uint>(MaximumRetiredPerPacket);
        private readonly List<uint> receivedRetired = new List<uint>(MaximumRetiredPerPacket);
        private readonly Dictionary<uint, float> retiredRemoteIds = new Dictionary<uint, float>();
        private readonly List<uint> retiredExpiryScratch = new List<uint>();
        private void Retire(uint id)
        {
            if (id == 0) return;
            if (retiredProjectiles.Count >= 256) retiredProjectiles.RemoveAt(0);
            retiredProjectiles.Add(new Retired { Id = id, Repeats = 3 });
        }

        internal void Track(Projectile projectile, bool active)
        {
            if ((object)projectile == null) return;
            if (active) activeProjectiles.Add(projectile);
            else
            {
                activeProjectiles.Remove(projectile);
                hostEntries.Remove(projectile);
                if (idsByProjectile.TryGetValue(projectile, out var id))
                {
                    Retire(id);
                    idsByProjectile.Remove(projectile); projectilesById.Remove(id);
                    previousPositionsById.Remove(id); playersHitByProjectile.Remove(id);
                }
            }
        }

        public void Update(NetworkService network, float deltaTime)
        {
            if (network == null || !network.IsConnected) return;
            if (network.IsHost && network.Players.Count <= 1) return;
            if (network.IsHost) UpdateHost(network, deltaTime);
            else UpdateClient(deltaTime);
        }

        public void SendCurrentToPlayer(NetworkService network, uint playerId)
        {
            if (network == null || !network.IsHost || playerId == 0) return;
            if (frame == 0) frame = 1;
            CaptureHostStates();
            for (var start = 0; start < stateScratch.Count; start += StatesPerBatch)
            {
                var count = Math.Min(StatesPerBatch, stateScratch.Count - start);
                network.SendToPlayer(playerId, MessageType.EnemyProjectileSnapshot,
                    EnemyProjectileCodec.EncodeBatch(frame, stateScratch, start, count));
            }
        }

        private readonly LatestSpawnQueue<EnemyProjectileState> pendingSpawns = new LatestSpawnQueue<EnemyProjectileState>(2048);
        public void ReceiveBatch(byte[] payload)
        {
            var states = EnemyProjectileCodec.DecodeBatch(payload, receivedRetired);
            foreach (var id in receivedRetired)
            {
                if (retiredRemoteIds.Count < 4096) retiredRemoteIds[id] = Time.unscaledTime + 2f;
                if (remoteById.TryGetValue(id, out var retired))
                {
                    if (retired.Visual != null) UnityEngine.Object.Destroy(retired.Visual.gameObject);
                    remoteById.Remove(id);
                }
            }
            foreach (var state in states)
            {
                if (retiredRemoteIds.ContainsKey(state.Id)) continue;
                if (remoteById.TryGetValue(state.Id, out var existing) && existing.Visual != null)
                { ApplyProjectileState(state); continue; }
                pendingSpawns.Enqueue(state.Id, state.Frame, state, Time.unscaledTime);
            }
        }
        private void ApplyProjectileState(EnemyProjectileState state)
        {
                if (retiredRemoteIds.ContainsKey(state.Id)) return;
                RemoteEntry entry;
                var exists = remoteById.TryGetValue(state.Id, out entry);
                if (exists && entry.LastFrame != 0 && !IsNewer(state.Frame, entry.LastFrame)) return;
                if (!exists || entry.Visual == null)
                {
                    var prefab = ResolvePrefab(state);
                    if (prefab == null) return;
                    var guard = new GameObject("Bloodlink inactive projectile preparation"); guard.SetActive(false);
                    GameObject instance = null;
                    try
                    {
                    instance = UnityEngine.Object.Instantiate(prefab, state.Position, state.Rotation, guard.transform);
                    instance.name = "Bloodlink Enemy Projectile " + state.Id;
                    foreach (var behaviour in instance.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (behaviour is Animator animator) { animator.fireEvents = false; animator.applyRootMotion = false; }
                        else if (behaviour is ULTRAKILL.Portal.PortalAwareRenderer || behaviour is PortalAwareLight ||
                            behaviour is ULTRAKILL.Portal.PortalAwareParticleSystem || behaviour is ULTRAKILL.Portal.PortalAwareRendererIgnore) { /* Native portal presentation only. */ }
                        else if (behaviour is Light) { /* Preserve authored visual lighting. */ }
                        else if (behaviour is AudioSource audio) { if (!audio.loop) { audio.playOnAwake = false; audio.enabled = false; } }
                        else if (behaviour is Spin && behaviour.transform != instance.transform) { /* Child-only cosmetic rotation. */ }
                        // Glow cards face the viewer and trail lights fade by themselves.
                        else if (behaviour is AlwaysLookAtCamera || behaviour is ScaleNFade) { /* Native presentation only. */ }
                        else behaviour.enabled = false;
                    }
                    var beams = RemoteProjectileBeams.Prepare(instance);
                    foreach (var body in instance.GetComponentsInChildren<Rigidbody>(true))
                    {
                        body.isKinematic = true;
                        body.useGravity = false;
                        body.velocity = Vector3.zero;
                    }
                    var visual = instance.AddComponent<RemoteEnemyProjectile>();
                    visual.SetNetworkId(state.Id); visual.SetBeams(beams);
                    entry = new RemoteEntry { Visual = visual, LastFrame = 0, LastReceivedAt = Time.unscaledTime };
                    remoteById[state.Id] = entry;
                    instance.transform.SetParent(null, true); instance.SetActive(true);
                    Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(visual);
                    }
                    catch { if (instance != null) UnityEngine.Object.Destroy(instance); remoteById.Remove(state.Id); throw; }
                    finally { UnityEngine.Object.Destroy(guard); }
                }
                if (entry.LastFrame != 0 && !IsNewer(state.Frame, entry.LastFrame)) return;
                entry.LastFrame = state.Frame;
                entry.LastReceivedAt = Time.unscaledTime;
                if (entry.Visual != null) entry.Visual.SetState(state);
        }

        public bool RequestParry(Projectile projectile, NetworkService network)
        {
            var visual = projectile != null ? projectile.GetComponent<RemoteEnemyProjectile>() : null;
            if (visual == null || visual.NetworkId == 0 || network == null || network.IsHost || !network.IsConnected) return false;
            unchecked { nextParrySequence++; }
            if (nextParrySequence == 0) nextParrySequence = 1;
            var payload = EnemyProjectileParryCodec.EncodeRequest(nextParrySequence, network.LocalSnapshotTick, visual.NetworkId);
            if (!network.SendToHost(MessageType.EnemyProjectileParryRequest, payload)) return false;
            return true;
        }

        private const float ParryPresentationDelay = .2f, ParryMaximumTravel = 14f;
        public bool TryAuthorizeParry(uint senderId, byte[] payload, NetworkService network, out byte[] resultPayload)
        {
            resultPayload = null;
            if (network == null || !network.IsHost || senderId == 0 || !network.HasFreshPlayerSnapshot(senderId, 0.5f)) return false;
            var request = EnemyProjectileParryCodec.DecodeRequest(payload);
            PlayerSnapshot currentPlayer;
            PlayerSnapshot attackSnapshot;
            if (!network.Players.TryGetValue(senderId, out currentPlayer) || currentPlayer == null ||
                (currentPlayer.MovementFlags & 4) != 0 ||
                !network.TryGetPlayerSnapshotAtTick(senderId, request.SnapshotTick, 15, out attackSnapshot) ||
                attackSnapshot == null || (attackSnapshot.MovementFlags & 4) != 0) return false;

            Projectile projectile;
            if (!projectilesById.TryGetValue(request.ProjectileId, out projectile) || projectile == null ||
                !projectile.gameObject.activeInHierarchy || projectile.friendly || projectile.playerBullet ||
                projectile.unparryable || projectile.undeflectable) return false;

            var origin = attackSnapshot.Position + Vector3.up * 1.2f;
            // The player punched the projectile where it was drawn on their screen:
            // network delay plus interpolation behind the host. A fast shot covers
            // more than the whole reach in that time, so measure against the path it
            // travelled during that window, not only where it is now.
            var projectileBody = projectile.GetComponent<Rigidbody>();
            var travel = projectileBody != null && projectileBody.velocity.sqrMagnitude > 1f ? projectileBody.velocity : projectile.transform.forward * Mathf.Max(0f, projectile.speed);
            var pathStart = projectile.transform.position - Vector3.ClampMagnitude(travel * ParryPresentationDelay, ParryMaximumTravel);
            var toProjectile = EnemyProjectileParryPath.Nearest(origin, pathStart, projectile.transform.position) - origin;
            if (toProjectile.sqrMagnitude > 4.5f * 4.5f) return false;
            var direction = attackSnapshot.ViewRotation * Vector3.forward;
            // Point blank the direction to the projectile says nothing about the aim.
            if (toProjectile.sqrMagnitude > 1f && Vector3.Angle(direction, toProjectile) > 55f) return false;
            if (!parryRequestRateLimiter.TryAccept(senderId, network.NetworkTimeSeconds) ||
                !parryRequestSequences.TryAccept(senderId, request.Sequence)) return false;

            projectile.hittingPlayer = false;
            projectile.friendly = true;
            projectile.parried = true;
            projectile.speed *= 2f;
            projectile.homingType = HomingType.None;
            projectile.precheckForCollisions = true;
            projectile.explosive = false;
            projectile.SetPortalTravellerType(PortalTravellerType.PLAYER_PROJECTILE);
            if (projectile.parryChallenge != null) projectile.parryChallenge.Done();
            var beams = projectile.GetComponentsInChildren<ContinuousBeam>(true);
            for (var i = 0; i < beams.Length; i++)
            {
                if (beams[i] == null) continue;
                if (beams[i].enemy) beams[i].parryMultiplier = 2.5f;
                beams[i].enemy = false;
                beams[i].canHitEnemy = true;
                beams[i].canHitPlayer = false;
            }
            projectile.transform.SetParent(null, true);
            projectile.transform.rotation = Quaternion.LookRotation(direction);
            var body = projectile.GetComponent<Rigidbody>();
            if (body != null)
            {
                body.constraints = RigidbodyConstraints.FreezeRotation;
                if (body.GetGravityMode()) body.SetGravityMode(false);
                var speed = projectile.speed <= 0f ? 250f : Mathf.Max(100f, projectile.speed);
                body.velocity = direction * speed;
            }
            else if (projectile.speed > 0f)
            {
                projectile.speed = Mathf.Max(100f, projectile.speed);
            }
            var velocity = body != null ? body.velocity : direction * Mathf.Max(projectile.speed, 100f);
            resultPayload = EnemyProjectileParryCodec.EncodeResult(new EnemyProjectileParryResult
            {
                ProjectileId = request.ProjectileId,
                PlayerId = senderId,
                Position = projectile.transform.position,
                Velocity = velocity
            });
            return true;
        }

        public void ReceiveParryResult(byte[] payload)
        {
            var result = EnemyProjectileParryCodec.DecodeResult(payload);
            RemoteEntry entry;
            if (!remoteById.TryGetValue(result.ProjectileId, out entry) || entry == null || entry.Visual == null) return;
            entry.Visual.ApplyParry(result);
        }

        public void RemovePlayer(uint playerId)
        {
            parryRequestSequences.Remove(playerId);
            parryRequestRateLimiter.Remove(playerId);
        }

        public void Reset()
        {
            foreach (var entry in remoteById.Values)
                if (entry.Visual != null) UnityEngine.Object.Destroy(entry.Visual.gameObject);
            remoteById.Clear();
            idsByProjectile.Clear();
            projectilesById.Clear();
            previousPositionsById.Clear();
            playersHitByProjectile.Clear();
            presentProjectiles.Clear();
            stateScratch.Clear();
            pendingSpawns.Clear();
            prefabCache.Clear(); prefabMisses.Clear(); prefabCandidates = Array.Empty<Projectile>(); nextPrefabDiscovery = 0;
            parryRequestSequences.Clear();
            parryRequestRateLimiter.Clear();
            nextId = 1;
            nextParrySequence = 0;
            frame = 0;
            timer = 0f;
            seededProjectiles = false;
            activeProjectiles.Clear(); staleProjectiles.Clear(); hostEntries.Clear();
            retiredProjectiles.Clear(); retiredScratch.Clear(); receivedRetired.Clear(); retiredRemoteIds.Clear(); retiredExpiryScratch.Clear();
        }

        private void UpdateHost(NetworkService network, float deltaTime)
        {
            // Keep swept damage authorization at frame cadence. Only network
            // serialization is throttled; cached native motion is allocation-free.
            CaptureHostStates();
            // Native projectile physics stops during loading and zero timescale.
            // A synthetic unscaled sweep must not damage clients during pause.
            if (network.SceneSnapshotSyncReady && !ULTRAKILL.Bloodlink.Levels.SceneLoadPatch.BlocksSharedWorldSimulation && Time.timeScale > 0f)
                AuthorizeRemotePlayerProjectileHits(network, Mathf.Max(0f, Time.deltaTime));
            timer += Mathf.Max(0f, deltaTime);
            if (timer < SnapshotInterval) return;
            timer %= SnapshotInterval;
            unchecked { frame++; }
            if (frame == 0) frame = 1;
            retiredScratch.Clear();
            for (var i = 0; i < retiredProjectiles.Count && retiredScratch.Count < MaximumRetiredPerPacket; i++)
            {
                retiredScratch.Add(retiredProjectiles[i].Id);
                retiredProjectiles[i].Repeats--;
            }
            retiredProjectiles.RemoveAll(entry => entry.Repeats <= 0);
            if (stateScratch.Count == 0 && retiredScratch.Count > 0)
                network.BroadcastUnreliable(MessageType.EnemyProjectileSnapshot, EnemyProjectileCodec.EncodeBatch(frame, stateScratch, 0, 0, retiredScratch));
            for (var start = 0; start < stateScratch.Count; start += StatesPerBatch)
            {
                var count = Math.Min(StatesPerBatch, stateScratch.Count - start);
                network.BroadcastUnreliable(MessageType.EnemyProjectileSnapshot,
                    EnemyProjectileCodec.EncodeBatch(frame, stateScratch, start, count, start == 0 ? retiredScratch : null));
            }
        }

        private void CaptureHostStates()
        {
            stateScratch.Clear();
            presentProjectiles.Clear();
            if (!seededProjectiles)
            {
                foreach (var projectile in ULTRAKILL.Bloodlink.Core.SceneQuery.Find<Projectile>()) Track(projectile, true);
                seededProjectiles = true;
            }
            foreach (var projectile in activeProjectiles)
            {
                if (projectile == null || !projectile.gameObject.activeInHierarchy || projectile.decorative ||
                    ((projectile.friendly || projectile.playerBullet) && !projectile.parried)) continue;
                presentProjectiles.Add(projectile);
                uint id;
                if (!idsByProjectile.TryGetValue(projectile, out id))
                {
                    id = nextId++;
                    if (id == 0) id = nextId++;
                    idsByProjectile[projectile] = id;
                }
                projectilesById[id] = projectile;
                if (!hostEntries.TryGetValue(projectile, out var entry))
                {
                    entry = new HostEntry {
                        Body = projectile.GetComponent<Rigidbody>(), Collider = projectile.GetComponentInChildren<Collider>(),
                        State = new EnemyProjectileState {
                            PrefabName = FitIdentifier(NormalizePrefabName(projectile.gameObject.name), 32),
                            BulletType = FitIdentifier(projectile.bulletType, 16), WeaponType = FitIdentifier(projectile.weaponType, 16) } };
                    hostEntries.Add(projectile, entry);
                }
                var state = entry.State;
                state.Id = id; state.Frame = frame;
                state.SafeEnemyType = (int)projectile.safeEnemyType;
                state.Damage = Mathf.Clamp(Mathf.RoundToInt(projectile.damage), 0, 10000);
                state.CollisionRadius = entry.Collider != null ? Mathf.Clamp(LargestExtent(entry.Collider.bounds.extents), 0.03f, 1.5f) : 0.12f;
                state.Explosive = projectile.explosive; state.Parried = projectile.parried;
                state.Position = projectile.transform.position; state.Rotation = projectile.transform.rotation;
                state.Velocity = entry.Body != null ? entry.Body.velocity : projectile.speed > 0f ? projectile.transform.forward * projectile.speed : Vector3.zero;
                stateScratch.Add(state);
                if (state.PrefabName.Length == 0 || !Finite(state.Position) || !Finite(state.Rotation) || !Finite(state.Velocity))
                    stateScratch.RemoveAt(stateScratch.Count - 1);
            }

            staleProjectiles.Clear();
            foreach (var projectile in idsByProjectile.Keys)
                if (projectile == null || !presentProjectiles.Contains(projectile)) staleProjectiles.Add(projectile);
            for (var i = 0; i < staleProjectiles.Count; i++)
            {
                uint id;
                if (idsByProjectile.TryGetValue(staleProjectiles[i], out id))
                {
                    Retire(id);
                    projectilesById.Remove(id);
                    previousPositionsById.Remove(id);
                    playersHitByProjectile.Remove(id);
                }
                idsByProjectile.Remove(staleProjectiles[i]);
                hostEntries.Remove(staleProjectiles[i]);
                activeProjectiles.Remove(staleProjectiles[i]);
            }
        }

        private void AuthorizeRemotePlayerProjectileHits(NetworkService network, float elapsed)
        {
            for (var i = 0; i < stateScratch.Count; i++)
            {
                var state = stateScratch[i];
                // Projectile.Collided/TimeToDie: a non-friendly projectile that
                // reaches the player stops there. Explosive ones Explode one unit
                // back along their path (the explosion then deals the damage);
                // the others hurt once and are destroyed. Remote players have no
                // collider on the host, so explosive projectiles used to pass
                // through them unharmed and both kinds kept flying.
                if (state.Parried || !state.Explosive && state.Damage <= 0) continue;
                projectilesById.TryGetValue(state.Id, out var native);
                if (native == null || !native.active) continue;

                Vector3 previousPosition;
                if (!previousPositionsById.TryGetValue(state.Id, out previousPosition))
                    previousPosition = state.Position - state.Velocity * elapsed;
                // A portal moves the shot to its exit mouth in one step. The line
                // between the two mouths is not a path it ever flew.
                float reachable = state.Velocity.magnitude * elapsed * 2f + 2f;
                if ((state.Position - previousPosition).sqrMagnitude > reachable * reachable) previousPosition = state.Position;

                HashSet<uint> hitPlayers;
                if (!playersHitByProjectile.TryGetValue(state.Id, out hitPlayers))
                {
                    hitPlayers = new HashSet<uint>();
                    playersHitByProjectile.Add(state.Id, hitPlayers);
                }

                bool consumed = false;
                foreach (var pair in network.Players)
                {
                    var player = pair.Value;
                    // A dashing or just-hurt player lets shots through natively.
                    if (player == null || hitPlayers.Contains(player.PlayerId) || !GuestCombat.CanBeHit(network, player, 0.25f)) continue;
                    if (!PlayerCapsule.Of(player, player.Position + player.Velocity * (elapsed * 0.5f))
                        .TouchesSegment(previousPosition, state.Position, state.CollisionRadius + ContactSlack)) continue;

                    hitPlayers.Add(player.PlayerId);
                    consumed = true;
                    if (state.Explosive)
                    {
                        native.transform.position -= native.transform.forward;
                        native.Explode();
                        break;
                    }
                    GuestCombat.Hit(network, player, state.Damage);
                    native.active = false;
                    UnityEngine.Object.Destroy(native.gameObject);
                    break;
                }

                if (!consumed) previousPositionsById[state.Id] = state.Position;
            }
        }

        // Snapshot error of a guest at ordinary speed.
        private const float ContactSlack = .1f;
        private static float LargestExtent(Vector3 extents) => Mathf.Max(extents.x, Mathf.Max(extents.y, extents.z));

        private void UpdateClient(float deltaTime)
        {
            var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.Network.SceneSnapshotSyncReady || ULTRAKILL.Bloodlink.Levels.SceneLoadPatch.BlocksSharedWorldSimulation) return;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int created = 0; created < 16 && pendingSpawns.Count > 0; created++)
            {
                if (created >= 4 && (System.Diagnostics.Stopwatch.GetTimestamp() - started) *
                    (1000d / System.Diagnostics.Stopwatch.Frequency) >= 2d) break;
                if (pendingSpawns.TryTake(Time.unscaledTime, RemoteExpiration, out var state)) ApplyProjectileState(state);
            }
            if (retiredRemoteIds.Count > 0)
            {
                retiredExpiryScratch.Clear();
                foreach (var pair in retiredRemoteIds) if (Time.unscaledTime >= pair.Value) retiredExpiryScratch.Add(pair.Key);
                foreach (var id in retiredExpiryScratch) retiredRemoteIds.Remove(id);
            }
            var expired = expiredRemoteIds; expired.Clear();
            foreach (var pair in remoteById)
                if (pair.Value.Visual == null || Time.unscaledTime - pair.Value.LastReceivedAt > RemoteExpiration) expired.Add(pair.Key);
            for (var i = 0; i < expired.Count; i++)
            {
                RemoteEntry entry;
                if (!remoteById.TryGetValue(expired[i], out entry)) continue;
                if (entry.Visual != null) UnityEngine.Object.Destroy(entry.Visual.gameObject);
                remoteById.Remove(expired[i]);
            }
        }

        private GameObject ResolvePrefab(EnemyProjectileState state)
        {
            var key = state.PrefabName + "|" + state.BulletType + "|" + state.WeaponType + "|" + state.SafeEnemyType;
            GameObject cached;
            if (prefabCache.TryGetValue(key, out cached) && cached != null) return cached;
            if (prefabMisses.TryGetValue(key, out var retryAt) && Time.unscaledTime < retryAt) return null;
            if (Time.unscaledTime >= nextPrefabDiscovery)
            {
                // Full asset scan: at most every 5 s, and earlier misses keep their
                // own back-off instead of being cleared (which re-triggered the scan
                // every second while an unknown projectile kept arriving).
                nextPrefabDiscovery = Time.unscaledTime + 5f;
                prefabCandidates = ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<Projectile>(true);
            }
            var candidates = prefabCandidates;
            for (var i = 0; i < candidates.Length; i++)
            {
                var candidate = candidates[i];
                if (candidate == null || candidate.gameObject.scene.IsValid() ||
                    !string.Equals(FitIdentifier(NormalizePrefabName(candidate.gameObject.name), 32), state.PrefabName, StringComparison.Ordinal) ||
                    !string.Equals(FitIdentifier(candidate.bulletType, 16), state.BulletType, StringComparison.Ordinal) ||
                    !string.Equals(FitIdentifier(candidate.weaponType, 16), state.WeaponType, StringComparison.Ordinal)) continue;
                prefabCache[key] = candidate.gameObject;
                return candidate.gameObject;
            }
            var prewarmed = FraudAttackSync.PrewarmedProjectile(state.PrefabName);
            if (prewarmed != null) { prefabCache[key] = prewarmed; return prewarmed; }
            // Short back-off: Fraud prefabs may still be arriving from an async prewarm.
            if (prefabMisses.Count < 2048) prefabMisses[key] = Time.unscaledTime + 3f;
            return null;
        }

        internal static string NormalizePrefabName(string name)
        {
            const string suffix = "(Clone)";
            if (string.IsNullOrEmpty(name)) return string.Empty;
            return name.EndsWith(suffix, StringComparison.Ordinal) ? name.Substring(0, name.Length - suffix.Length).TrimEnd() : name;
        }

        private static string FitIdentifier(string value, int maximumUtf8Bytes)
        {
            value = value ?? string.Empty;
            if (Encoding.UTF8.GetByteCount(value) <= maximumUtf8Bytes) return value;
            for (var length = value.Length - 1; length > 0; length--)
            {
                var prefix = value.Substring(0, length);
                if (Encoding.UTF8.GetByteCount(prefix) <= maximumUtf8Bytes) return prefix;
            }
            return string.Empty;
        }

        private static bool Finite(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z);
        }

        private static bool Finite(Quaternion value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z) && Finite(value.w);
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

        private static bool IsNewer(uint candidate, uint previous)
        {
            return unchecked((int)(candidate - previous)) > 0;
        }
    }
}
