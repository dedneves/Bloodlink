using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static class EnemyReplicaFactory
    {
        internal static int ClearRuntimeReplicasForCheckpoint()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return 0;
            int removed = 0;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var marker in root.GetComponentsInChildren<RuntimeEnemyReplicaMarker>(true))
                {
                    if (marker == null || marker.gameObject.scene != scene || !marker.IsFactoryInstance) continue;
                    marker.gameObject.SetActive(false);
                    Object.Destroy(marker.gameObject);
                    removed++;
                }
            return removed;
        }
        internal static EnemyIdentifier Create(EnemyType type, uint archetypeKey, Vector3 position, Quaternion rotation)
        {
            var prefab = FindPrefab(ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<EnemyIdentifier>(), type, archetypeKey) ??
                FindPrefab(ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<EnemyIdentifier>(true), type, archetypeKey);
            return prefab == null ? null : Build(prefab, position, rotation);
        }
        private static EnemyIdentifier FindPrefab(EnemyIdentifier[] prefabs, EnemyType type, uint archetypeKey)
        {
            int variants = 0;
            foreach (var candidate in prefabs) if (candidate != null && candidate.enemyType == type && !candidate.gameObject.scene.IsValid()) variants++;
            foreach (var candidate in prefabs)
            {
                if (candidate == null || candidate.enemyType != type || candidate.gameObject.scene.IsValid()) continue;
                if (!ULTRAKILL.Bloodlink.Networking.EnemyArchetypeKey.CanUse(archetypeKey, ULTRAKILL.Bloodlink.Networking.EnemyArchetypeKey.ForName(candidate.name), variants)) continue;
                return candidate;
            }
            return null;
        }
        private static EnemyIdentifier Build(EnemyIdentifier prefab, Vector3 position, Quaternion rotation)
        {
            var guard = new GameObject("Bloodlink inactive enemy construction");
            guard.SetActive(false);
            GameObject replica = null;
            try
            {
                replica = Object.Instantiate(prefab.gameObject, guard.transform, false);
                replica.name = prefab.name + " (Bloodlink replica)";
                replica.transform.SetPositionAndRotation(position, rotation);
                var identity = replica.GetComponent<EnemyIdentifier>();
                if (identity == null) { Object.Destroy(replica); return null; }
                var marker = replica.GetComponent<RuntimeEnemyReplicaMarker>();
                if (marker == null) marker = replica.AddComponent<RuntimeEnemyReplicaMarker>();
                marker.MarkCreated();
                var authority = replica.GetComponent<EnemyReplicaAuthority>();
                if (authority == null) authority = replica.AddComponent<EnemyReplicaAuthority>();
                authority.Activate();
                replica.SetActive(true);
                replica.transform.SetParent(null, true);
                return identity;
            }
            finally { Object.Destroy(guard); }
        }
    }
}
