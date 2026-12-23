using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Shared host rules for every enemy attack that can reach a guest.
    internal static class GuestCombat
    {
        internal const byte CannotBeHit = PlayerMovementFlags.Dead | PlayerMovementFlags.Untouchable;
        internal static readonly PlayerHurtWindow Immunity = new PlayerHurtWindow();

        internal static bool CanBeHit(NetworkService network, PlayerSnapshot player, float maximumSnapshotAge) =>
            player != null && player.PlayerId != network.LocalPlayerId && player.Health != 0 &&
            (player.MovementFlags & CannotBeHit) == 0 && !Immunity.IsImmune(player.PlayerId, Time.unscaledTime) &&
            network.HasFreshPlayerSnapshot(player.PlayerId, maximumSnapshotAge);

        // One native GetHurt(invincible: true) on a guest.
        internal static bool Hit(NetworkService network, PlayerSnapshot player, int damage, PlayerVitalsCause cause = PlayerVitalsCause.EnemyHit, uint blast = 0)
        {
            damage = Mathf.Clamp(damage, 1, 200);
            return Immunity.TryHit(player.PlayerId, Time.unscaledTime, damage) && Hurt(network, player, damage, cause, blast);
        }

        // An accepted hit. The 4-S body dies or loses a protector on its own
        // machine; the first-person health it left behind is not part of it.
        internal static bool Hurt(NetworkService network, PlayerSnapshot player, int damage, PlayerVitalsCause cause, uint blast = 0)
        {
            if ((player.MovementFlags & PlayerMovementFlags.Platformer) != 0)
            {
                var plugin = BloodlinkPlugin.Instance;
                if (plugin == null || plugin.HasSlashGod(player.PlayerId)) return false;
                plugin.SendPlayerStatus(new PlayerStatusEvent { PlayerId = player.PlayerId,
                    Kind = cause == PlayerVitalsCause.EnemyBlast ? PlayerStatusKind.PlatformerBurned : PlayerStatusKind.PlatformerHit });
                return true;
            }
            var health = (ushort)Mathf.Max(0, player.Health - damage);
            return network.SetAuthoritativePlayerVitals(player.PlayerId, health, health == 0, cause, blast: blast);
        }
    }
}
