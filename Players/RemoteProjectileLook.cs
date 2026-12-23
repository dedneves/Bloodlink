using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // The parts of a projectile its own script switches while it lives. The
    // copy has no script, so the references are taken from it before it is
    // stripped. Public fields: Instantiate has to carry them to every copy.
    internal sealed class RemoteProjectileLook : MonoBehaviour
    {
        public GameObject frozenEffect, chargedEffect, body, openProngs, closedProngs;
        public GameObject flashPrefab, chargePrefab, spentPrefab, attachPrefab, endPrefab;
        public AudioSource drillPrefab;
        public Transform pulse, sprite;
        public LineRenderer line, pulseLine;
        public Material spentMaterial;
        public bool spins;
        private PlayerProjectileLook shown;
        private GameObject charge;
        private float spin, clampedAt;

        internal static void Read(GameObject source)
        {
            if (source.TryGetComponent<Coin>(out var coin))
            {
                var look = source.AddComponent<RemoteProjectileLook>();
                look.flashPrefab = coin.flash; look.chargePrefab = coin.chargeEffect; look.spentPrefab = coin.coinBreak; look.spentMaterial = coin.uselessMaterial;
            }
            else if (source.TryGetComponent<Chainsaw>(out var chainsaw))
            {
                var look = source.AddComponent<RemoteProjectileLook>();
                look.line = source.GetComponentInChildren<LineRenderer>(true);
                look.body = chainsaw.model != null ? chainsaw.model.gameObject : null; look.sprite = chainsaw.sprite;
            }
            else if (source.TryGetComponent<Harpoon>(out var harpoon))
            {
                if (!harpoon.drill) return;
                var look = source.AddComponent<RemoteProjectileLook>();
                look.spins = true; look.drillPrefab = harpoon.drillSound; look.endPrefab = harpoon.breakEffect;
            }
            else if (source.TryGetComponent<Cannonball>(out var cannonball))
                source.AddComponent<RemoteProjectileLook>().endPrefab = cannonball.breakEffect;
            else if (source.TryGetComponent<Zapper>(out var zapper))
            {
                var look = source.AddComponent<RemoteProjectileLook>();
                look.line = source.GetComponent<LineRenderer>(); look.openProngs = zapper.openProngs; look.closedProngs = zapper.closedProngs;
                look.pulse = zapper.lightningPulseOrb; look.pulseLine = look.pulse != null ? look.pulse.GetComponent<LineRenderer>() : null;
                look.attachPrefab = zapper.zapParticle; look.endPrefab = zapper.breakParticle;
            }
            else
            {
                var grenade = source.GetComponentInChildren<Grenade>(true);
                if (grenade == null || !grenade.rocket) return;
                var look = source.AddComponent<RemoteProjectileLook>();
                look.frozenEffect = grenade.freezeEffect; look.chargedEffect = grenade.levelUpEffect;
            }
        }

        internal void Show(PlayerProjectileLook look, bool hasMuzzle, Vector3 muzzle)
        {
            if (look != shown) { Change(shown, look); shown = look; }
            bool attached = (look & PlayerProjectileLook.Attached) != 0;
            if (spins && attached) { spin = Mathf.Repeat(spin + 14400f * Time.deltaTime, 360f); transform.Rotate(Vector3.forward, spin); }
            if (line == null) return;
            if (line.enabled != hasMuzzle) line.enabled = hasMuzzle;
            if (!hasMuzzle) return;
            var end = transform.position;
            line.useWorldSpace = true; line.positionCount = 2;
            line.SetPosition(0, muzzle); line.SetPosition(1, end);
            if (pulse == null || !attached) return;
            // Zapper.Update: the pulse runs the cable faster as the charge builds.
            float charged = Mathf.Clamp(Time.time - clampedAt, .01f, 5f);
            var at = Vector3.Lerp(muzzle, end, charged % (.25f / (charged / 4f)) * charged);
            pulse.position = at;
            if (pulseLine != null) { pulseLine.SetPosition(0, at); pulseLine.SetPosition(1, muzzle); }
        }

        private void Change(PlayerProjectileLook before, PlayerProjectileLook now)
        {
            bool frozen = (now & PlayerProjectileLook.Frozen) != 0, charged = (now & PlayerProjectileLook.Charged) != 0;
            bool attached = (now & PlayerProjectileLook.Attached) != 0, hidden = (now & PlayerProjectileLook.Hidden) != 0;
            if (frozenEffect != null) frozenEffect.SetActive(frozen);
            if (chargedEffect != null) chargedEffect.SetActive(charged);
            if (body != null) body.SetActive(!hidden);
            if (sprite != null) sprite.localScale = Vector3.one * (hidden ? 20f : 100f);
            if (openProngs != null) openProngs.SetActive(!attached);
            if (closedProngs != null) closedProngs.SetActive(attached);
            if (pulse != null) pulse.gameObject.SetActive(attached);
            if (attached && (before & PlayerProjectileLook.Attached) == 0)
            {
                clampedAt = Time.time;
                if (drillPrefab != null)
                {
                    var sound = Instantiate(drillPrefab, transform.position, transform.rotation, transform);
                    sound.spatialBlend = 1f;
                }
            }
            var prefab = charged ? chargePrefab : frozen ? flashPrefab : null;
            if (chargePrefab != null || flashPrefab != null)
            {
                if (charge != null) Destroy(charge);
                charge = prefab != null ? RemotePlayerVisual.SpawnHarmlessEffect(prefab, transform.position, transform.rotation, 5f) : null;
                if (charge != null) charge.transform.SetParent(transform, true);
            }
            if ((now & PlayerProjectileLook.Spent) != 0 && (before & PlayerProjectileLook.Spent) == 0)
            {
                RemotePlayerVisual.SpawnHarmlessEffect(spentPrefab, transform.position, Quaternion.identity, 3f);
                var model = GetComponentInChildren<MeshRenderer>();
                if (model != null && spentMaterial != null) model.sharedMaterial = spentMaterial;
                if (TryGetComponent<TrailRenderer>(out var trail)) trail.enabled = false;
                foreach (var source in GetComponentsInChildren<AudioSource>()) source.Stop();
            }
        }

        internal void End(Vector3 position)
        {
            // An Explosion is reported by the shooter as its own effect.
            if (endPrefab != null && endPrefab.GetComponentInChildren<Explosion>(true) == null)
                RemotePlayerVisual.SpawnHarmlessEffect(endPrefab, position, transform.rotation, 4f);
            if (attachPrefab != null && (shown & PlayerProjectileLook.Attached) != 0)
                RemotePlayerVisual.SpawnHarmlessEffect(attachPrefab, position, Quaternion.identity, 3f);
        }
    }
}
