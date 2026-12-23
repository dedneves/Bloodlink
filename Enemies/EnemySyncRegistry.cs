using System;
using System.Collections.Generic;
using System.IO;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Levels;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class EnemyWireState
    {
        public uint NetworkId;
        public uint StableKey;
        public EnemyType Type;
        public uint ArchetypeKey;
        public Vector3 Position;
        public Quaternion Rotation;
        public float Health;
        public bool Dead;
        public bool Active = true;
        public float HealthBefore;
        public byte[] ImpactPayload;
        public Vector3 Velocity;
        public int AnimationStateHash;
        public float AnimationNormalizedTime;
        public float AnimationSpeed = 1f;
        public EnemyAnimatorParameter[] AnimationParameters;
        public EnemyAnimatorState[] AnimationLayers;
        public EnemyBossPose[] BossPoses;
        public float ReceivedAt;
        public bool HasKinematics;
        public bool HasAnimation;
        public uint Frame;
    }

    public sealed partial class EnemySyncRegistry
    {
        private static EnemyIdentifier applyingAuthoritativeHealthTarget;
        private static bool authoritativeDeathAllowed;
        internal static bool IsReplayingAuthoritativeDamage => (object)applyingAuthoritativeHealthTarget != null;
        internal static bool IsApplyingAuthoritativeHealthFor(EnemyIdentifier enemy)
        {
            return enemy != null && applyingAuthoritativeHealthTarget == enemy;
        }
        internal static bool CanApplyAuthoritativeDeathFor(EnemyIdentifier enemy) =>
            IsApplyingAuthoritativeHealthFor(enemy) && authoritativeDeathAllowed;

        private const int EnemiesPerDatagram = 2;
        // Pose/animation updates run at 20 Hz, while hierarchy discovery is
        // cached separately so more frequent motion does not multiply scene scans.
        private const float HostUpdateInterval = 1f / 20f;
        private readonly Dictionary<uint, uint> appliedAnimationFrameByEnemy = new Dictionary<uint, uint>();
        private readonly Dictionary<EnemyIdentifier, uint> idsByEnemy = new Dictionary<EnemyIdentifier, uint>();
        private readonly Dictionary<uint, EnemyIdentifier> enemiesById = new Dictionary<uint, EnemyIdentifier>();
        private readonly Dictionary<uint, EnemyWireState> latestRemoteStates = new Dictionary<uint, EnemyWireState>();
        private readonly Dictionary<uint, uint> latestFrameByEnemy = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, uint> appliedHealthFrameByEnemy = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, uint> latestDamageFrameByEnemy = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, uint> appliedDamageFrameByEnemy = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, EnemyImpactQueue<EnemyWireState>> pendingImpacts = new Dictionary<uint, EnemyImpactQueue<EnemyWireState>>();
        private readonly Dictionary<uint, EnemyWireState> latestDamageStates = new Dictionary<uint, EnemyWireState>();
        private readonly Dictionary<uint, float> unresolvedAgeByEnemy = new Dictionary<uint, float>();
        private readonly Dictionary<uint, float> nextReplicaAttempt = new Dictionary<uint, float>();
        private readonly Dictionary<uint, float> absentSinceByEnemy = new Dictionary<uint, float>();
        private readonly Dictionary<uint, uint> stableKeyByEnemyId = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, EnemyType> enemyTypeById = new Dictionary<uint, EnemyType>();
        private readonly Dictionary<uint, uint> archetypeByEnemyId = new Dictionary<uint, uint>();
        private readonly HashSet<uint> publishedDeaths = new HashSet<uint>();
        private readonly HashSet<uint> despawnedNetworkIds = new HashSet<uint>();
        private readonly HashSet<EnemyIdentifier> presentHostEnemies = new HashSet<EnemyIdentifier>();
        private readonly List<EnemyWireState> snapshotStates = new List<EnemyWireState>(64);
        private readonly List<uint> destroyedIdsScratch = new List<uint>(16);
        private readonly List<uint> missingIdsScratch = new List<uint>(16);
        private readonly List<EnemyIdentifier> destroyedReferencesScratch = new List<EnemyIdentifier>(16);
        private readonly List<EnemyIdentifier> trackedKeysScratch = new List<EnemyIdentifier>(16);
        private EnemyIdentifier[] cachedHostEnemies = new EnemyIdentifier[0];
        private EnemyIdentifier[] cachedLocalEnemyCandidates = new EnemyIdentifier[0];
        private float nextLocalEnemyScanTime;
        private int localCandidateGeneration, localSuppressionGeneration = -1;
        private readonly Dictionary<ulong, List<EnemyIdentifier>> localIdentityIndex = new Dictionary<ulong, List<EnemyIdentifier>>();
        private readonly List<EnemyIdentifier> candidateScratch = new List<EnemyIdentifier>(128);
        private readonly HashSet<EnemyIdentifier> hostCandidateScratch = new HashSet<EnemyIdentifier>();
        private readonly List<EnemyAnimatorParameter> parameterScratch = new List<EnemyAnimatorParameter>(16);
        internal void NoteEnemyActivation(EnemyIdentifier enemy)
        {
            if (enemy == null || enemy.gameObject.scene != SceneManager.GetActiveScene()) return;
            // Defer all work to the existing tick, after native OnEnable completes.
            ULTRAKILL.Bloodlink.Core.SceneQuery.Invalidate<EnemyIdentifier>();
            nextLocalEnemyScanTime = nextHostEnemyScanTime = 0f;
        }
        internal void InvalidateSceneCandidates()
        {
            ULTRAKILL.Bloodlink.Core.SceneQuery.Invalidate<EnemyIdentifier>();
            nextLocalEnemyScanTime = nextHostEnemyScanTime = 0f;
        }
        private static ulong IdentityIndexKey(uint key, EnemyType type) => ((ulong)key << 32) | (uint)type;

        private uint nextId = 1;
        private uint frame;
        private float hostSnapshotTimer;
        private float nextHostEnemyScanTime;
        private float nextPresenceAt;
        private uint lastPresenceFrame;
        private bool receivedPresence;
        private readonly Dictionary<uint, int> missingPresence = new Dictionary<uint, int>();
        private int receivedStateCount;
        private int resolvedStateCount;
        private int unresolvedStateCount;
        private const float DespawnConfirmationSeconds = 0.75f;

        public bool TryGetNetworkId(EnemyIdentifier enemy, out uint id)
        {
            return idsByEnemy.TryGetValue(enemy, out id);
        }

        public uint EnsureNetworkId(EnemyIdentifier enemy)
        {
            uint id;
            if (!idsByEnemy.TryGetValue(enemy, out id))
            { unchecked { id = nextId++; if (id == 0) id = nextId++; } TrackEnemy(enemy, id); }
            return id;
        }

        public EnemyIdentifier ResolveDamageTarget(uint id, uint key, int type, Vector3 position)
        {
            var mapped = Find(id);
            // The host-issued ID already identifies this entity in the current
            // world epoch. Boss teleports and runtime prefab paths can differ by
            // much more than 12m before a reliable hit arrives. Spatial matching
            // must only resolve unknown IDs, never veto a known live target.
            if (IsLiveDamageTarget(mapped, type)) return mapped;
            var candidates = cachedHostEnemies.Length > 0 ? cachedHostEnemies : ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>();
            var result = ResolveDamageCandidate(candidates, key, type, position);
            if (result != null) return result;
            // A hit can precede periodic discovery immediately after a wave spawns.
            // Refresh once per discovery window, rather than silently losing it.
            if (Time.unscaledTime >= nextHostEnemyScanTime)
            {
                cachedHostEnemies = CaptureHostEnemyCandidates();
                nextHostEnemyScanTime = Time.unscaledTime + 1f;
                return ResolveDamageCandidate(cachedHostEnemies, key, type, position);
            }
            return null;
        }

        private static bool IsLiveDamageTarget(EnemyIdentifier enemy, int type) => enemy != null && !enemy.dead &&
            (int)enemy.enemyType == type && enemy.gameObject.scene == SceneManager.GetActiveScene() && enemy.gameObject.activeInHierarchy;

        private static EnemyIdentifier ResolveDamageCandidate(EnemyIdentifier[] candidates, uint key, int type, Vector3 position)
        {
            EnemyIdentifier nearest = null; var best = 144f; var second = float.PositiveInfinity;
            foreach (var candidate in candidates)
            {
                if (!IsLiveDamageTarget(candidate, type)) continue;
                if (key != 0 && EnemyIdentityKey.For(candidate.transform) == key) return candidate;
                var distance = (candidate.transform.position - position).sqrMagnitude;
                if (distance < best) { second = best; best = distance; nearest = candidate; }
                else if (distance < second) second = distance;
            }
            return nearest != null && EnemyMatchPolicy.IsUnambiguousNearest(best, second) ? nearest : null;
        }

        public EnemyIdentifier Find(uint id)
        {
            EnemyIdentifier enemy;
            return enemiesById.TryGetValue(id, out enemy) ? enemy : null;
        }

        public void ResetForLevel()
        {
            ClearVisualBindings();
            localIdentityIndex.Clear(); candidateScratch.Clear(); hostCandidateScratch.Clear(); parameterScratch.Clear();
            localCandidateGeneration = 0; localSuppressionGeneration = -1;
            idsByEnemy.Clear();
            animatorBindings.Clear();
            enemiesById.Clear();
            latestRemoteStates.Clear();
            latestFrameByEnemy.Clear();
            appliedHealthFrameByEnemy.Clear();
            appliedAnimationFrameByEnemy.Clear();
            latestDamageFrameByEnemy.Clear();
            appliedDamageFrameByEnemy.Clear();
            latestDamageStates.Clear();
            pendingImpacts.Clear();
            unresolvedAgeByEnemy.Clear();
            nextReplicaAttempt.Clear();
            absentSinceByEnemy.Clear();
            stableKeyByEnemyId.Clear();
            enemyTypeById.Clear(); archetypeByEnemyId.Clear();
            despawnedNetworkIds.Clear();
            publishedDeaths.Clear();
            presentHostEnemies.Clear();
            snapshotStates.Clear(); snapshotCount = 0;
            captureIndex = -1; captureRoster = new EnemyIdentifier[0]; replicas.Clear();
            destroyedIdsScratch.Clear();
            missingIdsScratch.Clear();
            destroyedReferencesScratch.Clear();
            trackedKeysScratch.Clear();
            cachedHostEnemies = new EnemyIdentifier[0];
            cachedLocalEnemyCandidates = new EnemyIdentifier[0];
            nextDestroyedPrune = 0f;
            nextLocalEnemyScanTime = 0f;
            nextId = 1;
            frame = 0;
            hostSnapshotTimer = 0f;
            nextHostEnemyScanTime = 0f;
            nextPresenceAt = 0f;
            receivedPresence = false;
            missingPresence.Clear();
            receivedStateCount = 0;
            resolvedStateCount = 0;
            unresolvedStateCount = 0;
        }

        public string GetDiagnostics()
        {
            return "enemy sync: received=" + receivedStateCount +
                ", tracked=" + latestRemoteStates.Count +
                ", matched=" + resolvedStateCount +
                ", unresolved=" + unresolvedStateCount +
                ", localCandidates=" + cachedLocalEnemyCandidates.Length + ".";
        }

        public void Update(NetworkService network, float deltaTime)
        {
            if (!network.IsConnected && (visualBindings.Count != 0 || remoteVisuals.Count != 0)) ClearVisualBindings();
            if (!network.IsHost && Time.unscaledTime >= nextDestroyedPrune)
            {
                nextDestroyedPrune = Time.unscaledTime + .25f;
                PruneDestroyed();
            }
            if (network.IsHost)
            {
                if (!network.IsConnected || network.Players.Count <= 1) { hostSnapshotTimer = 0f; return; }
                hostSnapshotTimer += Mathf.Max(0f, deltaTime);
                if (captureIndex < 0 && hostSnapshotTimer >= HostUpdateInterval)
                {
                    hostSnapshotTimer %= HostUpdateInterval;
                    if (Time.unscaledTime >= nextHostEnemyScanTime)
                    {
                        // Deferred (null) when another native scan already ran
                        // this frame: keep the previous roster one more tick.
                        var captured = CaptureHostEnemyCandidates(true);
                        if (captured != null)
                        {
                            cachedHostEnemies = captured;
                            nextHostEnemyScanTime = Time.unscaledTime + 1f;
                        }
                    }
                    captureRoster = cachedHostEnemies; captureIndex = 0;
                    presentHostEnemies.Clear();
                    if (network.SceneSnapshotSyncReady && Time.unscaledTime >= nextPresenceAt)
                    {
                        nextPresenceAt = Time.unscaledTime + 2f;
                        var present = new List<uint>();
                        foreach (var pair in enemiesById)
                            if (pair.Value != null && pair.Value.gameObject.scene == SceneManager.GetActiveScene()) present.Add(pair.Key);
                        if (present.Count <= 4096) network.BroadcastUnreliable(MessageType.EnemyPresence,
                            EnemyPresenceCodec.Encode(SceneManager.GetActiveScene().name, present.ToArray(), frame));
                    }
                }
                if (captureIndex >= 0) BroadcastSnapshots(network, deltaTime);
            }
            else if (network.IsConnected && network.SceneSnapshotSyncReady)
            {
                // Also run when there are no host states: local room activation
                // may have awakened authored enemies the host has not spawned.
                var localCandidates = GetLocalEnemyCandidates(true);
                if (localSuppressionGeneration != localCandidateGeneration)
                {
                    localSuppressionGeneration = localCandidateGeneration;
                    foreach (var candidate in localCandidates)
                    {
                        if (candidate == null || candidate.dead || !candidate.gameObject.activeInHierarchy || idsByEnemy.ContainsKey(candidate)) continue;
                        var authority = candidate.GetComponent<EnemyReplicaAuthority>();
                        if (authority == null) authority = candidate.gameObject.AddComponent<EnemyReplicaAuthority>();
                        authority.Activate();
                        var pending = candidate.GetComponent<PendingEnemyPresentation>();
                        if (pending == null) { pending = candidate.gameObject.AddComponent<PendingEnemyPresentation>(); pending.Hide(candidate); }
                        // Hidden again: the next binding has to confirm it, not reuse the old one.
                        replicas.Remove(candidate);
                    }
                }
                ApplyRemoteStates(deltaTime);
            }
        }

        private EnemyIdentifier[] CaptureHostEnemyCandidates(bool periodic = false)
        {
            EnemyIdentifier[] active;
            if (!periodic) active = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>();
            else if (!ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic(false, out active)) return null;
            var scene = SceneManager.GetActiveScene();
            var result = hostCandidateScratch;
            result.Clear();
            for (var i = 0; i < active.Length; i++)
            {
                var enemy = active[i];
                if (enemy != null && enemy.gameObject.scene == scene) result.Add(enemy);
            }
            // FindObjectsOfType omits inactive objects. Preserve tracked scene
            // enemies across boss phases, intro cutscenes, and scripted hide/show
            // windows so one inactive frame cannot be mistaken for a despawn.
            foreach (var enemy in idsByEnemy.Keys)
            {
                // Tracked and alive means present, active or not (result is a set).
                if (enemy == null || enemy.gameObject.scene != scene || !enemy.gameObject.scene.isLoaded) continue;
                result.Add(enemy);
            }
            var snapshot = new EnemyIdentifier[result.Count];
            result.CopyTo(snapshot);
            return snapshot;
        }

        public void BroadcastNativeDamage(NetworkService network, uint id, uint stableKey, int enemyType,
            Vector3 position, Quaternion rotation, float health, bool dead, float healthBefore, byte[] impact)
        {
            if (network == null || !network.IsHost || id == 0) return;
            if (!ValidVector(position) || !ValidRotation(rotation)) return;
            unchecked { frame++; }
            if (frame == 0) frame = 1;
            var payload = EnemyDamageStateCodec.Encode(new EnemyDamageState
            {
                Scene = SceneManager.GetActiveScene().name,
                NetworkId = id,
                Frame = frame,
                StableKey = stableKey,
                EnemyType = enemyType,
                Position = position,
                Rotation = rotation,
                Health = health,
                Dead = dead,
                HealthBefore = healthBefore,
                ImpactPayload = impact
            });
            network.BroadcastReliable(MessageType.EnemyDamageState, payload);
            if (dead) publishedDeaths.Add(id);
        }

        public void SendFullSnapshotToPlayer(NetworkService network, uint playerId)
        {
            if (network == null || !network.IsHost || playerId == 0) return;
            // Reuse the host's recent scene scan when available instead of rescanning on the
            // peer-ready callback. If the join precedes the first network scan, capture once.
            var all = CaptureHostEnemyCandidates();
            snapshotCount = 0;
            foreach (var enemy in all)
            {
                if (enemy == null) continue;
                uint id = EnsureNetworkId(enemy);
                enemy.ForceGetHealth();
                CaptureVisual(network, enemy, id, playerId);
                CaptureHostState(enemy, id);
            }
            SendHostStates(payload => network.SendToPlayer(playerId, MessageType.EnemySnapshot, payload));
        }

        // The states of one broadcast, reused by the next: twenty broadcasts per
        // second of every enemy are encoded on the spot and never kept.
        private int snapshotCount;
        private readonly MemoryStream snapshotStream = new MemoryStream(4096);
        private BinaryWriter snapshotWriter;
        private void CaptureHostState(EnemyIdentifier enemy, uint id)
        {
            var target = enemy.transform;
            var position = target.position;
            var rotation = target.rotation;
            var velocity = CaptureVelocity(enemy);
            var health = Mathf.Clamp(enemy.health, 0f, 100000f);
            var animationHash = CaptureAnimation(enemy, out var animationTime);
            // A Unity enemy can briefly expose NaN values while dying,
            // spawning, or leaving a NavMesh. One invalid record poisons the
            // entire UDP batch, so omit that entity until its next valid tick.
            if (!ValidVector(position) || position.sqrMagnitude > 100000f * 100000f ||
                !ValidRotation(rotation) || !Finite(health) || health < 0f || health > 100000f)
                return;
            if (!ValidVector(velocity)) velocity = Vector3.zero;
            if (!Finite(animationTime) || animationTime < 0f) animationTime = 0f;
            if (snapshotCount == snapshotStates.Count) snapshotStates.Add(new EnemyWireState());
            var state = snapshotStates[snapshotCount++];
            state.NetworkId = id;
            stableKeyByEnemyId.TryGetValue(id, out state.StableKey);
            if (!enemyTypeById.TryGetValue(id, out state.Type)) state.Type = enemy.enemyType;
            if (!archetypeByEnemyId.TryGetValue(id, out state.ArchetypeKey)) archetypeByEnemyId[id] = state.ArchetypeKey = EnemyArchetypeKey.ForName(enemy.name);
            state.Position = position; state.Rotation = rotation;
            state.Health = health; state.Dead = enemy.dead; state.Active = enemy.gameObject.activeInHierarchy;
            state.Velocity = velocity; state.HasKinematics = true;
            state.AnimationStateHash = animationHash; state.AnimationNormalizedTime = Mathf.Min(animationTime, .999999f); state.HasAnimation = true;
            state.AnimationParameters = CaptureAnimationParameters(enemy);
            state.AnimationLayers = CaptureLayers(enemy);
            state.BossPoses = VisualBinding(enemy).CaptureBossPoses();
            state.AnimationSpeed = CaptureAnimationSpeed(enemy);
            state.Frame = frame;
        }
        private void SendHostStates(Action<byte[]> send)
        {
            if (snapshotCount == 0) return;
            if (snapshotWriter == null) snapshotWriter = new BinaryWriter(snapshotStream);
            var scene = SceneManager.GetActiveScene().name;
            for (var start = 0; start < snapshotCount; start += EnemiesPerDatagram)
            {
                var count = Math.Min(EnemiesPerDatagram, snapshotCount - start);
                snapshotStream.SetLength(0);
                snapshotWriter.Write(scene);
                snapshotWriter.Write(frame);
                snapshotWriter.Write((byte)count);
                for (var i = 0; i < count; i++) WriteState(snapshotWriter, snapshotStates[start + i]);
                send(snapshotStream.ToArray());
            }
            snapshotCount = 0;
        }

        public void ReceiveDamageState(byte[] payload)
        {
            var received = EnemyDamageStateCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(received.Scene)) return;
            if (despawnedNetworkIds.Contains(received.NetworkId)) return;
            var enemyType = (EnemyType)received.EnemyType;
            if (!Enum.IsDefined(typeof(EnemyType), enemyType)) throw new InvalidDataException("Invalid enemy type in authoritative damage state.");

            uint previousDamageFrame;
            if (latestDamageFrameByEnemy.TryGetValue(received.NetworkId, out previousDamageFrame) &&
                !IsNewer(received.Frame, previousDamageFrame)) return;

            var state = new EnemyWireState
            {
                NetworkId = received.NetworkId,
                Frame = received.Frame,
                StableKey = received.StableKey,
                Type = enemyType,
                Position = received.Position,
                Rotation = received.Rotation,
                Health = received.Health,
                Dead = received.Dead,
                HealthBefore = received.HealthBefore,
                ImpactPayload = received.ImpactPayload
            };
            // Reliable impacts are events, not snapshots. A newer pose/health
            // packet must never discard the blood or limb hit of an earlier shot.
            if (state.ImpactPayload != null && state.ImpactPayload.Length > 0)
            {
                if (!pendingImpacts.TryGetValue(state.NetworkId, out var impacts))
                    pendingImpacts[state.NetworkId] = impacts = new EnemyImpactQueue<EnemyWireState>();
                impacts.Enqueue(state);
            }
            latestDamageFrameByEnemy[state.NetworkId] = state.Frame;
            latestDamageStates[state.NetworkId] = state;
            EnemyWireState latestSnapshot;
            // Damage commits carry health/impact, not motion or animator state.
            // Replacing a full snapshot here freezes the replica until another
            // motion packet arrives, especially under reliable-channel backlog.
            if (!latestRemoteStates.TryGetValue(state.NetworkId, out latestSnapshot))
            {
                state.ReceivedAt = Time.unscaledTime;
                latestRemoteStates[state.NetworkId] = state;
            }

            var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation) return;
            var enemy = ResolveLocalEnemy(state, false, GetLocalEnemyCandidates());
            if (enemy == null) return;
            EnsureReplicaAuthority(enemy);
            var current = latestSnapshot != null && IsNewer(latestSnapshot.Frame, state.Frame) ? latestSnapshot : state;
            if (current.Dead) enemy.GetComponent<EnemyReplicaAuthority>()?.ReleaseBodyForDeath();
            ReplayPendingImpacts(enemy, state.NetworkId, current.Dead);
            ApplyAuthoritativeHealth(enemy, current);
            appliedDamageFrameByEnemy[state.NetworkId] = state.Frame;
        }

        private Action<byte[]> broadcastSnapshot;
        private NetworkService broadcastNetwork;
        // The roster being sampled and how far this cycle got (-1: idle).
        private EnemyIdentifier[] captureRoster = new EnemyIdentifier[0];
        private int captureIndex = -1;
        private void BroadcastSnapshots(NetworkService network, float deltaTime)
        {
            snapshotCount = 0;
            var all = captureRoster;
            int end = captureIndex + EnemyStateOrderPolicy.CaptureSlice(all.Length, all.Length - captureIndex, deltaTime, HostUpdateInterval, EnemiesPerDatagram);
            for (; captureIndex < end; captureIndex++)
            {
                var enemy = all[captureIndex];
                if (enemy == null) continue;
                presentHostEnemies.Add(enemy);
                if (!enemy.dead && enemy.GetComponent<GroundEnemyGuard>() == null) enemy.gameObject.AddComponent<GroundEnemyGuard>();
                uint id = EnsureNetworkId(enemy);
                enemy.ForceGetHealth();
                CaptureVisual(network, enemy, id);
                if (!enemy.dead) publishedDeaths.Remove(id);
                else if (!publishedDeaths.Contains(id))
                {
                    WaveIntegrityVerifier.RecordDeath(enemy);
                    stableKeyByEnemyId.TryGetValue(id, out var stableKey);
                    if (!enemyTypeById.TryGetValue(id, out var trackedType)) trackedType = enemy.enemyType;
                    BroadcastNativeDamage(network, id, stableKey, (int)trackedType, enemy.transform.position,
                        enemy.transform.rotation, 0f, true, 0f, null);
                }
                CaptureHostState(enemy, id);
            }
            if (broadcastSnapshot == null || broadcastNetwork != network)
            { broadcastNetwork = network; broadcastSnapshot = payload => network.BroadcastUnreliable(MessageType.EnemySnapshot, payload); }
            SendHostStates(broadcastSnapshot);
            frame++;
            if (captureIndex < all.Length) return;
            captureIndex = -1;
            PruneMissingHostEnemies(network, presentHostEnemies);
        }

        public void ReceiveSnapshotBatch(byte[] payload)
        {
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var scene = reader.ReadString();
                if (scene.Length > 128 || !SceneObjectIdentity.IsCurrentScene(scene)) return;
                var batchFrame = reader.ReadUInt32();
                var count = reader.ReadByte();
                if (count > EnemiesPerDatagram) throw new InvalidDataException("Enemy snapshot batch is too large.");
                var batch = new List<EnemyWireState>(count);
                for (var i = 0; i < count; i++)
                {
                    batch.Add(ReadState(reader, batchFrame));
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing bytes in enemy snapshot batch.");
                foreach (var state in batch)
                {
                    receivedStateCount++;
                    state.ReceivedAt = Time.unscaledTime;
                    if (despawnedNetworkIds.Contains(state.NetworkId)) continue;
                    if (state.StableKey != 0) stableKeyByEnemyId[state.NetworkId] = state.StableKey;
                    enemyTypeById[state.NetworkId] = state.Type;
                    uint previousFrame;
                    if (!latestFrameByEnemy.TryGetValue(state.NetworkId, out previousFrame) || IsNewer(state.Frame, previousFrame))
                    {
                        latestFrameByEnemy[state.NetworkId] = state.Frame;
                        latestRemoteStates[state.NetworkId] = state;
                    }
                }
            }
        }

        public void ReceiveDespawn(byte[] payload)
        {
            var despawn = EnemyDespawnCodec.Decode(payload);
            if (!despawnedNetworkIds.Add(despawn.NetworkId)) return;
            EnemyIdentifier enemy = Find(despawn.NetworkId);
            if (enemy != null && (int)enemy.enemyType != despawn.EnemyType) enemy = null;
            if (enemy == null)
            {
                var matches = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>();
                for (var i = 0; i < matches.Length; i++)
                {
                    var candidate = matches[i];
                    if (candidate == null || (int)candidate.enemyType != despawn.EnemyType ||
                        EnemyIdentityKey.For(candidate.transform) != despawn.StableKey) continue;
                    enemy = candidate;
                    break;
                }
            }
            latestRemoteStates.TryGetValue(despawn.NetworkId, out var lastHostState);
            RemoveTrackedEnemy(despawn.NetworkId);
            if (enemy != null)
            {
                enemy.ForceGetHealth();
                var preserveCorpse = enemy.dead || enemy.health <= 0f;
                idsByEnemy.Remove(enemy); replicas.Remove(enemy);
                // The host destroys a crashing drone only from Drone.Explode.
                // Finish the replica's native crash at the host's last pose now
                // rather than at its own five-second fallback.
                if (preserveCorpse && IsCrashingReplicaDrone(enemy, out var drone))
                {
                    if (lastHostState != null && lastHostState.HasKinematics) enemy.transform.position = lastHostState.Position;
                    drone.canInterruptCrash = true;
                    drone.Explode();
                }
                // Host despawn ends synchronization ownership; it must not erase a
                // dead replica's game-authored ragdoll, gore, and corpse animations.
                if (!preserveCorpse) UnityEngine.Object.Destroy(enemy.gameObject);
            }
        }

        public void ReceivePresence(byte[] payload)
        {
            var roster = EnemyPresenceCodec.Decode(payload);
            if (!SceneObjectIdentity.IsCurrentScene(roster.Scene)) return;
            if (receivedPresence && !IsNewer(roster.Frame, lastPresenceFrame)) return;
            receivedPresence = true;
            lastPresenceFrame = roster.Frame;
            var present = new HashSet<uint>(roster.Ids);
            foreach (var id in new List<uint>(latestRemoteStates.Keys))
            {
                if (present.Contains(id)) { missingPresence.Remove(id); continue; }
                if (IsNewer(latestRemoteStates[id].Frame, roster.Frame)) continue;
                int missing; missingPresence.TryGetValue(id, out missing);
                missingPresence[id] = ++missing;
                // Two independent rosters avoid treating a spawn arriving between
                // a snapshot and its roster as a nonexistent enemy.
                if (missing < 2) continue;
                var state = latestRemoteStates[id];
                ReceiveDespawn(EnemyDespawnCodec.Encode(id, state.StableKey, (int)state.Type));
                missingPresence.Remove(id);
            }
        }

        public void ApplyJoinSnapshot()
        {
            ApplyRemoteStates(0.1f, false, true);
        }

        private void ApplyRemoteStates(float deltaTime, bool allowNearestFallback = true, bool snapToAuthority = false)
        {
            if (latestRemoteStates.Count == 0) return;
            var candidates = GetLocalEnemyCandidates(!snapToAuthority);
            foreach (var state in latestRemoteStates.Values)
            {
                float unresolvedAge = 0f;
                var enemy = Find(state.NetworkId);
                if (enemy == null)
                {
                    unresolvedAgeByEnemy.TryGetValue(state.NetworkId, out unresolvedAge);
                    unresolvedAge += Mathf.Max(0f, deltaTime);
                    unresolvedAgeByEnemy[state.NetworkId] = unresolvedAge;
                    enemy = ResolveLocalEnemy(state,
                        allowNearestFallback && EnemyMatchPolicy.ShouldAllowNearestFallback(state.StableKey, unresolvedAge), candidates);
                }
                float nextAttempt;
                if (enemy == null && allowNearestFallback && unresolvedAge >= 2f &&
                    (!nextReplicaAttempt.TryGetValue(state.NetworkId, out nextAttempt) || Time.unscaledTime >= nextAttempt) &&
                    !AuthoredCandidateNearby(state, candidates))
                {
                    nextReplicaAttempt[state.NetworkId] = Time.unscaledTime + 1f;
                    enemy = EnemyReplicaFactory.Create(state.Type, state.ArchetypeKey, state.Position, state.Rotation);
                    if (enemy != null) { TrackEnemy(enemy, state.NetworkId); nextReplicaAttempt.Remove(state.NetworkId); }
                }
                if (enemy == null)
                {
                    unresolvedStateCount++;
                    continue;
                }
                resolvedStateCount++;
                unresolvedAgeByEnemy.Remove(state.NetworkId);

                var parts = Replica(enemy);
                EnemyWireState damageState;
                var hasDamageState = latestDamageStates.TryGetValue(state.NetworkId, out damageState);
                var damageOverridesSnapshot = hasDamageState && EnemyStateOrderPolicy.DamageOverridesSnapshot(state.Frame, damageState.Frame);
                var authoritativeDead = EnemyStateOrderPolicy.IsDead(state.Frame, state.Dead, hasDamageState, hasDamageState ? damageState.Frame : 0, hasDamageState && damageState.Dead);
                if (authoritativeDead) parts.Authority.ReleaseBodyForDeath();
                ReplayPendingImpacts(enemy, state.NetworkId, authoritativeDead);
                if (authoritativeDead)
                {
                    // Let the local game own corpse physics and ragdoll motion. Reapplying
                    // host root transforms every snapshot pins the body upright/frozen.
                    var nativeBody = parts.Native;
                    if (EnemyStateOrderPolicy.NeedsDeathCompletion(true, enemy.dead, nativeBody != null, nativeBody != null && nativeBody.limp))
                        ApplyAuthoritativeHealth(enemy, damageOverridesSnapshot ? damageState : state);
                    // Ragdolls keep native physics. Scripted boss/chest outros
                    // still have an Animator and the host already sends their
                    // layers after death; do not discard those packets here.
                    // A live snapshot overtaken by a lethal reliable hit must
                    // never put the dead model back in an attack animation.
                    if (nativeBody != null && EnemyAnimationSyncPolicy.SynchronizeDeathAnimator(state.Dead, nativeBody.specialDeath, nativeBody.chestExploding) &&
                        (!appliedAnimationFrameByEnemy.TryGetValue(state.NetworkId, out var deathAnimationFrame) || deathAnimationFrame != state.Frame))
                    {
                        if (ApplyLayers(enemy, state.AnimationLayers, state.Frame, true)) appliedAnimationFrameByEnemy[state.NetworkId] = state.Frame;
                    }
                    if (state.Dead && !damageOverridesSnapshot) VisualBinding(enemy).ReceiveBossPoses(state.BossPoses);
                    FollowCrashingDrone(enemy, state, deltaTime);
                    appliedHealthFrameByEnemy[state.NetworkId] = state.Frame;
                    if (hasDamageState) appliedDamageFrameByEnemy[state.NetworkId] = damageState.Frame;
                    if (!damageOverridesSnapshot && !state.Active && enemy.gameObject.activeSelf) enemy.gameObject.SetActive(false);
                    continue;
                }
                if (!state.Active)
                {
                    // Scripted boss phases sometimes hide an enemy instead of
                    // destroying it. Mirror that state so the client does not keep
                    // a frozen, apparently living boss in the arena.
                    if (enemy.gameObject.activeSelf) enemy.gameObject.SetActive(false);
                    continue;
                }
                // Enable only after replica authority has disabled local AI.
                if (!enemy.gameObject.activeInHierarchy)
                {
                    enemy.gameObject.SetActive(true);
                    // An active host enemy inside a hidden local room must not
                    // remain invisible because only its own activeSelf was set.
                    for (var parent = enemy.transform.parent; parent != null; parent = parent.parent)
                    {
                        if (!parent.gameObject.activeSelf) parent.gameObject.SetActive(true);
                        if (parent.GetComponent<GoreZone>() != null) break;
                    }
                }
                if (enemy.dead) continue;
                BindVisual(enemy, state);
                var body = parts.Body;
                var currentPosition = body != null ? body.position : enemy.transform.position;
                var targetPosition = state.Position;
                if (state.HasKinematics)
                    targetPosition += state.Velocity * Mathf.Clamp(Time.unscaledTime - state.ReceivedAt, 0f, 0.1f);
                var correction = snapToAuthority || (targetPosition - currentPosition).sqrMagnitude > 144f
                    ? 1f : 1f - Mathf.Exp(-22f * Mathf.Max(0f, deltaTime));
                var corrected = Vector3.Lerp(currentPosition, targetPosition, correction);
                enemy.transform.SetPositionAndRotation(corrected, Quaternion.Slerp(enemy.transform.rotation, state.Rotation, correction));
                if (body != null) body.position = corrected;

                if (state.HasKinematics)
                {
                    if (body != null && !body.isKinematic) body.velocity = state.Velocity;
                    // Replica authority disables navigation; no agent hierarchy
                    // search or local navigation writes belong in reconciliation.
                }
                uint appliedAnimationFrame;
                if (state.HasAnimation && (!appliedAnimationFrameByEnemy.TryGetValue(state.NetworkId, out appliedAnimationFrame) ||
                    IsNewer(state.Frame, appliedAnimationFrame)))
                {
                    bool layersApplied = ApplyLayers(enemy, state.AnimationLayers, state.Frame);
                    if (state.AnimationLayers == null || state.AnimationLayers.Length == 0)
                        ApplyAnimation(enemy, state.AnimationStateHash, state.AnimationNormalizedTime, state.AnimationSpeed, state.AnimationParameters);
                    else if (state.AnimationLayers.Length == 1 && state.AnimationLayers[0].Key == 1)
                        ApplyAnimation(enemy, 0, 0, state.AnimationSpeed, state.AnimationParameters, false);
                    // An authored phase may activate later in this frame during
                    // visual projection. Retry that same packet until its rig can
                    // receive the pose, instead of consuming it while inactive.
                    if (layersApplied) appliedAnimationFrameByEnemy[state.NetworkId] = state.Frame;
                }

                uint appliedFrame;
                if (damageOverridesSnapshot)
                {
                    uint appliedDamageFrame;
                    if (!appliedDamageFrameByEnemy.TryGetValue(state.NetworkId, out appliedDamageFrame) ||
                        IsNewer(damageState.Frame, appliedDamageFrame))
                    {
                        ApplyAuthoritativeHealth(enemy, damageState);
                        appliedDamageFrameByEnemy[state.NetworkId] = damageState.Frame;
                    }
                }
                else if (!appliedHealthFrameByEnemy.TryGetValue(state.NetworkId, out appliedFrame) || IsNewer(state.Frame, appliedFrame))
                {
                    appliedHealthFrameByEnemy[state.NetworkId] = state.Frame;
                    ApplyAuthoritativeHealth(enemy, state);
                }
            }
        }

        // Drone.Death starts a crash (crashing=true) that is driven entirely by
        // Drone.FixedUpdate -> ProcessCrashing and ends in Explode on contact
        // (OnCollisionStay/OnTriggerEnter) or after Invoke("Explode", 5f). The
        // replica's Drone script stays disabled after death, so the client's
        // corpse used to hover where it died for up to five seconds while the
        // host's drone had already rammed the player and exploded. Keep the
        // crashing replica on the host trajectory until the host destroys it.
        private static bool IsCrashingReplicaDrone(EnemyIdentifier enemy, out Drone drone)
        {
            drone = enemy != null && (enemy.enemyType == EnemyType.Drone || enemy.enemyType == EnemyType.Virtue) ? enemy.GetComponent<Drone>() : null;
            return drone != null && drone.crashing && !drone.exploded && enemy.gameObject.activeInHierarchy;
        }
        private static void FollowCrashingDrone(EnemyIdentifier enemy, EnemyWireState state, float deltaTime)
        {
            if (!state.HasKinematics || !IsCrashingReplicaDrone(enemy, out _)) return;
            var body = enemy.GetComponent<Rigidbody>();
            var currentPosition = body != null ? body.position : enemy.transform.position;
            var targetPosition = state.Position + state.Velocity * Mathf.Clamp(Time.unscaledTime - state.ReceivedAt, 0f, 0.1f);
            var correction = (targetPosition - currentPosition).sqrMagnitude > 144f ? 1f : 1f - Mathf.Exp(-22f * Mathf.Max(0f, deltaTime));
            var corrected = Vector3.Lerp(currentPosition, targetPosition, correction);
            enemy.transform.SetPositionAndRotation(corrected, Quaternion.Slerp(enemy.transform.rotation, state.Rotation, correction));
            if (body != null) { body.position = corrected; if (!body.isKinematic) body.velocity = state.Velocity; }
        }

        private void ReplayPendingImpacts(EnemyIdentifier enemy, uint id, bool hostDead)
        {
            if (!pendingImpacts.TryGetValue(id, out var impacts)) return;
            while (enemy != null && impacts.TryDequeue(out var impact))
            {
                // Dequeue before native callbacks to make replay at most once.
                ReplayAuthoritativeImpact(enemy, impact, hostDead);
            }
            pendingImpacts.Remove(id);
        }

        private static void ReplayAuthoritativeImpact(EnemyIdentifier enemy, EnemyWireState state, bool hostDead)
        {
            // A newer living boss phase supersedes an old phase's fatal effects.
            // Replaying its explosion could dismantle the current living body.
            if (!EnemyStateOrderPolicy.CanReplayImpact(state.Dead, hostDead)) return;
            if (state.ImpactPayload != null && state.ImpactPayload.Length > 0)
            {
                var hit = DamageRequestCodec.Decode(state.ImpactPayload);
                var healthBeforeReplay = enemy.health;
                if (!enemy.dead) EnemyHealthSynchronizer.Apply(enemy, state.HealthBefore);
                var previous = applyingAuthoritativeHealthTarget;
                var previousDeathAllowed = authoritativeDeathAllowed;
                applyingAuthoritativeHealthTarget = enemy;
                authoritativeDeathAllowed = hostDead;
                try
                {
                    enemy.hitter = hit.Hitter;
                    enemy.hitterAttributes.Clear();
                    foreach (var attribute in hit.HitterAttributes)
                        if (Enum.IsDefined(typeof(HitterAttribute), attribute)) enemy.hitterAttributes.Add((HitterAttribute)attribute);
                    var target = string.IsNullOrEmpty(hit.TargetPath) ? null : enemy.transform.Find(hit.TargetPath);
                    using (Combat.RemoteStrike.BeginReplay())
                        enemy.DeliverDamage(target != null ? target.gameObject : enemy.gameObject, hit.Force, hit.HitPoint,
                            hit.Multiplier, hit.TryForExplode, hit.CritMultiplier, null, hit.IgnoreDamageMultiplier, hit.FromExplosion);
                }
                finally
                {
                    applyingAuthoritativeHealthTarget = previous;
                    authoritativeDeathAllowed = previousDeathAllowed;
                    // Cosmetic replay never rolls back newer host health/phase.
                    if (enemy != null && !enemy.dead) EnemyHealthSynchronizer.Apply(enemy, healthBeforeReplay);
                }
                if (enemy == null) return;
            }
        }

        private static void ApplyAuthoritativeHealth(EnemyIdentifier enemy, EnemyWireState state)
        {
            if (state.Dead)
            {
                var authority = enemy.GetComponent<EnemyReplicaAuthority>();
                if (authority != null) authority.ReleaseBodyForDeath();
            }
            if (state.Dead)
            {
                var previous = applyingAuthoritativeHealthTarget;
                var previousDeathAllowed = authoritativeDeathAllowed;
                applyingAuthoritativeHealthTarget = enemy;
                authoritativeDeathAllowed = true;
                try
                {
                    if (!enemy.dead) enemy.InstaKill();
                    // DeliverDamage may commit identity death before the body's
                    // death callback. InstaKill returns early for a dead identity,
                    // so complete that body explicitly instead of leaving an
                    // animated, untouchable enemy in the arena.
                    if (enemy != null && enemy.dead)
                    {
                        var body = enemy.GetComponent<global::Enemy>();
                        if (EnemyStateOrderPolicy.NeedsDeathCompletion(true, true, body != null, body != null && body.limp))
                            body.GoLimp();
                    }
                }
                finally { applyingAuthoritativeHealthTarget = previous; authoritativeDeathAllowed = previousDeathAllowed; }
                return;
            }
            if (enemy.dead) return;
            if (EnemyHealthSynchronizer.Apply(enemy, state.Health)) return;
            enemy.ForceGetHealth();
            var difference = enemy.health - state.Health;
            if (difference > 0.01f)
            {
                var previousTarget = applyingAuthoritativeHealthTarget;
                var previousDeathAllowed = authoritativeDeathAllowed;
                applyingAuthoritativeHealthTarget = enemy;
                authoritativeDeathAllowed = false;
                try { enemy.SimpleDamage(difference); }
                finally { applyingAuthoritativeHealthTarget = previousTarget; authoritativeDeathAllowed = previousDeathAllowed; }
            }
        }

        private static Vector3 CaptureVelocity(EnemyIdentifier enemy)
        {
            var body = enemy.GetComponent<Rigidbody>();
            if (body != null) return ValidVector(body.velocity) ? body.velocity : Vector3.zero;
            var agent = enemy.GetComponentInChildren<NavMeshAgent>(true);
            if (agent == null || !agent.enabled || !agent.isOnNavMesh || !ValidVector(agent.velocity)) return Vector3.zero;
            return agent.velocity;
        }

        // What the per-frame pass needs of a bound replica. Looking the same
        // five components up on every enemy on every frame bought nothing: a
        // replica keeps them for as long as its authority exists.
        private sealed class ReplicaParts { internal EnemyReplicaAuthority Authority; internal Rigidbody Body; internal global::Enemy Native; }
        private readonly Dictionary<EnemyIdentifier, ReplicaParts> replicas = new Dictionary<EnemyIdentifier, ReplicaParts>();
        private ReplicaParts Replica(EnemyIdentifier enemy)
        {
            if (replicas.TryGetValue(enemy, out var parts) && parts.Authority != null) return parts;
            EnsureReplicaAuthority(enemy);
            if (parts == null) replicas[enemy] = parts = new ReplicaParts();
            parts.Authority = enemy.GetComponent<EnemyReplicaAuthority>();
            parts.Body = enemy.GetComponent<Rigidbody>(); parts.Native = enemy.GetComponent<global::Enemy>();
            return parts;
        }

        private bool AuthoredCandidateNearby(EnemyWireState state, EnemyIdentifier[] candidates)
        {
            foreach (var candidate in candidates)
                if (candidate != null && candidate.enemyType == state.Type && !idsByEnemy.ContainsKey(candidate) && (!candidate.dead || state.Dead) &&
                    (candidate.transform.position - state.Position).sqrMagnitude <= 30f * 30f &&
                    (state.ArchetypeKey == 0 || EnemyArchetypeKey.ForName(candidate.name) == state.ArchetypeKey)) return true;
            return false;
        }

        private void EnsureReplicaAuthority(EnemyIdentifier enemy)
        {
            enemy.GetComponent<PendingEnemyPresentation>()?.Confirm();
            var authority = enemy.GetComponent<EnemyReplicaAuthority>();
            if (authority == null) authority = enemy.gameObject.AddComponent<EnemyReplicaAuthority>();
            authority.Activate();
            NativeEnemyEffectResources.Prewarm(enemy);
            authority.BindVisual(VisualBinding(enemy));
        }

        // periodic: the per-frame client tick, which may keep the previous
        // candidates one more frame when another native scan already ran this
        // frame (SceneScanGate). Receive/join paths always refresh when due.
        private EnemyIdentifier[] GetLocalEnemyCandidates(bool periodic = false)
        {
            EnemyIdentifier[] all = null;
            if (Time.unscaledTime >= nextLocalEnemyScanTime &&
                (!periodic || ULTRAKILL.Bloodlink.Core.SceneQuery.TryFindPeriodic(true, out all)))
            {
                // Include inactive scene-authored encounter objects. FindObjectsOfType
                // silently omitted those, which made clients unable to bind a host
                // snapshot when the encounter had not locally awakened yet.
                var scene = SceneManager.GetActiveScene();
                if (all == null) all = ULTRAKILL.Bloodlink.Core.SceneQuery.Find<EnemyIdentifier>(true);
                var candidates = candidateScratch;
                candidates.Clear();
                foreach (var bucket in localIdentityIndex.Values) bucket.Clear();
                for (var i = 0; i < all.Length; i++)
                {
                    var candidate = all[i];
                    if (candidate == null || !candidate.gameObject.scene.IsValid() ||
                        !candidate.gameObject.scene.isLoaded || candidate.gameObject.scene != scene ||
                        SceneObjectIdentity.IsCheckpointBackup(candidate.transform)) continue;
                    candidates.Add(candidate);
                    uint key = EnemyIdentityKey.For(candidate.transform);
                    if (key != 0)
                    {
                        ulong indexKey = IdentityIndexKey(key, candidate.enemyType);
                        if (!localIdentityIndex.TryGetValue(indexKey, out var bucket))
                            localIdentityIndex.Add(indexKey, bucket = new List<EnemyIdentifier>(1));
                        bucket.Add(candidate);
                    }
                }
                unchecked { localCandidateGeneration++; }
                cachedLocalEnemyCandidates = candidates.ToArray();
                nextLocalEnemyScanTime = Time.unscaledTime + 0.5f;
            }
            return cachedLocalEnemyCandidates;
        }

        private EnemyIdentifier ResolveLocalEnemy(EnemyWireState state, bool allowNearestFallback, EnemyIdentifier[] candidates)
        {
            EnemyIdentifier enemy;
            if (enemiesById.TryGetValue(state.NetworkId, out enemy) && enemy != null) return enemy;
            if (enemy != null) enemiesById.Remove(state.NetworkId);

            if (state.StableKey != 0)
            {
                if (localIdentityIndex.TryGetValue(IdentityIndexKey(state.StableKey, state.Type), out var bucket))
                    foreach (var candidate in bucket)
                    {
                        if (candidate == null || candidate.enemyType != state.Type || idsByEnemy.ContainsKey(candidate)) continue;
                        // Recheck at use time: reparenting/identity priming can
                        // happen after the index was built within the same tick.
                        if (EnemyIdentityKey.For(candidate.transform) != state.StableKey) continue;
                        TrackEnemy(candidate, state.NetworkId);
                        return candidate;
                    }
                // Conservative fallback preserves matches if hierarchy identities
                // changed after indexing; never hide a valid native candidate.
                foreach (var candidate in candidates)
                {
                    if (candidate == null || candidate.enemyType != state.Type || idsByEnemy.ContainsKey(candidate)) continue;
                    if (EnemyIdentityKey.For(candidate.transform) != state.StableKey) continue;
                    TrackEnemy(candidate, state.NetworkId); return candidate;
                }
            }

            // Give a client still loading a level time to create the matching hierarchy before
            // considering a spatial fallback that could claim a different same-type enemy.
            if (!allowNearestFallback) return null;

            var bestDistance = float.PositiveInfinity;
            var secondBestDistance = float.PositiveInfinity;
            EnemyIdentifier best = null;
            foreach (var candidate in candidates)
            {
                // A host health-wave can activate a still-inactive local live
                // room. Such candidates must remain matchable; backup rooms were
                // excluded from discovery and are never awakened by fallback.
                if (candidate == null ||
                    candidate.enemyType != state.Type || candidate.dead && !state.Dead || idsByEnemy.ContainsKey(candidate) ||
                    state.ArchetypeKey != 0 && EnemyArchetypeKey.ForName(candidate.name) != state.ArchetypeKey) continue;
                var distance = (candidate.transform.position - state.Position).sqrMagnitude;
                if (distance < bestDistance)
                {
                    secondBestDistance = bestDistance;
                    bestDistance = distance;
                    best = candidate;
                }
                else if (distance < secondBestDistance) secondBestDistance = distance;
            }
            if (best == null || !EnemyMatchPolicy.IsUnambiguousNearest(bestDistance, secondBestDistance)) return null;
            TrackEnemy(best, state.NetworkId);
            return best;
        }

        private float nextDestroyedPrune;
        private void PruneDestroyed()
        {
            destroyedIdsScratch.Clear();
            foreach (var pair in enemiesById) if (pair.Value == null) destroyedIdsScratch.Add(pair.Key);
            for (var i = 0; i < destroyedIdsScratch.Count; i++) RemoveTrackedEnemy(destroyedIdsScratch[i]);
            destroyedIdsScratch.Clear();

            destroyedReferencesScratch.Clear();
            foreach (var pair in idsByEnemy) if (pair.Key == null) destroyedReferencesScratch.Add(pair.Key);
            for (var i = 0; i < destroyedReferencesScratch.Count; i++) { RemoveVisualBinding(destroyedReferencesScratch[i]); animatorBindings.Remove(destroyedReferencesScratch[i]); replicas.Remove(destroyedReferencesScratch[i]); idsByEnemy.Remove(destroyedReferencesScratch[i]); }
            destroyedReferencesScratch.Clear();
        }

        private void PruneMissingHostEnemies(NetworkService network, HashSet<EnemyIdentifier> present)
        {
            var now = network.NetworkTimeSeconds;
            missingIdsScratch.Clear();
            foreach (var pair in idsByEnemy)
            {
                var id = pair.Value;
                if (pair.Key != null && present.Contains(pair.Key))
                {
                    absentSinceByEnemy.Remove(id);
                    continue;
                }
                // The confirmation window protects inactive or not-yet-scanned
                // identities. A destroyed one (Drone.Explode, gibbing, scripted
                // removal) can never return: retire it on this tick instead of
                // leaving the client's copy alive for another 0.75 s.
                if (pair.Key == null)
                {
                    missingIdsScratch.Add(id);
                    continue;
                }
                float firstMissingAt;
                if (!absentSinceByEnemy.TryGetValue(id, out firstMissingAt))
                {
                    absentSinceByEnemy[id] = now;
                    continue;
                }
                if (now - firstMissingAt >= DespawnConfirmationSeconds) missingIdsScratch.Add(id);
            }

            for (var i = 0; i < missingIdsScratch.Count; i++)
            {
                var id = missingIdsScratch[i];
                uint stableKey;
                EnemyType enemyType;
                if (!stableKeyByEnemyId.TryGetValue(id, out stableKey) || stableKey == 0 || !enemyTypeById.TryGetValue(id, out enemyType))
                {
                    RemoveTrackedEnemy(id);
                    continue;
                }
                network.BroadcastReliable(MessageType.EnemyDespawn, EnemyDespawnCodec.Encode(id, stableKey, (int)enemyType));
                RemoveTrackedEnemy(id);
            }
            missingIdsScratch.Clear();
        }

        private void RemoveTrackedEnemy(uint id)
        {
            remoteVisuals.Remove(id); nextVisualCapture.Remove(id); invalidVisualWarnings.Remove(id);
            enemiesById.Remove(id);
            stableKeyByEnemyId.Remove(id);
            enemyTypeById.Remove(id); archetypeByEnemyId.Remove(id);
            latestRemoteStates.Remove(id);
            latestFrameByEnemy.Remove(id);
            appliedHealthFrameByEnemy.Remove(id);
            appliedAnimationFrameByEnemy.Remove(id);
            latestDamageFrameByEnemy.Remove(id);
            appliedDamageFrameByEnemy.Remove(id);
            latestDamageStates.Remove(id);
            pendingImpacts.Remove(id);
            unresolvedAgeByEnemy.Remove(id);
            nextReplicaAttempt.Remove(id);
            absentSinceByEnemy.Remove(id);
            trackedKeysScratch.Clear();
            foreach (var pair in idsByEnemy)
                if (pair.Value == id) trackedKeysScratch.Add(pair.Key);
            for (var i = 0; i < trackedKeysScratch.Count; i++) { RemoveVisualBinding(trackedKeysScratch[i]); animatorBindings.Remove(trackedKeysScratch[i]); replicas.Remove(trackedKeysScratch[i]); idsByEnemy.Remove(trackedKeysScratch[i]); }
            trackedKeysScratch.Clear();
        }

        private void TrackEnemy(EnemyIdentifier enemy, uint id)
        {
            if (enemy == null || id == 0) return;
            idsByEnemy[enemy] = id;
            enemiesById[id] = enemy;
            var stableKey = EnemyIdentityKey.For(enemy.transform);
            if (stableKey != 0) stableKeyByEnemyId[id] = stableKey;
            enemyTypeById[id] = enemy.enemyType;
        }

        private static void WriteState(BinaryWriter writer, EnemyWireState state)
        {
            writer.Write(state.NetworkId);
            writer.Write(state.StableKey);
            writer.Write((int)state.Type);
            writer.Write(state.ArchetypeKey);
            writer.Write(state.Position.x); writer.Write(state.Position.y); writer.Write(state.Position.z);
            writer.Write(state.Rotation.x); writer.Write(state.Rotation.y); writer.Write(state.Rotation.z); writer.Write(state.Rotation.w);
            writer.Write(Finite(state.Health) ? Mathf.Clamp(state.Health, 0f, 100000f) : 0f);
            writer.Write(state.Dead);
            writer.Write((byte)((state.HasKinematics ? 1 : 0) | (state.HasAnimation ? 2 : 0) | (state.Active ? 4 : 0)));
            var velocity = ValidVector(state.Velocity) && state.Velocity.sqrMagnitude <= 100000000f ? state.Velocity : Vector3.zero;
            writer.Write(velocity.x); writer.Write(velocity.y); writer.Write(velocity.z);
            writer.Write(state.AnimationStateHash);
            writer.Write(Finite(state.AnimationNormalizedTime) && state.AnimationNormalizedTime >= 0f && state.AnimationNormalizedTime < 1f ? state.AnimationNormalizedTime : 0f);
            EnemyAnimatorParameterCodec.Write(writer, state.AnimationParameters);
            writer.Write(state.AnimationSpeed);
            EnemyPresentationCodec.WriteAnimation(writer, state.AnimationLayers);
            EnemyPresentationCodec.WriteBossPoses(writer, state.BossPoses);
        }

        private static EnemyWireState ReadState(BinaryReader reader, uint frame)
        {
            var id = reader.ReadUInt32();
            var stableKey = reader.ReadUInt32();
            var type = (EnemyType)reader.ReadInt32();
            var archetypeKey = reader.ReadUInt32();
            var position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var health = reader.ReadSingle();
            var dead = reader.ReadBoolean();
            var flags = reader.ReadByte();
            var velocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var animationHash = reader.ReadInt32();
            var animationTime = reader.ReadSingle();
            var animationParameters = EnemyAnimatorParameterCodec.Read(reader);
            var animationSpeed = reader.ReadSingle();
            var animationLayers = EnemyPresentationCodec.ReadAnimation(reader);
            var bossPoses = EnemyPresentationCodec.ReadBossPoses(reader);
            var rotationMagnitude = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
            if (id == 0 || !Enum.IsDefined(typeof(EnemyType), type) ||
                !Finite(position.x) || !Finite(position.y) || !Finite(position.z) || position.sqrMagnitude > 100000f * 100000f ||
                !Finite(rotation.x) || !Finite(rotation.y) || !Finite(rotation.z) || !Finite(rotation.w) || rotationMagnitude < 0.01f || rotationMagnitude > 4f ||
                !Finite(health) || health < 0 || health > 100000f || (flags & ~7) != 0 ||
                !Finite(velocity.x) || !Finite(velocity.y) || !Finite(velocity.z) || velocity.sqrMagnitude > 100000000f ||
                !Finite(animationTime) || animationTime < 0f || animationTime >= 1f ||
                !Finite(animationSpeed) || animationSpeed < 0f || animationSpeed > 16f)
                throw new InvalidDataException("Invalid enemy snapshot values.");
            return new EnemyWireState { NetworkId = id, StableKey = stableKey, Type = type, ArchetypeKey = archetypeKey, Position = position, Rotation = rotation, Health = health, Dead = dead, Active = (flags & 4) != 0, Velocity = velocity, AnimationStateHash = animationHash, AnimationNormalizedTime = animationTime, AnimationSpeed = animationSpeed, AnimationParameters = animationParameters, AnimationLayers = animationLayers, BossPoses = bossPoses, HasKinematics = (flags & 1) != 0, HasAnimation = (flags & 2) != 0, Frame = frame };
        }

        private static bool IsNewer(uint candidate, uint previous)
        {
            return unchecked((int)(candidate - previous)) > 0;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        private static bool ValidVector(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z);
        }
        private static bool ValidRotation(Quaternion value)
        {
            if (!Finite(value.x) || !Finite(value.y) || !Finite(value.z) || !Finite(value.w)) return false;
            var magnitude = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
            return Finite(magnitude) && magnitude >= 0.01f && magnitude <= 4f;
        }
    }
}

