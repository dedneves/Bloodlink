using System.Collections.Generic;
using System.Linq;
using System.Text;
using ULTRAKILL.Portal;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    // What the simulation had to carry, next to how long it took: one log line says
    // whether a slow stretch was enemies, portals or loose bodies.
    internal static class SceneLoadReport
    {
        private const double SlowStep = 3d;
        private static readonly Dictionary<EnemyType, int> kinds = new Dictionary<EnemyType, int>();
        private static float nextBodies;

        internal static string Describe(double stepMilliseconds)
        {
            var text = new StringBuilder("load: ");
            int alive = 0, dead = 0; kinds.Clear();
            if (SceneIndex.TryLive<EnemyIdentifier>(out var enemies))
                foreach (var enemy in enemies)
                {
                    if (enemy == null || !enemy.gameObject.activeInHierarchy) continue;
                    if (enemy.dead) { dead++; continue; }
                    alive++; kinds.TryGetValue(enemy.enemyType, out int same); kinds[enemy.enemyType] = same + 1;
                }
            text.Append("enemies=").Append(alive).Append(", corpses=").Append(dead);
            foreach (var kind in kinds.OrderByDescending(pair => pair.Value).Take(5)) text.Append(' ').Append(kind.Key).Append('x').Append(kind.Value);
            if (MonoSingleton<PortalManagerV2>.TryGetInstance(out var portals) && portals.Scene != null && portals.TargetTracker != null)
                text.Append(", portals=").Append(portals.portalCount).Append(", sequences=").Append(portals.Scene.portalSequences.Count)
                    .Append(", travellers=").Append(portals.travellers.Count).Append(", targets=").Append(portals.TargetTracker.targets.Count)
                    .Append(", visions=").Append(portals.TargetTracker.visions.Count);
            text.Append(", outOfWorld=").Append(Levels.OutOfWorldGuard.Ended);
            // Walks the whole scene: only when the steps are slow, twice a minute.
            if (stepMilliseconds >= SlowStep && Time.unscaledTime >= nextBodies)
            {
                nextBodies = Time.unscaledTime + 30f;
                int awake = 0, moving = 0, all = 0;
                foreach (var body in Object.FindObjectsByType<Rigidbody>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                { all++; if (body.isKinematic) moving++; else if (!body.IsSleeping()) awake++; }
                text.Append(", bodies=").Append(all).Append(" awake=").Append(awake).Append(" kinematic=").Append(moving);
            }
            return text.ToString();
        }
    }
}
