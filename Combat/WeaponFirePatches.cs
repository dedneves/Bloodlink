using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal static class WeaponFirePatchRelay
    {
        internal static void Fire(byte kind, byte detail = 0)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin != null) plugin.NotifyLocalWeaponFire(kind, detail, false, Vector3.zero);
        }

        internal static void FireAt(byte kind, byte detail, Vector3 point)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin != null) plugin.NotifyLocalWeaponFire(kind, detail, true, point);
        }
    }

    // Shooter-side capture of what the native weapon code actually resolved:
    // every RevolverBeam segment (ricochets, coin reflections, rail beams) and
    // every Explosion created by the local player's own weapons. Viewers draw
    // these with the same native prefabs in a harmless, visual-only form.
    internal static class LocalWeaponEffectCapture
    {
        private struct BeamHit { internal string Name; internal Vector3 Point; internal float Time; }
        private static readonly BeamHit[] beamHits = new BeamHit[16];
        private static int beamHitCursor;
        private static readonly int[] explosionRoots = new int[16];
        private static int explosionRootCursor;

        internal static bool IsLocalWeapon(GameObject weapon)
        {
            if (weapon == null || !MonoSingleton<GunControl>.TryGetInstance(out var gun) || gun == null) return false;
            // Dual-wield duplicates live under the same GunControl.
            return weapon == gun.currentWeapon || weapon.transform.IsChildOf(gun.transform);
        }

        private static bool IsRemotePresentation(Component component)
        {
            return component.GetComponentInParent<RemoteWeaponEffectMarker>(true) != null ||
                component.GetComponentInParent<Enemies.RemoteEnemyExplosionLifetime>(true) != null ||
                component.GetComponentInParent<RemotePlayerVisual>(true) != null;
        }

        private static void Describe(GameObject weapon, out byte slot, out byte variation, out bool alternate)
        {
            if (NativeWeapon.TryDescribe(weapon, out slot, out variation, out alternate)) return;
            if (MonoSingleton<GunControl>.TryGetInstance(out var gun) && gun != null)
            {
                slot = WeaponInventoryPolicy.ToNetworkSlot(gun.currentSlotIndex);
                variation = NativeWeapon.CurrentVariation(gun);
            }
            if (weapon.TryGetComponent<WeaponIdentifier>(out var identifier) && identifier.alternateVersion) alternate = true;
        }

        // RevolverBeam.Start has finished: Shoot() (or the coin for a fake
        // reflection beam) has written the final LineRenderer endpoints.
        internal static void OnBeamStarted(RevolverBeam beam)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || beam == null || beam.beamType == BeamType.Enemy ||
                beam.beamType == BeamType.MaliciousFace || !IsLocalWeapon(beam.sourceWeapon) || IsRemotePresentation(beam)) return;
            var line = beam.lr != null ? beam.lr : beam.GetComponent<LineRenderer>();
            if (line == null || line.positionCount < 2) return;
            var start = line.GetPosition(0);
            var end = line.GetPosition(line.positionCount - 1);
            if (!line.useWorldSpace) { start = line.transform.TransformPoint(start); end = line.transform.TransformPoint(end); }
            var name = PlayerWeaponResources.NativePrefabName(beam.gameObject.name);
            if (!WeaponFireCodec.IsValidPrefabName(name) || (end - start).sqrMagnitude < 0.0001f) return;
            Describe(beam.sourceWeapon, out var slot, out var variation, out var alternate);
            if (slot < 1 || slot > 5) return;
            var camera = MonoSingleton<CameraController>.TryGetInstance(out var cc) && cc != null ? cc.transform.position : start;
            var primary = (beam.transform.position - camera).sqrMagnitude < 4f;
            // A miss is drawn to transform + forward * 1000 by native Shoot().
            var hitSurface = (end - beam.transform.position).sqrMagnitude < 990f * 990f;
            if (hitSurface && beam.hitParticle != null && beam.hitParticle.GetComponentInChildren<Explosion>(true) != null)
            {
                // The viewer spawns this hit particle with the beam; do not
                // also relay the Explosion it instantiates on this machine.
                beamHits[beamHitCursor] = new BeamHit { Name = beam.hitParticle.name, Point = end, Time = Time.unscaledTime };
                beamHitCursor = (beamHitCursor + 1) % beamHits.Length;
            }
            plugin.NotifyLocalWeaponBeam(new WeaponBeamEvent
            {
                WeaponSlot = slot, WeaponVariation = variation, WeaponAlternate = alternate,
                Primary = primary, HitSurface = hitSurface, PrefabName = name, Start = start, End = end
            });
        }

        // Prefix of Explosion.Start: sourceWeapon and the per-shot size
        // changes (big/charged/overpump) are set, globalSizeMulti is not yet.
        internal static void OnExplosionStarting(Explosion explosion)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || explosion == null || explosion.enemy) return;
            if (!IsLocalWeapon(explosion.sourceWeapon) && !explosion.playerProjectileForceDirection.HasValue) return;
            if (IsRemotePresentation(explosion)) return;
            // The instantiated prefab root is the closest "(Clone)" ancestor.
            var root = explosion.transform;
            var current = explosion.transform;
            for (var depth = 0; current != null && depth < 8; depth++, current = current.parent)
                if (current.name.EndsWith("(Clone)", System.StringComparison.Ordinal)) { root = current; break; }
            var id = root.GetInstanceID();
            for (var i = 0; i < explosionRoots.Length; i++) if (explosionRoots[i] == id) return;
            explosionRoots[explosionRootCursor] = id;
            explosionRootCursor = (explosionRootCursor + 1) % explosionRoots.Length;
            var name = PlayerWeaponResources.NativePrefabName(root.name);
            if (!WeaponFireCodec.IsValidPrefabName(name)) return;
            for (var i = 0; i < beamHits.Length; i++)
            {
                var hit = beamHits[i];
                if (hit.Name == name && Time.unscaledTime - hit.Time < 1f && (hit.Point - root.position).sqrMagnitude < 16f) return;
            }
            var first = root.GetComponentInChildren<Explosion>(true) ?? explosion;
            var size = first.maxSize;
            if (float.IsNaN(size) || size <= 0f || size > WeaponFireCodec.MaximumExplosionSize) return;
            plugin.NotifyLocalWeaponExplosion(new WeaponExplosionEvent
            {
                PrefabName = name, Position = root.position, Rotation = root.rotation, MaxSize = size
            });
        }

        internal static void Reset()
        {
            for (var i = 0; i < beamHits.Length; i++) beamHits[i] = default;
            for (var i = 0; i < explosionRoots.Length; i++) explosionRoots[i] = 0;
        }
    }

    [HarmonyPatch(typeof(Revolver), "Shoot")]
    internal static class RevolverFirePatch
    {
        private static void Postfix(int shotType) { WeaponFirePatchRelay.Fire((byte)(shotType == 2 ? 1 : 0)); }
    }

    [HarmonyPatch(typeof(Shotgun), "Shoot")]
    internal static class ShotgunFirePatch
    {
        // Shoot() resets primaryCharge for the pump variant before returning.
        private static void Prefix(Shotgun __instance, out byte __state)
        { __state = (byte)(__instance != null && __instance.variation == 1 ? Mathf.Clamp(__instance.primaryCharge, 0, 3) : 0); }
        private static void Postfix(byte __state) { WeaponFirePatchRelay.Fire(2, __state); }
    }

    [HarmonyPatch(typeof(Shotgun), "ShootSinks")]
    internal static class ShotgunSinksFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(3); }
    }

    [HarmonyPatch(typeof(Shotgun), "ShootSaw", new[] { typeof(bool) })]
    internal static class ShotgunSawFirePatch
    {
        // noSaw: the charge ends without a saw leaving the gun.
        private static void Postfix(bool noSaw) { if (!noSaw) WeaponFirePatchRelay.Fire(4); }
    }

    [HarmonyPatch(typeof(ShotgunHammer), "ImpactEffects")]
    internal static class ShotgunHammerImpactFirePatch
    {
        // Same impact point as the native ImpactEffects(); it resets
        // primaryCharge, so read everything before it runs.
        private static void Prefix(ShotgunHammer __instance)
        {
            if (__instance == null || !MonoSingleton<CameraController>.TryGetInstance(out var cc) || cc == null) return;
            var eye = cc.GetDefaultPos();
            var point = __instance.hitPosition != Vector3.zero
                ? __instance.hitPosition - (__instance.hitPosition - eye).normalized
                : eye + __instance.direction * 2.5f;
            var tier = __instance.forceWeakHit ? 0 : Mathf.Clamp(__instance.tier, 0, 2);
            var detail = (byte)(tier | (Mathf.Clamp(__instance.primaryCharge, 0, 3) << 2));
            WeaponFirePatchRelay.FireAt(10, detail, point);
        }
    }

    [HarmonyPatch(typeof(ShotgunHammer), "ThrowNade")]
    internal static class ShotgunHammerNadeFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(3); }
    }

    [HarmonyPatch(typeof(ShotgunHammer), "ShootSaw", new[] { typeof(bool) })]
    internal static class ShotgunHammerSawFirePatch
    {
        private static void Postfix(bool noSaw) { if (!noSaw) WeaponFirePatchRelay.Fire(4); }
    }

    [HarmonyPatch(typeof(Railcannon), "Shoot")]
    internal static class RailcannonFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(5); }
    }

    [HarmonyPatch(typeof(Nailgun), "Shoot")]
    internal static class NailgunFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(6); }
    }

    [HarmonyPatch(typeof(Nailgun), "ShootMagnet")]
    internal static class NailgunMagnetFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(7); }
    }

    [HarmonyPatch(typeof(Nailgun), "ShootZapper")]
    internal static class NailgunZapperFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(7, 1); }
    }

    [HarmonyPatch(typeof(RocketLauncher), "Shoot")]
    internal static class RocketLauncherFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(7); }
    }

    [HarmonyPatch(typeof(RocketLauncher), "ShootCannonball")]
    internal static class RocketCannonballFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(8); }
    }

    [HarmonyPatch(typeof(RocketLauncher), "ShootNapalm")]
    internal static class RocketNapalmFirePatch
    {
        private static void Postfix() { WeaponFirePatchRelay.Fire(9); }
    }

    [HarmonyPatch(typeof(RevolverBeam), "Start")]
    internal static class LocalWeaponBeamCapturePatch
    {
        private static void Postfix(RevolverBeam __instance) { LocalWeaponEffectCapture.OnBeamStarted(__instance); }
    }

    [HarmonyPatch(typeof(Explosion), "Start")]
    internal static class LocalWeaponExplosionCapturePatch
    {
        private static void Prefix(Explosion __instance) { LocalWeaponEffectCapture.OnExplosionStarting(__instance); }
    }

    // Remote weapon presentations are harmless by construction (harmless=true,
    // zero damage). Refuse the native hit routine outright as well, on host
    // and clients, so a cosmetic copy can never damage, push or break anything.
    [HarmonyPatch(typeof(Explosion), "Collide")]
    internal static class RemoteWeaponExplosionCollideGuard
    {
        private static bool Prefix(Explosion __instance)
        {
            return __instance == null || __instance.GetComponentInParent<RemoteWeaponEffectMarker>(true) == null;
        }
    }
}
