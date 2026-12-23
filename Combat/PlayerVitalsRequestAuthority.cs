using System;
using System.Collections.Generic;
using ULTRAKILL.Enemy;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    /// <summary>
    /// Finds a live game-side source near the sender's authoritative snapshot before the host
    /// accepts client-reported health changes. Projectile sweeps and enemy explosions are
    /// applied directly by the host and do not use this request path.
    /// </summary>
    internal static class PlayerVitalsRequestAuthority
    {
        // Validating one report walks up to 18 kinds of hazard. SceneIndex keeps those
        // lists alive; the native search is only the fallback while a level primes.
        private static List<T> Live<T>() where T : MonoBehaviour =>
            Core.SceneIndex.TryLive<T>(out var items) ? items : new List<T>(Core.SceneQuery.Find<T>());

        // The body being checked: its native capsule at the reported tick. A report
        // names a contact between two snapshots, so the margin grows with speed.
        private static PlayerCapsule body;
        private static float slack;
        private static readonly HashSet<ulong> claimedSuperCharges = new HashSet<ulong>();

        // Blood is spawned by each machine on its own, in another order and place.
        // The host therefore also accepts healing beside a fresh hit on an enemy.
        private const int MaximumRecentHits = 48;
        private const float BloodLifetime = 2.5f, BloodReach = 14f;
        private static readonly Vector3[] recentHitPositions = new Vector3[MaximumRecentHits];
        private static readonly float[] recentHitTimes = new float[MaximumRecentHits];
        private static int nextRecentHit;

        internal static void NoteEnemyHit(Vector3 position)
        {
            recentHitPositions[nextRecentHit] = position;
            recentHitTimes[nextRecentHit] = Time.time;
            nextRecentHit = (nextRecentHit + 1) % MaximumRecentHits;
        }

        private static void Probe(PlayerSnapshot player)
        {
            body = PlayerCapsule.Of(player);
            slack = .22f + Mathf.Min(1.8f, player.Velocity.magnitude * .04f);
        }

        internal static int GetAuthorizedDamage(NetworkService network, PlayerSnapshot player, int requested)
        {
            if (network == null || player == null) return 0;
            Probe(player);
            var health = network.Players.TryGetValue(player.PlayerId, out var current) && current != null ? current.Health : player.Health;
            return FindDamageLimit(player.Position, health, requested);
        }

        internal static int GetAuthorizedHeal(PlayerSnapshot player, int requested)
        {
            if (player == null || requested <= 0) return 0;
            // Leaving the heat of an Encore level heals its own player completely.
            if (requested >= 200 && MonoSingleton<HeatResistance>.Instance != null) return requested;
            Probe(player);
            float now = Time.time;
            for (var i = 0; i < MaximumRecentHits; i++)
                if (recentHitTimes[i] > 0f && now - recentHitTimes[i] <= BloodLifetime &&
                    (recentHitPositions[i] - player.Position).sqrMagnitude <= BloodReach * BloodReach) return requested;
            var maximum = 0;
            var blood = Live<Bloodsplatter>();
            for (var i = 0; i < blood.Count && maximum < requested; i++)
            {
                var splatter = blood[i];
                if (splatter != null && splatter.enabled && splatter.ready && splatter.gameObject.activeInHierarchy && Touches(splatter))
                    maximum += Mathf.Clamp(Math.Max(3, splatter.hpAmount), 1, 200);
            }
            return Math.Min(requested, maximum);
        }

        // Each player may use a red soul orb once, even though every machine keeps
        // its own copy of the orb.
        internal static bool TryClaimSuperCharge(PlayerSnapshot player)
        {
            if (player == null) return false;
            Probe(player);
            slack += 1.5f;
            var bonuses = Live<Bonus>();
            for (var i = 0; i < bonuses.Count; i++)
            {
                var bonus = bonuses[i];
                if (bonus == null || !bonus.superCharge || !bonus.gameObject.activeInHierarchy || !Touches(bonus)) continue;
                if (claimedSuperCharges.Add(ClaimKey(player.PlayerId, bonus.GetInstanceID()))) return true;
            }
            return false;
        }

        // Things a guest parries with its own arm that the host does not resolve:
        // the live object next to the player is the proof.
        internal static bool HasFullHealSource(PlayerSnapshot player)
        {
            const float reach = 7f;
            var center = player.Position;
            return Near(Live<ThrownSword>(), center, reach) || Near(Live<MassSpear>(), center, reach) || Near(Live<Landmine>(), center, reach) ||
                Near(Live<Cannonball>(), center, reach) || Near(Live<ParryReceiver>(), center, reach);
        }

        private static bool Near<T>(List<T> items, Vector3 center, float reach) where T : MonoBehaviour
        {
            for (var i = 0; i < items.Count; i++)
                if (items[i] != null && items[i].isActiveAndEnabled && (items[i].transform.position - center).sqrMagnitude <= reach * reach) return true;
            return false;
        }

        public static void ForgetPlayer(uint playerId)
        {
            if (playerId == 0) return;
            claimedSuperCharges.RemoveWhere(key => (uint)(key >> 32) == playerId);
        }

        public static void Reset()
        {
            claimedSuperCharges.Clear();
            Array.Clear(recentHitTimes, 0, recentHitTimes.Length);
        }

        private static int FindDamageLimit(Vector3 position, int currentHealth, int requested)
        {
            if (requested <= 0) return 0;
            var maximum = ULTRAKILL.Bloodlink.Enemies.FraudAttackSync.GetAuthorizedBeamDamage(position);

            if (maximum >= requested) return requested;

            var hurtZones = Live<HurtZone>();
            for (var i = 0; i < hurtZones.Count; i++)
            {
                var zone = hurtZones[i];
                if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy ||
                    zone.affected == AffectedSubjects.EnemiesOnly || zone.setDamage <= 0f) continue;
                if (Touches(zone))
                {
                    var damage = zone.setDamage;
                    var difficulty = MonoSingleton<PrefsManager>.Instance != null
                        ? MonoSingleton<PrefsManager>.Instance.GetInt("difficulty") : 2;
                    if (difficulty < 2 && damage < 100f) damage *= difficulty == 1 ? 0.5f : 0.25f;
                    maximum = Math.Max(maximum, Mathf.Clamp(Mathf.FloorToInt(damage), 1, 200));
                }
            }

            // SwingCheck2 damage is resolved by EnemyMeleeSync on the host. Do not
            // also accept a client report for that swing and charge the hit twice.

            if (maximum >= requested) return requested;

            var fireZones = Live<FireZone>();
            for (var i = 0; i < fireZones.Count; i++)
            {
                var zone = fireZones[i];
                if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy || !zone.canHurtPlayer ||
                    zone.source == FlameSource.None || zone.playerDamage <= 0) continue;
                if (Touches(zone))
                {
                    var damage = zone.playerDamage;
                    if (zone.source == FlameSource.Streetcleaner)
                    {
                        var cleaner = zone.GetComponentInParent<Streetcleaner>();
                        if (cleaner == null || !cleaner.damaging || cleaner.eid == null || cleaner.eid.target == null || !cleaner.eid.target.isPlayer) continue;
                        damage = Mathf.FloorToInt(damage * cleaner.eid.totalDamageModifier);
                    }
                    maximum = Math.Max(maximum, Mathf.Clamp(damage, 1, 200));
                }
            }

            if (maximum >= requested) return requested;

            var deathZones = Live<DeathZone>();
            for (var i = 0; i < deathZones.Count; i++)
            {
                var zone = deathZones[i];
                if (zone == null || !zone.enabled || !zone.gameObject.activeInHierarchy ||
                    zone.affected == AffectedSubjects.EnemiesOnly) continue;
                if (Touches(zone))
                    maximum = Math.Max(maximum, zone.notInstakill ? Mathf.Clamp(zone.damage, 1, 200) : 200);
            }

            if (maximum >= requested) return requested;

            var nails = Live<Nail>();
            for (var i = 0; i < nails.Count; i++)
            {
                var nail = nails[i];
                if (nail == null || !nail.enabled || !nail.gameObject.activeInHierarchy || !nail.enemy || nail.hit) continue;
                var travel = (nail.rb != null ? nail.rb.velocity.magnitude : 0f) * Time.fixedDeltaTime;
                if (body.Distance(nail.transform.position) <= Mathf.Min(1.5f, travel) + slack)
                    maximum = Math.Max(maximum, 8);
            }

            if (maximum >= requested) return requested;

            var massSpears = Live<MassSpear>();
            for (var i = 0; i < massSpears.Count; i++)
            {
                var spear = massSpears[i];
                if (spear == null || !spear.enabled || !spear.gameObject.activeInHierarchy || spear.hitPlayer) continue;
                var targetsPlayer = spear.targetHandle != null && spear.targetHandle.target != null &&
                    spear.targetHandle.target.Type == TargetType.PLAYER;
                if (!targetsPlayer) continue;
                var velocity = spear.rb != null ? spear.rb.velocity : Vector3.zero;
                if (body.TouchesSegment(spear.transform.position - velocity * Time.fixedDeltaTime, spear.transform.position, .5f + slack))
                    maximum = Math.Max(maximum, Mathf.Clamp(Mathf.RoundToInt(25f * spear.damageMultiplier), 1, 200));
            }

            if (maximum >= requested) return requested;

            var blackHoles = Live<BlackHoleProjectile>();
            for (var i = 0; i < blackHoles.Count; i++)
            {
                var hole = blackHoles[i];
                if (hole == null || !hole.enabled || !hole.gameObject.activeInHierarchy || !hole.enemy ||
                    hole.target == null || !hole.target.isPlayer) continue;
                var colliders = hole.GetComponentsInChildren<Collider>(false);
                var hasLiveCollider = false;
                for (var colliderIndex = 0; colliderIndex < colliders.Length; colliderIndex++)
                    if (colliders[colliderIndex] != null && colliders[colliderIndex].enabled) { hasLiveCollider = true; break; }
                if (!hasLiveCollider) continue;
                if (!TouchesAny(colliders)) continue;
                maximum = Math.Max(maximum, currentHealth > 10 ? Math.Max(1, currentHealth - 1) : 10);
            }

            if (maximum >= requested) return requested;

            var waters = Live<Water>();
            List<EnemyIdentifier> enemies = null;
            for (var waterIndex = 0; waterIndex < waters.Count; waterIndex++)
            {
                var water = waters[waterIndex];
                if (water == null || !water.enabled || !water.gameObject.activeInHierarchy ||
                    !Touches(water)) continue;
                // Most damage reports do not touch electrified water. Do not
                // scan every enemy until a live water collider actually overlaps.
                if (enemies == null) enemies = Live<EnemyIdentifier>();
                for (var enemyIndex = 0; enemyIndex < enemies.Count; enemyIndex++)
                {
                    var enemy = enemies[enemyIndex];
                    if (enemy != null && !enemy.dead && enemy.gameObject.activeInHierarchy &&
                        enemy.touchingWaters != null && enemy.touchingWaters.Contains(water))
                    {
                        maximum = Math.Max(maximum, 50);
                        break;
                    }
                }
                if (maximum >= 50) break;
            }

            if (maximum >= requested) return requested;

            var wickedEnemies = Live<Wicked>();
            for (var i = 0; i < wickedEnemies.Count; i++)
            {
                var wicked = wickedEnemies[i];
                if (wicked == null || !wicked.enabled || !wicked.gameObject.activeInHierarchy) continue;
                var identifier = wicked.GetComponent<EnemyIdentifier>();
                if (identifier == null || identifier.dead) continue;
                if (Touches(wicked))
                    maximum = Math.Max(maximum, 200);
            }

            if (maximum >= requested) return requested;

            var heatResistance = MonoSingleton<HeatResistance>.Instance;
            if (currentHealth > 100 && heatResistance != null && heatResistance.heatResistance <= 0f)
                maximum = Math.Max(maximum, currentHealth - 100);

            if (maximum >= requested) return requested;

            var continuousBeams = Live<ContinuousBeam>();
            for (var i = 0; i < continuousBeams.Count; i++)
            {
                var beam = continuousBeams[i];
                if (beam == null || !beam.enabled || !beam.gameObject.activeInHierarchy || !beam.enemy ||
                    !beam.canHitPlayer || beam.off || beam.dying || beam.damage <= 0f) continue;
                var line = beam.GetComponent<LineRenderer>();
                if (line == null || !line.enabled || line.positionCount < 2) continue;
                var start = line.GetPosition(0);
                var end = line.GetPosition(line.positionCount - 1);
                if (body.TouchesSegment(start, end, Mathf.Min(2.3f, beam.beamWidth) + slack))
                    maximum = Math.Max(maximum, 200);
            }

            if (maximum >= requested) return requested;

            var beamguns = Live<BeamgunBeam>();
            for (var i = 0; i < beamguns.Count; i++)
            {
                var beam = beamguns[i];
                if (beam == null || !beam.enabled || !beam.gameObject.activeInHierarchy || !beam.active || !beam.canHitPlayer) continue;
                var line = beam.GetComponent<LineRenderer>();
                if (line == null || !line.enabled || line.positionCount < 2) continue;
                if (body.TouchesSegment(line.GetPosition(0), line.GetPosition(line.positionCount - 1), Mathf.Min(2.3f, beam.beamWidth) + slack))
                    maximum = Math.Max(maximum, 10);
            }

            if (maximum >= requested) return requested;

            var revolverBeams = Live<RevolverBeam>();
            for (var i = 0; i < revolverBeams.Count; i++)
            {
                var beam = revolverBeams[i];
                if (beam == null || !beam.enabled || !beam.gameObject.activeInHierarchy || beam.beamType != BeamType.Enemy || beam.damage <= 0f) continue;
                var line = beam.GetComponent<LineRenderer>();
                if (line == null || !line.enabled || line.positionCount < 2) continue;
                if (body.TouchesSegment(line.GetPosition(0), line.GetPosition(line.positionCount - 1), Mathf.Min(2.3f, line.widthMultiplier) + slack))
                    maximum = Math.Max(maximum, Mathf.Clamp(Mathf.RoundToInt(beam.damage * 10f), 1, 200));
            }

            if (maximum >= requested) return requested;

            var thrownSwords = Live<ThrownSword>();
            for (var i = 0; i < thrownSwords.Count; i++)
            {
                var sword = thrownSwords[i];
                if (sword == null || !sword.enabled || !sword.gameObject.activeInHierarchy || !sword.active || sword.friendly || sword.thrownBy == null) continue;
                if (body.Distance(sword.transform.position) <= .6f + slack)
                    maximum = Math.Max(maximum, 30);
            }

            if (maximum >= requested) return requested;

            var insignias = Live<VirtueInsignia>();
            for (var i = 0; i < insignias.Count; i++)
            {
                var insignia = insignias[i];
                if (insignia == null || !insignia.enabled || !insignia.gameObject.activeInHierarchy ||
                    insignia.target == null || !insignia.target.isPlayer || insignia.damage <= 0) continue;
                var source = insignia.explosion != null ? insignia.explosion.transform : insignia.transform;
                if (Touches(source)) maximum = Math.Max(maximum, Mathf.Clamp(insignia.damage, 1, 200));
            }

            if (maximum >= requested) return requested;

            var shockwaves = Live<PhysicalShockwave>();
            for (var i = 0; i < shockwaves.Count; i++)
            {
                var wave = shockwaves[i];
                if (wave == null || !wave.enabled || !wave.gameObject.activeInHierarchy || !wave.enemy || wave.fading ||
                    wave.damage <= 0) continue;
                var colliders = wave.GetComponentsInChildren<Collider>(false);
                var overlaps = TouchesAny(colliders);
                if (!overlaps && wave.portalReplicas != null)
                    foreach (var replica in wave.portalReplicas)
                        if (replica != null && Touches(replica.transform)) { overlaps = true; break; }
                var withinWaveRadius = (position - wave.transform.position).sqrMagnitude <=
                    Mathf.Pow(Mathf.Max(wave.maxSize, wave.transform.lossyScale.x), 2f);
                if (overlaps || withinWaveRadius)
                    maximum = Math.Max(maximum, Mathf.Clamp(wave.damage, 1, 200));
            }

            if (maximum >= requested) return requested;

            var attackTrails = Live<AttackTrail>();
            for (var i = 0; i < attackTrails.Count; i++)
            {
                var trail = attackTrails[i];
                if (trail == null || !trail.enabled || !trail.gameObject.activeInHierarchy || trail.target == null || trail.pivot == null) continue;
                var start = trail.target.position;
                var end = trail.target.position + (trail.target.position - trail.pivot.position).normalized * Mathf.Max(1, trail.distance);
                if (body.TouchesSegment(start, end, 5f + slack))
                    maximum = Math.Max(maximum, 30);
            }

            return requested > 0 && maximum > 0 ? Math.Min(requested, maximum) : 0;
        }

        private static bool Touches(Component source)
        {
            colliderScratch.Clear();
            source.GetComponentsInChildren(false, colliderScratch);
            var touches = TouchesAny(colliderScratch);
            colliderScratch.Clear();
            return touches;
        }

        private static readonly List<Collider> colliderScratch = new List<Collider>(16);
        private static bool TouchesAny(IReadOnlyList<Collider> colliders)
        {
            for (var i = 0; i < colliders.Count; i++) if (body.Touches(colliders[i], slack)) return true;
            return false;
        }

        private static ulong ClaimKey(uint playerId, int bonusInstanceId)
        {
            return ((ulong)playerId << 32) | (uint)bonusInstanceId;
        }
    }
}
