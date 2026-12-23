using System;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    public enum PlayerVitalsAction : byte
    {
        Damage = 1,
        Heal = 2,
        Respawn = 3,
        // Red soul orb: 200 health, above the ordinary limit.
        SuperCharge = 4,
        // Hard damage pushed the sender below their own health. Only lowers.
        Reduce = 5
    }

    public sealed class PlayerVitalsRequest
    {
        public uint Sequence;
        public uint SnapshotTick;
        public PlayerVitalsAction Action;
        public ushort Amount;
        // What the sender's hard damage still lets them heal up to.
        public ushort Ceiling = PlayerVitalsPolicy.MaximumHealth;
        // NewMovement.GetHurt(invincible: true): shares the post-hit immunity.
        public bool GrantsImmunity;
    }

    public static class PlayerVitalsRequestCodec
    {
        public const int EncodedLength = 14;

        public static byte[] Encode(uint sequence, uint snapshotTick, PlayerVitalsAction action, int amount,
            int ceiling = PlayerVitalsPolicy.MaximumHealth, bool grantsImmunity = false)
        {
            if (!IsValid(sequence, snapshotTick, action, amount, ceiling)) throw new ArgumentOutOfRangeException(nameof(amount));
            using (var stream = new MemoryStream(EncodedLength))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(sequence);
                writer.Write(snapshotTick);
                writer.Write((byte)action);
                writer.Write((ushort)amount);
                writer.Write((ushort)ceiling);
                writer.Write(grantsImmunity ? (byte)1 : (byte)0);
                return stream.ToArray();
            }
        }

        public static PlayerVitalsRequest Decode(byte[] payload)
        {
            if (payload == null || payload.Length != EncodedLength) throw new InvalidDataException("Invalid player vitals request length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var sequence = reader.ReadUInt32();
                var snapshotTick = reader.ReadUInt32();
                var action = (PlayerVitalsAction)reader.ReadByte();
                var amount = reader.ReadUInt16();
                var ceiling = reader.ReadUInt16();
                var flags = reader.ReadByte();
                if (flags > 1 || !IsValid(sequence, snapshotTick, action, amount, ceiling))
                    throw new InvalidDataException("Invalid player vitals request values.");
                return new PlayerVitalsRequest { Sequence = sequence, SnapshotTick = snapshotTick, Action = action,
                    Amount = amount, Ceiling = ceiling, GrantsImmunity = flags == 1 };
            }
        }

        private static bool IsValid(uint sequence, uint snapshotTick, PlayerVitalsAction action, int amount, int ceiling)
        {
            if (sequence == 0 || snapshotTick == 0 || ceiling < 0 || ceiling > PlayerVitalsPolicy.MaximumHealth || amount < 1) return false;
            switch (action)
            {
                case PlayerVitalsAction.Damage:
                case PlayerVitalsAction.Reduce: return amount <= PlayerVitalsPolicy.MaximumHealth;
                case PlayerVitalsAction.Heal: return amount <= 1000;
                case PlayerVitalsAction.Respawn:
                case PlayerVitalsAction.SuperCharge: return amount == 1;
                default: return false;
            }
        }
    }
}
