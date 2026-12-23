using UnityEngine;
using UnityEngine.AI;
using ULTRAKILL.Bloodlink.Core;
namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class GroundEnemyGuard : MonoBehaviour
    {
        private EnemyIdentifier enemy; private NavMeshAgent agent; private Rigidbody body;
        private Vector3 safe; private bool valid, isV2; private float next;
        private static int ground;
        private void Update()
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || !p.IsHost || !p.Network.SceneSnapshotSyncReady || Time.timeScale <= 0 || Time.unscaledTime < next) return;
            next = Time.unscaledTime + .15f;
            if (enemy == null) { enemy = GetComponent<EnemyIdentifier>(); agent = GetComponent<NavMeshAgent>(); body = GetComponent<Rigidbody>(); isV2 = GetComponent<V2>() != null; }
            if (ground == 0) ground = LayerMask.GetMask("Environment", "Outdoors", "EnvironmentBaked", "OutdoorsBaked");
            // Only grounded NavMesh enemies; flying enemies and scripted bosses own traversal.
            if (enemy == null || enemy.dead || enemy.isBoss || enemy.flying || isV2 || agent == null || !agent.enabled) return;
            var at = transform.position;
            if (valid && at.y < safe.y - 18f && !Physics.Raycast(at + Vector3.up, Vector3.down, 25f, ground, QueryTriggerInteraction.Ignore))
            {
                if (NavMesh.SamplePosition(safe, out var back, 2f, agent.areaMask))
                { agent.Warp(back.position); if (body != null) { body.position = back.position; body.velocity = Vector3.zero; } }
                return;
            }
            if (agent.isOnNavMesh && NavMesh.SamplePosition(at, out var hit, .8f, agent.areaMask) &&
                Physics.Raycast(at + Vector3.up, Vector3.down, 3f, ground, QueryTriggerInteraction.Ignore))
            {
                if (valid)
                {
                    var delta = at - safe;
                    if (delta.sqrMagnitude < 400f && Physics.Linecast(safe, at, out var wall, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        var door = wall.collider.GetComponentInParent<Door>();
                        if (door != null && (door.locked || !door.open))
                        { agent.Warp(safe); if (body != null) { body.position = safe; body.velocity = Vector3.zero; } return; }
                    }
                }
                safe = hit.position; valid = true;
            }
        }
    }
}
