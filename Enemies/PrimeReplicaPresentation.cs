using UnityEngine;
using UnityEngine.AI;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Prepare only native cached references, never AI Start or attack selection.
    // Spawned replicas can be suppressed before Awake/Start initializes them.
    internal static class PrimeReplicaPresentation
    {
        internal static void Prepare(EnemyIdentifier owner)
        {
            var body = owner.GetComponent<global::Enemy>();
            var animator = owner.GetComponentInChildren<Animator>(true);
            var agent = owner.GetComponent<NavMeshAgent>();
            var ground = owner.GetComponentInChildren<GroundCheckEnemy>(true);
            var rb = owner.GetComponent<Rigidbody>();
            var swing = owner.GetComponentInChildren<SwingCheck2>(true);
            var collider = owner.GetComponent<Collider>();
            var audio = owner.GetComponent<AudioSource>();
            var minos = owner.GetComponent<MinosPrime>();
            if (minos != null)
            {
                minos.eid = owner; minos.mach = body; minos.anim = animator;
                minos.nma = agent; minos.gce = ground; minos.rb = rb;
                minos.sc = swing; minos.col = collider; minos.aud = audio;
                minos.head = owner.weakPoint != null ? owner.weakPoint.transform : owner.transform;
                minos.gz = GoreZone.ResolveGoreZone(owner.transform);
                minos.bossVersion = owner.GetComponent<BossHealthBar>() != null;
                if (minos.originalHp <= 0f && body != null)
                { minos.originalHp = body.health; minos.spawnPoint = owner.transform.position; }
            }
            var sisyphus = owner.GetComponent<SisyphusPrime>();
            if (sisyphus != null)
            {
                sisyphus.eid = owner; sisyphus.mach = body; sisyphus.anim = animator;
                sisyphus.nma = agent; sisyphus.gce = ground; sisyphus.rb = rb;
                sisyphus.sc = swing; sisyphus.col = collider; sisyphus.aud = audio;
                sisyphus.head = owner.weakPoint != null ? owner.weakPoint.transform : owner.transform;
                sisyphus.gz = GoreZone.ResolveGoreZone(owner.transform);
                sisyphus.bossVersion = owner.GetComponent<BossHealthBar>() != null;
                if (sisyphus.originalHp <= 0f && body != null)
                { sisyphus.originalHp = body.health; sisyphus.spawnPoint = owner.transform.position; }
            }
            var drone = owner.GetComponent<Drone>();
            if (drone != null)
            {
                // Drone.Start is skipped on replicas, but native death and the
                // crash explosion still run during authoritative death.
                if (drone.enemy == null) drone.enemy = body;
                if (drone.eid == null) drone.eid = owner;
                if (drone.rb == null) drone.rb = rb;
                if (drone.aud == null) drone.aud = audio;
                if (drone.anim == null) drone.anim = animator;
                if (drone.bsm == null) drone.bsm = MonoSingleton<BloodsplatterManager>.Instance;
                if (drone.gz == null) drone.gz = GoreZone.ResolveGoreZone(owner.transform);
                if (drone.kib == null) drone.kib = owner.GetComponent<KeepInBounds>();
                if (drone.difficulty < 0) drone.difficulty = global::Enemy.InitializeDifficulty(owner);
            }
            if ((minos != null || sisyphus != null) && swing != null) swing.OverrideEnemyIdentifier(owner);
            var chase = owner.GetComponent<MinotaurChase>();
            if (chase != null) chase.GetValues();
            var geryon = owner.GetComponent<Geryon>();
            if (geryon != null)
            {
                geryon.anim = animator; geryon.rb = rb; geryon.eid = owner; geryon.aud = audio;
                geryon.gz = GoreZone.ResolveGoreZone(owner.transform);
                geryon.bhb = owner.GetComponent<BossHealthBar>();
                if (geryon.projectileParent == null)
                { geryon.projectileParent = new GameObject("Bloodlink Geryon visual projectiles").transform; geryon.projectileParent.SetParent(owner.transform, false); }
            }
            var flesh = owner.GetComponent<DroneFlesh>();
            if (flesh != null)
            {
                flesh.eid = owner; flesh.drn = owner.GetComponent<Drone>();
                if (flesh.drn != null) flesh.drn.fleshDrone = true;
            }
            var catcher = owner.GetComponent<Deathcatcher>();
            if (catcher != null)
            {
                catcher.eid = owner; catcher.anim = animator; catcher.col = owner.GetComponent<CapsuleCollider>();
                catcher.affectedGoreZone = GoreZone.ResolveGoreZone(owner.transform);
                if (catcher.chargeSphere != null)
                { catcher.block = new MaterialPropertyBlock(); catcher.chargeAud = catcher.chargeSphere.GetComponent<AudioSource>(); }
            }
        }

        internal static void TickDeath(EnemyIdentifier owner)
        {
            if (owner == null || !owner.dead) return;
            var minos = owner.GetComponent<MinosPrime>();
            if (minos != null && !minos.activated && minos.rb != null) minos.Update();
            var sisyphus = owner.GetComponent<SisyphusPrime>();
            if (sisyphus != null && !sisyphus.activated && sisyphus.rb != null) sisyphus.Update();
            // Do not enable the script: Prime.OnEnable immediately ends an outro
            // once activated=false. Its dead-only presentation is ticked directly.
        }
    }
}
