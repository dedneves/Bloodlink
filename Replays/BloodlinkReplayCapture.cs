using System.Linq;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private PlayerSnapshot[] CaptureReplayPlayers()
        {
            var players = network.Players.Values.Select(player => player.Clone()).ToArray();
            var own = players.FirstOrDefault(player => player.PlayerId == network.LocalPlayerId);
            if (own == null || localPlayer == null) return players;
            // Capture presentation at the current late-update sample rather than
            // retaining the local packet values from an earlier Update callback.
            own.Position = localPlayer.transform.position;
            if (localPlayer.rb != null) own.Velocity = localPlayer.rb.velocity;
            // The rider's own body is held still: the rocket carries the speed
            // (PlayerTracker.GetPlayerVelocity reads it the same way).
            if (localPlayer.ridingRocket != null && localPlayer.ridingRocket.rb != null) own.Velocity += localPlayer.ridingRocket.rb.velocity;
            own.Rotation = localPlayer.transform.rotation;
            own.ViewRotation = localPlayer.cc != null && localPlayer.cc.cam != null ? localPlayer.cc.cam.transform.rotation : own.Rotation;
            own.Health = (ushort)Mathf.Clamp(localPlayer.hp, 0, ushort.MaxValue);
            own.MovementFlags = 0;
            if (localPlayer.boost) own.MovementFlags |= 1;
            if (localPlayer.sliding) own.MovementFlags |= 2;
            if (localPlayer.dead) own.MovementFlags |= 4;
            if (localPlayer.gc != null && localPlayer.gc.onGround) own.MovementFlags |= 8;
            var gun = localGun;
            if (gun != null)
            {
                own.WeaponSlot = WeaponInventoryPolicy.ToNetworkSlot(gun.currentSlotIndex);
                own.WeaponVariation = Combat.NativeWeapon.CurrentVariation(gun);
                own.WeaponName = gun.currentWeapon != null ? gun.currentWeapon.name : "";
                var identity = gun.currentWeapon != null ? gun.currentWeapon.GetComponent<WeaponIdentifier>() : null;
                own.WeaponAlternate = identity != null && identity.alternateVersion;
            }
            return players;
        }
    }
}
