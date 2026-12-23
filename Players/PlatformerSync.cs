using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // 4-S and the clash mode cheat play a second body: PlatformerMovement, seen
    // from outside, unarmed and killed by a single touch. NewMovement is
    // switched off meanwhile, so it knows neither where the player is nor that
    // they died.
    internal static class PlatformerSync
    {
        // PlayerTracker.ChangeToFPS puts the first-person body this far above.
        private static readonly Vector3 bodyOffset = Vector3.up * 1.5f;
        private static Camera view;
        private static Vector3 start;
        private static Quaternion startRotation;
        private static bool hasStart;

        private static PlatformerMovement Body
        {
            get
            {
                if (!MonoSingleton<PlayerTracker>.TryGetInstance(out var tracker) || tracker == null || tracker.playerType != PlayerType.Platformer) return null;
                return tracker.pmov;
            }
        }
        internal static bool Active => Body != null;
        internal static Vector3 Position => Body.transform.position + bodyOffset;

        internal static Camera View
        {
            get
            {
                var body = Body;
                if (body == null) return null;
                if (view == null && body.platformerCamera != null) view = body.platformerCamera.GetComponentInChildren<Camera>(true);
                return view;
            }
        }

        internal static bool TryDescribe(out Vector3 position, out Quaternion rotation, out Vector3 velocity, out byte flags)
        {
            position = velocity = default; rotation = Quaternion.identity; flags = 0;
            var body = Body;
            if (body == null) { hasStart = false; return false; }
            position = Position;
            rotation = Quaternion.Euler(0f, body.playerModel != null ? body.playerModel.eulerAngles.y : body.transform.eulerAngles.y, 0f);
            if (!hasStart) { hasStart = true; start = body.transform.position; startRotation = rotation; }
            if (body.rb != null) velocity = body.rb.velocity;
            flags = PlayerMovementFlags.Platformer;
            if (body.boost) flags |= PlayerMovementFlags.Boosting;
            if (body.sliding) flags |= PlayerMovementFlags.Sliding;
            if (body.groundCheck != null && body.groundCheck.onGround) flags |= PlayerMovementFlags.Grounded;
            if (body.dead || body.invincible) flags |= PlayerMovementFlags.Untouchable;
            return true;
        }

        // What an enemy does to this body natively, instead of taking health.
        internal static bool TakeHit(bool burned = false)
        {
            var body = Body;
            if (body == null) return false;
            if (burned) body.Burn(); else body.Explode();
            return true;
        }

        // CheckPoint.OnRespawn, only the part about this player: the level and
        // whoever is still running through it stay as they are.
        internal static bool Respawn()
        {
            var body = Body;
            if (body == null) return false;
            var checkpoint = MonoSingleton<StatsManager>.Instance != null ? MonoSingleton<StatsManager>.Instance.currentCheckPoint : null;
            var position = checkpoint != null ? checkpoint.transform.position : hasStart ? start : body.transform.position;
            var rotation = checkpoint != null ? checkpoint.transform.rotation * Quaternion.Euler(0f, checkpoint.additionalSpawnRotation, 0f) : startRotation;
            if (body.GetComponentInParent<GoreZone>() != null) body.transform.parent = null;
            body.transform.position = position;
            if (body.rb != null) { body.rb.position = position; body.rb.velocity = Vector3.zero; }
            if (body.playerModel != null) body.playerModel.rotation = rotation;
            body.gameObject.SetActive(true);
            if (body.freeCamera) body.ResetCamera(rotation.eulerAngles.y);
            body.SnapCamera();
            body.Respawn();
            return true;
        }

        internal static void LeaveForExit()
        {
            if (Active) MonoSingleton<PlayerTracker>.Instance.ChangeToFPS();
        }

        internal static void Reset() { view = null; hasStart = false; }
    }

    // Natively this death reloads the checkpoint for the whole level. In co-op
    // nobody else may lose their progress to it, and the ordinary co-op death
    // never sees it, so the player stayed gone for good.
    [HarmonyPatch(typeof(PlatformerMovement), "DeathOver")]
    internal static class PlatformerDeathPatch
    {
        private static bool Prefix()
        {
            var plugin = BloodlinkPlugin.Instance;
            return plugin == null || !plugin.IsConnected || !plugin.RespawnPlatformer();
        }
    }
}
