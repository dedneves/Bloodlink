using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class PlayerLifecycleUpdate
    {
        public uint PlayerId { get; private set; }
        public ushort Health { get; private set; }
        public bool IsDead { get; private set; }
        public uint SnapshotTick { get; private set; }
        public PlayerVitalsCause Cause { get; private set; }
        // EnemyExplosionEvent.Sequence of the blast behind an EnemyBlast hit.
        public uint Blast { get; private set; }

        internal PlayerLifecycleUpdate(uint playerId, ushort health, bool isDead, uint snapshotTick, PlayerVitalsCause cause = PlayerVitalsCause.Sync, uint blast = 0)
        {
            Blast = blast;
            PlayerId = playerId;
            Health = health;
            IsDead = isDead;
            SnapshotTick = snapshotTick;
            Cause = cause;
        }
    }

    public static class PlayerLifecycleCodec
    {
        public static byte[] Encode(uint playerId, ushort health, bool isDead, uint snapshotTick,
            PlayerVitalsCause cause = PlayerVitalsCause.Sync, uint blast = 0)
        {
            if (playerId == 0) throw new ArgumentOutOfRangeException(nameof(playerId));
            if (health > 200) throw new ArgumentOutOfRangeException(nameof(health));
            if (cause > PlayerVitalsCause.EnemyBlast) throw new ArgumentOutOfRangeException(nameof(cause));
            using (var stream = new MemoryStream(16))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(playerId);
                writer.Write(health);
                writer.Write(isDead);
                writer.Write(snapshotTick);
                writer.Write((byte)cause);
                writer.Write(blast);
                return stream.ToArray();
            }
        }

        public static PlayerLifecycleUpdate Decode(byte[] payload)
        {
            if (payload == null || payload.Length != 16) throw new InvalidDataException("Invalid player lifecycle payload length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var playerId = reader.ReadUInt32();
                var health = reader.ReadUInt16();
                var dead = reader.ReadBoolean();
                var snapshotTick = reader.ReadUInt32();
                var cause = (PlayerVitalsCause)reader.ReadByte();
                var blast = reader.ReadUInt32();
                if (playerId == 0 || health > 200 || cause > PlayerVitalsCause.EnemyBlast) throw new InvalidDataException("Invalid player lifecycle values.");
                return new PlayerLifecycleUpdate(playerId, health, dead, snapshotTick, cause, blast);
            }
        }
    }
}
