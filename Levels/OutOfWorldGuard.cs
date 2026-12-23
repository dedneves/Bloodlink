using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Cheats;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Ends what fell out of the level (see OutOfWorldPolicy). A living enemy dies the
    // way the game's own terminal velocity kills it, on the host, so the wave that
    // still counts it can finish. Bodies and loose props are only stopped.
    internal static class OutOfWorldGuard
    {
        private const int VisitedPerFrame = 12, BodiesPerFrame = 2;
        private static readonly List<Rigidbody> limbs = new List<Rigidbody>(32);
        private static int cursor;
        private static float lowest = float.NaN, nextLowest;
        internal static int Ended { get; private set; }

        internal static void Reset() { cursor = 0; lowest = float.NaN; nextLowest = 0f; Ended = 0; limbs.Clear(); }

        private static void RefreshLowest(BloodlinkPlugin plugin)
        {
            if (Time.unscaledTime < nextLowest) return;
            nextLowest = Time.unscaledTime + .5f;
            float found = float.PositiveInfinity;
            var local = MonoSingleton<NewMovement>.Instance;
            if (local != null) found = local.transform.position.y;
            foreach (var player in plugin.Network.Players.Values)
                if (player.PlayerId != plugin.Network.LocalPlayerId && player.Health > 0) found = Mathf.Min(found, player.Position.y);
            lowest = float.IsInfinity(found) ? float.NaN : found;
        }

        internal static bool Lost(Rigidbody body) =>
            body != null && !body.isKinematic && OutOfWorldPolicy.Lost(body.position.y, body.velocity.y, lowest);

        internal static void Park(Rigidbody body)
        {
            body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; body.isKinematic = true; Ended++;
        }

        internal static void Update()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !plugin.Network.SceneSnapshotSyncReady || SceneLoadPatch.IsTransitionInProgress || Time.timeScale <= 0f) return;
            RefreshLowest(plugin);
            if (float.IsNaN(lowest) || !SceneIndex.TryLive<EnemyIdentifier>(out var enemies) || enemies.Count == 0) return;
            int bodies = 0;
            for (int visited = 0; visited < VisitedPerFrame && visited < enemies.Count; visited++)
            {
                if (cursor >= enemies.Count) cursor = 0;
                var enemy = enemies[cursor++];
                if (enemy == null || enemy.isBoss || !enemy.gameObject.activeInHierarchy) continue;
                if (enemy.dead)
                {
                    // The limbs of a body fall on their own.
                    if (++bodies > BodiesPerFrame) { cursor--; return; }
                    enemy.GetComponentsInChildren(limbs);
                    foreach (var limb in limbs) if (Lost(limb)) Park(limb);
                    limbs.Clear();
                }
                else if (plugin.IsHost && enemy.transform.position.y < lowest - OutOfWorldPolicy.Depth && !InvincibleEnemies.Enabled &&
                    enemy.TryGetComponent<Rigidbody>(out var body) && Lost(body))
                {
                    enemy.hitter = "terminalvelocity"; enemy.InstaKill(); Ended++;
                }
            }
        }
    }
}
