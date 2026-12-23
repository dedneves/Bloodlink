using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Fraud's TV/hallway quads have camera-visibility retirement, not a puzzle
    // latch. Replaying another camera's retirement disables a still-needed TV.
    // Keep only structurally cosmetic graphs local; unknown callbacks stay shared.
    internal static class LocalViewCulling
    {
        private static readonly Dictionary<OnCameraVisible, bool> views = new Dictionary<OnCameraVisible, bool>();
        private static readonly Dictionary<ObjectActivator, bool> activators = new Dictionary<ObjectActivator, bool>();
        private static readonly Dictionary<GameObject, bool> audioRoots = new Dictionary<GameObject, bool>();
        private static readonly Dictionary<GameObject, bool> visualTargets = new Dictionary<GameObject, bool>();
        private static int sceneHandle = -1;
        // Fraud door routes: an activator whose only effect is
        // CopyPositionAndRotation.set_target re-points a door portal at the room
        // matching the side THIS player approaches from (8-1 lobby, 30 such zones in
        // 8-x). Shared through the host, the last player's route overwrote the
        // other's, so the same door led to different places. Keep it per player.
        private static readonly HashSet<CopyPositionAndRotation> routedCopies = new HashSet<CopyPositionAndRotation>();
        private static bool RouteCalls(UnityEvent evt, ref bool any, List<CopyPositionAndRotation> found)
        {
            if (evt == null) return true;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                if (evt.GetPersistentTarget(i) is CopyPositionAndRotation copy && evt.GetPersistentMethodName(i) == "set_target")
                { any = true; found.Add(copy); continue; }
                return false;
            }
            return true;
        }
        private static readonly List<CopyPositionAndRotation> routeScratch = new List<CopyPositionAndRotation>();
        private static bool IsRouteActivator(ObjectActivator source)
        {
            var evt = source.events; bool any = false; routeScratch.Clear();
            if (evt == null || !Empty(evt.toActivateObjects) || !Empty(evt.toDisActivateObjects) ||
                !RouteCalls(evt.onActivate, ref any, routeScratch) || !RouteCalls(evt.onDisActivate, ref any, routeScratch) || !any) return false;
            foreach (var copy in routeScratch) if (copy != null) routedCopies.Add(copy);
            return true;
        }
        // 8-1 TV -> hotel hallway: PortalMover enables the MovingPlatform that
        // carries the hallway portal (Portals/Quad (2)), which is the TV's
        // destination. Shared through the host, the first player entering the
        // hallway moved the portal for everybody; the player still in the TV room
        // saw the TV go black on the next camera/body movement. A moving platform
        // that carries a portal in Fraud is per-player presentation, and so is an
        // activator that only enables such platforms (plus shake/audio).
        internal static bool IsLocalPortalMover(MovingPlatform platform)
        {
            if (platform == null) return false;
            var scene = platform.gameObject.scene.name ?? "";
            if (!(SceneHelper.CurrentScene ?? "").StartsWith("Level 8-", System.StringComparison.Ordinal) &&
                !scene.StartsWith("Level 8-", System.StringComparison.Ordinal)) return false;
            return platform.GetComponent<ULTRAKILL.Portal.Portal>() != null;
        }
        private static bool ShakeOrAudioOnly(GameObject root)
        {
            if (root == null) return true;
            if (AudioOnly(root)) return true;
            if (root.GetComponentInChildren<Collider>(true) != null || root.GetComponentInChildren<Renderer>(true) != null) return false;
            foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (script != null && !(script is Screenshaker) && !(script is PlayOnAwakeTracker)) return false;
            return true;
        }
        private static bool MoverCalls(UnityEvent evt, ref bool any)
        {
            if (evt == null) return true;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                if (evt.GetPersistentTarget(i) is MovingPlatform platform && evt.GetPersistentMethodName(i) == "set_enabled" && IsLocalPortalMover(platform))
                { any = true; continue; }
                return false;
            }
            return true;
        }
        private static bool IsPortalMoverActivator(ObjectActivator source)
        {
            var evt = source.events; bool any = false;
            if (evt == null || !MoverCalls(evt.onActivate, ref any) || !MoverCalls(evt.onDisActivate, ref any) || !any) return false;
            if (evt.toActivateObjects != null) foreach (var t in evt.toActivateObjects) if (!ShakeOrAudioOnly(t)) return false;
            if (evt.toDisActivateObjects != null) foreach (var t in evt.toDisActivateObjects) if (!ShakeOrAudioOnly(t)) return false;
            return true;
        }
        // A portal whose entry/exit follows a per-player route target, or that is
        // carried by a per-player portal mover.
        internal static bool IsPlayerRoutedPortal(ULTRAKILL.Portal.Portal portal)
        {
            CheckScene();
            if (portal == null) return false;
            if (IsLocalPortalMover(portal.GetComponent<MovingPlatform>())) return true;
            if (routedCopies.Count == 0) return false;
            return Routed(portal.entry) || Routed(portal.exit) || Routed(portal.transform);
        }
        private static bool Routed(Transform t)
        {
            if (t == null) return false;
            var copy = t.GetComponentInParent<CopyPositionAndRotation>(true);
            if (copy != null && routedCopies.Contains(copy)) return true;
            foreach (var child in t.GetComponentsInChildren<CopyPositionAndRotation>(true)) if (routedCopies.Contains(child)) return true;
            return false;
        }
        internal static void Reset() { views.Clear(); retirementViews.Clear(); activators.Clear(); audioRoots.Clear(); visualTargets.Clear(); routedCopies.Clear(); sceneHandle = -1; }
        private static void CheckScene()
        {
            int current = SceneManager.GetActiveScene().handle;
            if (current == sceneHandle) return;
            Reset(); sceneHandle = current;
        }
        private static bool AudioCalls(UnityEvent evt)
        {
            if (evt == null) return true;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                if (!(evt.GetPersistentTarget(i) is AudioSource)) return false;
                string method = evt.GetPersistentMethodName(i);
                if (method != "Play" && method != "Stop" && method != "PlayDelayed") return false;
            }
            return true;
        }
        private static bool Empty(GameObject[] array) => array == null || array.Length == 0;
        private static bool AudioOnly(GameObject root)
        {
            if (root == null) return false;
            if (audioRoots.TryGetValue(root, out bool value)) return value;
            value = root.GetComponentInChildren<AudioSource>(true) != null && root.GetComponentInChildren<Renderer>(true) == null &&
                root.GetComponentInChildren<Collider>(true) == null && root.GetComponentInChildren<Canvas>(true) == null;
            if (value) foreach (var script in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (script == null || script is PlayOnAwakeTracker || script is FadeOut) continue;
                if (script is ObjectActivator a && a.events != null && Empty(a.events.toActivateObjects) && Empty(a.events.toDisActivateObjects) &&
                    AudioCalls(a.events.onActivate) && AudioCalls(a.events.onDisActivate)) continue;
                value = false; break;
            }
            audioRoots[root] = value; return value;
        }
        private static bool VisualTargets(GameObject[] array, GameObject owner)
        {
            if (array == null) return true;
            foreach (var target in array) if (target != null && target != owner && !AudioOnly(target)) return false;
            return true;
        }
        private static bool ViewCalls(UnityEvent evt, OnCameraVisible owner, ref bool selfRetirement)
        {
            if (evt == null) return true;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                var target = evt.GetPersistentTarget(i); string method = evt.GetPersistentMethodName(i);
                if (target == owner && method == "set_enabled") continue;
                if (target == owner.gameObject && method == "SetActive") { selfRetirement = true; continue; }
                if (target is GameObject audioRoot && method == "SetActive" && AudioOnly(audioRoot)) continue;
                if (target is AudioSource && (method == "Play" || method == "Stop" || method == "PlayDelayed")) continue;
                return false;
            }
            return true;
        }
        private static bool IsLocalView(OnCameraVisible owner)
        {
            if (owner == null) return false;
            if (views.TryGetValue(owner, out bool value)) return value;
            var evt = owner.onVisible; bool selfRetirement = false;
            value = evt != null && owner.GetComponent<Renderer>() != null &&
                ViewCalls(evt.onActivate, owner, ref selfRetirement) && ViewCalls(evt.onDisActivate, owner, ref selfRetirement) &&
                VisualTargets(evt.toActivateObjects, owner.gameObject) && VisualTargets(evt.toDisActivateObjects, owner.gameObject) &&
                (selfRetirement || Contains(evt.toDisActivateObjects, owner.gameObject));
            if (value) RegisterTargets(evt);
            views[owner] = value; return value;
        }
        // A camera-visibility trigger that only retires its own object (or its own
        // trigger) plus audio, but has no Renderer of its own: e.g. 8-1 hotel
        // hallway "Portals/Quad (1)", a portal surface. Arming it is per-camera.
        private static readonly Dictionary<OnCameraVisible, bool> retirementViews = new Dictionary<OnCameraVisible, bool>();
        private static bool IsRetirementView(OnCameraVisible owner)
        {
            if (owner == null) return false;
            if (retirementViews.TryGetValue(owner, out bool value)) return value;
            var evt = owner.onVisible; bool selfRetirement = false;
            value = evt != null &&
                ViewCalls(evt.onActivate, owner, ref selfRetirement) && ViewCalls(evt.onDisActivate, owner, ref selfRetirement) &&
                VisualTargets(evt.toActivateObjects, owner.gameObject) && VisualTargets(evt.toDisActivateObjects, owner.gameObject) &&
                (selfRetirement || Contains(evt.toDisActivateObjects, owner.gameObject));
            retirementViews[owner] = value; return value;
        }
        private static void RegisterTargets(UltrakillEvent evt)
        {
            if (evt == null) return;
            MarkTargets(evt.toActivateObjects);
            MarkTargets(evt.toDisActivateObjects);
            MarkEventTargets(evt.onActivate);
            MarkEventTargets(evt.onDisActivate);
        }
        private static void MarkTargets(GameObject[] targets)
        {
            if (targets == null) return;
            foreach (var target in targets) MarkTarget(target);
        }
        private static void MarkEventTargets(UnityEvent evt)
        {
            if (evt == null) return;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
                MarkTarget(evt.GetPersistentTarget(i) as GameObject);
        }
        private static void MarkTarget(GameObject target)
        {
            if (target != null && AudioOnly(target)) visualTargets[target] = true;
        }
        private static bool Contains(GameObject[] array, GameObject item)
        { if (array != null) foreach (var entry in array) if (entry == item) return true; return false; }
        private static bool ActivatorCalls(UnityEvent evt, ref bool controlsView)
        {
            if (evt == null) return true;
            for (int i = 0; i < evt.GetPersistentEventCount(); i++)
            {
                var target = evt.GetPersistentTarget(i); string method = evt.GetPersistentMethodName(i);
                // 8-1: ScreenDeactivator arms Quad (1)'s camera trigger. Shared, the
                // host entering the hallway armed it on the client still in the TV
                // room, whose camera then saw Quad (1) THROUGH the TV and retired it:
                // the TV went black after a small camera/body movement.
                if (target is OnCameraVisible view && method == "set_enabled" && (IsLocalView(view) || IsRetirementView(view))) { controlsView = true; continue; }
                if (target is MusicManager && (method == "StartMusic" || method == "StopMusic")) continue;
                if (target is AudioSource && (method == "Play" || method == "Stop" || method == "PlayDelayed")) continue;
                return false;
            }
            return true;
        }
        internal static bool OwnsActivator(ObjectActivator source)
        {
            CheckScene();
            if (source == null || source.forEnemies || !SceneObjectIdentity.HasPrimedIdentity(source.transform) || SceneObjectIdentity.IsCheckpointBackup(source.transform)) return false;
            if (activators.TryGetValue(source, out bool value)) return value;
            bool controlsView = false; var evt = source.events;
            value = evt != null && ActivatorCalls(evt.onActivate, ref controlsView) && ActivatorCalls(evt.onDisActivate, ref controlsView) &&
                VisualTargets(evt.toActivateObjects, null) && VisualTargets(evt.toDisActivateObjects, null) && controlsView;
            if (!value) value = IsRouteActivator(source) || IsPortalMoverActivator(source);
            activators[source] = value; return value;
        }
        internal static bool OwnsActivation(GameObject target)
        {
            return OwnsObject(target);
        }
        internal static bool PreserveSurface(OnCameraVisible view)
        { CheckScene(); return IsLocalView(view); }
        internal static bool OwnsObject(GameObject target)
        {
            CheckScene();
            if (target == null) return false;
            // Portal and TV quads are rendered and retired by each local camera.
            // Their active state is not shared movement or puzzle state.
            if (target.GetComponent<ULTRAKILL.Portal.Portal>() != null ||
                IsLocalView(target.GetComponent<OnCameraVisible>())) return true;
            return visualTargets.TryGetValue(target, out bool value) && value;
        }
    }
}
