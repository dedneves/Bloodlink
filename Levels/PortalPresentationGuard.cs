using HarmonyLib;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Fraud TV/passage quads are presentation. A remote activator or room
    // snapshot may turn them off only on the peer that executed it; deactivating
    // the quad on the other peer removes the passage/TV even though its own
    // camera and player are still on this side.
    internal static class PortalPresentationGuard
    {
        // GameObject.SetActive is one of the hottest engine calls. Resolve the
        // session/scene conditions once per frame and cache component lookups
        // per object, instead of repeating them for every deactivation.
        private static int stateFrame = -1, cacheFrame = -1, cacheSceneHandle = -1;
        private static bool fraudCoop;
        private static readonly System.Collections.Generic.Dictionary<int, OnCameraVisible> viewByObject =
            new System.Collections.Generic.Dictionary<int, OnCameraVisible>();
        private static readonly System.Collections.Generic.Dictionary<int, bool> surfaceByObject =
            new System.Collections.Generic.Dictionary<int, bool>();
        // An authored callback the host executed (NativeEventRelay) may retire the
        // portal quads it lists itself, e.g. a MovingPlatform portal mover that
        // disables its own Portal on arrival. TV routes and camera-retired surfaces
        // stay protected: FraudTvPassage and PreserveSurface run first.
        private static UltrakillEvent authoredRetirement;
        internal static UltrakillEvent BeginAuthoredRetirement(UltrakillEvent evt) { var previous = authoredRetirement; authoredRetirement = evt; return previous; }
        internal static void EndAuthoredRetirement(UltrakillEvent previous) { authoredRetirement = previous; }
        private static bool AuthoredRetirement(GameObject target)
        {
            var list = authoredRetirement?.toDisActivateObjects;
            if (list != null) foreach (var entry in list) if (ReferenceEquals(entry, target)) return true;
            return false;
        }
        private static bool FraudCoop
        {
            get
            {
                int frame = Time.frameCount;
                if (frame == stateFrame) return fraudCoop;
                stateFrame = frame;
                var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
                fraudCoop = plugin != null && plugin.IsConnected && plugin.Network.Players.Count > 1 &&
                    (SceneHelper.CurrentScene ?? "").StartsWith("Level 8-", System.StringComparison.Ordinal);
                return fraudCoop;
            }
        }
        private static void SyncCaches()
        {
            int frame = Time.frameCount;
            if (frame == cacheFrame) return;
            cacheFrame = frame;
            int handle = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (handle != cacheSceneHandle) { viewByObject.Clear(); surfaceByObject.Clear(); portalByObject.Clear(); reportedPortalOff.Clear(); cacheSceneHandle = handle; }
        }
        private static OnCameraVisible ViewOf(GameObject target)
        {
            SyncCaches();
            int id = target.GetInstanceID();
            if (!viewByObject.TryGetValue(id, out var view)) viewByObject[id] = view = target.GetComponent<OnCameraVisible>();
            return view;
        }
        // Baselines and room snapshots deactivate thousands of objects; four
        // component searches per call were repeated for the same hierarchy.
        // Cache only "no surface anywhere below" (authored hierarchies do not
        // gain portals); subtrees that have one keep the live active-child query.
        private static bool PresentationSurface(GameObject target)
        {
            SyncCaches();
            int id = target.GetInstanceID();
            if (!surfaceByObject.TryGetValue(id, out var any))
                surfaceByObject[id] = any = target.GetComponentInChildren<ULTRAKILL.Portal.Portal>(true) != null ||
                    target.GetComponentInChildren<OnCameraVisible>(true) != null;
            if (!any) return false;
            return target.GetComponent<ULTRAKILL.Portal.Portal>() != null || target.GetComponentInChildren<ULTRAKILL.Portal.Portal>() != null ||
                   target.GetComponent<OnCameraVisible>() != null || target.GetComponentInChildren<OnCameraVisible>() != null;
        }
        private static bool AnyRemoteApply(ULTRAKILL.Bloodlink.Core.BloodlinkPlugin plugin) =>
            SceneObjectStateSync.IsApplyingRemote || DoorStateSync.IsApplyingRemote || WorldObjectSync.IsApplyingRemote ||
            (plugin != null && plugin.NativeMechanisms.IsApplying) || RoomStreaming.IsApplying || WorldInputSync.IsApplying;
        // Evidence for playtests: report once per object when something carrying a
        // portal is turned off in Fraud co-op, and by which path.
        private static readonly System.Collections.Generic.Dictionary<int, bool> portalByObject = new System.Collections.Generic.Dictionary<int, bool>();
        private static readonly System.Collections.Generic.HashSet<int> reportedPortalOff = new System.Collections.Generic.HashSet<int>();
        private static void ReportPortalDeactivation(GameObject target, bool blocked)
        {
            SyncCaches();
            int id = target.GetInstanceID();
            // Most objects were already found to carry no surface at all.
            if (surfaceByObject.TryGetValue(id, out bool surface) && !surface) return;
            if (!portalByObject.TryGetValue(id, out bool hasPortal))
                portalByObject[id] = hasPortal = target.GetComponentInChildren<ULTRAKILL.Portal.Portal>(true) != null;
            if (!hasPortal || !reportedPortalOff.Add(id)) return;
            var path = target.name; for (var p = target.transform.parent; p != null && path.Length < 200; p = p.parent) path = p.name + "/" + path;
            var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
            plugin?.LogPresentationWarning("[Fraud portal] SetActive(false) " + (blocked ? "BLOCKED" : "allowed") + " on " + path +
                " (remoteApply=" + AnyRemoteApply(plugin) + ", host=" + (plugin != null && plugin.IsHost) + ")");
        }
        internal static bool BlocksRemoteDeactivation(GameObject target)
        {
            if (target == null) return false;
            var plugin = ULTRAKILL.Bloodlink.Core.BloodlinkPlugin.Instance;
            bool fraud = FraudCoop;
            if (fraud && target.activeSelf)
            {
                bool blocked = BlocksRemoteDeactivationCore(target, plugin, fraud);
                ReportPortalDeactivation(target, blocked);
                return blocked;
            }
            return BlocksRemoteDeactivationCore(target, plugin, fraud);
        }
        private static bool BlocksRemoteDeactivationCore(GameObject target, ULTRAKILL.Bloodlink.Core.BloodlinkPlugin plugin, bool fraud)
        {
            if (!fraud && !AnyRemoteApply(plugin)) return false;
            // Prevent native retirement BEFORE OnDisable runs. Restoring the
            // object in an OnCameraVisible postfix was too late for callbacks.
            if (fraud && LocalViewCulling.PreserveSurface(ViewOf(target))) return true;
            // RoomStreaming already checked who can see or cross the passages of a
            // room it unloads; the start TV answers through FraudTvPassage.
            if (!AnyRemoteApply(plugin) || AuthoredRetirement(target) || RoomStreaming.IsUnloading(target)) return false;
            return PresentationSurface(target);
        }
    }

    [HarmonyPatch(typeof(GameObject), nameof(GameObject.SetActive))]
    internal static class PortalPresentationGuardPatch
    {
        private static bool Prefix(GameObject __instance, bool value)
        {
            // The level turning on a room that is only loaded for a teammate
            // means this player gets to see it too.
            if (value && RoomView.HiddenRooms != 0) RoomStreaming.ShownByLevel(__instance);
            if (FraudTvPassage.TryHandleActivation(__instance, value, out bool allow)) return allow;
            return value || !PortalPresentationGuard.BlocksRemoteDeactivation(__instance);
        }
    }
}
