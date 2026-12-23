using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using PortalObject = ULTRAKILL.Portal.Portal;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class FraudTvPassage
    {
        private sealed class Route
        {
            internal PortalObject Original, Alternative;
            internal FraudTvRoutePolicy Policy;
            internal bool Backup;
            internal float BackupCheckedAt = float.NegativeInfinity;
        }
        // Update runs every frame; the checkpoint-template walk (GetComponent per
        // parent) only needs refreshing when CheckPoint.Start/ResetRoom can have
        // changed it, so sample it at most once per second per route.
        private static bool IsBackup(Route route)
        {
            float now = Time.unscaledTime;
            if (now - route.BackupCheckedAt >= 1f)
            { route.Backup = SceneObjectIdentity.IsCheckpointBackup(route.Original.transform); route.BackupCheckedAt = now; }
            return route.Backup;
        }
        private static readonly Dictionary<GameObject, Route> routes = new Dictionary<GameObject, Route>();
        private static readonly HashSet<GameObject> singleScreens = new HashSet<GameObject>();
        private static readonly HashSet<GameObject> candidates = new HashSet<GameObject>();
        private static readonly HashSet<GameObject> checkpointRooms = new HashSet<GameObject>();
        private static readonly List<Route> pairs = new List<Route>();
        private static int sceneHandle = -1;
        private static bool applying;
        private static bool sessionObserved;
        internal static void ResetSession() { sessionObserved = false; }
        // The passage is drawn only while BOTH endpoints are active in the
        // hierarchy (NativePortalScene.Create). The first player to walk on makes
        // doors and room switches turn off the room, or the exit surface, that the
        // TV still shows to whoever stayed behind: a small movement later the
        // screen is black. Such a deactivation waits until nobody is near the TV.
        private sealed class Passage { internal PortalObject Portal; internal bool Backup; internal float BackupCheckedAt = float.NegativeInfinity; }
        private const float NearTv = 40f;
        private static readonly Dictionary<GameObject, List<Passage>> endpointChains = new Dictionary<GameObject, List<Passage>>();
        private static readonly HashSet<GameObject> wantedOff = new HashSet<GameObject>();
        private static readonly List<GameObject> wantedOffScratch = new List<GameObject>();
        private static float nextPassageCheck;
        private static void AddPassage(PortalObject portal)
        {
            var passage = new Passage { Portal = portal };
            AddChain(portal.entry, passage); AddChain(portal.exit, passage);
        }
        private static void AddChain(Transform endpoint, Passage passage)
        {
            for (var t = endpoint; t != null; t = t.parent)
            {
                if (!endpointChains.TryGetValue(t.gameObject, out var list)) endpointChains[t.gameObject] = list = new List<Passage>(1);
                if (!list.Contains(passage)) list.Add(passage);
            }
        }
        // The start TV still shows something of this room to a player near it.
        internal static bool Holds(GameObject room) =>
            endpointChains.Count != 0 && room != null && endpointChains.TryGetValue(room, out var passages) && Enabled && Needed(passages);
        private static bool Needed(List<Passage> passages)
        {
            foreach (var passage in passages)
            {
                var portal = passage.Portal;
                if (portal == null || portal.entry == null || portal.exit == null ||
                    !portal.gameObject.activeSelf || !portal.entry.gameObject.activeInHierarchy) continue;
                float now = Time.unscaledTime;
                if (now - passage.BackupCheckedAt >= 1f)
                { passage.Backup = SceneObjectIdentity.IsCheckpointBackup(portal.transform); passage.BackupCheckedAt = now; }
                if (!passage.Backup && SomeoneNear(portal.entry.position)) return true;
            }
            return false;
        }
        private static bool SomeoneNear(Vector3 screen)
        {
            if (MonoSingleton<NewMovement>.TryGetInstance(out NewMovement local) && local != null && !local.dead &&
                (local.transform.position - screen).sqrMagnitude <= NearTv * NearTv) return true;
            var network = BloodlinkPlugin.Instance.Network;
            foreach (var player in network.Players.Values)
                if (player.PlayerId != network.LocalPlayerId && player.Health > 0 && (player.MovementFlags & 4) == 0 &&
                    network.HasFreshPlayerSnapshot(player.PlayerId, 1) && (player.Position - screen).sqrMagnitude <= NearTv * NearTv) return true;
            return false;
        }
        private static void UpdatePassages()
        {
            if (wantedOff.Count == 0 || Time.unscaledTime < nextPassageCheck) return;
            nextPassageCheck = Time.unscaledTime + .25f;
            wantedOffScratch.Clear(); wantedOffScratch.AddRange(wantedOff);
            foreach (var target in wantedOffScratch)
            {
                if (target == null || !endpointChains.TryGetValue(target, out var passages)) { wantedOff.Remove(target); continue; }
                bool needed = Needed(passages);
                if (target.activeSelf != needed) target.SetActive(needed);
            }
        }
        private static bool FraudScene(Scene scene) =>
            (SceneHelper.CurrentScene ?? "").StartsWith("Level 8-", System.StringComparison.Ordinal) ||
            scene.name.StartsWith("Level 8-", System.StringComparison.Ordinal);
        private static bool Enabled
        {
            get
            {
                var p = BloodlinkPlugin.Instance;
                return p != null && p.IsConnected && SceneManager.GetActiveScene().handle == sceneHandle &&
                    FraudScene(SceneManager.GetActiveScene());
            }
        }
        internal static void Prime(Scene scene)
        {
            if (scene != SceneManager.GetActiveScene()) return;
            endpointChains.Clear(); wantedOff.Clear(); nextPassageCheck = 0f;
            routes.Clear(); singleScreens.Clear(); candidates.Clear(); reported.Clear(); reportedHeld.Clear(); checkpointRooms.Clear(); pairs.Clear(); sceneHandle = scene.handle;
            sessionObserved = BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.IsConnected;
            if (!FraudScene(scene)) return;
            Register(SceneQuery.Find<PortalObject>(true), SceneQuery.Find<ObjectActivator>(true), scene);
        }
        internal static void RegisterCheckpointRooms(CheckPoint checkpoint)
        {
            if (checkpoint == null || checkpoint.newRooms == null || checkpoint.gameObject.scene.handle != sceneHandle || !FraudScene(checkpoint.gameObject.scene)) return;
            // Template conversion just happened: re-sample every route next frame.
            foreach (var pair in pairs) pair.BackupCheckedAt = float.NegativeInfinity;
            foreach (var room in checkpoint.newRooms)
                if (room != null && checkpointRooms.Add(room))
                    Register(room.GetComponentsInChildren<PortalObject>(true), room.GetComponentsInChildren<ObjectActivator>(true), room.scene);
        }
        private static void Register(PortalObject[] portals, ObjectActivator[] switchers, Scene scene)
        {
            foreach (var portal in portals)
                if (AuthoredTv(portal, scene))
                {
                    if (candidates.Add(portal.gameObject)) AddPassage(portal);
                    // Never pin both halves of an unrecognized overlapping pair.
                    if (portal.transform.parent.GetComponentsInChildren<PortalObject>(true).Length == 1)
                    {
                        singleScreens.Add(portal.gameObject);
                        singleScreens.Add(portal.transform.parent.gameObject);
                    }
                }
            if (candidates.Count == 0) return;
            foreach (var switcher in switchers)
            {
                if (switcher == null || switcher.gameObject.scene != scene || switcher.name != "ChannelChanger" ||
                    SceneObjectIdentity.IsCheckpointBackup(switcher.transform) || switcher.events == null ||
                    (switcher.events.onActivate != null && switcher.events.onActivate.GetPersistentEventCount() != 0) ||
                    (switcher.events.onDisActivate != null && switcher.events.onDisActivate.GetPersistentEventCount() != 0)) continue;
                var original = SingleTv(switcher.events.toDisActivateObjects);
                var alternative = SingleTv(switcher.events.toActivateObjects);
                // Both channels live under the same authored "TV" and are swapped by
                // the same ChannelChanger. Their entry transforms are not required to
                // coincide: requiring it left 8-1's start TV unprotected, so one
                // player's channel change removed the passage for the other.
                if (original == null || alternative == null || original == alternative ||
                    original.transform.parent != alternative.transform.parent) continue;
                var pair = new Route { Original = original, Alternative = alternative,
                    Policy = new FraudTvRoutePolicy(!original.gameObject.activeSelf && alternative.gameObject.activeSelf) };
                if (routes.ContainsKey(original.gameObject) || routes.ContainsKey(alternative.gameObject)) continue;
                pairs.Add(pair); routes.Add(original.gameObject, pair); routes.Add(alternative.gameObject, pair);
                singleScreens.Remove(original.gameObject); singleScreens.Remove(alternative.gameObject);
                // A parent SetActive(false) also unregisters its child portals.
                singleScreens.Add(original.transform.parent.gameObject);
            }
        }
        private static bool AuthoredTv(PortalObject portal, Scene scene)
        {
            return portal != null && portal.gameObject.scene == scene && portal.entry != null && portal.exit != null && !portal.mirror &&
                portal.transform.parent != null && portal.transform.parent.name == "TV" &&
                SceneObjectIdentity.HasPrimedIdentity(portal.transform) && !SceneObjectIdentity.IsCheckpointBackup(portal.transform);
        }
        private static PortalObject SingleTv(GameObject[] targets)
        {
            PortalObject found = null;
            if (targets == null) return null;
            foreach (var target in targets)
            {
                if (target == null || !candidates.Contains(target)) continue;
                var portal = target.GetComponent<PortalObject>();
                if (found != null) return null;
                found = portal;
            }
            return found;
        }
        internal static bool TryHandleActivation(GameObject target, bool active, out bool allow)
        {
            allow = true;
            // Called from the global SetActive prefix: leave immediately outside
            // scenes that registered a TV, before any UnityEngine.Object compare.
            if (applying || (routes.Count == 0 && singleScreens.Count == 0 && endpointChains.Count == 0) || ReferenceEquals(target, null)) return false;
            bool paired = routes.TryGetValue(target, out var route);
            if (!active && !paired && candidates.Contains(target) && !singleScreens.Contains(target)) ReportUnguarded(target);
            if (!paired && !singleScreens.Contains(target))
            {
                if (!endpointChains.TryGetValue(target, out var passages) || !Enabled) return false;
                if (active) { wantedOff.Remove(target); return false; }
                if (!target.activeSelf || SceneObjectIdentity.IsCheckpointBackup(target.transform)) return false;
                wantedOff.Add(target);
                if (!Needed(passages)) return false;
                ReportHeld(target);
                allow = false; return true;
            }
            if (!Enabled || SceneObjectIdentity.IsCheckpointBackup(target.transform)) return false;
            ObserveSession();
            if (paired)
            {
                if (route.Original == null || route.Alternative == null) return false;
                route.Policy.Request(target == route.Alternative.gameObject, active);
                // Commit both mutually exclusive surfaces together in Update,
                // after the native portal traversal callback has returned.
                allow = false; return true;
            }
            if (!active && target.activeSelf)
            { allow = false; return true; }
            return false;
        }
        private static readonly HashSet<GameObject> reported = new HashSet<GameObject>();
        // Evidence for the next playtest: a Fraud TV portal that is neither a
        // recognized channel pair nor a single screen is still turned off natively.
        private static string DescribePath(Transform t)
        {
            var path = t.name;
            for (var p = t.parent; p != null; p = p.parent) path = p.name + "/" + path;
            return path;
        }
        private static void ReportUnguarded(GameObject target)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !reported.Add(target)) return;
            plugin.LogPresentationWarning("Fraud TV portal deactivated without passage protection: " + DescribePath(target.transform) + ".");
        }
        private static readonly HashSet<GameObject> reportedHeld = new HashSet<GameObject>();
        private static void ReportHeld(GameObject target)
        {
            if (reportedHeld.Add(target))
                BloodlinkPlugin.Instance.LogPresentationWarning("[Fraud portal] kept on for a player near the TV: " + DescribePath(target.transform));
        }
        internal static void Traversed(PortalObject portal)
        {
            if (!Enabled || portal == null || !routes.TryGetValue(portal.gameObject, out var route) || route.Original != portal) return;
            ObserveSession();
            route.Policy.CrossOriginal();
        }
        private static void ObserveSession()
        {
            if (sessionObserved) return;
            sessionObserved = true;
            // Hosting may begin after the player completed this sequence offline.
            // Adopt that local route, rather than rewinding the TV on connection.
            foreach (var route in pairs)
                if (route.Original != null && route.Alternative != null)
                    route.Policy = new FraudTvRoutePolicy(!route.Original.gameObject.activeSelf && route.Alternative.gameObject.activeSelf);
        }
        internal static void Update()
        {
            if (!Enabled || !BloodlinkPlugin.Instance.Network.SceneSnapshotSyncReady || SceneLoadPatch.BlocksSharedWorldSimulation) return;
            ObserveSession();
            applying = true;
            try
            {
                foreach (var route in pairs)
                {
                    if (route.Original == null || route.Alternative == null || IsBackup(route)) continue;
                    bool alternative = route.Policy.UseAlternative;
                    var inactive = alternative ? route.Original.gameObject : route.Alternative.gameObject;
                    var active = alternative ? route.Alternative.gameObject : route.Original.gameObject;
                    if (inactive.activeSelf) inactive.SetActive(false);
                    if (!active.activeSelf) active.SetActive(true);
                }
                UpdatePassages();
            }
            finally { applying = false; }
        }
    }
}
