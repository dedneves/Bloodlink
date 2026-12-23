using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Every campaign exit is two pits: the one under the final door, and a second
    // one 20 m to the side that starts switched off. A trigger near the bottom of
    // the first turns the second on and throws the player into it; only the second
    // has the walls of the endless fall and lets the results screen continue.
    internal static class ExitPassage
    {
        private static bool Usable(FinalPit pit) => pit != null && !pit.fakeEnd && !SceneObjectIdentity.IsCheckpointBackup(pit.transform);

        private static bool InPlace(FinalPit pit, Vector3 position, out float distance)
        {
            var offset = pit.transform.position - position;
            distance = offset.x * offset.x + offset.z * offset.z;
            return LevelExitPolicy.IsSamePlace(distance, offset.y);
        }

        internal static FinalPit Second(FinalPit first)
        {
            if (first == null || first.secondPit) return null;
            var climbed = 0;
            for (var parent = first.transform.parent; parent != null && climbed < 3; parent = parent.parent, climbed++)
            {
                FinalPit best = null; var nearest = float.PositiveInfinity;
                foreach (var pit in parent.GetComponentsInChildren<FinalPit>(true))
                {
                    if (!pit.secondPit || pit.fakeEnd || pit.targetLevelName != first.targetLevelName) continue;
                    var distance = (pit.transform.position - first.transform.position).sqrMagnitude;
                    if (distance < nearest) { nearest = distance; best = pit; }
                }
                if (best != null) return best;
            }
            return null;
        }

        // Turns on whatever still hides the exit on this machine.
        internal static void Reveal(FinalPit pit, BloodlinkPlugin plugin)
        {
            if (!Usable(pit)) return;
            for (var part = pit.transform; part != null; part = part.parent)
            {
                var target = part.gameObject;
                RoomView.Show(target);
                if (target.activeSelf) continue;
                target.SetActive(true);
                plugin.AcknowledgeNativeObject(target);
            }
        }

        // The name decides while it points at a pit where the exit was entered. Room
        // copies made in a different order carry other names on the other machine;
        // the pit standing in that place is the same one.
        internal static FinalPit Find(string scene, string path, Vector3 position, bool byPlace)
        {
            var named = SceneObjectIdentity.Resolve<FinalPit>(scene, path, 0);
            if (!Usable(named)) named = null;
            if (named != null && InPlace(named, position, out _)) return named;
            if (!byPlace) return null;
            FinalPit best = null; var nearest = float.PositiveInfinity;
            foreach (var pit in Object.FindObjectsOfType<FinalPit>(true))
            {
                if (!Usable(pit) || pit.gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene() ||
                    !InPlace(pit, position, out var distance)) continue;
                // A copy the level is not using only counts without a live one.
                if (!pit.gameObject.activeInHierarchy) distance += 1000f;
                if (distance < nearest) { nearest = distance; best = pit; }
            }
            return best != null ? best : named;
        }

        internal static Vector3 Entry(FinalPit pit)
        {
            foreach (var trigger in pit.GetComponents<Collider>())
                if (trigger.enabled && trigger.isTrigger && trigger.bounds.size.sqrMagnitude > 0f) return trigger.bounds.center;
            return pit.transform.position;
        }

        // The trigger that turns the second pit on belongs to whoever is falling:
        // shared mechanisms stop as soon as the party is leaving.
        internal static bool OpensSecondPit(ObjectActivator activator)
        {
            var targets = activator != null && activator.events != null ? activator.events.toActivateObjects : null;
            if (targets == null) return false;
            foreach (var target in targets)
            {
                if (target == null) continue;
                var room = target.transform;
                for (int i = 0, children = room.childCount; i < children; i++)
                    if (room.GetChild(i).TryGetComponent<FinalPit>(out var pit) && pit.secondPit) return true;
            }
            return false;
        }
    }
}
