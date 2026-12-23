using System;
using System.IO;
using System.Linq;
using System.Text;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new Vector3(0, 0, 0);
        public float sqrMagnitude => x * x + y * y + z * z;
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public override bool Equals(object o) => o is Vector3 v && v == this;
        public override int GetHashCode() => x.GetHashCode() ^ y.GetHashCode() ^ z.GetHashCode();
    }
    public struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0, 0, 0, 1);
    }
}

namespace ULTRAKILL.Bloodlink.Networking
{
    // Fields WeaponFireCodec reads; the real type lives in NetworkService.cs.
    public sealed class PlayerSnapshot
    {
        public Vector3 Position;
        public Quaternion ViewRotation = Quaternion.identity;
        public byte MovementFlags;
        public byte WeaponSlot;
        public byte WeaponVariation;
        public string WeaponName;
        public ulong WeaponInventoryMask;
    }
}

internal static class WeaponPresentationChecks
{
    private static int checks;
    private static void Check(bool value, string message) { checks++; if (!value) throw new Exception("FAILED: " + message); }
    private static void Reject(Action action, string message)
    {
        try { action(); }
        catch (InvalidDataException) { checks++; return; }
        catch (ArgumentException) { checks++; return; }
        throw new Exception("Accepted invalid data: " + message);
    }

    private static readonly Quaternion Aim = new Quaternion(0f, 0.38268343f, 0f, 0.9238795f);

    private static void Main()
    {
        Check(NetworkMessage.CurrentProtocolVersion == 106, "wire format change bumps the protocol to 106");
        FireRecords();
        BeamRecords();
        ExplosionRecords();
        RelayAndLegacy();
        HostPlausibility();
        Console.WriteLine("PASS Bloodlink.WeaponPresentationChecks (" + checks + " checks)");
    }

    private static void FireRecords()
    {
        for (byte slot = 0; slot <= 6; slot++)
            for (byte kind = 0; kind <= 11; kind++)
            {
                var valid = (slot == 1 && kind <= 1) || (slot == 2 && (kind == 2 || kind == 3 || kind == 4 || kind == 10)) ||
                    (slot == 3 && (kind == 6 || kind == 7)) || (slot == 4 && kind == 5) || (slot == 5 && kind >= 7 && kind <= 9);
                Check(WeaponFireCodec.IsValidWeaponFire(slot, kind) == valid, "fire kind table slot " + slot + " kind " + kind);
                if (valid)
                {
                    var decoded = WeaponFireCodec.Decode(WeaponFireCodec.Encode(slot, 3, kind, Aim, slot == 2));
                    Check(decoded.WeaponSlot == slot && decoded.FireKind == kind && decoded.WeaponVariation == 3 && decoded.WeaponAlternate == (slot == 2) &&
                        !decoded.HasPoint && decoded.Detail == 0, "fire round trip slot " + slot + " kind " + kind);
                }
                else Reject(() => WeaponFireCodec.Encode(slot, 0, kind, Aim), "spoofed fire kind slot " + slot + " kind " + kind);
            }

        var hammer = new WeaponFireEvent { WeaponSlot = 2, WeaponVariation = 1, FireKind = 10, AimRotation = Aim, WeaponAlternate = true,
            Detail = 2 | (3 << 2), HasPoint = true, Point = new Vector3(12.5f, -3f, 400f) };
        var payload = WeaponFireCodec.Encode(hammer);
        Check(payload.Length == WeaponFireCodec.FireRecordLength, "fire record has a fixed 34-byte length");
        var read = WeaponFireCodec.Decode(payload);
        Check(read.FireKind == 10 && read.Detail == 14 && read.HasPoint && read.Point == hammer.Point && read.WeaponAlternate,
            "hammer impact keeps tier, pump charge and impact point");
        Check(Math.Abs(read.AimRotation.y - Aim.y) < 1e-6f && Math.Abs(read.AimRotation.w - Aim.w) < 1e-6f, "aim survives");

        var pump = WeaponFireCodec.Decode(WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 2, WeaponVariation = 1, FireKind = 2, AimRotation = Aim, Detail = 3 }));
        Check(pump.Detail == 3, "pump overcharge detail survives (no pellets on the viewer)");

        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 2, FireKind = 2, AimRotation = Aim, Detail = 16 }), "detail above 15");
        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 2, FireKind = 2, AimRotation = Aim, Point = new Vector3(1, 0, 0) }), "point without HasPoint");
        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 2, FireKind = 10, AimRotation = Aim, HasPoint = true, Point = new Vector3(float.NaN, 0, 0) }), "NaN point");
        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 2, FireKind = 10, AimRotation = Aim, HasPoint = true, Point = new Vector3(200000f, 0, 0) }), "far point");
        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 1, FireKind = 0, AimRotation = new Quaternion(0, 0, 0, 0) }), "zero aim");
        Reject(() => WeaponFireCodec.Encode(new WeaponFireEvent { WeaponSlot = 1, FireKind = 0, WeaponVariation = 9, AimRotation = Aim }), "variation 9");

        var flags = (byte[])payload.Clone(); flags[20] |= 4;
        Reject(() => WeaponFireCodec.Decode(flags), "unknown fire flag bit");
        var detail = (byte[])payload.Clone(); detail[21] = 16;
        Reject(() => WeaponFireCodec.Decode(detail), "decoded detail above 15");
        var noPoint = (byte[])payload.Clone(); noPoint[20] &= 0xFD;
        Reject(() => WeaponFireCodec.Decode(noPoint), "decoded point without HasPoint");
        var crossSlot = (byte[])payload.Clone(); crossSlot[1] = 3;
        Reject(() => WeaponFireCodec.Decode(crossSlot), "decoded hammer kind on the nailgun slot");
        for (var n = 0; n < payload.Length; n++) Reject(() => WeaponFireCodec.Decode(payload.Take(n).ToArray()), "truncated fire " + n);
        Reject(() => WeaponFireCodec.Decode(payload.Concat(new byte[] { 0 }).ToArray()), "trailing fire byte");
        Reject(() => WeaponFireCodec.Decode(null), "null fire payload");
    }

    private static WeaponBeamEvent Beam() => new WeaponBeamEvent
    {
        WeaponSlot = 1, WeaponVariation = 2, WeaponAlternate = false, Primary = false, HitSurface = true,
        PrefabName = "Revolver Beam Super", Start = new Vector3(10f, 2f, 30f), End = new Vector3(40f, 2f, 70f)
    };

    private static void BeamRecords()
    {
        var beam = Beam();
        var payload = WeaponFireCodec.EncodeBeam(beam);
        var record = WeaponFireCodec.DecodeRecord(payload);
        Check(record.Kind == WeaponEffectKind.Beam && record.Beam.PrefabName == beam.PrefabName && record.Beam.Start == beam.Start &&
            record.Beam.End == beam.End && record.Beam.HitSurface && !record.Beam.Primary && record.Beam.WeaponVariation == 2,
            "ricochet beam segment round trip");
        var primary = Beam(); primary.Primary = true; primary.WeaponSlot = 4; primary.WeaponAlternate = true; primary.HitSurface = false;
        var p2 = WeaponFireCodec.DecodeRecord(WeaponFireCodec.EncodeBeam(primary)).Beam;
        Check(p2.Primary && p2.WeaponAlternate && !p2.HitSurface && p2.WeaponSlot == 4, "beam flags round trip");
        Reject(() => WeaponFireCodec.Decode(payload), "a beam record is not a fire event");

        foreach (var name in new[] { null, "", new string('x', 49), "Beam\nName", "Beam\u0000" })
        {
            var bad = Beam(); bad.PrefabName = name;
            Reject(() => WeaponFireCodec.EncodeBeam(bad), "invalid beam prefab name");
        }
        var maxName = Beam(); maxName.PrefabName = new string('x', 48);
        Check(WeaponFireCodec.DecodeRecord(WeaponFireCodec.EncodeBeam(maxName)).Beam.PrefabName.Length == 48, "48-byte prefab name accepted");
        var zero = Beam(); zero.End = zero.Start;
        Reject(() => WeaponFireCodec.EncodeBeam(zero), "zero-length beam");
        var huge = Beam(); huge.End = new Vector3(10f, 2f, 2031f);
        Reject(() => WeaponFireCodec.EncodeBeam(huge), "beam longer than 2000");
        var nan = Beam(); nan.Start = new Vector3(float.PositiveInfinity, 0, 0);
        Reject(() => WeaponFireCodec.EncodeBeam(nan), "non-finite beam");
        var slot0 = Beam(); slot0.WeaponSlot = 0;
        Reject(() => WeaponFireCodec.EncodeBeam(slot0), "beam slot 0");
        var slot6 = Beam(); slot6.WeaponSlot = 6;
        Reject(() => WeaponFireCodec.EncodeBeam(slot6), "beam slot 6");

        var flags = (byte[])payload.Clone(); flags[3] |= 8;
        Reject(() => WeaponFireCodec.DecodeRecord(flags), "unknown beam flag bit");
        var length0 = (byte[])payload.Clone(); length0[4] = 0;
        Reject(() => WeaponFireCodec.DecodeRecord(length0), "zero name length");
        var length49 = (byte[])payload.Clone(); length49[4] = 49;
        Reject(() => WeaponFireCodec.DecodeRecord(length49), "oversized name length");
        var utf8 = (byte[])payload.Clone(); utf8[5] = 0xFF;
        Reject(() => WeaponFireCodec.DecodeRecord(utf8), "invalid UTF-8 prefab name");
        for (var n = 0; n < payload.Length; n++) Reject(() => WeaponFireCodec.DecodeRecord(payload.Take(n).ToArray()), "truncated beam " + n);
        Reject(() => WeaponFireCodec.DecodeRecord(payload.Concat(new byte[] { 1 }).ToArray()), "trailing beam byte");
    }

    private static WeaponExplosionEvent Explosion() => new WeaponExplosionEvent
    {
        PrefabName = "Explosion Malicious Railcannon", Position = new Vector3(-50f, 10f, 220f), Rotation = Aim, MaxSize = 12.5f
    };

    private static void ExplosionRecords()
    {
        var payload = WeaponFireCodec.EncodeExplosion(Explosion());
        var record = WeaponFireCodec.DecodeRecord(payload);
        Check(record.Kind == WeaponEffectKind.Explosion && record.Explosion.PrefabName == "Explosion Malicious Railcannon" &&
            record.Explosion.MaxSize == 12.5f && record.Explosion.Position == new Vector3(-50f, 10f, 220f), "weapon explosion round trip");
        foreach (var size in new[] { 0f, -1f, float.NaN, float.PositiveInfinity, 200.5f })
        {
            var bad = Explosion(); bad.MaxSize = size;
            Reject(() => WeaponFireCodec.EncodeExplosion(bad), "explosion size " + size);
        }
        var rotation = Explosion(); rotation.Rotation = new Quaternion(0, 0, 0, 0);
        Reject(() => WeaponFireCodec.EncodeExplosion(rotation), "zero explosion rotation");
        var position = Explosion(); position.Position = new Vector3(0, float.NaN, 0);
        Reject(() => WeaponFireCodec.EncodeExplosion(position), "NaN explosion position");
        for (var n = 0; n < payload.Length; n++) Reject(() => WeaponFireCodec.DecodeRecord(payload.Take(n).ToArray()), "truncated explosion " + n);
        Reject(() => WeaponFireCodec.DecodeRecord(payload.Concat(new byte[] { 1 }).ToArray()), "trailing explosion byte");
        var kind = (byte[])payload.Clone(); kind[0] = 3;
        Reject(() => WeaponFireCodec.DecodeRecord(kind), "unknown weapon effect kind");
    }

    private static void RelayAndLegacy()
    {
        var fire = new WeaponFireEvent { WeaponSlot = 2, WeaponVariation = 1, FireKind = 2, AimRotation = Aim, WeaponAlternate = true, Detail = 2 };
        var relay = WeaponFireCodec.EncodeRelay(7, fire);
        Check(relay.Length == WeaponFireCodec.FireRecordLength + 4, "relay adds the owner id");
        var relayed = WeaponFireCodec.DecodeRelayRecord(relay);
        Check(relayed.OwnerPlayerId == 7 && relayed.Fire.OwnerPlayerId == 7 && relayed.Fire.Detail == 2 && relayed.Fire.WeaponAlternate, "relayed fire keeps owner and detail");
        Check(WeaponFireCodec.DecodeRelay(relay).OwnerPlayerId == 7, "replay decoder reads current relay fire");
        var beamRelay = WeaponFireCodec.DecodeRelayRecord(WeaponFireCodec.EncodeRelay(9, new WeaponEffectRecord { Kind = WeaponEffectKind.Beam, Beam = Beam() }));
        Check(beamRelay.Kind == WeaponEffectKind.Beam && beamRelay.Beam.OwnerPlayerId == 9, "relayed beam keeps owner");
        var explosionRelay = WeaponFireCodec.DecodeRelayRecord(WeaponFireCodec.EncodeRelay(9, new WeaponEffectRecord { Kind = WeaponEffectKind.Explosion, Explosion = Explosion() }));
        Check(explosionRelay.Kind == WeaponEffectKind.Explosion && explosionRelay.Explosion.OwnerPlayerId == 9, "relayed explosion keeps owner");
        Reject(() => WeaponFireCodec.EncodeRelay(0, fire), "zero relay owner");
        var zeroOwner = (byte[])relay.Clone(); zeroOwner[0] = zeroOwner[1] = zeroOwner[2] = zeroOwner[3] = 0;
        Reject(() => WeaponFireCodec.DecodeRelayRecord(zeroOwner), "decoded zero relay owner");
        Reject(() => WeaponFireCodec.DecodeRecord(relay), "relay payload is not a client request");

        // Pre-protocol-100 relay as stored in older replay files.
        var legacy = new byte[24];
        BitConverter.GetBytes(5u).CopyTo(legacy, 0);
        legacy[4] = 1; legacy[5] = 0; legacy[6] = 1;
        BitConverter.GetBytes(Aim.x).CopyTo(legacy, 7); BitConverter.GetBytes(Aim.y).CopyTo(legacy, 11);
        BitConverter.GetBytes(Aim.z).CopyTo(legacy, 15); BitConverter.GetBytes(Aim.w).CopyTo(legacy, 19);
        legacy[23] = 1;
        var old = WeaponFireCodec.DecodeRelay(legacy);
        Check(old.OwnerPlayerId == 5 && old.WeaponSlot == 1 && old.FireKind == 1 && old.WeaponAlternate, "legacy replay fire still decodes");
        Reject(() => WeaponFireCodec.DecodeRelayRecord(legacy), "network decoder refuses the legacy layout");
        var legacyBad = (byte[])legacy.Clone(); legacyBad[6] = 7;
        Reject(() => WeaponFireCodec.DecodeRelay(legacyBad), "legacy cross-slot fire kind");
    }

    private static void HostPlausibility()
    {
        var player = new Vector3(10f, 0f, 30f);
        var primary = Beam(); primary.Primary = true; primary.Start = new Vector3(10f, 1.5f, 31f);
        Check(WeaponFireCodec.IsBeamNearShooter(primary, player), "primary beam starts at the shooter");
        primary.Start = new Vector3(10f, 1.5f, 90f);
        Check(!WeaponFireCodec.IsBeamNearShooter(primary, player), "primary beam far from the shooter is refused");
        var ricochet = Beam(); ricochet.Start = new Vector3(400f, 0f, 30f);
        Check(WeaponFireCodec.IsBeamNearShooter(ricochet, player), "ricochet/coin segment may start away from the shooter");
        ricochet.Start = new Vector3(4000f, 0f, 30f);
        Check(!WeaponFireCodec.IsBeamNearShooter(ricochet, player), "segment outside the play radius is refused");
        var explosion = Explosion(); explosion.Position = new Vector3(10f, 0f, 1700f);
        Check(!WeaponFireCodec.IsExplosionNearShooter(explosion, player), "explosion outside the play radius is refused");
        explosion.Position = new Vector3(10f, 0f, 300f);
        Check(WeaponFireCodec.IsExplosionNearShooter(explosion, player), "rocket explosion downrange accepted");
        var hammer = new WeaponFireEvent { WeaponSlot = 2, FireKind = 10, AimRotation = Aim, HasPoint = true, Point = new Vector3(10f, 1.5f, 36f) };
        Check(WeaponFireCodec.IsFirePointNearShooter(hammer, player), "hammer impact within reach");
        hammer.Point = new Vector3(10f, 1.5f, 80f);
        Check(!WeaponFireCodec.IsFirePointNearShooter(hammer, player), "hammer impact out of reach refused");
        Check(WeaponFireCodec.IsFirePointNearShooter(new WeaponFireEvent { WeaponSlot = 1, AimRotation = Aim }, player), "pointless fire unaffected");
    }
}
