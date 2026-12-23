using System;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // Marks presentation-only copies of native weapon effects spawned for a
    // remote shooter. Local capture/relay code skips anything under it and the
    // Explosion.Collide guard refuses to let it touch anything.
    internal sealed class RemoteWeaponEffectMarker : MonoBehaviour
    {
        internal uint OwnerPlayerId;
    }

    internal enum CosmeticImpact : byte { PassThrough = 0, Vanish = 1, Stick = 2 }

    internal sealed class CosmeticProjectileFlight : MonoBehaviour
    {
        private Vector3 velocity;
        private Vector3 gravity;
        private Vector3 angularVelocity;
        private float remaining = 5f;
        private CosmeticImpact impact;
        private float stuckLifetime;
        private bool stuck;
        private GameObject impactPrefab;
        private int environmentMask;
        private bool faceAgainstVelocity;

        // Native Nail.Update: transform.LookAt(position - velocity) every frame (the
        // nail model points backwards along its flight). The copy has no Nail script,
        // so without this it flew sideways/reversed and read as a flat card.
        internal void FaceAgainstVelocity() { faceAgainstVelocity = true; ApplyFacing(); }
        private void ApplyFacing()
        {
            if (faceAgainstVelocity && velocity.sqrMagnitude > 0.0001f) transform.rotation = Quaternion.LookRotation(-velocity);
        }

        public void Initialize(Vector3 initialVelocity, Vector3 gravityAcceleration, Vector3 initialAngularVelocity, float lifetime = 5f)
        {
            velocity = initialVelocity;
            gravity = gravityAcceleration;
            angularVelocity = initialAngularVelocity;
            remaining = Mathf.Clamp(lifetime, 0.1f, 10f);
        }

        // Environment response of the native projectile, decided by the caller.
        // One non-allocating raycast per frame per live cosmetic (bounded pools).
        internal void SetImpact(CosmeticImpact mode, float lifetimeAfterStick = 0f, GameObject nativeImpactEffect = null)
        {
            impact = mode;
            stuckLifetime = Mathf.Clamp(lifetimeAfterStick, 0.05f, 10f);
            impactPrefab = nativeImpactEffect;
            environmentMask = LayerMaskDefaults.Get(LMD.Environment);
        }

        private void Update()
        {
            // Native projectiles stop with pause/hitstop and follow slow motion.
            var delta = Mathf.Min(Time.deltaTime, 0.05f);
            remaining -= delta;
            if (remaining <= 0f) { Destroy(gameObject); return; }
            if (stuck) return;
            var step = velocity * delta;
            if (impact != CosmeticImpact.PassThrough && step.sqrMagnitude > 0.000001f)
            {
                var distance = step.magnitude;
                if (Physics.Raycast(transform.position, step / distance, out var hit, distance, environmentMask, QueryTriggerInteraction.Ignore))
                {
                    transform.position = hit.point;
                    if (impactPrefab != null) RemotePlayerVisual.SpawnHarmlessEffect(impactPrefab, hit.point, Quaternion.LookRotation(hit.normal), 3f);
                    if (impact == CosmeticImpact.Vanish) { Destroy(gameObject); return; }
                    stuck = true;
                    remaining = Mathf.Min(remaining, stuckLifetime);
                    return;
                }
            }
            transform.position += step;
            velocity += gravity * delta;
            if (faceAgainstVelocity) ApplyFacing();
            else transform.Rotate(angularVelocity * Mathf.Rad2Deg * delta, Space.World);
        }
    }
}
