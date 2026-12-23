using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Why the host changed a player's health. The receiving client needs it to
    // run the same native consequences the host's own player would get.
    public enum PlayerVitalsCause : byte
    {
        // Session state (join, restart, heal, command): no hit effects.
        Sync = 0,
        // Resolved by the host against an enemy attack: hard damage and style loss.
        EnemyHit = 1,
        // Reported by the client itself, which remembers the exact native call.
        Reported = 2,
        // Another player's shot: no hard damage, no post-hit immunity.
        Versus = 3,
        // EnemyHit by an explosion, which also throws the body.
        EnemyBlast = 4
    }

    // Health rules of NewMovement, kept free of Unity so they can be tested.
    public static class PlayerVitalsPolicy
    {
        public const int MaximumHealth = 200;

        // NewMovement.GetHealth: never lowers health, never passes the limit
        // left by hard damage, and does nothing for a player above that limit.
        public static int Heal(int health, int ceiling, int amount)
        {
            ceiling = Clamp(ceiling);
            health = Clamp(health);
            if (amount <= 0 || health >= ceiling) return health;
            return amount >= ceiling - health ? ceiling : health + amount;
        }

        public static int Ceiling(int healthCap, float hardDamage)
        {
            if (float.IsNaN(hardDamage) || float.IsInfinity(hardDamage)) hardDamage = 0f;
            return Clamp(healthCap - (int)Math.Round(hardDamage, MidpointRounding.ToEven));
        }

        // A commit may keep health the player already has above the ordinary
        // limit (red soul orb), but only an explicit grant may create it.
        public static int Commit(int previous, int next, int ordinaryMaximum, bool allowOverheal)
        {
            next = Clamp(next);
            return allowOverheal ? next : Math.Min(next, Math.Max(ordinaryMaximum, Clamp(previous)));
        }

        private static int Clamp(int value) => value < 0 ? 0 : value > MaximumHealth ? MaximumHealth : value;
    }

    // NewMovement moves a hurt player to the "Invincible" layer for .5 s, or .8 s
    // after 50 damage or more. Guests have no body on the host, so every host-side
    // attack shares this window instead of each one keeping its own.
    public sealed class PlayerHurtWindow
    {
        private readonly Dictionary<uint, float> until = new Dictionary<uint, float>();

        public static float Duration(int damage) => damage >= 50 ? .8f : .5f;
        public bool IsImmune(uint playerId, float now) => until.TryGetValue(playerId, out var end) && now < end;
        public bool TryHit(uint playerId, float now, int damage)
        {
            if (playerId == 0 || damage <= 0 || float.IsNaN(now) || float.IsInfinity(now) || IsImmune(playerId, now)) return false;
            until[playerId] = now + Duration(damage);
            return true;
        }
        public void Forget(uint playerId) { until.Remove(playerId); }
        public void Clear() { until.Clear(); }
    }

    // A full heal (parry, boss phase, new wave) needs two halves that travel in
    // either order: the host's proof and the player's own native heal request.
    public sealed class PlayerRewardLedger
    {
        private const float CreditLifetime = 5f, ClaimPatience = 1.5f;
        private const int MaximumCredits = 3;
        private struct Credit { public int Count; public float Until; }
        private struct Claim { public int Ceiling; public float Until; }
        private readonly Dictionary<uint, Credit> credits = new Dictionary<uint, Credit>();
        private readonly Dictionary<uint, Claim> claims = new Dictionary<uint, Claim>();

        // Returns true when the player had already asked: heal them up to 'ceiling'.
        public bool Grant(uint playerId, float now, out int ceiling)
        {
            ceiling = 0;
            if (playerId == 0) return false;
            if (claims.TryGetValue(playerId, out var claim))
            {
                claims.Remove(playerId);
                if (now <= claim.Until) { ceiling = claim.Ceiling; return true; }
            }
            credits.TryGetValue(playerId, out var credit);
            credit.Count = now > credit.Until ? 1 : Math.Min(MaximumCredits, credit.Count + 1);
            credit.Until = now + CreditLifetime;
            credits[playerId] = credit;
            return false;
        }

        // Returns true when the proof is already here. Otherwise the request waits.
        public bool Redeem(uint playerId, float now, int ceiling)
        {
            if (playerId == 0) return false;
            if (credits.TryGetValue(playerId, out var credit) && credit.Count > 0 && now <= credit.Until)
            {
                if (--credit.Count == 0) credits.Remove(playerId); else credits[playerId] = credit;
                return true;
            }
            claims[playerId] = new Claim { Ceiling = ceiling, Until = now + ClaimPatience };
            return false;
        }

        public void Forget(uint playerId) { credits.Remove(playerId); claims.Remove(playerId); }
        public void Clear() { credits.Clear(); claims.Clear(); }
    }

    internal static class PlayerMovementFlags
    {
        // NewMovement.boost: true for a dash AND for the whole slide. It drives
        // the pose, never invulnerability.
        internal const byte Boosting = 1, Sliding = 2, Dead = 4, Grounded = 8;
        // The body is on the "Invincible" layer: dash frames or just hurt.
        internal const byte Untouchable = 16;
        // The outside-view body of 4-S (PlatformerMovement): unarmed.
        internal const byte Platformer = 32;
        internal const byte All = 63;
    }
}
