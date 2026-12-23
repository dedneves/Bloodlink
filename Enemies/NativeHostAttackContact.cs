using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
namespace ULTRAKILL.Bloodlink.Enemies
{
    // Remote target proxies deliberately have no local NewMovement/collider.
    // Native callbacks that address the singleton therefore need explicit host
    // contact resolution. The replica itself never executes these attack scripts.
    [DefaultExecutionOrder(2100)]
    internal sealed class NativeHostAttackContact : MonoBehaviour
    {
        private RevolverBeam beam;
        private LineRenderer beamLine;
        private ThrownSword[] swords;
        private Collider[] swordColliders;
        private MassSpear spear;
        private BlackHoleProjectile hole;
        private Landmine mine;
        private Grenade rocket;
        private Wicked wicked;
        private EnemyIdentifier identity;
        private Collider volume;
        private bool sampledBeam;
        private int attack;
        private readonly List<float> segments = new List<float>(96);
        internal static void Register(GameObject instance)
        {
            if (instance.GetComponent<NativeHostAttackContact>() != null) return;
            var beam = instance.GetComponent<RevolverBeam>();
            var swords = instance.GetComponentsInChildren<ThrownSword>(true);
            var spear = instance.GetComponent<MassSpear>(); var hole = instance.GetComponent<BlackHoleProjectile>();
            var mine = instance.GetComponent<Landmine>(); var rocket = instance.GetComponent<Grenade>();
            var wicked = instance.GetComponent<Wicked>();
            if (beam == null && swords.Length == 0 && spear == null && hole == null && mine == null && rocket == null && wicked == null) return;
            var contact = instance.AddComponent<NativeHostAttackContact>();
            contact.beam = beam; contact.beamLine = beam != null ? beam.GetComponent<LineRenderer>() : null;
            contact.swords = swords; contact.spear = spear; contact.hole = hole; contact.mine = mine; contact.rocket = rocket;
            contact.wicked = wicked; contact.identity = wicked != null ? instance.GetComponent<EnemyIdentifier>() : null;
            contact.swordColliders = new Collider[swords.Length];
            for (int i = 0; i < swords.Length; i++) contact.swordColliders[i] = swords[i].GetComponent<Collider>();
            contact.volume = instance.GetComponent<Collider>(); contact.attack = contact.GetInstanceID();
            EnemyMeleeSync.BeginExternalAttack(contact.attack);
        }
        // Snapshot error of a guest at ordinary speed.
        private const float ContactSlack = .15f;
        private void LateUpdate()
        {
            var plugin = BloodlinkPlugin.Instance; var network = plugin?.Network;
            if (network == null || !network.IsConnected || !network.IsHost || network.Players.Count <= 1 || !network.SceneSnapshotSyncReady ||
                Levels.SceneLoadPatch.BlocksSharedWorldSimulation || Time.timeScale <= 0f) return;
            bool isBeam = beam != null && beamLine != null && !sampledBeam && beam.isActiveAndEnabled &&
                beam.beamType == BeamType.Enemy && !beam.fake && !beam.deflected && beam.damage > 0;
            if (isBeam) FraudAttackSync.CopyLineSegments(beamLine, segments);
            foreach (var player in network.Players.Values)
            {
                if (player == null || player.PlayerId == network.LocalPlayerId || player.Health == 0 || (player.MovementFlags & GuestCombat.CannotBeHit) != 0 ||
                    !network.HasFreshPlayerSnapshot(player.PlayerId, .5f)) continue;
                var body = PlayerCapsule.Of(player);
                int damage = 0;
                bool wickedHit = wicked != null && identity != null && !identity.dead && body.Touches(volume, ContactSlack);
                if (wickedHit) damage = Mathf.Clamp(Mathf.RoundToInt(999f * identity.totalDamageModifier), 1, 200);
                if (isBeam)
                    for (int i = 0; i + 5 < segments.Count; i += 6)
                        if (body.TouchesSegment(new Vector3(segments[i], segments[i + 1], segments[i + 2]),
                            new Vector3(segments[i + 3], segments[i + 4], segments[i + 5]), Mathf.Min(2.3f, beamLine.widthMultiplier) + ContactSlack))
                        { damage = Mathf.Clamp(Mathf.RoundToInt(beam.damage * 10f), 1, 200); break; }
                if (swords != null) for (int i = 0; i < swords.Length; i++)
                {
                    var sword = swords[i];
                    if (sword != null && sword.active && !sword.friendly && sword.gameObject.activeInHierarchy && body.Touches(swordColliders[i], ContactSlack))
                    { damage = Mathf.Max(damage, 30); break; }
                }
                bool spearHit = spear != null && !spear.hitPlayer && !spear.beenStopped && !spear.deflected && !spear.returning && body.Touches(volume, ContactSlack);
                if (spearHit)
                    damage = Mathf.Max(damage, Mathf.Clamp(Mathf.RoundToInt(25f * spear.damageMultiplier), 1, 200));
                var target = hole != null ? RemoteLegacyTarget.Resolve(hole.target) : null;
                bool blackHole = hole != null && hole.enemy && target != null && target.PlayerId == player.PlayerId && body.Touches(volume, ContactSlack);
                bool hardDamage = blackHole && player.Health > 10;
                if (blackHole) damage = Mathf.Max(damage, NativeAttackContactPolicy.BlackHoleDamage(player.Health));
                if (damage > 0 && EnemyMeleeSync.ApplyExternalDamage(attack, network, player.PlayerId, damage))
                {
                    if (spearHit) { RemoteSpearLatch.Attach(spear, player.PlayerId); return; }
                    if (wickedHit)
                    {
                        wicked.GetHit();
                        EnemyMeleeSync.EndExternalAttack(attack);
                        EnemyMeleeSync.BeginExternalAttack(attack);
                        return;
                    }
                    if (blackHole)
                    {
                        if (hardDamage) plugin.SendPlayerStatus(new PlayerStatusEvent { PlayerId = player.PlayerId, Kind = PlayerStatusKind.HardDamage });
                        hole.Explode(); return;
                    }
                }
                if (mine != null && !mine.activated && body.Touches(volume, ContactSlack)) { mine.Activate(); return; }
                if (rocket != null && rocket.enemy && !rocket.exploded && body.Touches(volume, ContactSlack)) { rocket.Explode(); return; }
            }
            if (isBeam && segments.Count != 0) sampledBeam = true;
        }
        private void OnDestroy() => EnemyMeleeSync.EndExternalAttack(attack);
    }
}
