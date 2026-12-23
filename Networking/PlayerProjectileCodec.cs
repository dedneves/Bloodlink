using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum PlayerProjectileKind : byte
    { Coin = 1, Saw = 2, HeatedSaw = 3, Chainsaw = 4, Rocket = 5, Cannonball = 6, Core = 7, Drill = 8, Magnet = 9, Zapper = 10 }

    internal enum PlayerProjectilePhase : byte { Birth = 0, Motion = 1, Removal = 2 }

    // What the owner's copy looks like beyond its pose. Bits a kind does not
    // use stay zero.
    [Flags]
    internal enum PlayerProjectileLook : byte
    {
        None = 0,
        Frozen = 1,    // rocket held by Freezeframe; coin in its split-shot flash
        Charged = 2,   // rocket levelled up; coin worth two hits
        Attached = 4,  // drill boring into an enemy; zapper clamped to one
        Hidden = 8,    // chainsaw buried in its owner
        Spent = 16,    // coin that can no longer be hit
        Broken = 32    // removal: it shattered here, it did not just expire
    }

    internal struct PlayerProjectileState
    {
        internal uint Id, Sequence;
        internal PlayerProjectileKind Kind;
        internal byte Variation;
        internal bool Alternate;
        internal PlayerProjectileLook Look;
        internal Vector3 Position, Velocity;
        internal Quaternion Rotation;
    }

    // Everything one player has in the air travels together: owner, phase and
    // count, then one fixed record per projectile.
    internal static class PlayerProjectileCodec
    {
        internal const int HeaderLength = 6, RecordLength = 43;
        // One unfragmented datagram.
        internal const int MaximumRecords = 24;
        private const byte AlternateBit = 8;

        internal static byte[] Encode(uint owner, PlayerProjectilePhase phase, List<PlayerProjectileState> states, int first, int count)
        {
            if (owner == 0 || phase > PlayerProjectilePhase.Removal || states == null || count < 1 || count > MaximumRecords ||
                first < 0 || first + count > states.Count) throw new ArgumentOutOfRangeException(nameof(count));
            using (var stream = new MemoryStream(HeaderLength + count * RecordLength)) using (var writer = new BinaryWriter(stream))
            {
                writer.Write(owner); writer.Write((byte)phase); writer.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    var state = states[first + i];
                    if (!IsValid(state)) throw new ArgumentOutOfRangeException(nameof(states), "Player projectile is outside supported bounds.");
                    writer.Write(state.Id); writer.Write(state.Sequence); writer.Write((byte)state.Kind);
                    writer.Write((byte)(state.Variation | (state.Alternate ? AlternateBit : 0))); writer.Write((byte)state.Look);
                    writer.Write(state.Position.x); writer.Write(state.Position.y); writer.Write(state.Position.z);
                    writer.Write(Pack(state.Rotation.x)); writer.Write(Pack(state.Rotation.y)); writer.Write(Pack(state.Rotation.z)); writer.Write(Pack(state.Rotation.w));
                    writer.Write(state.Velocity.x); writer.Write(state.Velocity.y); writer.Write(state.Velocity.z);
                }
                return stream.ToArray();
            }
        }

        internal static void Decode(byte[] payload, out uint owner, out PlayerProjectilePhase phase, List<PlayerProjectileState> states)
        {
            states.Clear();
            if (payload == null || payload.Length < HeaderLength + RecordLength) throw new InvalidDataException("Invalid player projectile length.");
            using (var stream = new MemoryStream(payload, false)) using (var reader = new BinaryReader(stream))
            {
                owner = reader.ReadUInt32(); phase = (PlayerProjectilePhase)reader.ReadByte(); int count = reader.ReadByte();
                if (owner == 0 || phase > PlayerProjectilePhase.Removal || count < 1 || count > MaximumRecords ||
                    payload.Length != HeaderLength + count * RecordLength) throw new InvalidDataException("Invalid player projectile header.");
                for (int i = 0; i < count; i++)
                {
                    var state = new PlayerProjectileState { Id = reader.ReadUInt32(), Sequence = reader.ReadUInt32(), Kind = (PlayerProjectileKind)reader.ReadByte() };
                    byte weapon = reader.ReadByte();
                    if (weapon > 15) throw new InvalidDataException("Invalid player projectile weapon.");
                    state.Variation = (byte)(weapon & 7); state.Alternate = (weapon & AlternateBit) != 0;
                    state.Look = (PlayerProjectileLook)reader.ReadByte();
                    state.Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    state.Rotation = new Quaternion(Unpack(reader.ReadInt16()), Unpack(reader.ReadInt16()), Unpack(reader.ReadInt16()), Unpack(reader.ReadInt16()));
                    state.Velocity = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    if (!IsValid(state)) throw new InvalidDataException("Invalid player projectile state.");
                    states.Add(state);
                }
            }
        }

        private static short Pack(float value) => (short)Math.Round(Math.Max(-1f, Math.Min(1f, value)) * 32767f);
        private static float Unpack(short value) => value / 32767f;
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        internal static bool IsValid(PlayerProjectileState state)
        {
            var p = state.Position; var v = state.Velocity; var r = state.Rotation;
            float norm = r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w;
            return state.Id != 0 && state.Sequence != 0 && state.Kind >= PlayerProjectileKind.Coin && state.Kind <= PlayerProjectileKind.Zapper &&
                state.Variation <= 7 && (byte)state.Look < 64 &&
                Finite(p.x) && Finite(p.y) && Finite(p.z) && Math.Abs(p.x) <= 100000f && Math.Abs(p.y) <= 100000f && Math.Abs(p.z) <= 100000f &&
                Finite(v.x) && Finite(v.y) && Finite(v.z) && v.x * v.x + v.y * v.y + v.z * v.z <= 2000f * 2000f &&
                Finite(norm) && Math.Abs(norm - 1f) <= .02f;
        }
    }

    // Per-owner identity/revision window. A late motion packet cannot resurrect
    // a removed projectile or turn an existing one into a different prefab.
    internal sealed class PlayerProjectileLedger
    {
        internal const int MaximumLive = 96;
        private readonly AttackRevisionWindow revisions = new AttackRevisionWindow();
        private readonly Dictionary<uint, PlayerProjectileKind> live = new Dictionary<uint, PlayerProjectileKind>();
        internal bool Accept(PlayerProjectilePhase phase, PlayerProjectileState state)
        {
            if (live.TryGetValue(state.Id, out var kind)) { if (kind != state.Kind) return false; }
            else if (phase == PlayerProjectilePhase.Motion || (phase == PlayerProjectilePhase.Birth && live.Count >= MaximumLive)) return false;
            if (!revisions.Accept(state.Id, state.Sequence)) return false;
            if (phase == PlayerProjectilePhase.Removal) live.Remove(state.Id); else live[state.Id] = state.Kind;
            return true;
        }
    }
}
