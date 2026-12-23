using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class V2ChasePassage
    {
        // 4-4 V2 escape diagnostics: rare, one line per event, so the next playtest
        // log shows exactly where the wall swap is lost (host publish, client
        // receive, client apply).
        internal static void Trace(string message) =>
            ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance?.LogPresentationWarning("[4-4 V2 exit] " + message);

        internal static string DescribeGeometry(UltrakillEvent evt)
        {
            if (evt == null) return "no events";
            var off = evt.toDisActivateObjects == null ? "" : string.Join(",", System.Array.ConvertAll(evt.toDisActivateObjects, t => t == null ? "null" : t.name + (t.activeSelf ? "(on)" : "(off)")));
            var on = evt.toActivateObjects == null ? "" : string.Join(",", System.Array.ConvertAll(evt.toActivateObjects, t => t == null ? "null" : t.name + (t.activeSelf ? "(on)" : "(off)")));
            return "off=[" + off + "] on=[" + on + "]";
        }

        internal static bool IsExit(ObjectActivator activator)
        {
            if (activator == null || !activator.forEnemies || !SceneObjectIdentity.IsCurrentScene("Level 4-4")) return false;
            var evt = activator.events?.onActivate;
            if (evt == null) return false;
            V2 restoresCombat = null, entersSlide = null;
            bool movesBoss = false;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                var target = evt.GetPersistentTarget(i);
                var method = evt.GetPersistentMethodName(i);
                if (target is V2 boss)
                {
                    if (method == nameof(V2.Undie)) restoresCombat = boss;
                    if (method == nameof(V2.SlideOnly)) entersSlide = boss;
                }
                movesBoss |= target is TeleportObject && method == nameof(TeleportObject.Teleport);
            }
            return restoresCombat != null && restoresCombat == entersSlide && movesBoss;
        }

        // Other 4-4 triggers that only the boss enters (forEnemies). On the client
        // the boss is a replica driven by host snapshots, so its native contacts
        // are late or absent and the doors/geometry it opens for the chase never
        // change there. The host owns these triggers and replicates the result.
        internal static bool IsHostOwnedEnemyTrigger(ObjectActivator activator) =>
            activator != null && activator.forEnemies && SceneObjectIdentity.IsCurrentScene("Level 4-4") && !IsExit(activator);

        internal static void ApplyEnemyTrigger(UltrakillEvent evt)
        {
            if (evt == null) return;
            if (TargetsEnemy(evt.onActivate)) { ApplyGeometry(evt); return; }
            evt.Invoke();
        }

        private static bool TargetsEnemy(UnityEngine.Events.UnityEvent evt)
        {
            if (evt == null) return false;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                var target = evt.GetPersistentTarget(i);
                var go = target is Component c ? c.gameObject : target as GameObject;
                if (go != null && go.GetComponentInParent<EnemyIdentifier>(true) != null) return true;
            }
            return false;
        }

        internal static void ApplyGeometry(UltrakillEvent evt)
        {
            if (evt == null) return;
            if (evt.toDisActivateObjects != null)
                foreach (var target in evt.toDisActivateObjects)
                    if (target != null) target.SetActive(false);
            if (evt.toActivateObjects != null)
                foreach (var target in evt.toActivateObjects)
                    if (target != null) target.SetActive(true);
        }
    }
}
