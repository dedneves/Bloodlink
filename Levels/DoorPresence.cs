using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // DoorController only knows the local singleton player. In co-op the host
    // must not close an authored door on a remote teammate who is still inside
    // its open zone; the second player would otherwise be crushed or blocked
    // behind the first player's exit.
    internal static class DoorPresence
    {
        private static readonly float[] Offsets = { -1f, 0f, 1f };

        internal static bool AnyLivingPlayerNear(Door door, NetworkService network)
        {
            if (door == null || network == null || !network.IsConnected) return false;
            foreach (var player in network.Players.Values)
            {
                if (player == null || player.Health == 0 || (player.MovementFlags & 4) != 0) continue;
                if (player.PlayerId != network.LocalPlayerId && !network.HasFreshPlayerSnapshot(player.PlayerId, 1f)) continue;
                if (Near(door, player.Position, 4.5f)) return true;
            }
            return false;
        }

        // Asked every frame for each closing door; the hierarchy hardly changes.
        private struct DoorZones { internal Collider[] Colliders; internal float RefreshAt; }
        private static readonly System.Collections.Generic.Dictionary<Door, DoorZones> zones = new System.Collections.Generic.Dictionary<Door, DoorZones>();
        internal static void Reset() => zones.Clear();
        private static Collider[] Zones(Door door)
        {
            if (!zones.TryGetValue(door, out var known) || Time.unscaledTime >= known.RefreshAt)
                zones[door] = known = new DoorZones { Colliders = door.GetComponentsInChildren<Collider>(true), RefreshAt = Time.unscaledTime + 3f };
            return known.Colliders;
        }

        private static bool Near(Door door, Vector3 position, float radius)
        {
            if (door.docons != null)
            {
                for (int i = 0; i < door.docons.Length; i++)
                {
                    var controller = door.docons[i];
                    if (controller == null) continue;
                    var collider = controller.GetComponent<Collider>();
                    if (collider != null && Touches(collider, position, radius)) return true;
                }
            }
            foreach (var collider in Zones(door))
                if (collider != null && collider.isTrigger && Touches(collider, position, radius)) return true;
            return false;
        }

        private static bool Touches(Collider collider, Vector3 position, float radius)
        {
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) return false;
            // Asked again every frame while the door is held open. The three points
            // below lie within one metre of the position: far boxes end here.
            if (collider is BoxCollider || collider is SphereCollider || collider is CapsuleCollider || collider is MeshCollider mesh && mesh.convex)
            {
                float reach = radius + 1.001f;
                if (collider.bounds.SqrDistance(position) > reach * reach) return false;
            }
            foreach (var offset in Offsets)
            {
                var point = position + Vector3.up * offset;
                if ((collider.ClosestPoint(point) - point).sqrMagnitude <= radius * radius) return true;
            }
            return false;
        }
    }
}
