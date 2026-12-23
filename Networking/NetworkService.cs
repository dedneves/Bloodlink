using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    [Serializable]
    public sealed class PlayerSnapshot
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public uint PlayerId;
        public string PlayerName;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Quaternion ViewRotation = Quaternion.identity;
        public Vector3 Velocity;
        public byte MovementFlags;
        public byte WeaponSlot;
        public byte WeaponVariation;
        public bool WeaponAlternate;
        public string WeaponName;
        public ulong WeaponInventoryMask;
        public ushort Health = 100;
        public uint Tick = 1;
        public uint PrimaryColor = PlayerAppearanceColor.DefaultPrimary;
        public uint SecondaryColor = PlayerAppearanceColor.DefaultSecondary;
        public uint LightColor = PlayerAppearanceColor.DefaultLight;
        public byte GlowIntensity = PlayerAppearanceColor.DefaultGlow;
        public int AnimatorStateHash;
        public float AnimatorNormalizedTime;

        internal byte[] Encode()
        {
            var nameBytes = EncodeBoundedUtf8(PlayerName ?? "Player", 48);
            using (var stream = new MemoryStream(64 + nameBytes.Length))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(PlayerId);
                writer.Write((byte)nameBytes.Length);
                writer.Write(nameBytes);
                WriteVector(writer, Position);
                writer.Write(Rotation.x); writer.Write(Rotation.y); writer.Write(Rotation.z); writer.Write(Rotation.w);
                writer.Write(ViewRotation.x); writer.Write(ViewRotation.y); writer.Write(ViewRotation.z); writer.Write(ViewRotation.w);
                WriteVector(writer, Velocity);
                writer.Write(MovementFlags);
                writer.Write(WeaponSlot);
                writer.Write(WeaponVariation);
                writer.Write(Health);
                writer.Write(Tick);
                var weaponNameBytes = EncodeBoundedUtf8(WeaponName ?? string.Empty, 48);
                writer.Write((byte)weaponNameBytes.Length);
                writer.Write(weaponNameBytes);
                writer.Write(WeaponInventoryMask);
                writer.Write(PrimaryColor);
                writer.Write(SecondaryColor);
                writer.Write(LightColor);
                writer.Write(GlowIntensity);
                writer.Write(AnimatorStateHash);
                writer.Write(AnimatorNormalizedTime);
                writer.Write(WeaponAlternate);
                return stream.ToArray();
            }
        }

        internal PlayerSnapshot Clone()
        {
            return new PlayerSnapshot
            {
                PlayerId = PlayerId,
                PlayerName = PlayerName,
                Position = Position,
                Rotation = Rotation,
                ViewRotation = ViewRotation,
                Velocity = Velocity,
                MovementFlags = MovementFlags,
                WeaponSlot = WeaponSlot,
                WeaponVariation = WeaponVariation,
                WeaponAlternate = WeaponAlternate,
                WeaponName = WeaponName,
                WeaponInventoryMask = WeaponInventoryMask,
                Health = Health,
                Tick = Tick,
                PrimaryColor = PrimaryColor,
                SecondaryColor = SecondaryColor,
                LightColor = LightColor,
                GlowIntensity = GlowIntensity,
                AnimatorStateHash = AnimatorStateHash,
                AnimatorNormalizedTime = AnimatorNormalizedTime
            };
        }

        internal static PlayerSnapshot Decode(byte[] payload)
        {
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var id = reader.ReadUInt32();
                var nameLength = reader.ReadByte();
                if (nameLength > 48 || stream.Length - stream.Position < nameLength + 12 + 16 + 16 + 12 + 3 + 1 + 2 + 8 + 4 + 21)
                    throw new InvalidDataException("Invalid player snapshot length.");
                string name;
                try { name = StrictUtf8.GetString(reader.ReadBytes(nameLength)); }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("Player snapshot contains invalid UTF-8 player name.", ex); }
                var position = ReadVector(reader);
                var rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var viewRotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                var velocity = ReadVector(reader);
                var movementFlags = reader.ReadByte();
                var weaponSlot = reader.ReadByte();
                var weaponVariation = reader.ReadByte();
                var health = reader.ReadUInt16();
                var tick = reader.ReadUInt32();
                var weaponNameLength = reader.ReadByte();
                if (weaponNameLength > 48 || stream.Length - stream.Position < weaponNameLength + 8 + 13)
                    throw new InvalidDataException("Invalid player weapon inventory length.");
                string weaponName;
                try { weaponName = StrictUtf8.GetString(reader.ReadBytes(weaponNameLength)); }
                catch (DecoderFallbackException ex) { throw new InvalidDataException("Player snapshot contains invalid UTF-8 weapon name.", ex); }
                var weaponInventoryMask = reader.ReadUInt64();
                if (!WeaponInventoryPolicy.IsValidMask(weaponInventoryMask))
                    throw new InvalidDataException("Player snapshot contains weapon inventory bits outside its slot layout.");
                var primaryColor = reader.ReadUInt32();
                var secondaryColor = reader.ReadUInt32();
                var lightColor = reader.ReadUInt32();
                var glowIntensity = reader.ReadByte();
                var animatorStateHash = reader.ReadInt32();
                var animatorNormalizedTime = reader.ReadSingle();
                var weaponAlternate = reader.ReadBoolean();
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing bytes in player snapshot.");
                if (id == 0 || tick == 0 || (movementFlags & ~PlayerMovementFlags.All) != 0 ||
                    !IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z) ||
                    !IsFinite(velocity.x) || !IsFinite(velocity.y) || !IsFinite(velocity.z) ||
                    !IsFinite(rotation.x) || !IsFinite(rotation.y) || !IsFinite(rotation.z) || !IsFinite(rotation.w) ||
                    !IsFinite(viewRotation.x) || !IsFinite(viewRotation.y) || !IsFinite(viewRotation.z) || !IsFinite(viewRotation.w) ||
                    position.sqrMagnitude > 100000f * 100000f || velocity.sqrMagnitude > 10000f * 10000f ||
                    rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w < 0.01f ||
                    rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w > 4f || health > 200 ||
                    primaryColor > 0xFFFFFF || secondaryColor > 0xFFFFFF || lightColor > 0xFFFFFF)
                    throw new InvalidDataException("Player snapshot contains invalid state values (tick=" + tick +
                        ", flags=" + movementFlags + ", health=" + health + ", position=" + position +
                        ", velocity=" + velocity + ", rotation=" + rotation + ", view=" + viewRotation +
                        ", inventory=0x" + weaponInventoryMask.ToString("X") + ", colors=" + primaryColor + "/" +
                        secondaryColor + "/" + lightColor + ").");
                var viewMagnitude = viewRotation.x * viewRotation.x + viewRotation.y * viewRotation.y + viewRotation.z * viewRotation.z + viewRotation.w * viewRotation.w;
                if (viewMagnitude < 0.01f || viewMagnitude > 4f) throw new InvalidDataException("Invalid player view rotation.");
                if (!IsFinite(animatorNormalizedTime) || animatorNormalizedTime < 0f || animatorNormalizedTime >= 1f)
                    throw new InvalidDataException("Invalid player animator normalized time.");
                return new PlayerSnapshot { PlayerId = id, PlayerName = name, Position = position, Rotation = rotation, ViewRotation = viewRotation, Velocity = velocity, MovementFlags = movementFlags, WeaponSlot = weaponSlot, WeaponVariation = weaponVariation, WeaponAlternate = weaponAlternate, WeaponName = weaponName, WeaponInventoryMask = weaponInventoryMask, Health = health, Tick = tick, PrimaryColor = primaryColor, SecondaryColor = secondaryColor, LightColor = lightColor, GlowIntensity = glowIntensity, AnimatorStateHash = animatorStateHash, AnimatorNormalizedTime = animatorNormalizedTime };
            }
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }

        private static byte[] EncodeBoundedUtf8(string value, int maximumBytes)
        {
            var chars = value.ToCharArray();
            var bytes = new byte[maximumBytes];
            int charsUsed, bytesUsed;
            bool completed;
            Encoding.UTF8.GetEncoder().Convert(chars, 0, chars.Length, bytes, 0, bytes.Length, true,
                out charsUsed, out bytesUsed, out completed);
            if (bytesUsed != bytes.Length) Array.Resize(ref bytes, bytesUsed);
            return bytes;
        }

        private static void WriteVector(BinaryWriter writer, Vector3 value)
        {
            writer.Write(value.x); writer.Write(value.y); writer.Write(value.z);
        }

        private static Vector3 ReadVector(BinaryReader reader)
        {
            return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        }
    }

    public sealed class DiscoveredLobby
    {
        public string SteamLobbyId { get; internal set; }
        public string MapName { get; internal set; }
        public int PingMilliseconds { get; internal set; }
        public string Name { get; internal set; }
        public string HostName { get; internal set; }
        public int PlayerCount { get; internal set; }
        public int MaxPlayers { get; internal set; }
        public bool RequiresPassword { get; internal set; }
        public string Address { get; internal set; }
        public int Port { get; internal set; }
        public DateTime LastSeenUtc { get; internal set; }
    }
    public sealed class NetworkService : IDisposable
    {
        private sealed class TransportPeer
        {
            public int SteamPeerId;
            public string Address;
            public Action<bool> DisconnectAction;
            public Func<int> ReadPing;
            public int Ping { get { return ReadPing?.Invoke() ?? 0; } }
            public void Disconnect(bool ban = false) { DisconnectAction?.Invoke(ban); }
            public override bool Equals(object obj)
            {
                var other = obj as TransportPeer;
                if (other == null) return false;
                return SteamPeerId == other.SteamPeerId;
            }
            public override int GetHashCode()
            {
                return SteamPeerId;
            }
        }

        private struct PendingNetworkEvent
        {
            // Either a callback or a received packet, the common case.
            public Action Callback;
            public TransportPeer Peer;
            public byte[] Packet;
            public int PayloadBytes;
        }

        private const int MaximumPendingNetworkEvents = 4096;
        private const int MaximumPendingNetworkBytes = 8 * 1024 * 1024;
        private const float PlayerHandshakeTimeoutSeconds = 12f;
        internal const float MaximumLocalPositionCorrection = 8f;
        internal const float MaximumPlayerMovementSpeed = 260f;
        private const float PlayerMovementPositionTolerance = 0.5f;
        internal static string DefaultConnectionKey
        {
            get { return "BLOODLINK-PROTOCOL-" + NetworkMessage.CurrentProtocolVersion; }
        }
        internal const float ReconnectReservationSeconds = 45f;
        // One snapshot per rendered frame flooded the send budget on fast machines
        // and overran the 12-sample smoothing buffer of the other players.
        internal const double SnapshotInterval = 1d / 60d;
        private const float LatencySampleSeconds = 0.5f;
        private readonly Queue<PendingNetworkEvent> pendingNetworkEvents = new Queue<PendingNetworkEvent>();
        private readonly object pendingNetworkEventsLock = new object();
        private int pendingNetworkBytes;
        private readonly object snapshotPumpLock = new object();
        private readonly object predictionLock = new object();
        private readonly object sequenceLock = new object();
        private readonly object diagnosticsLock = new object();
        private volatile PlayerSnapshot latestLocalSnapshot;
        private volatile bool sceneSnapshotSyncReady = true;
        private volatile bool localSnapshotsDuringBarrier;
        private bool snapshotPumpEnabled;
        private long snapshotPumpLastTimestamp;
        private double snapshotPumpHeartbeatElapsed, snapshotPumpSendElapsed;
        private float nextLatencySample;
        private readonly Dictionary<TransportPeer, uint> playerIds = new Dictionary<TransportPeer, uint>();
        private readonly Dictionary<TransportPeer, float> pendingPlayerHandshakes = new Dictionary<TransportPeer, float>();
        private readonly Dictionary<uint, string> playerNames = new Dictionary<uint, string>();
        private readonly Dictionary<uint, string> sessionTokenByPlayer = new Dictionary<uint, string>();
        private readonly Dictionary<uint, PlayerSnapshot> players = new Dictionary<uint, PlayerSnapshot>();
        private readonly Dictionary<uint, List<PlayerSnapshot>> playerSnapshotHistory = new Dictionary<uint, List<PlayerSnapshot>>();
        private readonly HashSet<uint> authoritativeVitalsInitialized = new HashSet<uint>();
        private readonly Dictionary<uint, uint> lastSnapshotTickByPlayer = new Dictionary<uint, uint>();
        private readonly Dictionary<uint, float> lastAcceptedMovementAt = new Dictionary<uint, float>();
        private readonly Dictionary<uint, float> respawnMovementGraceUntil = new Dictionary<uint, float>();
        private readonly Dictionary<uint, Vector3> predictedLocalPositionsByTick = new Dictionary<uint, Vector3>();
        private readonly Dictionary<uint, PlayerLifecycleUpdate> latestLifecycleByPlayer = new Dictionary<uint, PlayerLifecycleUpdate>();
        private readonly Dictionary<uint, uint> lifecycleEventTickByPlayer = new Dictionary<uint, uint>();
        private readonly List<uint> disconnectedRemotePlayerIds = new List<uint>(4);
        private readonly List<TransportPeer> expiredHandshakePeers = new List<TransportPeer>(4);
        private readonly ReconnectReservationStore reconnectReservations = new ReconnectReservationStore();
        private readonly List<uint> expiredReconnectPlayerIds = new List<uint>(4);
        private readonly SnapshotFreshnessTracker snapshotFreshness = new SnapshotFreshnessTracker();
        private readonly Dictionary<TransportPeer, int> lastLatencyByPeer = new Dictionary<TransportPeer, int>();
        private readonly LatencyWindow latencyWindow = new LatencyWindow(128);
        // Prediction buffers are used only while predictionLock is held. Separate
        // snapshots preserve reentrant correction callbacks without per-packet lists.
        private readonly List<uint> stalePredictionTicks = new List<uint>(192);
        private readonly List<uint> correctionPredictionTicks = new List<uint>(192);
        private readonly List<uint> acknowledgedPredictionTicks = new List<uint>(192);
        private readonly Dictionary<int, TransportPeer> steamPeerMap = new Dictionary<int, TransportPeer>();
        private readonly HashSet<string> kickedSessionTokens = new HashSet<string>();
        private readonly Dictionary<TransportPeer, float> pendingKicks = new Dictionary<TransportPeer, float>();
        private IOnlineTransport steamTransport;
        public bool IsSteamSession { get; private set; }
        public bool IsSteamTransportReady => IsSteamSession && steamTransport != null;
        private volatile TransportPeer hostPeer;
        private volatile bool isHost;
        private int maxPlayers = 4;
        private uint nextPlayerId = 2;
        private uint sequence;
        private volatile uint snapshotTick;
        private float diagnosticsAccumulator;
        private float networkTimeSeconds;
        private const float DepartedSnapshotSeconds = 2f;
        private readonly Dictionary<uint, float> departedAt = new Dictionary<uint, float>();
        private long sentBytesWindow;
        private long receivedBytesWindow;
        private long sentPacketsWindow;
        private long receivedPacketsWindow;
        private long sentSnapshotsWindow;
        private long receivedSnapshotsWindow;
        private long lostSnapshots;
        private long observedSnapshots;
        private float jitterEwma;
        private string localPlayerName = "Player";
        private string connectionKey = DefaultConnectionKey;
        private string clientSessionToken;
        private bool requiresPassword;
        private bool clientEverWelcomed;
        private bool connectAttemptPending;
        private string lostSessionToken;
        private uint localPlayerId = 1;
        private Vector3 currentPosition;
        private Quaternion currentRotation = Quaternion.identity;
        private Vector3 currentVelocity;
        private byte currentMovementFlags;
        private byte currentWeaponSlot = 1;
        private byte currentWeaponVariation;
        private string currentWeaponName = string.Empty;
        private ulong currentWeaponInventoryMask;
        private ushort currentHealth = 100;
        private Quaternion currentViewRotation = Quaternion.identity;
        private uint currentPrimaryColor = PlayerAppearanceColor.DefaultPrimary;
        private uint currentSecondaryColor = PlayerAppearanceColor.DefaultSecondary;
        private uint currentLightColor = PlayerAppearanceColor.DefaultLight;
        private byte currentGlowIntensity = PlayerAppearanceColor.DefaultGlow;

        public bool IsRunning { get; private set; }

        public bool IsHost { get { return IsRunning && isHost; } }
        public bool IsConnected { get; private set; }
        public float NetworkTimeSeconds { get { return networkTimeSeconds; } }
        public uint LocalPlayerId { get { return localPlayerId; } }
        public int ListenPort { get; private set; }
        public int PlayerLimit => maxPlayers;
        public ushort MaximumPlayerHealth { get; set; } = 100;
        public string LastError { get; private set; }

        public int PingMilliseconds
        {
            get
            {
                if (hostPeer != null) return hostPeer.Ping;
                if (!isHost || lastLatencyByPeer.Count == 0) return 0;
                var total = 0;
                foreach (var latency in lastLatencyByPeer.Values) total += latency;
                return total / lastLatencyByPeer.Count;
            }
        }
        private int ConnectedPeerCount { get { return steamTransport != null ? steamTransport.PeerCount : 0; } }
        public int Rtt95Milliseconds { get { return latencyWindow.Percentile95; } }
        public float JitterMilliseconds { get { return jitterEwma; } }
        public float PacketLossPercent { get { return observedSnapshots + lostSnapshots == 0 ? 0f : 100f * lostSnapshots / (observedSnapshots + lostSnapshots); } }
        public float SnapshotSendRate { get; private set; }
        public float SnapshotReceiveRate { get; private set; }
        public float PacketSendRate { get; private set; }
        public float PacketReceiveRate { get; private set; }
        public float SentBytesPerSecond { get; private set; }
        public float ReceivedBytesPerSecond { get; private set; }
        public long TotalBytesSent { get; private set; }
        public long TotalBytesReceived { get; private set; }
        public ushort LocalHealth { get { return currentHealth; } }
        public byte CurrentWeaponSlot { get { return currentWeaponSlot; } }
        public byte CurrentWeaponVariation { get { return currentWeaponVariation; } }

        public void SetLocalAppearance(uint primaryColor, uint secondaryColor, uint lightColor, byte glowIntensity)
        {
            currentPrimaryColor = primaryColor & 0xFFFFFF;
            currentSecondaryColor = secondaryColor & 0xFFFFFF;
            currentLightColor = lightColor & 0xFFFFFF;
            currentGlowIntensity = glowIntensity;
        }
        public string LobbyName { get; set; } = "Bloodlink Room";
        public string LobbyMapName { get; set; } = "";
        public bool IsPublic { get; set; } = true;
        public IReadOnlyDictionary<uint, PlayerSnapshot> Players { get { return players; } }
        public uint LocalSnapshotTick { get { return snapshotTick; } }
        public bool HasFreshPlayerSnapshot(uint playerId, float maximumAgeSeconds)
        {
            return snapshotFreshness.IsFresh(playerId, networkTimeSeconds, maximumAgeSeconds);
        }
        public bool TryGetPlayerSnapshotAtTick(uint playerId, uint tick, out PlayerSnapshot snapshot)
        {
            return TryGetPlayerSnapshotAtTick(playerId, tick, 4, out snapshot);
        }
        public bool TryGetPlayerSnapshotAtTick(uint playerId, uint tick, int maximumTickDistance, out PlayerSnapshot snapshot)
        {
            snapshot = null;
            if (maximumTickDistance < 0) return false;
            List<PlayerSnapshot> history;
            if (!playerSnapshotHistory.TryGetValue(playerId, out history) || history.Count == 0) return false;
            var bestDelta = int.MaxValue;
            foreach (var candidate in history)
            {
                var delta = Math.Abs(unchecked((int)(tick - candidate.Tick)));
                if (delta < bestDelta)
                {
                    bestDelta = delta;
                    snapshot = candidate;
                }
            }
            if (bestDelta > maximumTickDistance) { snapshot = null; return false; }
            snapshot = snapshot.Clone();
            return true;
        }
        public float EstimateOneWayLatencySeconds(uint playerId)
        {
            if (!isHost || playerId == 0) return 0f;
            foreach (var pair in playerIds)
                if (pair.Value == playerId) return Mathf.Clamp(pair.Key.Ping * 0.0005f, 0f, 0.25f);
            return 0f;
        }
        public ulong SteamUserId(uint playerId)
        {
            if (playerId == LocalPlayerId) return Steamworks.SteamClient.SteamId.Value;
#if BLOODLINK_LOCAL_TEST
            // Both local windows run under the same Steam account: show that
            // account's avatar/profile for every participant of the session.
            if (IsLocalTestSession && players.ContainsKey(playerId)) return Steamworks.SteamClient.IsValid ? Steamworks.SteamClient.SteamId.Value : 0;
#endif
            foreach (var pair in playerIds) if (pair.Value == playerId) return (steamTransport as SteamTransport)?.UserId(pair.Key.SteamPeerId) ?? 0;
            return 0;
        }
        public event Action<PlayerSnapshot> PlayerJoined;
        public event Action<uint> PlayerLeft;
        public event Action<PlayerLifecycleUpdate> PlayerLifecycleChanged;
        public event Action<PlayerSnapshot, Vector3> LocalPositionReconciled;
        public bool SceneSnapshotSyncReady { get { return sceneSnapshotSyncReady; } }
        public event Action<string> StatusChanged;
        public event Action<uint, MessageType, byte[]> MessageReceived;

        public async Task StartSteamHostAsync(SteamRuntime runtime, SteamLobbyService lobby, int playerLimit,
            string playerName, string roomPassword, bool visible)
        {
            PrepareSession(true, playerName, playerLimit, roomPassword, null);
            IsSteamSession = true; IsPublic = visible;
            SetStatus("Preparing P2P connection...");
            try
            {
                await runtime.Await(runtime.SignInAsync(playerName), "sign in");
                if (!IsRunning || !IsSteamSession) throw new OperationCanceledException();
                await runtime.Await(lobby.CreateAsync(LobbyName, playerName, LobbyMapName, maxPlayers, visible, requiresPassword), "create room");
                if (!IsRunning || !IsSteamSession) { lobby.Close(); throw new OperationCanceledException(); }
                OpenTransport(new SteamTransport(runtime, lobby, true, connectionKey));
                SetStatus("Hosting P2P room. Players can join from the room list.");
            }
            catch { if (IsSteamSession) Stop(); lobby.Close(); throw; }
        }

        public async Task StartSteamClientAsync(SteamRuntime runtime, SteamLobbyService lobby, string lobbyId,
            string playerName, string roomPassword, string resumeToken = null)
        {
            PrepareSession(false, playerName, 4, roomPassword, resumeToken);
            IsSteamSession = true;
            SetStatus("Joining P2P room...");
            try
            {
                await runtime.Await(runtime.SignInAsync(playerName), "sign in");
                if (!IsRunning || !IsSteamSession) throw new OperationCanceledException();
                await runtime.Await(lobby.JoinAsync(lobbyId), "join room");
                if (!IsRunning || !IsSteamSession) { lobby.Close(); throw new OperationCanceledException(); }
                OpenTransport(new SteamTransport(runtime, lobby, false, connectionKey));
            }
            catch { if (IsSteamSession) Stop(); lobby.Close(); throw; }
        }

#if BLOODLINK_LOCAL_TEST
        // Test-only: two game processes on the same PC over 127.0.0.1.
        // No Steam lobby, no password, never bound to a LAN/public interface.
        public bool IsLocalTestSession { get; private set; }
        public void StartLocalTest(bool host, string playerName, string resumeToken = null)
        {
            StartWithTransport(() => new LoopbackTransport(host), host, playerName, 4, "", resumeToken);
            IsLocalTestSession = true; ListenPort = LoopbackTransport.Port;
            SetStatus(host ? "LOCAL TEST: hosting on 127.0.0.1:" + LoopbackTransport.Port + "." : "LOCAL TEST: joining 127.0.0.1:" + LoopbackTransport.Port + "...");
        }
#endif

        // Every way into a session goes through these three steps.
        internal void StartWithTransport(Func<IOnlineTransport> open, bool host, string playerName, int playerLimit, string password, string resumeToken = null)
        {
            PrepareSession(host, playerName, playerLimit, password, resumeToken);
            try { OpenTransport(open()); }
            catch { Stop(); throw; }
        }

        private void PrepareSession(bool host, string playerName, int playerLimit, string password, string resumeToken)
        {
            Stop(); LastError = null; RoomClosed = false;
            maxPlayers = Math.Max(2, Math.Min(4, playerLimit));
            localPlayerName = SanitizeName(playerName, host ? "Host" : "Player");
            connectionKey = BuildConnectionKey(password); requiresPassword = !string.IsNullOrEmpty(password);
            isHost = host; localPlayerId = 1; ListenPort = 0;
            if (host) players[localPlayerId] = new PlayerSnapshot { PlayerId = localPlayerId, PlayerName = localPlayerName };
            else { clientSessionToken = resumeToken ?? CreateSessionToken(); connectAttemptPending = true; }
            IsRunning = true; IsConnected = false;
        }

        private void OpenTransport(IOnlineTransport transport)
        {
            steamTransport = transport;
            AttachSteamEvents(transport); IsConnected = isHost; StartSnapshotPump();
        }

        private void AttachSteamEvents(IOnlineTransport transport)
        {
            transport.PeerConnected += id =>
            {
                var peer = GetSteamPeer(id);
                EnqueueNetworkEvent(() => HandlePeerConnected(peer));
            };
            transport.PeerDisconnected += (id, cause) => { var peer = GetSteamPeer(id); EnqueueNetworkEvent(() => HandlePeerDisconnected(peer, cause)); };
            transport.PacketReceived += (id, bytes) =>
            {
                TransportPeer peer;
                if (!steamPeerMap.TryGetValue(id, out peer)) return;
                if (!EnqueueNetworkEvent(null, bytes.Length, peer, bytes))
                    transport.Disconnect(id);
            };
        }

        private TransportPeer GetSteamPeer(int id)
        {
            TransportPeer peer;
            if (!steamPeerMap.TryGetValue(id, out peer))
            {
                peer = new TransportPeer { SteamPeerId = id, Address = "Steam player " + id,
                    ReadPing = () => steamTransport?.Ping(id) ?? 0,
                    DisconnectAction = ban => steamTransport?.Disconnect(id, ban) };
                steamPeerMap[id] = peer;
            }
            return peer;
        }

        public void Update(float deltaTime, Vector3 localPosition, Quaternion localRotation, Vector3 localVelocity)
        {
            Update(deltaTime, localPosition, localRotation, localVelocity, 0, 1, 0, 100);
        }

        public void Update(float deltaTime, Vector3 localPosition, Quaternion localRotation, Vector3 localVelocity, byte movementFlags, byte weaponSlot, byte weaponVariation, int health = 100)
        {
            Update(deltaTime, localPosition, localRotation, localVelocity, movementFlags, weaponSlot, weaponVariation, health, localRotation);
        }

        public void Update(float deltaTime, Vector3 localPosition, Quaternion localRotation, Vector3 localVelocity, byte movementFlags, byte weaponSlot, byte weaponVariation, int health, Quaternion viewRotation, string weaponName = null, ulong weaponInventoryMask = 0, bool hasLocalPlayer = true, int animatorStateHash = 0, float animatorNormalizedTime = 0f, bool weaponAlternate = false)
        {
            if (!IsRunning || steamTransport == null) return;
            try
            {
                // Pump Steam receives with a fixed per-frame budget, then dispatch protocol events.
                steamTransport?.Update();
            }
            catch (Exception ex) { LoseSession(ex.Message, !(ex is RoomClosedException)); return; }
            DrainPendingNetworkEvents();
            if (!IsRunning || steamTransport == null) return;
            networkTimeSeconds += Math.Max(0f, deltaTime);
            if (networkTimeSeconds >= nextLatencySample)
            {
                nextLatencySample = networkTimeSeconds + LatencySampleSeconds;
                foreach (var peer in steamPeerMap.Values) HandleNetworkLatencyUpdate(peer, peer.Ping);
            }
            PumpNetworkSnapshots();
            if (isHost)
            {
                if (pendingKicks.Count > 0) foreach (var kick in pendingKicks.ToArray())
                    if (networkTimeSeconds >= kick.Value) { pendingKicks.Remove(kick.Key); kick.Key.Disconnect(true); }
                RemoveExpiredReconnectReservations();
                RemoveExpiredPlayerHandshakes();
            }
            currentPosition = localPosition;
            currentRotation = localRotation;
            currentVelocity = localVelocity;
            currentMovementFlags = movementFlags;
            currentWeaponSlot = weaponSlot;
            currentWeaponVariation = weaponVariation;
            currentWeaponName = weaponName ?? string.Empty;
            currentWeaponInventoryMask = weaponInventoryMask;
            currentHealth = (ushort)Math.Max(0, Math.Min(200, health));
            currentViewRotation = viewRotation;

            var local = new PlayerSnapshot
            {
                PlayerId = localPlayerId,
                PlayerName = localPlayerName,
                Position = currentPosition,
                Rotation = currentRotation,
                ViewRotation = currentViewRotation,
                Velocity = currentVelocity,
                MovementFlags = currentMovementFlags,
                WeaponSlot = currentWeaponSlot,
                WeaponVariation = currentWeaponVariation,
                WeaponAlternate = weaponAlternate,
                WeaponName = currentWeaponName,
                WeaponInventoryMask = currentWeaponInventoryMask,
                Health = currentHealth,
                // The first Unity Update can race the timer's first pump. Tick zero
                // is reserved as invalid on the wire, so seed the initial snapshot.
                Tick = snapshotTick == 0 ? 1u : snapshotTick,
                PrimaryColor = currentPrimaryColor,
                SecondaryColor = currentSecondaryColor,
                LightColor = currentLightColor,
                GlowIntensity = currentGlowIntensity,
                AnimatorStateHash = animatorStateHash,
                AnimatorNormalizedTime = Mathf.Clamp(animatorNormalizedTime, 0f, 0.9999f)
            };
            if (!hasLocalPlayer || (!sceneSnapshotSyncReady && !localSnapshotsDuringBarrier))
            {
                UpdateDiagnostics(deltaTime);
                return;
            }
            if (isHost) authoritativeVitalsInitialized.Add(localPlayerId);
            else if (!isHost && sceneSnapshotSyncReady)
            {
                PlayerSnapshot authoritativeLocal;
                if (players.TryGetValue(localPlayerId, out authoritativeLocal))
                {
                    local.Health = authoritativeLocal.Health;
                    local.MovementFlags = (byte)((local.MovementFlags & ~4) | (authoritativeLocal.MovementFlags & 4));
                }
            }
            PlayerSnapshot previousLocal;
            var localLifecycleChanged = isHost && players.TryGetValue(localPlayerId, out previousLocal) && HasLifecycleChange(previousLocal, local);
            players[localPlayerId] = local;
            if (localLifecycleChanged) BroadcastPlayerLifecycle(local);
            System.Threading.Interlocked.Exchange(ref latestLocalSnapshot, local);
            UpdateDiagnostics(deltaTime);
        }

        private void StartSnapshotPump()
        {
            lock (snapshotPumpLock)
            {
                snapshotPumpEnabled = true;
                snapshotPumpHeartbeatElapsed = 0d; snapshotPumpSendElapsed = SnapshotInterval;
                snapshotPumpLastTimestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            }
        }

        private void PumpNetworkSnapshots()
        {
            lock (snapshotPumpLock)
            {
                if (!snapshotPumpEnabled || !IsRunning || steamTransport == null) return;
                try
                {
                    var now = System.Diagnostics.Stopwatch.GetTimestamp();
                    var elapsed = (now - snapshotPumpLastTimestamp) / (double)System.Diagnostics.Stopwatch.Frequency;
                    snapshotPumpLastTimestamp = now;
                    snapshotPumpHeartbeatElapsed += Math.Max(0d, elapsed);
                    if (snapshotPumpHeartbeatElapsed >= 2d)
                    {
                        snapshotPumpHeartbeatElapsed %= 2d;
                        var ping = BitConverter.GetBytes(Environment.TickCount);
                        if (isHost)
                        {
                            BroadcastUnreliable(MessageType.Ping, ping);
                        }
                        else if (IsConnected && hostPeer != null)
                        {
                            Send(hostPeer, MessageType.Ping, ping, DeliveryMethod.Unreliable);
                        }
                    }

                    if (!sceneSnapshotSyncReady && !localSnapshotsDuringBarrier) return;
                    var latest = System.Threading.Interlocked.CompareExchange(ref latestLocalSnapshot, null, null);
                    if (latest == null) return;
                    // Half a millisecond of slack keeps a steady 60 FPS at one snapshot a frame.
                    snapshotPumpSendElapsed += Math.Max(0d, elapsed);
                    if (snapshotPumpSendElapsed < SnapshotInterval - 0.0005d) return;
                    snapshotPumpSendElapsed = Math.Min(snapshotPumpSendElapsed - SnapshotInterval, SnapshotInterval);
                    var snapshot = latest.Clone();
                    unchecked { snapshotTick++; }
                    if (snapshotTick == 0) snapshotTick = 1;
                    snapshot.Tick = snapshotTick;
                    if (isHost)
                    {
                        if (ConnectedPeerCount > 0)
                        {
                            lock (diagnosticsLock) sentSnapshotsWindow++;
                        }
                        BroadcastSnapshot(snapshot);
                    }
                    else if (IsConnected && hostPeer != null)
                    {
                        RecordLocalPrediction(snapshot.Tick, snapshot.Position);
                        Send(hostPeer, MessageType.PlayerSnapshot, snapshot.Encode(), DeliveryMethod.Sequenced);
                        lock (diagnosticsLock) sentSnapshotsWindow++;
                    }
                }
                catch (Exception ex)
                {
                    LastError = "Snapshot network pump failed: " + ex.Message;
                }
            }
        }

        public void SetSceneSnapshotSyncReady(bool ready)
        {
            lock (snapshotPumpLock)
            {
                sceneSnapshotSyncReady = ready;
                if (ready) localSnapshotsDuringBarrier = false;
                if (!ready)
                {
                    localSnapshotsDuringBarrier = false;
                    lastAcceptedMovementAt.Clear();
                }
                System.Threading.Interlocked.Exchange(ref latestLocalSnapshot, null);
                lock (predictionLock) predictedLocalPositionsByTick.Clear();
            }
        }

        public void SetLocalSnapshotsDuringBarrier(bool enabled)
        {
            localSnapshotsDuringBarrier = enabled;
        }

        private void RecordLocalPrediction(uint tick, Vector3 position)
        {
            lock (predictionLock)
            {
                predictedLocalPositionsByTick[tick] = position;
                if (predictedLocalPositionsByTick.Count <= 180) return;
                var staleTicks = stalePredictionTicks; staleTicks.Clear();
                foreach (var savedTick in predictedLocalPositionsByTick.Keys)
                    if (unchecked((int)(tick - savedTick)) > 120) staleTicks.Add(savedTick);
                foreach (var staleTick in staleTicks) predictedLocalPositionsByTick.Remove(staleTick);
                staleTicks.Clear();
            }
        }

        public void RecordAppliedPositionCorrection(Vector3 correction)
        {
            if (!IsFinite(correction)) return;
            lock (predictionLock)
            {
                // Acknowledge corrections already applied to the current player so
                // a batch of old snapshots cannot apply the same displacement again.
                var ticks = correctionPredictionTicks; ticks.Clear(); ticks.AddRange(predictedLocalPositionsByTick.Keys);
                foreach (var tick in ticks) predictedLocalPositionsByTick[tick] += correction;
                ticks.Clear();
            }
        }

        internal void ResetLocalPrediction()
        {
            lock (snapshotPumpLock)
            {
                System.Threading.Interlocked.Exchange(ref latestLocalSnapshot, null);
                lock (predictionLock) predictedLocalPositionsByTick.Clear();
            }
        }

        // The client's line to the host is gone. Everything is released; the token is
        // kept only when the same room may take this player back into its seat.
        private void LoseSession(string reason, bool recoverable)
        {
            var token = !isHost && clientEverWelcomed && recoverable ? clientSessionToken : null;
            if (!isHost && clientEverWelcomed) { IsConnected = false; ClearDisconnectedRemotePlayers(); }
            Stop(token != null);
            lostSessionToken = token; RoomClosed = !recoverable; LastError = reason;
            SetStatus(reason);
        }
        // The host ended or refused the last session; trying again cannot help.
        public bool RoomClosed { get; private set; }
        // Hands out the seat of a session that dropped, once.
        public bool TakeLostSession(out string resumeToken)
        {
            resumeToken = lostSessionToken; lostSessionToken = null;
            return resumeToken != null;
        }

        // Player ids are never reused, so what the host granted to one goes with it.
        private void ForgetSeat(uint playerId)
        {
            authoritativeVitalsInitialized.Remove(playerId);
            latestLifecycleByPlayer.Remove(playerId);
            lifecycleEventTickByPlayer.Remove(playerId);
            respawnMovementGraceUntil.Remove(playerId);
        }

        private void RemoveExpiredReconnectReservations()
        {
            expiredReconnectPlayerIds.Clear();
            reconnectReservations.RemoveExpired(networkTimeSeconds, expiredReconnectPlayerIds);
            foreach (var playerId in expiredReconnectPlayerIds) ForgetSeat(playerId);
            expiredReconnectPlayerIds.Clear();
        }

        public bool SendToHost(MessageType type, byte[] payload)
        {
            if (isHost || !IsConnected || hostPeer == null) return false;
            return Send(hostPeer, type, payload ?? Array.Empty<byte>(), DeliveryMethod.ReliableOrdered);
        }

        public bool SendUnreliableToHost(MessageType type, byte[] payload)
        {
            if (isHost || !IsConnected || hostPeer == null) return false;
            return Send(hostPeer, type, payload ?? Array.Empty<byte>(), DeliveryMethod.Unreliable);
        }

        public void SendToPlayer(uint playerId, MessageType type, byte[] payload)
        {
            if (!isHost || steamTransport == null) return;
            foreach (var pair in playerIds)
                if (pair.Value == playerId) { Send(pair.Key, type, payload ?? Array.Empty<byte>(), DeliveryMethod.ReliableOrdered); return; }
        }

        public bool KickPlayer(uint playerId)
        {
            if (!isHost || playerId == LocalPlayerId) return false;
            foreach (var pair in playerIds)
            {
                if (pair.Value != playerId) continue;
                string token;
                if (sessionTokenByPlayer.TryGetValue(playerId, out token)) kickedSessionTokens.Add(token);
                sessionTokenByPlayer.Remove(playerId);
                Send(pair.Key, MessageType.Kicked, Array.Empty<byte>(), DeliveryMethod.ReliableOrdered);
                pendingKicks[pair.Key] = networkTimeSeconds + 0.5f;
                return true;
            }
            return false;
        }

        public void BroadcastReliable(MessageType type, byte[] payload)
        {
            if (!isHost || steamTransport == null) return;
            var frame = Frame(type, payload ?? Array.Empty<byte>());
            CountSent(frame.Length, ConnectedPeerCount);
            steamTransport.SendToAll(frame, IsCombatMessage(type) ? DeliveryMethod.ReliableUnordered : DeliveryMethod.ReliableOrdered);
        }

        public void BroadcastUnreliable(MessageType type, byte[] payload)
        {
            if (!isHost || steamTransport == null) return;
            var frame = Frame(type, payload ?? Array.Empty<byte>());
            CountSent(frame.Length, ConnectedPeerCount);
            steamTransport.SendToAll(frame, DeliveryMethod.Unreliable);
        }

        private void Process(TransportPeer peer, byte[] bytes)
        {
            try
            {
                var message = NetworkMessage.Decode(bytes);
                if (!WorldEpochPolicy.Accept(message.Type, message.WorldEpoch, worldEpoch)) return;
                if (isHost) ProcessHost(peer, message);
                else ProcessClient(peer, message);
            }
            catch (Exception ex)
            {
                LastError = "Rejected packet: " + ex.Message;
            }
        }

        private void ProcessHost(TransportPeer peer, NetworkMessage message)
        {
            uint senderId;
            var knownPeer = playerIds.TryGetValue(peer, out senderId);
            if (!knownPeer) return;
            if (message.Type == MessageType.Hello)
            {
                if (sessionTokenByPlayer.ContainsKey(senderId)) return;
                pendingPlayerHandshakes.Remove(peer);
                var hello = SessionHandshakeCodec.DecodeHello(message.Payload);
                if (kickedSessionTokens.Contains(hello.SessionToken))
                {
                    Send(peer, MessageType.Kicked, Array.Empty<byte>(), DeliveryMethod.ReliableOrdered);
                    pendingKicks[peer] = networkTimeSeconds + 0.5f;
                    return;
                }
                var name = SanitizeName(hello.PlayerName, "Player " + senderId);
                RemoveExpiredReconnectReservations();
                ReconnectReservation reservation;
                var hasReservation = reconnectReservations.TryTake(hello.SessionToken, networkTimeSeconds, out reservation);
                var otherPeerCount = Math.Max(0, playerIds.Count - 1); // Exclude this provisional handshake peer.
                var reservedPeerCapacity = otherPeerCount + 1 + reconnectReservations.Count;
                if (reservedPeerCapacity > maxPlayers - 1)
                {
                    if (hasReservation)
                        reconnectReservations.Store(hello.SessionToken, reservation.PlayerId, reservation.PlayerName,
                            reservation.Snapshot, networkTimeSeconds + ReconnectReservationSeconds);
                    peer.Disconnect();
                    return;
                }
                if (hasReservation && IsPlayerIdConnected(reservation.PlayerId))
                {
                    reconnectReservations.Store(hello.SessionToken, reservation.PlayerId, reservation.PlayerName,
                        reservation.Snapshot, networkTimeSeconds + ReconnectReservationSeconds);
                    peer.Disconnect();
                    return;
                }
                if (hasReservation)
                {
                    playerIds.Remove(peer);
                    playerNames.Remove(senderId);
                    players.Remove(senderId);
                    authoritativeVitalsInitialized.Remove(senderId);
                    lastSnapshotTickByPlayer.Remove(senderId);
                    senderId = reservation.PlayerId;
                    playerIds[peer] = senderId;
                    playerNames[senderId] = name;
                    var restored = reservation.Snapshot.Clone();
                    restored.PlayerId = senderId;
                    restored.PlayerName = name;
                    players[senderId] = restored;
                    authoritativeVitalsInitialized.Add(senderId);
                }
                else
                {
                    playerNames[senderId] = name;
                    players[senderId] = new PlayerSnapshot { PlayerId = senderId, PlayerName = name };
                    authoritativeVitalsInitialized.Remove(senderId);
                }
                sessionTokenByPlayer[senderId] = hello.SessionToken;
                Send(peer, MessageType.Welcome, EncodeWelcome(senderId, maxPlayers), DeliveryMethod.ReliableOrdered);
                foreach (var player in players.Values) Send(peer, MessageType.PlayerSnapshot, player.Encode(), DeliveryMethod.ReliableOrdered);
                // Their own machine takes the health the host kept, and everybody
                // else stops ignoring this seat, which has just been left.
                if (hasReservation) BroadcastPlayerLifecycle(players[senderId]);
                PlayerJoined?.Invoke(players[senderId]);
                SetStatus(hasReservation ? name + " reconnected as player " + senderId + "." : name + " connected.");
            }
            else if (message.Type == MessageType.PlayerSnapshot)
            {
                if (!sceneSnapshotSyncReady && !localSnapshotsDuringBarrier) return;
                var snapshot = PlayerSnapshot.Decode(message.Payload);
                if (!ObserveSnapshot(senderId, snapshot.Tick)) return;
                snapshotFreshness.Record(senderId, networkTimeSeconds);
                receivedSnapshotsWindow++;
                snapshot.PlayerId = senderId;
                snapshot.PlayerName = playerNames.ContainsKey(senderId) ? playerNames[senderId] : "Player " + senderId;
                PlayerSnapshot previous;
                var hadPrevious = players.TryGetValue(senderId, out previous);
                if (authoritativeVitalsInitialized.Contains(senderId) && hadPrevious)
                {
                    snapshot.Health = previous.Health;
                    snapshot.MovementFlags = (byte)((snapshot.MovementFlags & ~4) | (previous.MovementFlags & 4));
                    // A hit still under way when they changed body cannot leave the
                    // 4-S body running with a dead player behind it.
                    if ((snapshot.MovementFlags & PlayerMovementFlags.Platformer) != 0 && (snapshot.MovementFlags & 4) != 0)
                    { snapshot.MovementFlags = (byte)(snapshot.MovementFlags & ~4); snapshot.Health = MaximumPlayerHealth; }
                }
                else
                {
                    snapshot.Health = (ushort)Math.Min(snapshot.Health, MaximumPlayerHealth);
                    authoritativeVitalsInitialized.Add(senderId);
                }
                ApplyEquippedWeapon(snapshot, previous);
                var lifecycleChanged = hadPrevious && HasLifecycleChange(previous, snapshot);
                if (hadPrevious) ApplyMovementAuthority(snapshot, previous, senderId);
                lastAcceptedMovementAt[senderId] = networkTimeSeconds;
                players[senderId] = snapshot;
                RecordPlayerSnapshot(senderId, snapshot);
                if (lifecycleChanged) BroadcastPlayerLifecycle(snapshot);
                // Echo the accepted authoritative state to the sending client for
                // prediction reconciliation as well as relaying it to other players.
                BroadcastSnapshot(snapshot);
            }
            else if (message.Type == MessageType.Ping)
            {
                Send(peer, MessageType.Pong, message.Payload, DeliveryMethod.Unreliable);
            }
            else
            {
                MessageReceived?.Invoke(senderId, message.Type, message.Payload);
            }
        }

        private void ProcessClient(TransportPeer peer, NetworkMessage message)
        {
            if (peer != hostPeer) return;
            if (message.Type == MessageType.Welcome)
            {
                SetWorldEpoch(message.WorldEpoch);
                using (var stream = new MemoryStream(message.Payload, false))
                using (var reader = new BinaryReader(stream))
                {
                    localPlayerId = reader.ReadUInt32();
                    maxPlayers = reader.ReadByte();
                    if (stream.Position != stream.Length) throw new InvalidDataException("Invalid welcome packet.");
                }
                players.Clear();
                playerSnapshotHistory.Clear();
                lastSnapshotTickByPlayer.Clear();
                snapshotFreshness.Clear(); departedAt.Clear();
                lock (predictionLock) predictedLocalPositionsByTick.Clear();
                latestLifecycleByPlayer.Clear();
                authoritativeVitalsInitialized.Clear();
                IsConnected = true;
                clientEverWelcomed = true;
                connectAttemptPending = false;
                SetStatus("Connected as player " + localPlayerId);
            }
            else if (message.Type == MessageType.PlayerSnapshot)
            {
                var snapshot = PlayerSnapshot.Decode(message.Payload);
                // Unreliable snapshots can still arrive after the reliable goodbye.
                if (departedAt.TryGetValue(snapshot.PlayerId, out var leftAt))
                {
                    if (networkTimeSeconds - leftAt < DepartedSnapshotSeconds) return;
                    departedAt.Remove(snapshot.PlayerId);
                }
                if (!ObserveSnapshot(snapshot.PlayerId, snapshot.Tick)) return;
                snapshotFreshness.Record(snapshot.PlayerId, networkTimeSeconds);
                receivedSnapshotsWindow++;
                if (snapshot.PlayerId == localPlayerId && sceneSnapshotSyncReady)
                {
                    Vector3 predictedPosition;
                    lock (predictionLock)
                    {
                        if (predictedLocalPositionsByTick.TryGetValue(snapshot.Tick, out predictedPosition))
                        {
                            var correction = snapshot.Position - predictedPosition;
                            // A stale acknowledgement or a level-origin mismatch must
                            // never teleport the local player. Normal prediction drift
                            // is small; discard anything beyond the active play space.
                            if (IsFinite(correction) && correction.sqrMagnitude > 0.0001f &&
                                correction.sqrMagnitude <= MaximumLocalPositionCorrection * MaximumLocalPositionCorrection)
                                LocalPositionReconciled?.Invoke(snapshot, correction);
                            var acknowledgedTicks = acknowledgedPredictionTicks; acknowledgedTicks.Clear();
                            foreach (var savedTick in predictedLocalPositionsByTick.Keys)
                                if (unchecked((int)(snapshot.Tick - savedTick)) >= 0) acknowledgedTicks.Add(savedTick);
                            foreach (var acknowledgedTick in acknowledgedTicks) predictedLocalPositionsByTick.Remove(acknowledgedTick);
                            acknowledgedTicks.Clear();
                        }
                    }
                }
                PlayerLifecycleUpdate latestLifecycle;
                if (latestLifecycleByPlayer.TryGetValue(snapshot.PlayerId, out latestLifecycle))
                    PlayerLifecycleStatePolicy.ApplyToSnapshot(latestLifecycle, snapshot);
                var isNew = !players.ContainsKey(snapshot.PlayerId);
                players[snapshot.PlayerId] = snapshot;
                if (isNew && snapshot.PlayerId != localPlayerId) PlayerJoined?.Invoke(snapshot);
            }
            else if (message.Type == MessageType.PlayerLeft)
            {
                if (message.Payload.Length != 4) throw new InvalidDataException("Invalid player-left packet.");
                var id = BitConverter.ToUInt32(message.Payload, 0);
                latestLifecycleByPlayer.Remove(id);
                lastSnapshotTickByPlayer.Remove(id);
                snapshotFreshness.Remove(id);
                playerSnapshotHistory.Remove(id);
                lastAcceptedMovementAt.Remove(id);
                respawnMovementGraceUntil.Remove(id);
                departedAt[id] = networkTimeSeconds;
                if (players.Remove(id)) PlayerLeft?.Invoke(id);
            }
            else if (message.Type == MessageType.PlayerLifecycle)
            {
                var update = PlayerLifecycleCodec.Decode(message.Payload);
                PlayerLifecycleUpdate previousLifecycle;
                if (latestLifecycleByPlayer.TryGetValue(update.PlayerId, out previousLifecycle) &&
                    !SnapshotTickPolicy.IsNewer(update.SnapshotTick, previousLifecycle.SnapshotTick)) return;
                latestLifecycleByPlayer[update.PlayerId] = update;
                departedAt.Remove(update.PlayerId); // came back to the same seat
                if (!update.IsDead && previousLifecycle != null && previousLifecycle.IsDead && update.PlayerId == localPlayerId)
                {
                    lock (predictionLock) predictedLocalPositionsByTick.Clear();
                }
                PlayerSnapshot player;
                if (players.TryGetValue(update.PlayerId, out player))
                {
                    player.Health = update.Health;
                    player.MovementFlags = update.IsDead ? (byte)(player.MovementFlags | 4) : (byte)(player.MovementFlags & ~4);
                }
                else if (update.PlayerId == localPlayerId)
                {
                    // Anyone else enters the roster with the first snapshot, which
                    // brings the name and place; this state is applied to it then.
                    players[update.PlayerId] = new PlayerSnapshot
                    {
                        PlayerId = update.PlayerId,
                        PlayerName = localPlayerName,
                        Health = update.Health,
                        MovementFlags = update.IsDead ? (byte)4 : (byte)0
                    };
                }
                PlayerLifecycleChanged?.Invoke(update);
            }
            else if (message.Type == MessageType.Ping)
            {
                Send(peer, MessageType.Pong, message.Payload, DeliveryMethod.Unreliable);
            }
            else
            {
                MessageReceived?.Invoke(1, message.Type, message.Payload);
            }
        }

        private void BroadcastSnapshot(PlayerSnapshot snapshot)
        {
            if (steamTransport == null) return;
            var frame = Frame(MessageType.PlayerSnapshot, snapshot.Encode());
            CountSent(frame.Length, ConnectedPeerCount);
            steamTransport.SendToAll(frame, DeliveryMethod.Sequenced);
        }

        private void BroadcastPlayerLifecycle(PlayerSnapshot snapshot, PlayerVitalsCause cause = PlayerVitalsCause.Sync, uint blast = 0)
        {
            uint previousTick;
            var eventTick = snapshot.Tick;
            if (lifecycleEventTickByPlayer.TryGetValue(snapshot.PlayerId, out previousTick) &&
                !SnapshotTickPolicy.IsNewer(eventTick, previousTick))
                unchecked { eventTick = previousTick + 1; }
            if (eventTick == 0) eventTick = 1;
            lifecycleEventTickByPlayer[snapshot.PlayerId] = eventTick;
            BroadcastReliable(MessageType.PlayerLifecycle,
                PlayerLifecycleCodec.Encode(snapshot.PlayerId, snapshot.Health, (snapshot.MovementFlags & 4) != 0, eventTick, cause, blast));
        }

        private void ApplyMovementAuthority(PlayerSnapshot snapshot, PlayerSnapshot previous, uint playerId)
        {
            float respawnUntil;
            if (respawnMovementGraceUntil.TryGetValue(playerId, out respawnUntil))
            {
                if (networkTimeSeconds <= respawnUntil) return;
                respawnMovementGraceUntil.Remove(playerId);
            }
            float lastAcceptedAt;
            if (snapshot == null || previous == null || !lastAcceptedMovementAt.TryGetValue(playerId, out lastAcceptedAt)) return;
            var elapsed = Mathf.Clamp(networkTimeSeconds - lastAcceptedAt, 1f / 60f, 0.25f);
            // Falling into a pit puts this body back at the checkpoint at once.
            if ((snapshot.MovementFlags & previous.MovementFlags & PlayerMovementFlags.Platformer) != 0) return;
            var displacement = snapshot.Position - previous.Position;
            var maximumDistance = PlayerMovementPositionTolerance + MaximumPlayerMovementSpeed * elapsed;
            if (displacement.sqrMagnitude > maximumDistance * maximumDistance)
            {
                if (Levels.NativeTraversalAuthority.IsAuthoredWarp(previous.Position, snapshot.Position, maximumDistance)) return;
                snapshot.Position = previous.Position + displacement.normalized * maximumDistance;
                snapshot.Velocity = displacement.normalized * Mathf.Min(MaximumPlayerMovementSpeed, maximumDistance / elapsed);
            }
            else if (snapshot.Velocity.sqrMagnitude > MaximumPlayerMovementSpeed * MaximumPlayerMovementSpeed)
            {
                snapshot.Velocity = snapshot.Velocity.normalized * MaximumPlayerMovementSpeed;
            }
        }

        private static bool IsFinite(Vector3 value)
        {
            return !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
                !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
                !float.IsNaN(value.z) && !float.IsInfinity(value.z);
        }

        // Shops, forced loadouts and pickups change what a player carries at any
        // moment on that player's own machine, so the inventory is theirs to
        // report. An equipped weapon missing from it is a torn report: keep the
        // last accepted weapon instead of drawing one nobody holds.
        private static void ApplyEquippedWeapon(PlayerSnapshot snapshot, PlayerSnapshot previous)
        {
            if (snapshot.WeaponSlot == 0 || WeaponInventoryPolicy.IsUnlocked(
                    snapshot.WeaponInventoryMask, snapshot.WeaponSlot, snapshot.WeaponVariation))
                return;
            snapshot.WeaponSlot = previous != null ? previous.WeaponSlot : (byte)0;
            snapshot.WeaponVariation = previous != null ? previous.WeaponVariation : (byte)0;
            snapshot.WeaponAlternate = previous != null && previous.WeaponAlternate;
            snapshot.WeaponName = previous != null ? previous.WeaponName : string.Empty;
        }

        private void RecordPlayerSnapshot(uint playerId, PlayerSnapshot snapshot)
        {
            List<PlayerSnapshot> history;
            if (!playerSnapshotHistory.TryGetValue(playerId, out history))
            {
                history = new List<PlayerSnapshot>(16);
                playerSnapshotHistory[playerId] = history;
            }
            history.Add(snapshot.Clone());
            while (history.Count > 16) history.RemoveAt(0);
        }

        public void AllowPlayerReposition(uint playerId)
        {
            if (!IsHost || !players.ContainsKey(playerId)) return;
            respawnMovementGraceUntil[playerId] = networkTimeSeconds + 2f;
            playerSnapshotHistory.Remove(playerId);
        }

        // A validated authored traversal (portal or scripted TeleportPlayer)
        // replaces the host's clamped guess with the exact result executed by
        // the client. The following snapshots remain protected by the normal
        // reposition grace so they are not reprojected through the old room.
        internal void ApplyAuthorizedTraversal(uint playerId, Vector3 position, Quaternion rotation, Vector3 velocity)
        {
            if (!IsHost || playerId == 0 || !players.TryGetValue(playerId, out var player) || player == null) return;
            player.Position = position;
            player.Rotation = rotation;
            player.ViewRotation = rotation;
            player.Velocity = IsFinite(velocity) ? velocity : Vector3.zero;
            lastAcceptedMovementAt[playerId] = networkTimeSeconds;
            respawnMovementGraceUntil[playerId] = networkTimeSeconds + 1f;
            playerSnapshotHistory.Remove(playerId);
        }

        public bool SetAuthoritativePlayerVitals(uint playerId, ushort health, bool isDead,
            PlayerVitalsCause cause = PlayerVitalsCause.Sync, bool allowOverheal = false, uint blast = 0)
        {
            if (!IsHost || playerId == 0 || health > 200) return false;
            PlayerSnapshot player;
            if (!players.TryGetValue(playerId, out player) || player == null) return false;
            // Losing 30 of the 200 health of a red orb leaves 170, not the ordinary 100.
            health = (ushort)PlayerVitalsPolicy.Commit(player.Health, health, MaximumPlayerHealth, allowOverheal);
            if (health < player.Health && Core.BloodlinkPlugin.Instance != null && Core.BloodlinkPlugin.Instance.HasSlashGod(playerId)) return false;
            var previousDead = (player.MovementFlags & 4) != 0;
            if (player.Health == health && previousDead == isDead) return false;
            if (previousDead && !isDead)
            {
                // The next alive snapshot can be at a distant checkpoint, rather
                // than a movement-speed violation from the corpse's old position.
                AllowPlayerReposition(playerId);
            }
            player.Health = health;
            player.MovementFlags = isDead ? (byte)(player.MovementFlags | 4) : (byte)(player.MovementFlags & ~4);
            authoritativeVitalsInitialized.Add(playerId);
            BroadcastPlayerLifecycle(player, cause, blast);
            return true;
        }

        internal void ReviveReservedSeats(bool everyone) => reconnectReservations.Revive(MaximumPlayerHealth, everyone);

        private static bool HasLifecycleChange(PlayerSnapshot previous, PlayerSnapshot current)
        {
            return previous.Health != current.Health || ((previous.MovementFlags ^ current.MovementFlags) & 4) != 0;
        }

        private uint NextSequence()
        {
            lock (sequenceLock) return sequence++;
        }

        private ushort worldEpoch;
        public ushort WorldEpoch => worldEpoch;
        internal void SetWorldEpoch(ushort epoch)
        {
            lock (snapshotPumpLock)
            {
                worldEpoch = epoch;
                latestLifecycleByPlayer.Clear(); lifecycleEventTickByPlayer.Clear();
                lastSnapshotTickByPlayer.Clear(); snapshotFreshness.Clear(); playerSnapshotHistory.Clear();
                lastAcceptedMovementAt.Clear();
                System.Threading.Interlocked.Exchange(ref latestLocalSnapshot, null);
                lock (predictionLock) predictedLocalPositionsByTick.Clear();
            }
        }
        private byte[] Frame(MessageType type, byte[] payload)
        {
            return new NetworkMessage(type, NextSequence(), payload, worldEpoch).Encode();
        }

        private bool Send(TransportPeer peer, MessageType type, byte[] payload, DeliveryMethod delivery)
        {
            if (peer == null) return false;
            try
            {
                var frame = Frame(type, payload);
                var combat = delivery == DeliveryMethod.ReliableOrdered && IsCombatMessage(type);
                if (steamTransport == null || !steamTransport.Send(peer.SteamPeerId, frame, combat ? DeliveryMethod.ReliableUnordered : delivery)) return false;
                CountSent(frame.Length, 1);
                return true;
            }
            catch (Exception ex) { LastError = "Send failed: " + ex.Message; return false; }
        }

        private static bool IsCombatMessage(MessageType type) => type == MessageType.DamageRequest || type == MessageType.EnemyDamageState || type == MessageType.WeaponFire;
        private void UpdateDiagnostics(float deltaTime)
        {
            lock (diagnosticsLock)
            {
                diagnosticsAccumulator += Math.Max(0f, deltaTime);
                if (diagnosticsAccumulator < 1f) return;
                var elapsed = diagnosticsAccumulator;
                diagnosticsAccumulator = 0f;
                SentBytesPerSecond = sentBytesWindow / elapsed;
                ReceivedBytesPerSecond = receivedBytesWindow / elapsed;
                SnapshotSendRate = sentSnapshotsWindow / elapsed;
                SnapshotReceiveRate = receivedSnapshotsWindow / elapsed;
                PacketSendRate = sentPacketsWindow / elapsed;
                PacketReceiveRate = receivedPacketsWindow / elapsed;
                sentBytesWindow = receivedBytesWindow = sentPacketsWindow = receivedPacketsWindow = 0;
                sentSnapshotsWindow = receivedSnapshotsWindow = 0;
            }
        }

        private void CountSent(int frameBytes, int recipients)
        {
            if (recipients <= 0) return;
            lock (diagnosticsLock)
            {
                var bytes = (long)frameBytes * recipients;
                sentBytesWindow += bytes;
                TotalBytesSent += bytes;
                sentPacketsWindow += recipients;
            }
        }

        private void CountReceived(int frameBytes)
        {
            lock (diagnosticsLock)
            {
                receivedBytesWindow += frameBytes;
                TotalBytesReceived += frameBytes;
                receivedPacketsWindow++;
            }
        }

        private bool ObserveSnapshot(uint playerId, uint tick)
        {
            uint previous;
            if (lastSnapshotTickByPlayer.TryGetValue(playerId, out previous))
            {
                var delta = unchecked(tick - previous);
                if (!SnapshotTickPolicy.IsNewer(tick, previous)) return false;
                if (delta > 1) lostSnapshots += delta - 1;
            }
            lastSnapshotTickByPlayer[playerId] = tick;
            observedSnapshots++;
            return true;
        }

        private void ResetDiagnostics()
        {
            worldEpoch = 0;
            lastSnapshotTickByPlayer.Clear();
            latestLifecycleByPlayer.Clear();
            lifecycleEventTickByPlayer.Clear();
            snapshotFreshness.Clear();
            lastLatencyByPeer.Clear();
            latencyWindow.Clear();
            sentBytesWindow = receivedBytesWindow = sentPacketsWindow = receivedPacketsWindow = 0;
            sentSnapshotsWindow = receivedSnapshotsWindow = lostSnapshots = observedSnapshots = 0;
            TotalBytesSent = TotalBytesReceived = 0;
            SnapshotSendRate = SnapshotReceiveRate = PacketSendRate = PacketReceiveRate = SentBytesPerSecond = ReceivedBytesPerSecond = jitterEwma = 0f;
            diagnosticsAccumulator = 0f;
        }

        private static string BuildConnectionKey(string password)
        {
            if (string.IsNullOrEmpty(password)) return DefaultConnectionKey;
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(DefaultConnectionKey + "\n" + password));
                var builder = new StringBuilder(digest.Length * 2);
                foreach (var value in digest) builder.Append(value.ToString("x2"));
                return builder.ToString();
            }
        }

        private static byte[] EncodeWelcome(uint id, int playerLimit)
        {
            using (var stream = new MemoryStream(5))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(id);
                writer.Write((byte)playerLimit);
                return stream.ToArray();
            }
        }

        private static string CreateSessionToken()
        {
            var bytes = new byte[SessionHandshakeCodec.SessionTokenHexLength / 2];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            var builder = new StringBuilder(SessionHandshakeCodec.SessionTokenHexLength);
            foreach (var value in bytes) builder.Append(value.ToString("x2"));
            return builder.ToString();
        }

        private bool IsPlayerIdConnected(uint playerId)
        {
            foreach (var id in playerIds.Values) if (id == playerId) return true;
            return false;
        }

        private static string SanitizeName(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) value = fallback;
            value = value.Trim();
            // Never through the middle of an emoji, nor with half of one inside:
            // the handshake refuses broken text and the player could not join.
            var clean = new StringBuilder(24);
            for (var i = 0; i < value.Length; i++)
            {
                var pair = char.IsSurrogatePair(value, i);
                if (!pair && (char.IsSurrogate(value[i]) || char.IsControl(value[i]))) continue;
                if (clean.Length + (pair ? 2 : 1) > 24) break;
                clean.Append(value[i]); if (pair) clean.Append(value[++i]);
            }
            var name = clean.ToString().Trim();
            return name.Length != 0 ? name : fallback;
        }

        private void SetStatus(string status) { StatusChanged?.Invoke(status); }

        private void HandlePeerConnected(TransportPeer peer)
        {
            if (isHost)
            {
                if (ConnectedPeerCount > maxPlayers - 1 && !reconnectReservations.HasLiveReservation(networkTimeSeconds))
                {
                    peer.Disconnect();
                    return;
                }
                var id = nextPlayerId++;
                playerIds[peer] = id;
                pendingPlayerHandshakes[peer] = networkTimeSeconds;
                playerNames[id] = "Player " + id;
                // Publish the roster entry only after Hello is validated.
                SetStatus("Peer connected from " + peer.Address + ". Waiting for player handshake.");
            }
            else
            {
                hostPeer = peer;
                connectAttemptPending = false;
                Send(hostPeer, MessageType.Hello, SessionHandshakeCodec.EncodeHello(localPlayerName, clientSessionToken), DeliveryMethod.ReliableOrdered);
                SetStatus("Connected to host. Handshaking...");
            }
        }

        private void HandlePeerDisconnected(TransportPeer peer, DisconnectCause cause)
        {
            var kicked = pendingKicks.Remove(peer);
            pendingPlayerHandshakes.Remove(peer);
            if (isHost)
            {
                uint id;
                if (playerIds.TryGetValue(peer, out id))
                {
                    string token; PlayerSnapshot last;
                    if (cause == DisconnectCause.Lost && !kicked && sessionTokenByPlayer.TryGetValue(id, out token) && players.TryGetValue(id, out last))
                        reconnectReservations.Store(token, id, last.PlayerName, last, networkTimeSeconds + ReconnectReservationSeconds);
                    else ForgetSeat(id);
                    sessionTokenByPlayer.Remove(id);
                    playerIds.Remove(peer);
                    playerNames.Remove(id);
                    players.Remove(id);
                    lastSnapshotTickByPlayer.Remove(id);
                    playerSnapshotHistory.Remove(id);
                    lastAcceptedMovementAt.Remove(id);
                    snapshotFreshness.Remove(id);
                    var payload = BitConverter.GetBytes(id);
                    var frame = Frame(MessageType.PlayerLeft, payload);
                    CountSent(frame.Length, ConnectedPeerCount);
                    steamTransport.SendToAll(frame, DeliveryMethod.ReliableOrdered);
                    PlayerLeft?.Invoke(id);
                }
                lastLatencyByPeer.Remove(peer);
            }
            else if (peer == hostPeer || (hostPeer == null && connectAttemptPending))
            {
                LoseSession(cause == DisconnectCause.Closed ? "The host closed the room." : cause == DisconnectCause.Removed ?
                    "The host removed you from the room." : "The connection to the host dropped.", cause == DisconnectCause.Lost);
                return;
            }
            steamPeerMap.Remove(peer.SteamPeerId);
        }

        private void RemoveExpiredPlayerHandshakes()
        {
            expiredHandshakePeers.Clear();
            foreach (var pair in pendingPlayerHandshakes)
                if (networkTimeSeconds - pair.Value >= PlayerHandshakeTimeoutSeconds)
                    expiredHandshakePeers.Add(pair.Key);

            for (var i = 0; i < expiredHandshakePeers.Count; i++)
            {
                var peer = expiredHandshakePeers[i];
                uint playerId;
                pendingPlayerHandshakes.Remove(peer);
                if (playerIds.TryGetValue(peer, out playerId))
                {
                    playerIds.Remove(peer);
                    playerNames.Remove(playerId);
                    players.Remove(playerId);
                }
                SetStatus("Player handshake timed out for " + peer.Address + ". Check the connection and try again.");
                try { peer.Disconnect(); }
                catch (Exception ex) { LastError = "Could not disconnect an unresponsive peer: " + ex.Message; }
            }
            expiredHandshakePeers.Clear();
        }

        private void ClearDisconnectedRemotePlayers()
        {
            disconnectedRemotePlayerIds.Clear();
            foreach (var playerId in players.Keys)
                if (playerId != localPlayerId) disconnectedRemotePlayerIds.Add(playerId);
            for (var i = 0; i < disconnectedRemotePlayerIds.Count; i++)
            {
                var playerId = disconnectedRemotePlayerIds[i];
                players.Remove(playerId);
                latestLifecycleByPlayer.Remove(playerId);
                lastSnapshotTickByPlayer.Remove(playerId);
                snapshotFreshness.Remove(playerId);
                playerSnapshotHistory.Remove(playerId);
                lastAcceptedMovementAt.Remove(playerId);
                authoritativeVitalsInitialized.Remove(playerId);
                PlayerLeft?.Invoke(playerId);
            }
            disconnectedRemotePlayerIds.Clear();
        }

        private void HandleNetworkLatencyUpdate(TransportPeer peer, int latency)
        {
            latencyWindow.Add(latency);
            int previous;
            if (lastLatencyByPeer.TryGetValue(peer, out previous))
            {
                var variation = Math.Abs(latency - previous);
                jitterEwma = jitterEwma == 0f ? variation : jitterEwma * 0.75f + variation * 0.25f;
            }
            lastLatencyByPeer[peer] = latency;
        }

        private bool EnqueueNetworkEvent(Action callback, int payloadBytes = 0, TransportPeer peer = null, byte[] packet = null)
        {
            if (callback == null && packet == null || payloadBytes < 0 || payloadBytes > MaximumPendingNetworkBytes) return false;
            lock (pendingNetworkEventsLock)
            {
                if (pendingNetworkEvents.Count >= MaximumPendingNetworkEvents ||
                    pendingNetworkBytes > MaximumPendingNetworkBytes - payloadBytes) return false;
                pendingNetworkEvents.Enqueue(new PendingNetworkEvent { Callback = callback, PayloadBytes = payloadBytes, Peer = peer, Packet = packet });
                pendingNetworkBytes += payloadBytes;
                return true;
            }
        }

        private void DrainPendingNetworkEvents()
        {
            var processed = 0;
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            // Preserve reliable FIFO events; spread bulk baselines over frames. A
            // few slow events must not add up to a hitch, but a queue that grows has
            // to be worked off: a full one costs the peer its connection.
            int waiting; lock (pendingNetworkEventsLock) waiting = pendingNetworkEvents.Count;
            int minimum = waiting > 64 ? 16 : 4; double budget = waiting > 1024 ? 6d : 3d;
            while (processed < 512)
            {
                if (processed >= minimum && (System.Diagnostics.Stopwatch.GetTimestamp() - started) *
                    (1000d / System.Diagnostics.Stopwatch.Frequency) >= budget) break;
                PendingNetworkEvent pending;
                lock (pendingNetworkEventsLock)
                {
                    if (pendingNetworkEvents.Count == 0) break;
                    pending = pendingNetworkEvents.Dequeue();
                    pendingNetworkBytes -= pending.PayloadBytes;
                }
                try
                {
                    if (pending.Packet == null) pending.Callback();
                    else { CountReceived(pending.Packet.Length); Process(pending.Peer, pending.Packet); }
                }
                catch (Exception ex) { LastError = "Network event processing failed: " + ex.Message; }
                processed++;
            }
        }

        public void Stop() { Stop(false); }

        private void Stop(bool keepSeat)
        {
            lostSessionToken = null;
            nextLatencySample = 0f;
            pendingKicks.Clear();
            kickedSessionTokens.Clear();
            respawnMovementGraceUntil.Clear();
            sceneSnapshotSyncReady = true;
            localSnapshotsDuringBarrier = false;
            clientEverWelcomed = false;
            connectAttemptPending = false;
            lock (snapshotPumpLock)
            {
                snapshotPumpEnabled = false;
                System.Threading.Interlocked.Exchange(ref latestLocalSnapshot, null);
                snapshotPumpHeartbeatElapsed = 0d;
                snapshotTick = 0;
            }
            if (steamTransport != null)
            {
                try { if (keepSeat) steamTransport.Abandon(); else steamTransport.Dispose(); }
                catch (Exception ex) { LastError = "Steam stop failed: " + ex.Message; }
                steamTransport = null;
            }
            IsSteamSession = false;
#if BLOODLINK_LOCAL_TEST
            IsLocalTestSession = false;
#endif
            steamPeerMap.Clear();
            lock (pendingNetworkEventsLock)
            {
                pendingNetworkEvents.Clear();
                pendingNetworkBytes = 0;
            }
            IsRunning = false;
            IsConnected = false;
            isHost = false;
            hostPeer = null;
            ListenPort = 0;
            localPlayerId = 1;
            nextPlayerId = 2;
            networkTimeSeconds = 0f;
            sequence = 0;
            playerIds.Clear();
            pendingPlayerHandshakes.Clear();
            playerNames.Clear();
            sessionTokenByPlayer.Clear();
            reconnectReservations.Clear();
            players.Clear();
            playerSnapshotHistory.Clear();
            authoritativeVitalsInitialized.Clear();
            lastSnapshotTickByPlayer.Clear();
            lastAcceptedMovementAt.Clear();
            lock (predictionLock) predictedLocalPositionsByTick.Clear();
            ResetDiagnostics();
            clientSessionToken = null;
        }

        public void Dispose() { Stop(); }
    }
}

