using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    [HarmonyPatch(typeof(Bonus), "OnTriggerEnter")]
    internal static class SecretBonusReplicationPatch
    {
        // Multiple soul orbs can share a physics step (for example when a room
        // is reactivated). Keep one identity per instance instead of a single
        // static slot that a second trigger could overwrite. A list keyed by
        // reference also remains usable after native pickup destroys the orb.
        private static readonly List<KeyValuePair<Bonus, SecretBonusLocation>> pendingHostPickups = new List<KeyValuePair<Bonus, SecretBonusLocation>>();
        private static bool applyingRemotePickup;
        internal static void Reset() => pendingHostPickups.Clear();

        private static void RemovePending(Bonus bonus)
        {
            for (var i = pendingHostPickups.Count - 1; i >= 0; i--)
                if (ReferenceEquals(pendingHostPickups[i].Key, bonus)) pendingHostPickups.RemoveAt(i);
        }
        private static bool TakePending(Bonus bonus, out SecretBonusLocation location)
        {
            for (var i = pendingHostPickups.Count - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(pendingHostPickups[i].Key, bonus)) continue;
                location = pendingHostPickups[i].Value;
                pendingHostPickups.RemoveAt(i);
                return true;
            }
            location = null;
            return false;
        }

        internal static bool IsActivated(Bonus bonus)
        {
            return bonus != null && bonus.activated;
        }

        internal static bool ApplyRemotePickup(Bonus bonus, Collider playerCollider)
        {
            if (bonus == null || playerCollider == null) return false;
            applyingRemotePickup = true;
            try { bonus.OnTriggerEnter(playerCollider); }
            finally { applyingRemotePickup = false; }
            // Native pickup destroys the orb; the Unity null comparison is a
            // success signal. A surviving instance must have activated.
            return bonus == null || IsActivated(bonus);
        }

        private static bool Prefix(Bonus __instance, Collider other, out bool __state)
        {
            __state = false;
            RemovePending(__instance);
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || __instance == null || __instance.ghost || __instance.superCharge ||
                __instance.secretNumber < 0 || other == null || !other.CompareTag("Player")) return true;
            __state = IsActivated(__instance);
            if (__state || applyingRemotePickup) return true;
            if (!plugin.IsHost)
            {
                plugin.RequestSecretBonusPickup(__instance);
                return false;
            }
            string sceneName;
            string objectPath;
            byte componentIndex;
            if (!SceneObjectIdentity.TryBuild(__instance, out sceneName, out objectPath, out componentIndex)) return true;
            pendingHostPickups.Add(new KeyValuePair<Bonus, SecretBonusLocation>(__instance, new SecretBonusLocation(sceneName, objectPath, componentIndex, __instance.secretNumber)));
            return true;
        }

        private static void Postfix(Bonus __instance, bool __state)
        {
            SecretBonusLocation identity;
            if (ReferenceEquals(__instance, null) || !TakePending(__instance, out identity)) return;
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost || !plugin.IsConnected || __state || applyingRemotePickup || identity == null) return;
            // Native OnTriggerEnter destroys the orb, so a Unity-null instance
            // here is success, not a rejected pickup.
            bool destroyed = __instance == null;
            if (!destroyed && !IsActivated(__instance)) return;
            plugin.NotifyHostSecretBonusPickedUp(identity);
        }
    }
}

