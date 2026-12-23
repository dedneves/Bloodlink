using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;
using UnityEngine.AI;

namespace ULTRAKILL.Bloodlink.Enemies
{
    /// <summary>
    /// Suppresses local enemy decision-making on clients while leaving collision,
    /// health, renderers, and animation available for host snapshots.
    /// </summary>
    internal sealed class EnemyReplicaAuthority : MonoBehaviour
    {
        private readonly Dictionary<Behaviour, bool> originalBehaviours = new Dictionary<Behaviour, bool>();
        private readonly Dictionary<NavMeshAgent, bool> originalAgents = new Dictionary<NavMeshAgent, bool>();
        private readonly Dictionary<Animator, bool> originalFireEvents = new Dictionary<Animator, bool>();
        private readonly Dictionary<Animator, bool> originalRootMotion = new Dictionary<Animator, bool>();
        private sealed class PlaybackState
        {
            internal RuntimeAnimatorController Controller;
            internal float Speed;
            internal AnimatorUpdateMode UpdateMode;
            internal float[] Weights;
        }
        private readonly Dictionary<Animator, bool> replicatedAnimatorEnabled = new Dictionary<Animator, bool>();
        internal void SetReplicatedAnimatorEnabled(Animator animator, bool enabled)
        {
            if (animator == null || releasedForDeath || !BelongsToReplica(animator)) return;
            if (!originalAnimatorEnabled.ContainsKey(animator)) originalAnimatorEnabled.Add(animator, animator.enabled);
            if (!originalAnimatorCulling.ContainsKey(animator)) originalAnimatorCulling.Add(animator, animator.cullingMode);
            if (!originalFireEvents.ContainsKey(animator)) originalFireEvents.Add(animator, animator.fireEvents);
            if (!originalRootMotion.ContainsKey(animator)) originalRootMotion.Add(animator, animator.applyRootMotion);
            replicatedAnimatorEnabled[animator] = enabled;
            animator.fireEvents = false; animator.applyRootMotion = false;
            animator.enabled = enabled;
            animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            if (enabled) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        private readonly Dictionary<Animator, PlaybackState> originalPlayback = new Dictionary<Animator, PlaybackState>();
        internal void RememberPlayback(Animator animator)
        {
            if (animator == null || releasedForDeath) return;
            PlaybackState state;
            if (originalPlayback.TryGetValue(animator, out state) && state.Controller == animator.runtimeAnimatorController) return;
            var weights = new float[Mathf.Min(animator.layerCount, ULTRAKILL.Bloodlink.Networking.EnemyPresentationCodec.MaximumLayers)];
            for (int i = 0; i < weights.Length; i++) weights[i] = animator.GetLayerWeight(i);
            originalPlayback[animator] = new PlaybackState { Controller = animator.runtimeAnimatorController, Speed = animator.speed, UpdateMode = animator.updateMode, Weights = weights };
        }
        private EnemyVisualBinding visualBinding;
        internal void BindVisual(EnemyVisualBinding binding)
        {
            visualBinding = binding;
            visualBinding.PrepareNativeReferences();
            if (releasedForDeath) visualBinding.ReleaseForDeath();
        }
        internal bool IsSuppressedVisualController(Component component)
        {
            if (!BelongsToReplica(component) || !(component is Behaviour behaviour) || behaviour.enabled) return false;
            return component is EnemyScript || component is global::Enemy || component is NavMeshAgent ||
                IsLegacyController(component);
        }
        private static bool IsLegacyController(Component component) => component is Geryon || component is MinotaurChase || component is DroneFlesh ||
            component is Deathcatcher || component is Wicked || component is Mandalore || component is LeviathanHead || component is LeviathanTail || component is Idol;
        // Turrets, parasites and mortars sit on a child of the enemy (or beside
        // its controller) and fire on their own. Left running, every guest saw
        // the host's shot plus one of their own machine's making.
        private readonly List<MonoBehaviour> mountedWeapons = new List<MonoBehaviour>();
        private void FindMountedWeapons()
        {
            mountedWeapons.Clear();
            mountedWeapons.AddRange(GetComponentsInChildren<MortarLauncher>(true));
            mountedWeapons.AddRange(GetComponentsInChildren<Parasite>(true));
            foreach (var turret in GetComponentsInChildren<DroneFlesh>(true)) if (turret.transform != transform) mountedWeapons.Add(turret);
            mountedWeapons.RemoveAll(notOwned);
        }
        // The shots come from the host; which way the barrel looks does not.
        private void AimMountedWeapons(BloodlinkPlugin plugin)
        {
            var target = Vector3.zero; float best = float.MaxValue;
            foreach (var player in plugin.Network.Players.Values)
            {
                if (player.Health == 0) continue;
                float distance = (player.Position - transform.position).sqrMagnitude;
                if (distance < best) { best = distance; target = player.Position; }
            }
            if (best == float.MaxValue) return;
            foreach (var weapon in mountedWeapons)
            {
                if (weapon == null || weapon is MortarLauncher) continue;
                var mount = weapon.transform; var direction = target - mount.position;
                if (direction.sqrMagnitude < .01f) continue;
                var aim = Quaternion.LookRotation(direction, Vector3.up);
                if (weapon is DroneFlesh turret && turret.rotationOffset != Vector3.zero)
                    aim = (mount.parent != null ? mount.parent.rotation : Quaternion.identity) *
                        Quaternion.Euler((Quaternion.Inverse(mount.parent != null ? mount.parent.rotation : Quaternion.identity) * aim).eulerAngles + turret.rotationOffset);
                mount.rotation = Quaternion.RotateTowards(mount.rotation, aim, Time.deltaTime * (Quaternion.Angle(mount.rotation, aim) * 6f + 1f));
            }
        }
        private bool activeReplica;
        private readonly List<EnemyScript> scripts = new List<EnemyScript>();
        private bool componentsDiscovered;
        private readonly List<global::Enemy> nativeControllers = new List<global::Enemy>();
        private readonly List<MonoBehaviour> legacyControllers = new List<MonoBehaviour>();
        private readonly List<MonoBehaviour> legacyDiscoveryScratch = new List<MonoBehaviour>();
        private readonly List<NavMeshAgent> agents = new List<NavMeshAgent>();
        private readonly List<Animator> animators = new List<Animator>();
        private sealed class BodyState { internal bool Kinematic, Gravity; }
        private readonly Dictionary<Rigidbody, BodyState> originalBodies = new Dictionary<Rigidbody, BodyState>();
        private readonly Dictionary<Animator, bool> originalAnimatorEnabled = new Dictionary<Animator, bool>();
        private readonly Dictionary<Animator, AnimatorCullingMode> originalAnimatorCulling = new Dictionary<Animator, AnimatorCullingMode>();
        private readonly List<Rigidbody> bodies = new List<Rigidbody>();
        private EnemyIdentifier identity;
        private bool releasedForDeath;
        private bool nativeBodiesPrepared;
        private float nextComponentRefresh;
        private float nextRigCheck;
        private Rigidbody rootBody;
        private float nextCorpseGuard;

        public void Activate()
        {
            if (activeReplica) return;
            activeReplica = true;
            identity = GetComponent<EnemyIdentifier>();
            releasedForDeath = identity != null && identity.dead;
            PrepareNativeBodyReferences();
            // Preserve authored visibility until the host projects the mesh state.
            SuppressControllers();
            FillControllerReferences();
        }

        // The replica is created inside an inactive construction root, so base
        // Start methods may be skipped. Native hurt/death/gore code still runs
        // on disabled behaviours, but it needs the same cached references the
        // game's Enemy.Start would have supplied. Prepare those fields without
        // running target registration, music or any AI code.
        private void PrepareNativeBodyReferences()
        {
            if (nativeBodiesPrepared || identity == null) return;
            nativeBodiesPrepared = true;
            try { identity.ForceGetHealth(); } catch (System.Exception) { }
            try { identity.GetGoreZone(); } catch (System.Exception) { }
            var controllers = identity.GetComponentsInChildren<global::Enemy>(true);
            for (var i = 0; i < controllers.Length; i++)
            {
                var body = controllers[i];
                if (body == null || body.GetComponentInParent<EnemyIdentifier>(true) != identity) continue;
                try
                {
                    if (body.eid == null) body.eid = identity;
                    if (body.script == null) body.script = identity.GetComponent<EnemyScript>();
                    if (body.bsm == null) body.bsm = MonoSingleton<BloodsplatterManager>.Instance;
                    if (body.aud == null) body.aud = body.GetComponent<AudioSource>();
                    if (body.deathTokenSource == null) body.deathTokenSource = new System.Threading.CancellationTokenSource();
                    if (body.rb == null) body.rb = body.GetComponent<Rigidbody>();
                    if (body.rbs == null || body.rbs.Length == 0) body.rbs = body.GetComponentsInChildren<Rigidbody>(true);
                    if (body.gc == null) body.gc = body.GetComponentInChildren<GroundCheckEnemy>(true);
                    if (body.anim == null) body.anim = body.GetComponentInChildren<Animator>();
                    if (body.smr == null) body.smr = body.GetComponentInChildren<SkinnedMeshRenderer>();
                    body.GetGoreZone();
                    if (body.originalHealth <= 0f && body.health > 0f) body.originalHealth = body.health;
                }
                catch (System.Exception) { }
            }
            PrimeReplicaPresentation.Prepare(identity);
        }
        // Called once the controllers are disabled (their Start will not run).
        private void FillControllerReferences()
        { try { NativeReplicaReferences.Fill(identity); } catch (System.Exception) { } }

        internal void ReleaseBodyForDeath()
        {
            if (releasedForDeath) return;
            releasedForDeath = true;
            try { NativeReplicaReferences.Fill(identity); } catch (System.Exception) { }
            visualBinding?.ReleaseForDeath();
            RestoreBodies();
            foreach (var pair in originalPlayback)
                if (pair.Key != null)
                {
                    pair.Key.updateMode = pair.Value.UpdateMode;
                    // The last live packet can carry host hitstop speed zero.
                    // Dead enemies no longer receive live animation packets, so
                    // leaving that value freezes the native outro indefinitely.
                    pair.Key.speed = EnemyAnimationSyncPolicy.DeathPlaybackSpeed(pair.Value.Speed);
                }
            foreach (var pair in originalAnimatorEnabled)
                if (pair.Key != null)
                {
                    bool known = replicatedAnimatorEnabled.TryGetValue(pair.Key, out var replicated);
                    pair.Key.enabled = EnemyAnimationSyncPolicy.DeathAnimatorEnabled(pair.Value, known, replicated);
                }
            // Death animation events own native cosmetic completion (including
            // chest explosion and limb release). Live attack events stay muted.
            foreach (var pair in originalFireEvents)
                if (pair.Key != null) pair.Key.fireEvents = pair.Value;
            foreach (var pair in originalRootMotion)
                if (pair.Key != null) pair.Key.applyRootMotion = pair.Value;
            // Native death methods still run on disabled behaviours. Never restore
            // live AI here: an identity can be dead before GoLimp has completed.
        }

        private void Update()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (!activeReplica || plugin == null || !plugin.IsConnected || plugin.IsHost)
            {
                RestoreControllers();
                Destroy(this);
                return;
            }
            if (identity != null && identity.dead) ReleaseBodyForDeath();
            if (releasedForDeath)
            {
                if (identity != null && (identity.enemyType == EnemyType.MinosPrime || identity.enemyType == EnemyType.SisyphusPrime))
                    PrimeReplicaPresentation.TickDeath(identity);
                if (Time.unscaledTime < nextCorpseGuard) return;
                nextCorpseGuard = Time.unscaledTime + .5f;
            }
            SuppressControllers();
            if (!releasedForDeath && mountedWeapons.Count != 0) AimMountedWeapons(plugin);
        }

        private void FixedUpdate()
        {
            if (!releasedForDeath || identity == null || !identity.dead) return;
            var chase = identity.GetComponent<MinotaurChase>();
            if (chase != null && chase.dead && chase.dragging) chase.FixedUpdate();
        }

        private void SuppressControllers()
        {
            // Only a fresh component list can hold a component not seen before.
            bool refreshed = !componentsDiscovered || Time.unscaledTime >= nextComponentRefresh;
            if (refreshed)
            {
                if (!componentsDiscovered) FindMountedWeapons();
                GetComponentsInChildren(true, scripts);
                componentsDiscovered = true;
                GetComponentsInChildren(true, nativeControllers);
                legacyControllers.Clear();
                // Head and tail are nested. The other legacy controllers are
                // authored on their identity root; avoid a second full tree
                // walk for every ordinary enemy in portal-heavy levels.
                if (identity != null && identity.enemyType == EnemyType.Leviathan)
                    GetComponentsInChildren(true, legacyDiscoveryScratch);
                else GetComponents(legacyDiscoveryScratch);
                foreach (var script in legacyDiscoveryScratch)
                    if (IsLegacyController(script))
                        legacyControllers.Add(script);
                foreach (var weapon in mountedWeapons) if (weapon != null && !legacyControllers.Contains(weapon)) legacyControllers.Add(weapon);
                GetComponentsInChildren(true, agents);
                GetComponentsInChildren(true, animators);
                GetComponentsInChildren(true, bodies);
                // Ownership is resolved once per refresh. Testing it per
                // component per frame cost one GetComponentInParent hierarchy
                // walk for every script, agent and animator of every replica.
                scripts.RemoveAll(notOwned); nativeControllers.RemoveAll(notOwned); legacyControllers.RemoveAll(notOwned);
                agents.RemoveAll(notOwned); animators.RemoveAll(notOwned);
                if (!releasedForDeath)
                    foreach (var body in bodies)
                        if (body != null && IsSnapshotBody(body) && !originalBodies.ContainsKey(body))
                            originalBodies.Add(body, new BodyState { Kinematic = body.isKinematic, Gravity = body.useGravity });
                nextComponentRefresh = Time.unscaledTime + 1f + (GetInstanceID() & 7) * .02f;
                rootBody = GetComponent<Rigidbody>();
                nextRigCheck = 0f;
            }
            foreach (var script in scripts)
                if (script != null) RememberAndDisable(script, originalBehaviours, refreshed);
            foreach (var controller in nativeControllers)
                if (controller != null) RememberAndDisable(controller, originalBehaviours, refreshed);
            foreach (var controller in legacyControllers)
                if (controller != null) RememberAndDisable(controller, originalBehaviours, refreshed);

            foreach (var agent in agents)
            {
                if (agent == null) continue;
                var wasEnabled = agent.enabled;
                if (refreshed && !originalAgents.ContainsKey(agent)) originalAgents.Add(agent, wasEnabled);
                if (wasEnabled) agent.enabled = false;
            }

            if (releasedForDeath) return;
            // A native hit may wake the root body at any moment; the rest of the
            // rig is only ever rewritten by this mod, which sets it right itself.
            if (rootBody != null && !rootBody.isKinematic && originalBodies.ContainsKey(rootBody)) Hold(rootBody);
            if (Time.unscaledTime < nextRigCheck) return;
            nextRigCheck = Time.unscaledTime + .1f;
            foreach (var animator in animators)
            {
                if (animator == null) continue;
                if (!originalAnimatorEnabled.ContainsKey(animator)) originalAnimatorEnabled.Add(animator, animator.enabled);
                if (!originalAnimatorCulling.ContainsKey(animator)) originalAnimatorCulling.Add(animator, animator.cullingMode);
                if (!originalRootMotion.ContainsKey(animator)) originalRootMotion.Add(animator, animator.applyRootMotion);
                if (!originalFireEvents.ContainsKey(animator)) originalFireEvents.Add(animator, animator.fireEvents);
                // Host snapshots animate the replica; animation events must not
                // spawn a second local attack or projectile.
                if (animator.fireEvents) animator.fireEvents = false;
                if (animator.applyRootMotion) animator.applyRootMotion = false;
                if (animator.runtimeAnimatorController != null)
                {
                    bool wanted = !replicatedAnimatorEnabled.TryGetValue(animator, out var desired) || desired;
                    if (animator.enabled != wanted) animator.enabled = wanted;
                    if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            // Root motion follows host snapshots. Every owned body except a
            // projectile is kinematic while alive, including boss attachments;
            // ReleaseBodyForDeath restores their authored ragdoll state.
            foreach (var pair in originalBodies)
                if (pair.Key != null && (!pair.Key.isKinematic || pair.Key.useGravity) && pair.Key.transform.IsChildOf(transform)) Hold(pair.Key);
        }

        private static void Hold(Rigidbody body)
        {
            if (!body.isKinematic) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; body.isKinematic = true; }
            if (body.useGravity) body.useGravity = false;
        }

        private System.Predicate<Component> notOwnedPredicate;
        private System.Predicate<Component> notOwned => notOwnedPredicate ?? (notOwnedPredicate = component => !BelongsToReplica(component));
        private bool BelongsToReplica(Component component)
        {
            // Summoned/nested identities have their own authority and cleanup.
            // A parent's cached hierarchy must not capture a child's original
            // enabled state after that child has already become a replica.
            return component != null && component.GetComponentInParent<EnemyIdentifier>(true) == identity;
        }

        private bool IsSnapshotBody(Rigidbody body)
        {
            if (body == null || identity == null || body.GetComponentInParent<EnemyIdentifier>(true) != identity) return false;
            // Projectiles and spawned props own their local trajectory. Every
            // other body in the replica hierarchy must be kinematic while alive;
            // otherwise arms, legs, wings and boss attachments keep simulating
            // gravity and visibly fly/fall away from the snapshot root.
            return body.GetComponentInParent<Projectile>(true) == null;
        }

        private static void RememberAndDisable(Behaviour behaviour, Dictionary<Behaviour, bool> remembered, bool refreshed)
        {
            if (refreshed && !remembered.ContainsKey(behaviour))
            {
                remembered.Add(behaviour, behaviour.enabled);
                if (behaviour is MonoBehaviour script)
                {
                    script.CancelInvoke();
                    script.StopAllCoroutines();
                }
            }
            if (behaviour.enabled) behaviour.enabled = false;
        }

        private void RestoreControllers()
        {
            visualBinding?.Dispose(); visualBinding = null;
            bool corpse = releasedForDeath || (identity != null && identity.dead);
            // A native death has already configured the ragdoll. Restoring the
            // pre-death body/AI state here would revive attacks or freeze limbs.
            if (!corpse) RestoreBodies();
            foreach (var pair in originalBehaviours)
                if (pair.Key != null) pair.Key.enabled = !corpse && pair.Value;
            foreach (var pair in originalAgents)
                if (pair.Key != null) pair.Key.enabled = !corpse && pair.Value;
            if (!corpse)
            {
                foreach (var pair in originalPlayback)
                    if (pair.Key != null && pair.Key.runtimeAnimatorController == pair.Value.Controller)
                    {
                        pair.Key.speed = pair.Value.Speed;
                        pair.Key.updateMode = pair.Value.UpdateMode;
                        for (int i = 0; i < Mathf.Min(pair.Key.layerCount, pair.Value.Weights.Length); i++) pair.Key.SetLayerWeight(i, pair.Value.Weights[i]);
                    }
                foreach (var pair in originalRootMotion)
                    if (pair.Key != null) pair.Key.applyRootMotion = pair.Value;
                foreach (var pair in originalFireEvents)
                    if (pair.Key != null) pair.Key.fireEvents = pair.Value;
                foreach (var pair in originalAnimatorEnabled)
                    if (pair.Key != null) pair.Key.enabled = pair.Value;
                foreach (var pair in originalAnimatorCulling)
                    if (pair.Key != null) pair.Key.cullingMode = pair.Value;
            }
            originalPlayback.Clear(); replicatedAnimatorEnabled.Clear();
            originalBehaviours.Clear(); originalAgents.Clear(); originalRootMotion.Clear();
            originalFireEvents.Clear(); originalAnimatorEnabled.Clear(); originalAnimatorCulling.Clear(); originalBodies.Clear();
            // Forgotten here: the next suppression has to remember them all again.
            nextComponentRefresh = 0f;
        }

        private void RestoreBodies()
        {
            foreach (var pair in originalBodies)
            {
                if (pair.Key == null || pair.Key.GetComponentInParent<EnemyIdentifier>(true) != identity) continue;
                pair.Key.isKinematic = pair.Value.Kinematic;
                pair.Key.useGravity = pair.Value.Gravity;
            }
        }

        private void OnDestroy()
        {
            RestoreControllers();
        }
    }
}
