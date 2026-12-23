using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    internal static class PlayerBloodEffects
    {
        internal static void Spawn(Vector3 position, Vector3 direction)
        {
            PrefsManager prefs;
            if (MonoSingleton<PrefsManager>.TryGetInstance(out prefs) && !prefs.GetBoolLocal("bloodEnabled")) return;
            BloodsplatterManager manager;
            if (!MonoSingleton<BloodsplatterManager>.TryGetInstance(out manager)) return;
            // Native body gore is the large blood burst used on enemy destruction.
            // Reuse the game's pool; do not destroy the teammate's actual model.
            var gore = manager.GetGore(GoreType.Body, fromExplosion: true);
            if (gore == null) return;
            gore.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction.sqrMagnitude > 0.01f ? direction : Vector3.up));
            var blood = gore.GetComponent<Bloodsplatter>();
            if (blood != null) { blood.hpAmount = 0; blood.eid = null; blood.fromExplosion = true; }
        }
    }
}
