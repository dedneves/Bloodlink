using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Players;

namespace ULTRAKILL.Bloodlink.Core
{
    // Native particle systems of the playback scene.
    //  * Systems the recording drew (blood, explosions, muzzle flashes, and
    //    with FULL FX every scene system) are posed proxies: the native copy is
    //    stopped AND loses playOnAwake, otherwise reactivating a pooled blood
    //    splatter (BS Limb/Body/Head) replays its own random native burst on
    //    top of the recorded one.
    //  * Looping ambient systems the recording did not capture (BASIC capture:
    //    gears smoke, gas vents, sparks) keep running natively in unscaled
    //    time so rooms are not missing their ambience; their activation still
    //    follows the recorded room state, and the replay speed/pause drives
    //    their simulation speed.
    public sealed partial class BloodlinkPlugin
    {
        private readonly Dictionary<ParticleSystem, float> replayAmbientParticles = new Dictionary<ParticleSystem, float>();
        private float replayAmbientSpeed = 1f;

        private void PrepareReplaySceneParticles()
        {
            replayAmbientParticles.Clear(); replayAmbientSpeed = 1f;
            var recorded = replayFrames?.ParticlePaths;
            foreach (var particles in ReplaySceneComponents<ParticleSystem>())
            {
                if (particles == null) continue;
                var main = particles.main;
                if (main.loop && (main.playOnAwake || particles.isPlaying) && IsReplayAmbientParticle(particles, recorded))
                {
                    bool unscaled = main.useUnscaledTime; float speed = main.simulationSpeed;
                    var system = particles;
                    replayWorldState.Remember(system, () => { if (system != null) { var restore = system.main; restore.useUnscaledTime = unscaled; restore.simulationSpeed = speed; } });
                    main.useUnscaledTime = true;
                    replayAmbientParticles[particles] = speed;
                    continue;
                }
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                if (main.playOnAwake)
                {
                    var system = particles;
                    replayWorldState.Remember(system, () => { if (system != null) { var restore = system.main; restore.playOnAwake = true; } });
                    main.playOnAwake = false;
                }
            }
        }

        private bool IsReplayAmbientParticle(ParticleSystem particles, HashSet<string> recorded)
        {
            var target = particles.transform;
            if (target.GetComponentInParent<EnemyIdentifier>(true) != null || target.GetComponentInParent<NewMovement>(true) != null ||
                target.GetComponentInParent<RemotePlayerVisual>(true) != null || target.GetComponentInParent<Bloodsplatter>(true) != null ||
                target.GetComponentInParent<BloodsplatterManager>(true) != null || target.GetComponentInParent<Camera>(true) != null ||
                target.GetComponentInParent<Canvas>(true) != null || target.GetComponentInParent<Projectile>(true) != null) return false;
            return recorded == null || !recorded.Contains(ReplayPath(target));
        }

        private void UpdateReplayAmbientParticles()
        {
            if (replayAmbientParticles.Count == 0) return;
            float speed = replayPaused ? 0f : Mathf.Clamp(replaySpeed, 0f, 8f);
            if (Mathf.Approximately(speed, replayAmbientSpeed)) return;
            replayAmbientSpeed = speed;
            foreach (var pair in replayAmbientParticles)
                if (pair.Key != null) { var main = pair.Key.main; main.simulationSpeed = pair.Value * speed; }
        }
    }
}
