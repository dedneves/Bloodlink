using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // Keep authored objects and stable hierarchy identities intact while waiting
    // for host ownership. Deactivating/destroying them would replay room events.
    internal sealed class PendingEnemyPresentation : MonoBehaviour
    {
        private readonly Dictionary<Renderer, bool> visible = new Dictionary<Renderer, bool>();
        private readonly Dictionary<Collider, bool> colliders = new Dictionary<Collider, bool>();
        internal void Hide(EnemyIdentifier owner)
        {
            foreach (var collider in owner.GetComponentsInChildren<Collider>(true))
            {
                if (collider.GetComponentInParent<EnemyIdentifier>(true) != owner) continue;
                if (!colliders.ContainsKey(collider)) colliders.Add(collider, collider.enabled);
                collider.enabled = false;
            }
            foreach (var renderer in owner.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.GetComponentInParent<EnemyIdentifier>(true) != owner) continue;
                if (!visible.ContainsKey(renderer)) visible.Add(renderer, renderer.enabled);
                renderer.enabled = false;
            }
        }
        internal void Confirm()
        {
            Restore();
            Destroy(this);
        }
        private void Restore()
        {
            foreach (var pair in visible) if (pair.Key != null) pair.Key.enabled = pair.Value;
            visible.Clear();
            foreach (var pair in colliders) if (pair.Key != null) pair.Key.enabled = pair.Value;
            colliders.Clear();
        }
        private void Update()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) Confirm();
        }
        private void OnDestroy() => Restore();
    }
}
