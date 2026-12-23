using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Enemies
{
    public sealed class EnemyMeleeHitLedger
    {
        private readonly Dictionary<int, HashSet<uint>> attacks = new Dictionary<int, HashSet<uint>>();
        // Shared with projectiles, explosions and client reports: one hit of any
        // kind protects the player from all of them for the native window.
        private readonly PlayerHurtWindow immunity;

        public EnemyMeleeHitLedger(PlayerHurtWindow immunity = null) { this.immunity = immunity ?? new PlayerHurtWindow(); }

        public void BeginAttack(int attackId) { attacks[attackId] = new HashSet<uint>(); }
        public void EndAttack(int attackId) { attacks.Remove(attackId); }
        public void Reset() { attacks.Clear(); immunity.Clear(); }
        public void ForgetPlayer(uint playerId)
        {
            immunity.Forget(playerId);
            foreach (var hit in attacks.Values) hit.Remove(playerId);
        }

        public bool TryAccept(int attackId, uint playerId, float now, int damage, bool canRepeat)
        {
            if (playerId == 0 || damage <= 0 || float.IsNaN(now) || float.IsInfinity(now)) return false;
            HashSet<uint> hits;
            if (!attacks.TryGetValue(attackId, out hits) || (!canRepeat && hits.Contains(playerId))) return false;
            if (!immunity.TryHit(playerId, now, damage)) return false;
            hits.Add(playerId);
            return true;
        }
    }
}
