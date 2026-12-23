using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class EnemyExplosionEvent
    {
        public uint Sequence;
        public Vector3 Position;
        public float Radius;
        public int Damage;
        public int PlayerDamageOverride;
        public float PushForceMultiplier;
        public bool UltraBooster;
        public bool Boosted;
        public bool IsFup;
        public string PrefabName;
        // Local only: this player has already been thrown by it.
        internal bool Launched;
    }

    internal static class EnemyExplosionCodec
    {
        // "<root prefab>|<child path>" (RemoteExplosionIdentityPolicy).
        internal const int MaximumPrefabNameBytes = 112;

        public static byte[] Encode(EnemyExplosionEvent value)
        {
            Validate(value);
            var prefabName = Encoding.UTF8.GetBytes(value.PrefabName ?? string.Empty);
            if (prefabName.Length > MaximumPrefabNameBytes) throw new InvalidDataException("Enemy explosion prefab name is too long.");
            using (var stream = new MemoryStream(36 + prefabName.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(value.Sequence);
                writer.Write(value.Position.x); writer.Write(value.Position.y); writer.Write(value.Position.z);
                writer.Write(value.Radius);
                writer.Write(value.Damage);
                writer.Write(value.PlayerDamageOverride);
                writer.Write(value.PushForceMultiplier);
                writer.Write(value.UltraBooster);
                writer.Write(value.Boosted);
                writer.Write(value.IsFup);
                writer.Write((byte)prefabName.Length);
                writer.Write(prefabName);
                return stream.ToArray();
            }
        }

        public static EnemyExplosionEvent Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 36) throw new InvalidDataException("Invalid enemy explosion payload length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var result = new EnemyExplosionEvent
                {
                    Sequence = reader.ReadUInt32(),
                    Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Radius = reader.ReadSingle(),
                    Damage = reader.ReadInt32(),
                    PlayerDamageOverride = reader.ReadInt32(),
                    PushForceMultiplier = reader.ReadSingle(),
                    UltraBooster = reader.ReadBoolean(),
                    Boosted = reader.ReadBoolean(),
                    IsFup = reader.ReadBoolean()
                };
                var nameLength = reader.ReadByte();
                if (nameLength > MaximumPrefabNameBytes || stream.Length - stream.Position != nameLength)
                    throw new InvalidDataException("Invalid enemy explosion prefab name length.");
                var nameBytes = reader.ReadBytes(nameLength);
                try { result.PrefabName = new UTF8Encoding(false, true).GetString(nameBytes); }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid enemy explosion prefab name encoding.", ex); }
                Validate(result);
                return result;
            }
        }

        private static void Validate(EnemyExplosionEvent value)
        {
            if (value == null || value.Sequence == 0 ||
                !Finite(value.Position.x) || !Finite(value.Position.y) || !Finite(value.Position.z) ||
                value.Position.sqrMagnitude > 100000f * 100000f || !Finite(value.Radius) ||
                value.Radius <= 0f || value.Radius > 200f || value.Damage < 0 || value.Damage > 10000 ||
                value.PlayerDamageOverride < -1 || value.PlayerDamageOverride > 10000 ||
                !Finite(value.PushForceMultiplier) || value.PushForceMultiplier < 0f || value.PushForceMultiplier > 100f)
                throw new InvalidDataException("Invalid enemy explosion values.");
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    public sealed class EnemyExplosionSync
    {
        private uint nextSequence;
        private uint lastReceivedSequence;
        private readonly Dictionary<string, GameObject> prefabCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> rootPrefabCache = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> missingPrefabs = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly List<GameObject> visuals = new List<GameObject>();
        private sealed class PendingVisual { internal EnemyExplosionEvent State; internal float Received; }
        private readonly Queue<PendingVisual> pendingVisuals = new Queue<PendingVisual>();
        private float nextPrefabDiscovery;
        private float nextVisualWarning;

        // Host: one visual event per instantiated explosion root. Every child
        // Explosion runs its own Start (and used to send its own event); the
        // first Start of a burst creates the entry and siblings started in the
        // same frame refine it before the next plugin Update publishes it.
        private sealed class PendingRoot { internal EnemyExplosionEvent Event; internal float Created; }
        private readonly Dictionary<int, PendingRoot> pendingRoots = new Dictionary<int, PendingRoot>();
        private readonly List<int> flushScratch = new List<int>(8);
        private struct PublishedRoot { internal float Until; internal uint Sequence; }
        private readonly Dictionary<int, PublishedRoot> publishedRoots = new Dictionary<int, PublishedRoot>();
        // A guest is hit when the growing sphere reaches them, like the host's own
        // player, so they can still dash away from the edge of a large blast.
        private sealed class LiveExplosion
        {
            internal Explosion Source;
            internal Vector3 Origin;
            internal int Root;
            internal float Radius;
            internal int Damage, DamageOverride;
            internal bool UltraBooster;
            internal readonly HashSet<uint> Players = new HashSet<uint>();
        }
        private readonly List<LiveExplosion> liveExplosions = new List<LiveExplosion>(8);
        private readonly List<int> expiredRootsScratch = new List<int>(8);
        private float nextRootPrune;

        // Client: recent native local enemy explosions and recent host visuals,
        // used to keep a single copy of one burst (see IsSameBurst).
        private sealed class RecentBurst { internal string Root; internal Vector3 Position; internal float Time; internal GameObject Object; internal int RootId; }
        private static readonly List<RecentBurst> recentLocal = new List<RecentBurst>(16);
        private static readonly List<RecentBurst> recentRemote = new List<RecentBurst>(16);
        private const int MaximumRecentBursts = 32;

        public void Reset()
        {
            nextSequence = 0;
            lastReceivedSequence = 0;
            foreach (var visual in visuals) if (visual != null) UnityEngine.Object.Destroy(visual);
            visuals.Clear(); pendingVisuals.Clear(); prefabCache.Clear(); rootPrefabCache.Clear(); missingPrefabs.Clear(); nextPrefabDiscovery = nextVisualWarning = 0;
            pendingRoots.Clear(); publishedRoots.Clear(); liveExplosions.Clear(); Array.Clear(recentEvents, 0, recentEvents.Length); recentEventCursor = 0; nextRootPrune = 0;
            recentLocal.Clear(); recentRemote.Clear();
        }

        // The instantiated prefab root of a native explosion: the nearest
        // ancestor (or self) created by Instantiate. Scene-authored copies fall
        // back to an ExplosionController parent or to the component itself.
        internal static Transform ExplosionRoot(Transform explosion)
        {
            if (explosion == null) return null;
            int depth = 0;
            for (var current = explosion; current != null && depth < 6; current = current.parent, depth++)
                if (current.name.EndsWith("(Clone)", StringComparison.Ordinal)) return current;
            var parent = explosion.parent;
            if (parent != null && parent.GetComponent<ExplosionController>() != null) return parent;
            return explosion;
        }

        private static string RelativePath(Transform root, Transform child)
        {
            if (root == child) return string.Empty;
            var path = child.name;
            for (var current = child.parent; current != null && current != root; current = current.parent) path = current.name + "/" + path;
            return path;
        }

        internal static string WireName(Explosion explosion)
        {
            var root = ExplosionRoot(explosion.transform);
            // Only an explosion prefab root (ExplosionController or its own
            // Explosion) may be instantiated whole on clients; an explosion
            // nested in another clone keeps the legacy sphere identity.
            if (root != explosion.transform && root.GetComponent<ExplosionController>() == null && root.GetComponent<Explosion>() == null)
                return FitIdentifier(NormalizePrefabName(explosion.gameObject.name), EnemyExplosionCodec.MaximumPrefabNameBytes);
            var key = RemoteExplosionIdentityPolicy.Key(NormalizePrefabName(root.name), RelativePath(root, explosion.transform), EnemyExplosionCodec.MaximumPrefabNameBytes);
            // Unrepresentable hierarchy: keep the legacy child-name identity.
            return key ?? FitIdentifier(NormalizePrefabName(explosion.gameObject.name), EnemyExplosionCodec.MaximumPrefabNameBytes);
        }

        public void Broadcast(NetworkService network, Explosion explosion)
        {
            if (network == null || !network.IsConnected || !network.IsHost || explosion == null ||
                network.Players.Count <= 1 || !explosion.enemy || explosion.harmless || explosion.maxSize <= 0f) return;
            var root = ExplosionRoot(explosion.transform);
            int rootId = root.GetInstanceID();
            if (explosion.damage > 0 && explosion.canHit != AffectedSubjects.EnemiesOnly)
                liveExplosions.Add(new LiveExplosion { Source = explosion, Root = rootId, Damage = explosion.damage, DamageOverride = explosion.playerDamageOverride, UltraBooster = explosion.ultrabooster });
            // A sibling activated later by ExplosionController belongs to the
            // burst already presented on clients.
            if (publishedRoots.ContainsKey(rootId)) return;
            if (!pendingRoots.TryGetValue(rootId, out var pending))
            {
                pendingRoots[rootId] = pending = new PendingRoot { Created = Time.unscaledTime, Event = new EnemyExplosionEvent() };
                pending.Event.Radius = 0f; pending.Event.PlayerDamageOverride = -1;
            }
            var state = pending.Event;
            // The largest sphere of the burst is the reference for position,
            // launch radius and the client's prefab scale.
            if (explosion.maxSize > state.Radius)
            {
                state.Position = explosion.transform.position;
                state.Radius = Mathf.Min(200f, explosion.maxSize);
                state.PrefabName = WireName(explosion);
            }
            state.Damage = Math.Max(state.Damage, Mathf.Clamp(explosion.damage, 0, 10000));
            state.PlayerDamageOverride = Math.Max(state.PlayerDamageOverride, explosion.playerDamageOverride);
            state.PushForceMultiplier = Mathf.Max(state.PushForceMultiplier, Mathf.Clamp(explosion.pushForceMultiplier, 0f, 100f));
            state.UltraBooster |= explosion.ultrabooster;
            state.Boosted |= explosion.boosted;
            state.IsFup |= explosion.isFup;
        }

        private void FlushHost(NetworkService network)
        {
            float now = Time.unscaledTime;
            if (now >= nextRootPrune)
            {
                nextRootPrune = now + 1f;
                expiredRootsScratch.Clear();
                foreach (var pair in publishedRoots) if (now >= pair.Value.Until) expiredRootsScratch.Add(pair.Key);
                foreach (var id in expiredRootsScratch) publishedRoots.Remove(id);
            }
            if (pendingRoots.Count == 0) return;
            flushScratch.Clear(); flushScratch.AddRange(pendingRoots.Keys);
            foreach (var rootId in flushScratch)
            {
                var pending = pendingRoots[rootId]; pendingRoots.Remove(rootId);
                publishedRoots[rootId] = new PublishedRoot { Until = now + 3f };
                if (network == null || !network.IsConnected || !network.IsHost || network.Players.Count <= 1 || now - pending.Created > .5f) continue;
                unchecked { nextSequence++; }
                if (nextSequence == 0) nextSequence = 1;
                pending.Event.Sequence = nextSequence;
                try
                {
                    network.BroadcastReliable(MessageType.EnemyExplosion, EnemyExplosionCodec.Encode(pending.Event));
                    publishedRoots[rootId] = new PublishedRoot { Until = now + 3f, Sequence = nextSequence };
                }
                catch (InvalidDataException) { }
            }
            flushScratch.Clear();
        }

        // Contacts belong to the physics steps in which the sphere grows. Native
        // code switches it off in the very step that takes it past its limit.
        internal void FixedUpdate(NetworkService network)
        {
            if (liveExplosions.Count == 0) return;
            if (network == null || !network.IsConnected || !network.IsHost || network.Players.Count <= 1) { liveExplosions.Clear(); return; }
            for (int i = liveExplosions.Count - 1; i >= 0; i--)
            {
                var live = liveExplosions[i];
                var source = live.Source;
                if (source == null || source.harmless || source.fading || !source.isActiveAndEnabled || source.scol == null) { liveExplosions.RemoveAt(i); continue; }
                live.Origin = source.transform.position;
                live.Damage = source.damage;
                live.Radius = source.transform.lossyScale.x * source.scol.radius;
                HitGuests(network, live);
            }
        }

        private void HitGuests(NetworkService network, LiveExplosion live)
        {
            foreach (var player in network.Players.Values)
            {
                if (player == null || live.Players.Contains(player.PlayerId) || !GuestCombat.CanBeHit(network, player, .25f)) continue;
                var body = PlayerCapsule.Of(player);
                if (body.Distance(live.Origin) > live.Radius) continue;
                var offset = body.Center - live.Origin;
                float distance = offset.magnitude;
                if (distance > .05f && Physics.Raycast(live.Origin, offset / distance, distance,
                    LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)) continue;
                int damage = RemoteExplosionIdentityPolicy.PlayerDamage(live.Damage, distance, live.UltraBooster, live.DamageOverride);
                if (damage <= 0) continue;
                // The very first step can already reach somebody: they need to know
                // the blast before the hit that throws them.
                FlushHost(network);
                publishedRoots.TryGetValue(live.Root, out var published);
                if (GuestCombat.Hit(network, player, damage, PlayerVitalsCause.EnemyBlast, published.Sequence)) live.Players.Add(player.PlayerId);
            }
        }

        public void Receive(NetworkService network, byte[] payload)
        {
            if (network == null || !network.IsConnected || network.IsHost) return;
            var explosion = EnemyExplosionCodec.Decode(payload);
            if (lastReceivedSequence != 0 && !IsNewer(explosion.Sequence, lastReceivedSequence)) return;
            lastReceivedSequence = explosion.Sequence;
            recentEvents[recentEventCursor++ % recentEvents.Length] = explosion;
            // A transient burst received while loading belongs to the host's
            // current fight, not to the old local map or a future READY screen.
            if (!network.SceneSnapshotSyncReady || Levels.SceneLoadPatch.BlocksSharedWorldSimulation) return;
            // Damage/launch below remain immediate. Unity instantiation belongs
            // to the bounded presentation pass, not the network receive pump.
            if (pendingVisuals.Count < 256)
            {
                // The push waits for the replica's sphere to reach this player.
                pendingVisuals.Enqueue(new PendingVisual { State = explosion, Received = Time.unscaledTime });
                return;
            }
            Launch(explosion);
        }

        // The host has just resolved a blast against this player. Native code
        // throws the body first and hurts it afterwards; the hurt puts it on a
        // layer the replica's sphere would never touch.
        // The host names the blast it decided on: with several at once, the nearest
        // one here may be the one a wall kept away from this player.
        internal void LaunchForHit(uint blast)
        {
            if (blast == 0) return;
            foreach (var state in recentEvents)
                if (state != null && state.Sequence == blast) { Launch(state, confirmed: true); return; }
        }
        private readonly EnemyExplosionEvent[] recentEvents = new EnemyExplosionEvent[64];
        private int recentEventCursor;

        // The movement half of Explosion.Collide for this machine's player. Health
        // is committed by the host and never touched here.
        internal static void Launch(EnemyExplosionEvent explosion, bool confirmed = false)
        {
            if (explosion.Launched) return;
            MonoSingleton<NewMovement>.TryGetInstance(out var player);
            // Dash frames and post-hit immunity put the body on a layer that
            // explosions do not touch at all.
            if (player == null || player.dead || (!confirmed && player.gameObject.layer == 15)) return;
            var collider = player.playerCollider;
            var playerPoint = collider != null ? collider.ClosestPoint(explosion.Position) : player.transform.position + Vector3.up;
            var offset = playerPoint - explosion.Position;
            var distance = offset.magnitude;
            if (!confirmed && (distance > explosion.Radius || (distance > 0.05f && Physics.Raycast(explosion.Position, offset / distance, distance,
                LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)))) return;
            explosion.Launched = true;

            if (!player.exploded && player.explosionLaunchResistance <= 0f &&
                (player.safeExplosionLaunchCooldown <= 0f || explosion.Damage > 0))
            {
                var launchOrigin = new Vector3(offset.x, 0f, offset.z).sqrMagnitude < 0.0625f ? playerPoint : explosion.Position;
                if (explosion.Boosted)
                    player.LaunchFromPointAtSpeed(launchOrigin, Mathf.Max(60f, player.rb != null ? player.rb.velocity.magnitude : 0f) * explosion.PushForceMultiplier);
                else if (explosion.IsFup)
                    player.LaunchFromPointAtSpeed(launchOrigin, 60f * explosion.PushForceMultiplier);
                else
                {
                    player.LaunchFromPoint(launchOrigin, 200f * explosion.PushForceMultiplier, explosion.Radius);
                    if (explosion.UltraBooster && distance < 12f)
                        player.LaunchFromPoint(launchOrigin, 200f * explosion.PushForceMultiplier, explosion.Radius);
                }
                // GetHurt(explosion: true): no second push from the same burst.
                if (explosion.Damage > 0) player.exploded = true;
                else player.safeExplosionLaunchCooldown = .5f;
            }
        }

        private static bool IsNewer(uint candidate, uint previous)
        {
            return unchecked((int)(candidate - previous)) > 0;
        }

        public void Update(NetworkService network)
        {
            if (network != null && network.IsConnected && network.IsHost) { FlushHost(network); pendingVisuals.Clear(); return; }
            if (pendingRoots.Count != 0) pendingRoots.Clear();
            if (liveExplosions.Count != 0) liveExplosions.Clear();
            if (network == null || !network.IsConnected || network.IsHost || !network.SceneSnapshotSyncReady || Levels.SceneLoadPatch.BlocksSharedWorldSimulation)
            { pendingVisuals.Clear(); return; }
            int count = Mathf.Min(16, pendingVisuals.Count);
            var work=Core.FrameWorkBudget.Start(2,1);
            int attempts=0;
            while (count-- > 0)
            {
                if(!work.Allows(attempts))break;
                attempts++;
                var pending = pendingVisuals.Dequeue();
                if (Time.unscaledTime - pending.Received > 1.5f) continue;
                // Without a replica sphere (native local copy, missing prefab) there
                // is nothing to wait for.
                if (!SpawnVisual(pending.State)) Launch(pending.State);
            }
        }

        // Client-side native Explosion.Start of an enemy burst (harmless here:
        // EnemyExplosionPatch already removed its damage). If the host's copy
        // of the same burst is already on screen, the local one is a duplicate.
        internal static void NoteLocalExplosion(Explosion explosion)
        {
            if (explosion == null || !explosion.enemy) return;
            var root = ExplosionRoot(explosion.transform);
            int rootId = root.GetInstanceID();
            float now = Time.unscaledTime;
            foreach (var entry in recentLocal) if (entry.RootId == rootId && entry.Object != null) return;
            var rootName = NormalizePrefabName(root.name);
            var position = explosion.transform.position;
            foreach (var remote in recentRemote)
            {
                if (remote.Object == null || !RemoteExplosionIdentityPolicy.IsSameBurst(rootName, position.x, position.y, position.z, now,
                    remote.Root, remote.Position.x, remote.Position.y, remote.Position.z, remote.Time)) continue;
                UnityEngine.Object.Destroy(root.gameObject);
                return;
            }
            Remember(recentLocal, new RecentBurst { Root = rootName, Position = position, Time = now, Object = root.gameObject, RootId = rootId });
        }

        private static void Remember(List<RecentBurst> list, RecentBurst entry)
        {
            float now = Time.unscaledTime;
            list.RemoveAll(item => item.Object == null || now - item.Time > 2f);
            if (list.Count >= MaximumRecentBursts) list.RemoveAt(0);
            list.Add(entry);
        }

        private void DiscoverPrefabs()
        {
            // FindObjectsOfTypeAll walks every loaded asset. Keep earlier misses
            // (they were already checked) and rescan at most every 5 s, instead of
            // clearing the miss list and rescanning each second per unknown name.
            nextPrefabDiscovery = Time.unscaledTime + 5f;
            foreach (var candidate in ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<Explosion>(true))
            {
                if (candidate == null || candidate.gameObject.scene.IsValid()) continue;
                var assetRoot = candidate.transform.root;
                var rootKey = NormalizePrefabName(assetRoot.name);
                if (!rootPrefabCache.TryGetValue(rootKey, out var cachedRoot) || cachedRoot == null) rootPrefabCache[rootKey] = assetRoot.gameObject;
                if (candidate.GetComponent<MeshRenderer>() == null || candidate.GetComponent<SphereCollider>() == null) continue;
                var key = FitIdentifier(NormalizePrefabName(candidate.gameObject.name), EnemyExplosionCodec.MaximumPrefabNameBytes);
                if (!prefabCache.TryGetValue(key, out var cached) || cached == null) prefabCache[key] = candidate.gameObject;
            }
        }

        // True when a replica sphere now owns this burst (and its push).
        private bool SpawnVisual(EnemyExplosionEvent state)
        {
            if (string.IsNullOrEmpty(state.PrefabName)) return false;
            if (missingPrefabs.TryGetValue(state.PrefabName, out var retryAt) && Time.unscaledTime < retryAt) return false;
            bool rooted = RemoteExplosionIdentityPolicy.TrySplit(state.PrefabName, out var rootName, out var childPath);
            var cache = rooted ? rootPrefabCache : prefabCache; var lookup = rooted ? rootName : state.PrefabName;
            if ((!cache.TryGetValue(lookup, out var prefab) || prefab == null) && Time.unscaledTime >= nextPrefabDiscovery)
            {
                DiscoverPrefabs();
                cache.TryGetValue(lookup, out prefab);
            }
            var reference = prefab == null ? null : rooted ? (childPath.Length == 0 ? prefab.transform : prefab.transform.Find(childPath)) : prefab.transform;
            var authored = reference != null ? reference.GetComponent<Explosion>() : null;
            if (prefab == null || authored == null)
            {
                // A name absent after a full scan is not a loading race: drop the
                // event and do not ask again for 30 s.
                if (missingPrefabs.Count < 1024) missingPrefabs[state.PrefabName] = Time.unscaledTime + 30f;
                return false;
            }
            if (rooted)
            {
                float now = Time.unscaledTime;
                foreach (var local in recentLocal)
                    if (local.Object != null && RemoteExplosionIdentityPolicy.IsSameBurst(rootName, state.Position.x, state.Position.y, state.Position.z, now,
                        local.Root, local.Position.x, local.Position.y, local.Position.z, local.Time)) return false;
            }
            var guard = new GameObject("Bloodlink inactive explosion preparation"); guard.SetActive(false);
            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(prefab, state.Position, prefab.transform.rotation, guard.transform);
                instance.name = "Bloodlink Enemy Explosion " + state.Sequence;
                var anchor = rooted && childPath.Length != 0 ? instance.transform.Find(childPath) : instance.transform;
                if (anchor == null) anchor = instance.transform;
                // The event carries the reference sphere's world position.
                instance.transform.position += state.Position - anchor.position;
                var effects = instance.GetComponentsInChildren<Explosion>(true);
                float multiplier = RemoteExplosionLifetimePolicy.ExpansionMultiplier(state.Radius, authored.maxSize, Explosion.globalSizeMulti);
                foreach (var effect in effects)
                {
                    effect.harmless = true; effect.enemy = false; effect.damage = 0; effect.playerDamageOverride = 0;
                    // The event proves that this sphere ran Start on the host.
                    // A disabled prefab component otherwise leaves only its
                    // static mesh/light alive on the remote copy.
                    if (effect.transform == anchor) effect.enabled = true;
                    // The event is emitted after native Start has multiplied by
                    // globalSizeMulti. The new instance has not run Start yet.
                    effect.maxSize *= multiplier;
                }
                foreach (var activation in instance.GetComponentsInChildren<ObjectActivator>(true))
                {
                    activation.onAwake = false; activation.dontActivateOnEnable = true; activation.reactivateOnEnable = false;
                    activation.activateOnDisable = false; activation.enabled = false; activation.CancelInvoke();
                }
                // Host world audio is replicated separately (WorldAudioSync):
                // a local RandomPitch would start a second, muted-source play.
                foreach (var pitch in instance.GetComponentsInChildren<RandomPitch>(true)) pitch.enabled = false;
                foreach (var audio in instance.GetComponentsInChildren<AudioSource>(true))
                    if (!audio.loop) { audio.playOnAwake = false; audio.enabled = false; }
                // Gasoline ignition is world state owned by the host.
                foreach (var controller in instance.GetComponentsInChildren<ExplosionController>(true)) controller.tryIgniteGasoline = false;
                // A whole root is presentation only: anything beyond the native
                // explosion/visual scripts stays inert on the client copy.
                foreach (var behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(behaviour is Explosion || behaviour is ExplosionController || behaviour is RemoveOnTime || behaviour is ScrollingTexture ||
                        // Without these a flash card stays full size and edge-on.
                        behaviour is ScaleNFade || behaviour is SpriteController || behaviour is AlwaysLookAtCamera || behaviour is AnimatedTexture ||
                        behaviour is ULTRAKILL.Portal.PortalAwareRenderer || behaviour is ULTRAKILL.Portal.PortalAwareRendererIgnore ||
                        behaviour is ULTRAKILL.Portal.PortalAwareParticleSystem || behaviour is PortalAwareLight || behaviour is DestroyOnCheckpointRestart))
                    { behaviour.CancelInvoke(); behaviour.enabled = false; }
                foreach (var body in instance.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
                foreach (var collider in instance.GetComponentsInChildren<Collider>(true))
                    if (collider.GetComponent<Explosion>() == null) collider.enabled = false;
                var lifetime = instance.AddComponent<RemoteEnemyExplosionLifetime>(); lifetime.Prepare(effects, state.Radius);
                lifetime.LaunchOnContact(state, anchor.GetComponent<Explosion>());
                instance.transform.SetParent(null, true); instance.SetActive(true);
                visuals.RemoveAll(visual => visual == null); visuals.Add(instance);
                if (rooted) Remember(recentRemote, new RecentBurst { Root = rootName, Position = state.Position, Time = Time.unscaledTime, Object = instance, RootId = instance.GetInstanceID() });
                return true;
            }
            catch (Exception error)
            {
                if (instance != null) UnityEngine.Object.Destroy(instance);
                // Do not retry a malformed effect every frame and turn a
                // presentation fault into a stream of exceptions and stalls.
                missingPrefabs[state.PrefabName] = Time.unscaledTime + 5f;
                if (Time.unscaledTime >= nextVisualWarning)
                {
                    nextVisualWarning = Time.unscaledTime + 5f;
                    Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Enemy explosion presentation failed for '" + state.PrefabName + "': " + error.Message);
                }
                return false;
            }
            finally { UnityEngine.Object.Destroy(guard); }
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
    }

    // Records native client-side enemy explosions so a host copy of the same
    // burst is not presented a second time (one light per sphere, not two).
    [HarmonyLib.HarmonyPatch(typeof(Explosion), "Start")]
    internal static class LocalEnemyExplosionDuplicatePatch
    {
        private static void Postfix(Explosion __instance)
        {
            var plugin = Core.BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost || __instance == null) return;
            if (__instance.GetComponentInParent<RemoteEnemyExplosionLifetime>(true) != null ||
                __instance.GetComponentInParent<Players.RemoteWeaponEffectMarker>(true) != null) return;
            EnemyExplosionSync.NoteLocalExplosion(__instance);
        }
    }
}
