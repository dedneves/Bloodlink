using System;
using System.Collections.Generic;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    // Existing boss beam objects are borrowed, not owned clones. Restore their
    // native state when replication releases them; never destroy a scene object.
    internal sealed class NativeAttachedEffectGuard
    {
        private readonly List<Action> restore = new List<Action>();
        internal NativeAttachedEffectGuard(GameObject root)
        {
            foreach (var target in root.GetComponentsInChildren<Transform>(true))
            {
                var p = target.localPosition; var r = target.localRotation; var s = target.localScale; bool active = target.gameObject.activeSelf;
                restore.Add(() => { if (target != null) { target.localPosition = p; target.localRotation = r; target.localScale = s; target.gameObject.SetActive(active); } });
            }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                bool enabled = renderer.enabled; int layer = renderer.gameObject.layer; var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
                restore.Add(() => { if (renderer != null) { renderer.enabled = enabled; renderer.gameObject.layer = layer; renderer.SetPropertyBlock(block); } });
            }
            foreach (var body in root.GetComponentsInChildren<Rigidbody>(true))
            {
                bool kinematic = body.isKinematic, gravity = body.useGravity;
                restore.Add(() => { if (body != null) { body.isKinematic = kinematic; body.useGravity = gravity; } });
                body.isKinematic = true; body.useGravity = false;
            }
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
            {
                bool enabled = collider.enabled; restore.Add(() => { if (collider != null) collider.enabled = enabled; }); collider.enabled = false;
            }
            foreach (var light in root.GetComponentsInChildren<Light>(true))
            {
                bool enabled = light.enabled; float intensity = light.intensity, range = light.range;
                restore.Add(() => { if (light != null) { light.enabled = enabled; light.intensity = intensity; light.range = range; } });
            }
            foreach (var particles in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = particles.main; var stopAction = main.stopAction;
                bool playing = particles.isPlaying, paused = particles.isPaused;
                restore.Add(() =>
                {
                    if (particles == null) return;
                    var settings = particles.main; settings.stopAction = stopAction;
                    if (playing) particles.Play(false); else if (paused) { particles.Play(false); particles.Pause(false); }
                    else particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                });
                main.stopAction = ParticleSystemStopAction.None;
            }
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
            {
                bool enabled = animator.enabled; restore.Add(() => { if (animator != null) animator.enabled = enabled; }); animator.enabled = false;
            }
            foreach (var activator in root.GetComponentsInChildren<ObjectActivator>(true))
            {
                bool onAwake = activator.onAwake, dontEnable = activator.dontActivateOnEnable, reactivate = activator.reactivateOnEnable, onDisable = activator.activateOnDisable;
                restore.Add(() => { if (activator != null) { activator.onAwake = onAwake; activator.dontActivateOnEnable = dontEnable; activator.reactivateOnEnable = reactivate; activator.activateOnDisable = onDisable; } });
                activator.onAwake = false; activator.dontActivateOnEnable = true; activator.reactivateOnEnable = false; activator.activateOnDisable = false;
            }
            // Behaviour restorations are deliberately last, after geometry and
            // callbacks have been put back. No native attack runs midway through.
            foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                bool enabled = script.enabled; restore.Add(() => { if (script != null) script.enabled = enabled; });
                if (script is HurtZone zone)
                {
                    var onPlayer = zone.onHitPlayer; var onEnemy = zone.onHitEnemy; var affected = zone.affected;
                    float damage = zone.setDamage, cooldown = zone.hurtCooldown, hard = zone.hardDamagePercentage, bounce = zone.bounceForce;
                    bool dash = zone.ignoreDashingPlayer, invincible = zone.ignoreInvincibility, trigger = zone.trigger;
                    restore.Add(() => { if (zone != null) { zone.onHitPlayer = onPlayer; zone.onHitEnemy = onEnemy; zone.affected = affected; zone.setDamage = damage;
                        zone.hurtCooldown = cooldown; zone.hardDamagePercentage = hard; zone.bounceForce = bounce; zone.ignoreDashingPlayer = dash; zone.ignoreInvincibility = invincible; zone.trigger = trigger; } });
                    zone.affected = AffectedSubjects.PlayerOnly; zone.onHitPlayer = new UltrakillEvent(); zone.onHitEnemy = new UltrakillEvent();
                }
                else if (!(script is RemoteFraudAttackMarker || script is ULTRAKILL.Portal.PortalAwareRenderer || script is ULTRAKILL.Portal.PortalAwareParticleSystem ||
                    script is PortalAwareLight || script is ULTRAKILL.Portal.PortalAwareRendererIgnore)) script.enabled = false;
            }
        }
        internal void Restore()
        {
            foreach (var action in restore)
                try { action(); } catch (Exception error) { Core.BloodlinkPlugin.Instance?.LogPresentationWarning("Native effect restoration: " + error.Message); }
            restore.Clear();
        }
    }
}
