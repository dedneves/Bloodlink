using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class WeaponFireEvent
    {
        public uint OwnerPlayerId;
        public byte WeaponSlot;
        public byte WeaponVariation;
        public byte FireKind;
        public bool WeaponAlternate;
        public Quaternion AimRotation;
        // Weapon-specific presentation detail: shotgun pump charge (0..3) or
        // hammer impact tier | pump charge << 2. Always <= MaximumDetail.
        public byte Detail;
        // World point resolved by the shooter (hammer impact position).
        public bool HasPoint;
        public Vector3 Point;
    }

    // One resolved native RevolverBeam segment from the shooter: the primary
    // shot, every sharpshooter ricochet, coin reflection and railcannon beam.
    public sealed class WeaponBeamEvent
    {
        public uint OwnerPlayerId;
        public byte WeaponSlot;
        public byte WeaponVariation;
        public bool WeaponAlternate;
        // The segment leaves the shooter's own gun (not a ricochet/coin copy).
        public bool Primary;
        // The segment ends on a surface/target instead of at maximum range.
        public bool HitSurface;
        // Native prefab root name without "(Clone)"; resolved only against
        // loaded RevolverBeam prefab assets on the viewer.
        public string PrefabName;
        public Vector3 Start;
        public Vector3 End;
    }

    // A native Explosion spawned by the shooter's own weapon (rocket, core,
    // malicious beam, pump overcharge, knuckleblaster...). Viewers present it
    // harmless; damage stays on the authoritative damage path.
    public sealed class WeaponExplosionEvent
    {
        public uint OwnerPlayerId;
        public string PrefabName;
        public Vector3 Position;
        public Quaternion Rotation;
        public float MaxSize;
    }

    public enum WeaponEffectKind : byte { Fire = 0, Beam = 1, Explosion = 2 }

    public sealed class WeaponEffectRecord
    {
        public WeaponEffectKind Kind;
        public uint OwnerPlayerId;
        public WeaponFireEvent Fire;
        public WeaponBeamEvent Beam;
        public WeaponExplosionEvent Explosion;
    }

    public static class WeaponFireCodec
    {
        public const byte MaximumFireKind = 10;
        public const byte MaximumDetail = 15;
        public const int MaximumPrefabNameBytes = 48;
        public const float MaximumWorldCoordinate = 100000f;
        public const float MaximumBeamLength = 2000f;
        public const float MaximumExplosionSize = 200f;
        public const int FireRecordLength = 34;
        private const int LegacyRelayLength = 24;
        private const int LegacyFireLength = 20;

        public static bool IsValidWeaponFire(byte weaponSlot, byte fireKind)
        {
            switch (weaponSlot)
            {
                case 1: return fireKind <= 1; // Revolver: normal or alternate shot.
                case 2: return (fireKind >= 2 && fireKind <= 4) || fireKind == 10; // Shotgun: primary, Sinks/core, Saw, hammer impact.
                case 3: return fireKind == 6 || fireKind == 7; // Nailgun: primary, Magnet or Zapper.
                case 4: return fireKind == 5; // Railcannon.
                case 5: return fireKind >= 7 && fireKind <= 9; // Rocket, Cannonball or Napalm.
                default: return false;
            }
        }

        public static byte[] Encode(byte weaponSlot, byte weaponVariation, byte fireKind)
        {
            return Encode(weaponSlot, weaponVariation, fireKind, Quaternion.identity);
        }

        public static byte[] Encode(byte weaponSlot, byte weaponVariation, byte fireKind, Quaternion aimRotation, bool weaponAlternate = false)
        {
            return Encode(new WeaponFireEvent { WeaponSlot = weaponSlot, WeaponVariation = weaponVariation, FireKind = fireKind,
                AimRotation = aimRotation, WeaponAlternate = weaponAlternate });
        }

        public static byte[] Encode(WeaponFireEvent fire) { return EncodeRecord(0, new WeaponEffectRecord { Kind = WeaponEffectKind.Fire, Fire = fire }, false); }
        public static byte[] EncodeBeam(WeaponBeamEvent beam) { return EncodeRecord(0, new WeaponEffectRecord { Kind = WeaponEffectKind.Beam, Beam = beam }, false); }
        public static byte[] EncodeExplosion(WeaponExplosionEvent explosion) { return EncodeRecord(0, new WeaponEffectRecord { Kind = WeaponEffectKind.Explosion, Explosion = explosion }, false); }

        public static byte[] EncodeRelay(uint ownerPlayerId, WeaponFireEvent fire)
        {
            if (fire == null) throw new ArgumentNullException(nameof(fire));
            return EncodeRecord(ownerPlayerId, new WeaponEffectRecord { Kind = WeaponEffectKind.Fire, Fire = fire }, true);
        }

        public static byte[] EncodeRelay(uint ownerPlayerId, byte weaponSlot, byte weaponVariation, byte fireKind, Quaternion aimRotation, bool weaponAlternate = false)
        {
            return EncodeRelay(ownerPlayerId, new WeaponFireEvent
            {
                WeaponSlot = weaponSlot,
                WeaponVariation = weaponVariation,
                FireKind = fireKind,
                AimRotation = aimRotation, WeaponAlternate = weaponAlternate
            });
        }

        public static byte[] EncodeRelay(uint ownerPlayerId, WeaponEffectRecord record) { return EncodeRecord(ownerPlayerId, record, true); }

        private static byte[] EncodeRecord(uint ownerPlayerId, WeaponEffectRecord record, bool relay)
        {
            if (relay && ownerPlayerId == 0) throw new ArgumentOutOfRangeException(nameof(ownerPlayerId));
            if (record == null) throw new ArgumentNullException(nameof(record));
            using (var stream = new MemoryStream(96))
            using (var writer = new BinaryWriter(stream))
            {
                if (relay) writer.Write(ownerPlayerId);
                writer.Write((byte)record.Kind);
                switch (record.Kind)
                {
                    case WeaponEffectKind.Fire: WriteFire(writer, record.Fire); break;
                    case WeaponEffectKind.Beam: WriteBeam(writer, record.Beam); break;
                    case WeaponEffectKind.Explosion: WriteExplosion(writer, record.Explosion); break;
                    default: throw new ArgumentOutOfRangeException(nameof(record), "Unknown weapon effect kind.");
                }
                return stream.ToArray();
            }
        }

        // Strict network decoders.
        public static WeaponEffectRecord DecodeRecord(byte[] payload) { return DecodeRecord(payload, false); }
        public static WeaponEffectRecord DecodeRelayRecord(byte[] payload) { return DecodeRecord(payload, true); }

        private static WeaponEffectRecord DecodeRecord(byte[] payload, bool relay)
        {
            if (payload == null || payload.Length < (relay ? 6 : 2)) throw new InvalidDataException("Invalid weapon effect length.");
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                uint owner = 0;
                if (relay)
                {
                    owner = reader.ReadUInt32();
                    if (owner == 0) throw new InvalidDataException("Invalid relayed weapon effect owner.");
                }
                var kind = (WeaponEffectKind)reader.ReadByte();
                var record = new WeaponEffectRecord { Kind = kind, OwnerPlayerId = owner };
                try
                {
                    switch (kind)
                    {
                        case WeaponEffectKind.Fire: record.Fire = ReadFire(reader); record.Fire.OwnerPlayerId = owner; break;
                        case WeaponEffectKind.Beam: record.Beam = ReadBeam(reader); record.Beam.OwnerPlayerId = owner; break;
                        case WeaponEffectKind.Explosion: record.Explosion = ReadExplosion(reader); record.Explosion.OwnerPlayerId = owner; break;
                        default: throw new InvalidDataException("Unknown weapon effect kind.");
                    }
                }
                catch (EndOfStreamException ex) { throw new InvalidDataException("Truncated weapon effect.", ex); }
                catch (ArgumentException ex) { throw new InvalidDataException("Invalid weapon effect values.", ex); }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing weapon effect data.");
                return record;
            }
        }

        public static WeaponFireEvent Decode(byte[] payload)
        {
            var record = DecodeRecord(payload);
            if (record.Kind != WeaponEffectKind.Fire) throw new InvalidDataException("Weapon effect is not a fire event.");
            return record.Fire;
        }

        // Fire-event decoder for stored replay payloads. Accepts the current
        // relay fire record and the legacy 24-byte relay written before
        // protocol 100. The network path uses DecodeRelayRecord (strict).
        public static WeaponFireEvent DecodeRelay(byte[] payload)
        {
            if (payload != null && payload.Length == LegacyRelayLength) return DecodeLegacyRelay(payload);
            var record = DecodeRelayRecord(payload);
            if (record.Kind != WeaponEffectKind.Fire) throw new InvalidDataException("Weapon effect is not a fire event.");
            return record.Fire;
        }

        private static WeaponFireEvent DecodeLegacyRelay(byte[] payload)
        {
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                var ownerPlayerId = reader.ReadUInt32();
                if (ownerPlayerId == 0) throw new InvalidDataException("Invalid relayed weapon-fire owner.");
                var body = reader.ReadBytes(LegacyFireLength);
                if (body[0] > 5 || body[1] > 8 || body[2] > 9 || !IsValidWeaponFire(body[0], body[2]))
                    throw new InvalidDataException("Invalid weapon-fire event values.");
                var aim = new Quaternion(BitConverter.ToSingle(body, 3), BitConverter.ToSingle(body, 7), BitConverter.ToSingle(body, 11), BitConverter.ToSingle(body, 15));
                if (!IsValidRotation(aim) || body[19] > 1) throw new InvalidDataException("Invalid weapon-fire aim rotation.");
                return new WeaponFireEvent { OwnerPlayerId = ownerPlayerId, WeaponSlot = body[0], WeaponVariation = body[1], FireKind = body[2],
                    AimRotation = NormalizeRotation(aim), WeaponAlternate = body[19] == 1 };
            }
        }

        private static void ValidateFire(WeaponFireEvent fire)
        {
            if (fire == null) throw new ArgumentNullException(nameof(fire));
            if (fire.WeaponSlot > 5) throw new ArgumentOutOfRangeException(nameof(fire.WeaponSlot));
            if (fire.WeaponVariation > 8) throw new ArgumentOutOfRangeException(nameof(fire.WeaponVariation));
            if (fire.FireKind > MaximumFireKind) throw new ArgumentOutOfRangeException(nameof(fire.FireKind));
            if (!IsValidWeaponFire(fire.WeaponSlot, fire.FireKind)) throw new ArgumentException("Fire kind does not belong to this weapon slot.", nameof(fire));
            if (!IsValidRotation(fire.AimRotation)) throw new ArgumentException("Aim rotation must be a finite unit quaternion.", nameof(fire));
            if (fire.Detail > MaximumDetail) throw new ArgumentOutOfRangeException(nameof(fire.Detail));
            if (fire.HasPoint ? !IsValidPosition(fire.Point) : (fire.Point.x != 0f || fire.Point.y != 0f || fire.Point.z != 0f))
                throw new ArgumentException("Fire point is outside supported bounds.", nameof(fire));
        }

        private static void WriteFire(BinaryWriter writer, WeaponFireEvent fire)
        {
            ValidateFire(fire);
            writer.Write(fire.WeaponSlot);
            writer.Write(fire.WeaponVariation);
            writer.Write(fire.FireKind);
            writer.Write(fire.AimRotation.x); writer.Write(fire.AimRotation.y); writer.Write(fire.AimRotation.z); writer.Write(fire.AimRotation.w);
            writer.Write((byte)((fire.WeaponAlternate ? 1 : 0) | (fire.HasPoint ? 2 : 0)));
            writer.Write(fire.Detail);
            WriteVector(writer, fire.Point);
        }

        private static WeaponFireEvent ReadFire(BinaryReader reader)
        {
            var fire = new WeaponFireEvent { WeaponSlot = reader.ReadByte(), WeaponVariation = reader.ReadByte(), FireKind = reader.ReadByte() };
            fire.AimRotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            var flags = reader.ReadByte();
            if ((flags & ~3) != 0) throw new InvalidDataException("Unknown weapon-fire flags.");
            fire.WeaponAlternate = (flags & 1) != 0;
            fire.HasPoint = (flags & 2) != 0;
            fire.Detail = reader.ReadByte();
            fire.Point = ReadVector(reader);
            ValidateFire(fire);
            fire.AimRotation = NormalizeRotation(fire.AimRotation);
            return fire;
        }

        private static void ValidateBeam(WeaponBeamEvent beam)
        {
            if (beam == null) throw new ArgumentNullException(nameof(beam));
            if (beam.WeaponSlot < 1 || beam.WeaponSlot > 5 || beam.WeaponVariation > 8) throw new ArgumentOutOfRangeException(nameof(beam));
            ValidatePrefabName(beam.PrefabName);
            if (!IsValidPosition(beam.Start) || !IsValidPosition(beam.End)) throw new ArgumentException("Beam points are outside supported bounds.", nameof(beam));
            var length = (beam.End - beam.Start).sqrMagnitude;
            if (length < 0.0001f || length > MaximumBeamLength * MaximumBeamLength) throw new ArgumentException("Beam length is outside supported bounds.", nameof(beam));
        }

        private static void WriteBeam(BinaryWriter writer, WeaponBeamEvent beam)
        {
            ValidateBeam(beam);
            writer.Write(beam.WeaponSlot);
            writer.Write(beam.WeaponVariation);
            writer.Write((byte)((beam.WeaponAlternate ? 1 : 0) | (beam.Primary ? 2 : 0) | (beam.HitSurface ? 4 : 0)));
            WriteName(writer, beam.PrefabName);
            WriteVector(writer, beam.Start);
            WriteVector(writer, beam.End);
        }

        private static WeaponBeamEvent ReadBeam(BinaryReader reader)
        {
            var beam = new WeaponBeamEvent { WeaponSlot = reader.ReadByte(), WeaponVariation = reader.ReadByte() };
            var flags = reader.ReadByte();
            if ((flags & ~7) != 0) throw new InvalidDataException("Unknown weapon-beam flags.");
            beam.WeaponAlternate = (flags & 1) != 0;
            beam.Primary = (flags & 2) != 0;
            beam.HitSurface = (flags & 4) != 0;
            beam.PrefabName = ReadName(reader);
            beam.Start = ReadVector(reader);
            beam.End = ReadVector(reader);
            ValidateBeam(beam);
            return beam;
        }

        private static void ValidateExplosion(WeaponExplosionEvent explosion)
        {
            if (explosion == null) throw new ArgumentNullException(nameof(explosion));
            ValidatePrefabName(explosion.PrefabName);
            if (!IsValidPosition(explosion.Position) || !IsValidRotation(explosion.Rotation) ||
                !Finite(explosion.MaxSize) || explosion.MaxSize <= 0f || explosion.MaxSize > MaximumExplosionSize)
                throw new ArgumentException("Explosion state is outside supported bounds.", nameof(explosion));
        }

        private static void WriteExplosion(BinaryWriter writer, WeaponExplosionEvent explosion)
        {
            ValidateExplosion(explosion);
            WriteName(writer, explosion.PrefabName);
            WriteVector(writer, explosion.Position);
            writer.Write(explosion.Rotation.x); writer.Write(explosion.Rotation.y); writer.Write(explosion.Rotation.z); writer.Write(explosion.Rotation.w);
            writer.Write(explosion.MaxSize);
        }

        private static WeaponExplosionEvent ReadExplosion(BinaryReader reader)
        {
            var explosion = new WeaponExplosionEvent { PrefabName = ReadName(reader), Position = ReadVector(reader) };
            explosion.Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            explosion.MaxSize = reader.ReadSingle();
            ValidateExplosion(explosion);
            explosion.Rotation = NormalizeRotation(explosion.Rotation);
            return explosion;
        }

        public static bool IsValidPrefabName(string name)
        {
            if (string.IsNullOrEmpty(name) || Encoding.UTF8.GetByteCount(name) > MaximumPrefabNameBytes) return false;
            for (var i = 0; i < name.Length; i++) if (char.IsControl(name[i])) return false;
            return true;
        }

        private static void ValidatePrefabName(string name)
        {
            if (!IsValidPrefabName(name)) throw new ArgumentException("Invalid native prefab name.", nameof(name));
        }

        private static void WriteName(BinaryWriter writer, string name)
        {
            var bytes = Encoding.UTF8.GetBytes(name);
            writer.Write((byte)bytes.Length);
            writer.Write(bytes);
        }

        private static string ReadName(BinaryReader reader)
        {
            var length = reader.ReadByte();
            if (length == 0 || length > MaximumPrefabNameBytes) throw new InvalidDataException("Invalid native prefab name length.");
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length) throw new EndOfStreamException();
            try { return new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException ex) { throw new InvalidDataException("Invalid native prefab name encoding.", ex); }
        }

        // Host-side plausibility checks for client-reported presentation.
        public static bool IsFirePointNearShooter(WeaponFireEvent fire, Vector3 shooterPosition, float maximumDistance = 20f)
        {
            if (fire == null) return false;
            if (!fire.HasPoint) return true;
            return IsValidPosition(shooterPosition) && (fire.Point - shooterPosition).sqrMagnitude <= maximumDistance * maximumDistance;
        }

        public static bool IsBeamNearShooter(WeaponBeamEvent beam, Vector3 shooterPosition, float primaryDistance = 25f, float secondaryDistance = 1500f)
        {
            if (beam == null || !IsValidPosition(shooterPosition)) return false;
            var limit = beam.Primary ? primaryDistance : secondaryDistance;
            return (beam.Start - shooterPosition).sqrMagnitude <= limit * limit;
        }

        public static bool IsExplosionNearShooter(WeaponExplosionEvent explosion, Vector3 shooterPosition, float maximumDistance = 1500f)
        {
            if (explosion == null || !IsValidPosition(shooterPosition)) return false;
            return (explosion.Position - shooterPosition).sqrMagnitude <= maximumDistance * maximumDistance;
        }

        public static bool IsPlausibleAimRotation(Quaternion aimRotation, Quaternion snapshotRotation, float maximumDifferenceDegrees = 120f)
        {
            if (!IsValidRotation(aimRotation) || !IsValidRotation(snapshotRotation) ||
                !Finite(maximumDifferenceDegrees) || maximumDifferenceDegrees < 0f || maximumDifferenceDegrees > 180f) return false;
            var aim = NormalizeRotation(aimRotation);
            var snapshot = NormalizeRotation(snapshotRotation);
            var dot = Math.Abs((double)aim.x * snapshot.x + (double)aim.y * snapshot.y + (double)aim.z * snapshot.z + (double)aim.w * snapshot.w);
            dot = Math.Min(1d, Math.Max(0d, dot));
            var difference = 2d * Math.Acos(dot) * (180d / Math.PI);
            return difference <= maximumDifferenceDegrees;
        }

        private static bool IsValidRotation(Quaternion value)
        {
            if (!Finite(value.x) || !Finite(value.y) || !Finite(value.z) || !Finite(value.w)) return false;
            var magnitude = value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w;
            return magnitude >= 0.25f && magnitude <= 2.25f;
        }

        private static bool IsValidPosition(Vector3 value)
        {
            return Finite(value.x) && Finite(value.y) && Finite(value.z) &&
                Math.Abs(value.x) <= MaximumWorldCoordinate && Math.Abs(value.y) <= MaximumWorldCoordinate && Math.Abs(value.z) <= MaximumWorldCoordinate;
        }

        private static Quaternion NormalizeRotation(Quaternion value)
        {
            var inverseMagnitude = 1f / (float)Math.Sqrt(value.x * value.x + value.y * value.y + value.z * value.z + value.w * value.w);
            return new Quaternion(value.x * inverseMagnitude, value.y * inverseMagnitude, value.z * inverseMagnitude, value.w * inverseMagnitude);
        }

        private static void WriteVector(BinaryWriter writer, Vector3 value) { writer.Write(value.x); writer.Write(value.y); writer.Write(value.z); }
        private static Vector3 ReadVector(BinaryReader reader) { return new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()); }
        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
