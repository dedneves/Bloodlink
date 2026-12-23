using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Enemies;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(Punch), "ParryProjectile")]
    internal static class RemoteEnemyProjectileParryPatch
    {
        private static bool Prefix(Punch __instance, Projectile proj)
        {
            if (proj != null && proj.GetComponent<RemoteEnemyProjectile>() != null)
            {
                // The arm, flash, stamina and heal are this player's own, right now,
                // as in Punch.ParryProjectile. Only the shot waits for the host.
                var plugin = BloodlinkPlugin.Instance;
                if (plugin != null && plugin.RequestEnemyProjectileParry(proj))
                {
                    __instance.anim.Play("Hook", 0, 0.065f);
                    __instance.Parry();
                }
                return false;
            }
            return true;
        }
    }

    // Unity can deliver trigger callbacks to disabled MonoBehaviours. Disabling
    // Projectile.Update alone does not stop its local explosion/destruction.
    // Keep its collider for parry detection; only the host resolves impacts.
    [HarmonyPatch(typeof(Projectile), "Collided")]
    internal static class RemoteProjectileCollisionAuthorityPatch
    {
        private static bool Prefix(Projectile __instance) => __instance.GetComponent<RemoteEnemyProjectile>() == null;
    }
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.Explode))]
    internal static class RemoteProjectileExplosionAuthorityPatch
    {
        private static bool Prefix(Projectile __instance) => __instance.GetComponent<RemoteEnemyProjectile>() == null;
    }
    [HarmonyPatch(typeof(Projectile), "CollidedWithPortal")]
    internal static class RemoteProjectilePortalCollisionAuthorityPatch
    {
        private static bool Prefix(Projectile __instance) => __instance.GetComponent<RemoteEnemyProjectile>() == null;
    }
}
