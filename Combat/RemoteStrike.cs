using System;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    // Enemy damage code rewards and measures "the player": the arm and body of
    // whoever runs it. While the host resolves a guest's hit, that must be the
    // guest: the host's own arm may be missing or dead (native code then throws
    // and the hit is lost), and a parry must heal and refill the one who did it.
    internal static class RemoteStrike
    {
        // Punch.ActiveStart without the punch assist.
        private const int NativePunchFrames = 6;
        private static Punch standIn;
        private static uint attacker;
        private static Vector3 attackerVelocity;
        private static bool rewarded;
        private static int depth;

        internal static bool Active => depth > 0;
        internal static bool IsStandIn(Punch punch) => punch != null && ReferenceEquals(punch, standIn);

        // Host: 'shooter' is striking an enemy.
        internal static Scope Begin(PlayerSnapshot shooter) => new Scope(shooter != null ? shooter.PlayerId : 0, shooter != null ? shooter.Velocity : Vector3.zero);
        // Client: replaying a hit the host already resolved. It rewards no one here.
        internal static Scope BeginReplay() => new Scope(0, Vector3.zero);

        internal struct Scope : IDisposable
        {
            private readonly FistControl fists;
            private readonly Punch realPunch;
            private readonly uint previousAttacker;
            private readonly Vector3 previousVelocity;
            private readonly bool previousRewarded;
            private bool open;

            internal Scope(uint player, Vector3 velocity)
            {
                previousAttacker = attacker; previousVelocity = attackerVelocity; previousRewarded = rewarded;
                fists = MonoSingleton<FistControl>.Instance;
                realPunch = fists != null ? fists.currentPunch : null;
                if (fists != null) fists.currentPunch = StandIn();
                attacker = player; attackerVelocity = velocity; rewarded = false; depth++;
                open = true;
            }

            public void Dispose()
            {
                if (!open) return;
                open = false; depth--;
                if (fists != null) fists.currentPunch = realPunch;
                attacker = previousAttacker; attackerVelocity = previousVelocity; rewarded = previousRewarded;
            }
        }

        private static Punch StandIn()
        {
            if (standIn == null)
            {
                // Inactive: Awake never runs, it only carries the fields native code reads.
                var holder = new GameObject("Bloodlink remote arm");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                holder.AddComponent<Animator>();
                standIn = holder.AddComponent<Punch>();
            }
            standIn.activeFrames = NativePunchFrames;
            return standIn;
        }

        internal static void Reward(EnemyIdentifier enemy, string text, bool withFist)
        {
            if (attacker == 0 || rewarded) return;
            rewarded = true;
            BloodlinkPlugin.Instance?.GrantParry(attacker, enemy != null && enemy.blessed, text, withFist);
        }

        internal static bool TryGetVelocity(out Vector3 velocity) { velocity = attackerVelocity; return attacker != 0; }

        internal static void Shutdown()
        {
            if (standIn != null) UnityEngine.Object.Destroy(standIn.gameObject);
            standIn = null; depth = 0; attacker = 0;
        }
    }

    [HarmonyPatch(typeof(Punch), nameof(Punch.Parry))]
    internal static class RemoteStrikePunchParryPatch
    {
        private static bool Prefix(Punch __instance, EnemyIdentifier eid, string customParryText)
        {
            if (!RemoteStrike.Active && !RemoteStrike.IsStandIn(__instance)) return true;
            RemoteStrike.Reward(eid, customParryText, true);
            return false;
        }
    }

    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.Parry))]
    internal static class RemoteStrikeParryPatch
    {
        private static bool Prefix(EnemyIdentifier eid, string customParryText)
        {
            if (!RemoteStrike.Active) return true;
            RemoteStrike.Reward(eid, customParryText, false);
            return false;
        }
    }

    // Shotgun parries ask how fast the player is moving.
    [HarmonyPatch(typeof(PlayerTracker), nameof(PlayerTracker.GetPlayerVelocity))]
    internal static class RemoteStrikeVelocityPatch
    {
        private static bool Prefix(ref Vector3 __result)
        {
            if (!RemoteStrike.Active || !RemoteStrike.TryGetVelocity(out var velocity)) return true;
            __result = velocity;
            return false;
        }
    }

    // Native code heals "the player" when a boss Swordsmachine changes phase, when
    // some bosses die and when a Cyber Grind wave starts. In co-op that is the team.
    [HarmonyPatch(typeof(SwordsMachine), "CheckPhases")]
    internal static class TeamPhaseHealPatch
    {
        private static void Prefix(SwordsMachine __instance, out bool __state) { __state = __instance.firstPhase && __instance.bossVersion; }
        private static void Postfix(SwordsMachine __instance, bool __state)
        {
            if (__state && !__instance.firstPhase) BloodlinkPlugin.Instance?.GrantTeam(PlayerStatusKind.FullHeal);
        }
    }

    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.FullHeal))]
    internal static class TeamFullHealPatch
    {
        private static void Postfix()
        {
            // "Heat Fixed" belongs to one player's own heat meter.
            if (MonoSingleton<HeatResistance>.Instance == null) BloodlinkPlugin.Instance?.GrantTeam(PlayerStatusKind.FullHeal);
        }
    }

    [HarmonyPatch(typeof(EndlessGrid), "NextWave")]
    internal static class TeamWaveRefreshPatch
    {
        private static void Postfix() { BloodlinkPlugin.Instance?.GrantTeam(PlayerStatusKind.WaveRefresh); }
    }

    // Heat, sand and hooks press health down through hard damage without GetHurt.
    [HarmonyPatch(typeof(NewMovement), nameof(NewMovement.ForceAntiHP))]
    internal static class HardDamageHealthPatch
    {
        private static void Prefix(NewMovement __instance, out int __state) { __state = __instance.hp; }
        private static void Postfix(NewMovement __instance, int __state)
        {
            if (__instance.hp < __state) BloodlinkPlugin.Instance?.OnLocalHealthPressedDown(__instance);
        }
    }
}
