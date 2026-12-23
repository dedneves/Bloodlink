using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    // GunControl.currentVariationIndex is a position in the player's own weapon
    // list: it moves with the weapon order preference and with every variation
    // that is missing or unequipped. Everything Bloodlink sends has to name the
    // weapon itself, so it reads the variation authored on the weapon.
    internal static class NativeWeapon
    {
        internal static bool TryDescribe(GameObject weapon, out byte slot, out byte variation, out bool alternate)
        {
            slot = 0; variation = 0; alternate = false;
            if (weapon == null) return false;
            int native;
            if (weapon.TryGetComponent<Revolver>(out var revolver)) { slot = 1; native = revolver.gunVariation; alternate = revolver.altVersion; }
            else if (weapon.TryGetComponent<Shotgun>(out var shotgun)) { slot = 2; native = shotgun.variation; }
            else if (weapon.TryGetComponent<ShotgunHammer>(out var hammer)) { slot = 2; native = hammer.variation; alternate = true; }
            else if (weapon.TryGetComponent<Nailgun>(out var nailgun)) { slot = 3; native = nailgun.variation; alternate = nailgun.altVersion; }
            else if (weapon.TryGetComponent<Railcannon>(out var rail)) { slot = 4; native = rail.variation; }
            else if (weapon.TryGetComponent<RocketLauncher>(out var rockets)) { slot = 5; native = rockets.variation; }
            else return false;
            variation = Clamp(native);
            if (weapon.TryGetComponent<WeaponIdentifier>(out var identifier) && identifier.alternateVersion) alternate = true;
            return true;
        }

        // Weapons without a native controller (spawner arm, custom level guns)
        // have no variation of their own: their list position is all there is.
        internal static byte Variation(GameObject weapon, int listIndex) =>
            TryDescribe(weapon, out _, out var variation, out _) ? variation : Clamp(listIndex);

        internal static byte CurrentVariation(GunControl gun) =>
            gun == null ? (byte)0 : Variation(gun.currentWeapon, gun.currentVariationIndex);

        internal static ulong InventoryMask(GunControl gun)
        {
            if (gun == null || gun.slots == null) return 0;
            ulong mask = 0;
            for (var index = 0; index < gun.slots.Count && index < WeaponInventoryPolicy.Slots; index++)
            {
                var slot = gun.slots[index];
                if (slot == null) continue;
                for (var position = 0; position < slot.Count; position++)
                    if (slot[position] != null)
                        mask = WeaponInventoryPolicy.Add(mask, (byte)(index + 1), Variation(slot[position], position));
            }
            return mask;
        }

        private static byte Clamp(int variation) => (byte)Mathf.Clamp(variation, 0, WeaponInventoryPolicy.VariationsPerSlot - 1);
    }
}
