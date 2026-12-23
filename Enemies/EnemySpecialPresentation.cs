using UnityEngine;
namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed partial class EnemyVisualBinding
    {
        private Streetcleaner cleaner;
        private BossHealthBar nativeBossBar;
        private bool bossBarControlled, beforeBossBarEnabled;
        private bool specialKnown, fireControlled, firePlaying, beforeDamaging, beforeFirstPhase, beforeEscaping, beforeV2Dead, beforeSlideOnly, beforeIntro, beforeActive, v2Controlled;
        private float beforeDamageMultiplier;
        private EnemyIdentifierIdentifier[] v2HitboxSource;
        private readonly System.Collections.Generic.List<Collider> v2Hitboxes = new System.Collections.Generic.List<Collider>();
        private readonly System.Collections.Generic.Dictionary<Collider, bool> beforeV2Hitboxes = new System.Collections.Generic.Dictionary<Collider, bool>();
        private void DiscoverV2Hitboxes()
        {
            if (v2 == null) return;
            if (v2.eidids == null) v2.eidids = owner.GetComponentsInChildren<EnemyIdentifierIdentifier>(true);
            if (ReferenceEquals(v2HitboxSource, v2.eidids)) return;
            v2HitboxSource = v2.eidids; v2Hitboxes.Clear();
            foreach (var identifier in v2HitboxSource)
            {
                if (identifier == null || !Owned(identifier)) continue;
                var collider = identifier.GetComponent<Collider>();
                if (collider != null && !v2Hitboxes.Contains(collider)) v2Hitboxes.Add(collider);
            }
        }
        private ParticleSystem fireParticles;
        private Light fireLamp;
        private AudioSource fireAudio;
        private Transform firePoint, warningSprite;
        private Vector3 warningScale;
        private bool warningControlled;
        private bool primeControlled, primeWasEnraged, primeVisualSpawned;
        private readonly System.Collections.Generic.List<GameObject> primeEffects = new System.Collections.Generic.List<GameObject>();
        private void DiscoverSpecial()
        {
            DiscoverPoseTypes();
            if (specialKnown) return;
            specialKnown = true;
            nativeBossBar = owner.GetComponent<BossHealthBar>();
            cleaner = owner.GetComponent<Streetcleaner>();
            if (cleaner != null && cleaner.firePoint != null)
            {
                firePoint = cleaner.firePoint.transform;
                var sprite = cleaner.firePoint.GetComponentInChildren<SpriteRenderer>(true);
                if (sprite != null) warningSprite = sprite.transform;
                fireParticles = cleaner.firePoint.GetComponentInChildren<ParticleSystem>(true);
                fireLamp = cleaner.firePoint.GetComponentInChildren<Light>(true);
                fireAudio = cleaner.firePoint.GetComponent<AudioSource>();
            }
        }
        private bool nativeReferencesPrepared;
        internal void PrepareNativeReferences()
        {
            if (nativeReferencesPrepared) return;
            nativeReferencesPrepared = true;
            DiscoverSpecial();
            // A replica may be disabled before Start. Native death callbacks
            // still execute, so prepare their references without running AI Start.
            if (cleaner != null)
            {
                if (cleaner.mach == null) cleaner.mach = owner.GetComponent<global::Enemy>();
                if (cleaner.gc == null) cleaner.gc = owner.GetComponentInChildren<GroundCheckEnemy>(true);
                if (cleaner.handTrail == null) cleaner.handTrail = owner.GetComponentInChildren<TrailRenderer>(true);
                if (cleaner.firePart == null) cleaner.firePart = fireParticles;
                if (cleaner.fireLight == null) cleaner.fireLight = fireLamp;
                if (cleaner.fireAud == null) cleaner.fireAud = fireAudio;
                if (cleaner.warningFlame == null) cleaner.warningFlame = warningSprite;
            }
            if (v2 != null)
            {
                if (v2.ensims == null) v2.ensims = owner.GetComponentsInChildren<EnemySimplifier>(true);
                if (v2.wingTrails == null) v2.wingTrails = owner.GetComponentsInChildren<TrailRenderer>(true);
                if (v2.drags == null) v2.drags = owner.GetComponentsInChildren<DragBehind>(true);
            }
        }
        internal ushort CaptureSpecial()
        {
            DiscoverSpecial();
            ushort flags = 0;
            if (cleaner != null)
            {
                if (fireParticles != null && fireParticles.isPlaying) flags |= 1;
                if (cleaner.damaging) flags |= 2;
            }
            if (v2 != null)
            {
                DiscoverV2Hitboxes();
                bool found = false, enabled = false, uniform = true;
                foreach (var collider in v2Hitboxes)
                {
                    if (collider == null) continue;
                    if (!found) { enabled = collider.enabled; found = true; }
                    else if (enabled != collider.enabled) uniform = false;
                }
                // Native IntroEnd/KnockedOut/Undie toggle this set together.
                // A heterogeneous authored set is left outside this adapter.
                if (found && uniform) { flags |= 2048; if (enabled) flags |= 4096; }
                if (v2.firstPhase) flags |= 4;
                if (v2.escaping) flags |= 8;
                if (v2.dead) flags |= 16;
                if (v2.slideOnly) flags |= 32;
                if (v2.inIntro) flags |= 64;
                if (v2.active) flags |= 128;
            }
            if (owner != null && owner.hookIgnore) flags |= 256;
            if (minos != null && minos.enraged) flags |= 512;
            if (sisyphus != null && sisyphus.enraged) flags |= 1024;
            if (nativeBossBar != null && nativeBossBar.enabled) flags |= 8192;
            return flags;
        }
        private void ApplySpecial()
        {
            if (remote == null) return;
            DiscoverSpecial();
            if (nativeBossBar != null)
            {
                if (!bossBarControlled)
                {
                    bossBarControlled = true;
                    beforeBossBarEnabled = nativeBossBar.enabled;
                }
                bool visible = (remoteSpecial & 8192) != 0;
                if (nativeBossBar.enabled != visible) nativeBossBar.enabled = visible;
            }
            ApplyPrimeEnrage();
            if (cleaner != null)
            {
                if (!fireControlled) { beforeDamaging = cleaner.damaging; fireControlled = true; }
                cleaner.damaging = (remoteSpecial & 2) != 0;
                // Match Streetcleaner.Start even when replica suppression ran
                // before Start: this nozzle sprite is zero-scaled natively.
                if (warningSprite != null)
                {
                    if (!warningControlled) { warningControlled = true; warningScale = warningSprite.localScale; }
                    warningSprite.localScale = Vector3.zero;
                }
                bool playing = (remoteSpecial & 1) != 0;
                if (playing != firePlaying)
                {
                    firePlaying = playing;
                    if (fireParticles != null)
                    {
                        if (playing) fireParticles.Play(true);
                        else fireParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                    }
                    if (fireLamp != null) fireLamp.enabled = playing;
                    if (fireAudio != null) { if (playing) fireAudio.Play(); else fireAudio.Stop(); }
                }
                // The nozzle aim is procedural in Streetcleaner.LateUpdate,
                // which remains disabled on replicas. A typed pose follows below.
            }
            if (v2 != null)
            {
                if (!v2Controlled)
                {
                    v2Controlled = true; beforeFirstPhase = v2.firstPhase; beforeEscaping = v2.escaping; beforeV2Dead = v2.dead;
                    beforeSlideOnly = v2.slideOnly; beforeIntro = v2.inIntro; beforeActive = v2.active; beforeDamageMultiplier = owner.totalDamageTakenMultiplier;
                }
                v2.firstPhase = (remoteSpecial & 4) != 0; v2.escaping = (remoteSpecial & 8) != 0;
                v2.dead = (remoteSpecial & 16) != 0; v2.slideOnly = (remoteSpecial & 32) != 0;
                v2.inIntro = (remoteSpecial & 64) != 0; v2.active = (remoteSpecial & 128) != 0;
                if ((remoteSpecial & 2048) != 0 && !owner.dead)
                {
                    DiscoverV2Hitboxes();
                    bool enabled = (remoteSpecial & 4096) != 0;
                    foreach (var collider in v2Hitboxes)
                    {
                        if (collider == null) continue;
                        if (!beforeV2Hitboxes.ContainsKey(collider)) beforeV2Hitboxes.Add(collider, collider.enabled);
                        if (collider.enabled != enabled) collider.enabled = enabled;
                    }
                }
                // firstPhase=false is a scripted chase/knockout, not EI death.
                // Do not execute KnockedOut/BeginEscape callbacks a second time.
            }
            if (owner != null)
            {
                if (!hookIgnoreControlled) { beforeHookIgnore = owner.hookIgnore; hookIgnoreControlled = true; }
                owner.hookIgnore = (remoteSpecial & 256) != 0;
            }
        }
        private void RestoreSpecial(bool restoreBossBar)
        {
            if (bossBarControlled && nativeBossBar != null)
                nativeBossBar.enabled = restoreBossBar && beforeBossBarEnabled;
            bossBarControlled = false;
            foreach (var effect in primeEffects) if (effect != null) UnityEngine.Object.Destroy(effect);
            primeEffects.Clear();
            if (primeControlled && owner != null && !owner.dead)
            { if (minos != null) minos.enraged = primeWasEnraged; if (sisyphus != null) sisyphus.enraged = primeWasEnraged; }
            primeControlled = primeVisualSpawned = false;
            if (fireControlled && cleaner != null)
            {
                cleaner.damaging = beforeDamaging;
                if (fireParticles != null) fireParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                if (fireLamp != null) fireLamp.enabled = false;
                if (fireAudio != null) fireAudio.Stop();
            }
            if (v2Controlled && v2 != null && owner != null && !owner.dead)
            {
                v2.firstPhase = beforeFirstPhase; v2.escaping = beforeEscaping; v2.dead = beforeV2Dead;
                v2.slideOnly = beforeSlideOnly; v2.inIntro = beforeIntro; v2.active = beforeActive;
                owner.totalDamageTakenMultiplier = beforeDamageMultiplier;
                foreach (var hitbox in beforeV2Hitboxes) if (hitbox.Key != null) hitbox.Key.enabled = hitbox.Value;
            }
            if (hookIgnoreControlled && owner != null && !owner.dead) owner.hookIgnore = beforeHookIgnore;
            hookIgnoreControlled = false;
            if (warningControlled && warningSprite != null) warningSprite.localScale = warningScale;
            warningControlled = false;
            beforeV2Hitboxes.Clear();
            fireControlled = v2Controlled = firePlaying = false;
        }

        private void ApplyPrimeEnrage()
        {
            if (minos == null && sisyphus == null || owner == null || owner.dead) return;
            bool desired = (remoteSpecial & (minos != null ? 512 : 1024)) != 0;
            if (!primeControlled)
            { primeControlled = true; primeWasEnraged = minos != null ? minos.enraged : sisyphus.enraged; }
            if (minos != null) minos.enraged = desired; else sisyphus.enraged = desired;
            if (!desired || primeVisualSpawned || primeWasEnraged) return;
            primeVisualSpawned = true;
            var passive = minos != null ? minos.passiveEffect : sisyphus.passiveEffect;
            var flame = minos != null ? minos.flameEffect : sisyphus.flameEffect;
            var change = minos != null ? minos.phaseChangeEffect : sisyphus.phaseChangeEffect;
            if (passive != null)
            {
                var instance = UnityEngine.Object.Instantiate(passive, owner.transform.position + Vector3.up * 3.5f, Quaternion.identity, owner.transform);
                primeEffects.Add(instance);
                if (minos != null) minos.currentPassiveEffect = instance; else sisyphus.currentPassiveEffect = instance;
            }
            if (flame != null) foreach (var limb in owner.GetComponentsInChildren<EnemyIdentifierIdentifier>(true))
                if (Owned(limb)) primeEffects.Add(UnityEngine.Object.Instantiate(flame, limb.transform));
            var body = owner.GetComponent<global::Enemy>();
            if (change != null && body != null && body.chest != null)
                primeEffects.Add(UnityEngine.Object.Instantiate(change, body.chest.transform.position, Quaternion.identity));
            foreach (var effect in primeEffects) if (effect != null) Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(effect.transform);
            // Visuals only: the native Enrage callback also invokes progression
            // events in P-2, which must remain host-authoritative.
        }
    }
}
