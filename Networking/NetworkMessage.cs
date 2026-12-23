using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    public enum MessageType : byte
    {
        Hello = 1,
        Welcome = 2,
        PlayerSnapshot = 3,
        Ping = 4,
        Pong = 5,
        Disconnect = 6,
        PlayerLeft = 7,
        DiscoveryRequest = 8,
        DiscoveryResponse = 9,
        DamageRequest = 10,
        EnemySnapshot = 11,
        LevelTransition = 12,
        PlayerLifecycle = 13,
        CheckpointEvent = 14,
        WeaponFire = 15,
        JoinSessionState = 16,
        EnemyDamageState = 17,
        LevelProgression = 18,
        PlayerAnimation = 19,
        // 20 and 22 reserved: coins and rockets are PlayerProjectile now.
        SprayProjectile = 21,
        PlayerVitalsRequest = 23,
        TeamMarker = 24,
        EnemyProjectileSnapshot = 25,
        EnemyExplosion = 26,
        DoorState = 27,
        DoorRequest = 28,
        WeaponPickupRequest = 29,
        WeaponPickupGrant = 30,
        EnemyDespawn = 31,
        EnemyProjectileParryRequest = 32,
        EnemyProjectileParryResult = 33,
        BonusPickupRequest = 34,
        BonusPickup = 35,
        WorldMutationRequest = 36,
        WorldMutation = 37,
        WorldAudio = 38,
        ItemRequest = 39,
        ItemState = 40,
        ResyncRequest = 41,
        SceneObjectRequest = 42,
        SceneObjectState = 43,
        EnemyPresence = 44,
        SessionRules = 45,
        LevelExit = 46,
        EncounterRecovery = 47,
        ChessSession = 48,
        ManualRecoveryRequest = 49,
        PlayerProfile = 50,
        Kicked = 51,
        PlayerMovementRule = 52,
        ChessArrival = 53,
        PlayerBlood = 54,
        // 55 reserved: removed replay camera stream.
        MechanismRequest = 56,
        MechanismState = 57,
        EnemyVisualState = 58,
        PropForceRequest = 59,
        Voice = 60,
        WorldInputRequest = 61,
        WorldInputCommit = 62,
        RoomStreamRequest = 63,
        RoomStreamState = 64,
        SecretMissionRequest = 65,
        SecretMissionUnlock = 66,
        CheatRequest = 67,
        CheatReply = 68,
        ArenaReleased = 69,
        ReplayCamera = 70,
        NextDestination = 71,
        SceneChangeRequest = 72,
        PartyRestart = 73,
        TramState = 74,
        TramCommand = 75,
        RestartRequest = 76,
        PhysicalShockwave = 77,
        PuzzleRequest = 78,
        PuzzleState = 79,
        BloodFillerState = 80,
        CoinMechanismRequest = 81,
        CoinMechanismCommit = 82,
        PrimeAttackEffect = 83,
        WorldMechanismState = 84,
        HookEventRequest = 85,
        FraudAttackState = 86,
        TraversalClaim = 87,
        WaveParryRequest = 88,
        PlayerProjectile = 89,
        PlayerStatus = 90,
        WeaponPickupAvailability = 91,
        CyberGrindState = 92,
        ChatMessage = 93,
        NativeEventRelay = 94,
        V2ChaseExit = 95,
        Fire = 96,
        Minigame = 97
    }

    public sealed class NetworkMessage
    {
        // 102: Fraud attack flags byte (owner-relative Pincer), enemy explosion
        // root identity "<root>|<child>" (112-byte names), one event per burst,
        // retired enemy projectile IDs appended to projectile snapshots.
        // 105: health causes and hard-damage ceilings, player status events,
        // untouchable flag, enemy look byte, moving sound anchors, effect trails,
        // owner-driven player projectiles, native weapon variations, shared gasoline.
        public const byte CurrentProtocolVersion = 106;
        public const int HeaderLength = 16;
        public const int MaximumPayloadLength = 1024 * 1024;
        private const uint Magic = 0x4B4C4242; // "BBLK" as little-endian bytes.

        public byte ProtocolVersion { get; }
        public MessageType Type { get; }
        public uint Sequence { get; }
        public ushort WorldEpoch { get; }
        public byte[] Payload { get; }

        public NetworkMessage(MessageType type, uint sequence, byte[] payload, ushort worldEpoch = 0)
            : this(CurrentProtocolVersion, type, sequence, payload, worldEpoch)
        {
        }

        private NetworkMessage(byte protocolVersion, MessageType type, uint sequence, byte[] payload, ushort worldEpoch)
        {
            if (payload == null) throw new ArgumentNullException(nameof(payload));
            if (payload.Length > MaximumPayloadLength) throw new ArgumentOutOfRangeException(nameof(payload));
            ProtocolVersion = protocolVersion;
            Type = type;
            Sequence = sequence; WorldEpoch = worldEpoch;
            Payload = payload;
        }

        public byte[] Encode()
        {
            // Every packet of the session passes here: one array, no stream.
            var data = new byte[HeaderLength + Payload.Length];
            Write32(data, 0, Magic);
            data[4] = ProtocolVersion;
            data[5] = (byte)Type;
            data[6] = (byte)WorldEpoch; data[7] = (byte)(WorldEpoch >> 8);
            Write32(data, 8, Sequence);
            Write32(data, 12, (uint)Payload.Length);
            Buffer.BlockCopy(Payload, 0, data, HeaderLength, Payload.Length);
            return data;
        }
        private static void Write32(byte[] data, int offset, uint value)
        { data[offset] = (byte)value; data[offset + 1] = (byte)(value >> 8); data[offset + 2] = (byte)(value >> 16); data[offset + 3] = (byte)(value >> 24); }
        private static uint Read32(byte[] data, int offset) =>
            (uint)(data[offset] | data[offset + 1] << 8 | data[offset + 2] << 16 | data[offset + 3] << 24);

        public static NetworkMessage Decode(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < HeaderLength) throw new InvalidDataException("Packet is shorter than the protocol header.");

            if (Read32(data, 0) != Magic) throw new InvalidDataException("Invalid Bloodlink packet magic.");
            var version = data[4];
            if (version != CurrentProtocolVersion) throw new InvalidDataException("Unsupported Bloodlink protocol version.");
            var type = (MessageType)data[5];
            if (!Known[data[5]]) throw new InvalidDataException("Unknown Bloodlink message type.");
            var payloadLength = Read32(data, 12);
            if (payloadLength > MaximumPayloadLength || payloadLength != data.Length - HeaderLength)
                throw new InvalidDataException("Invalid Bloodlink payload length.");
            var payload = new byte[payloadLength];
            Buffer.BlockCopy(data, HeaderLength, payload, 0, payload.Length);
            return new NetworkMessage(version, type, Read32(data, 8), payload, (ushort)(data[6] | data[7] << 8));
        }
        private static readonly bool[] Known = KnownTypes();
        private static bool[] KnownTypes()
        {
            var known = new bool[256];
            foreach (MessageType type in Enum.GetValues(typeof(MessageType))) known[(byte)type] = true;
            return known;
        }
    }
}




