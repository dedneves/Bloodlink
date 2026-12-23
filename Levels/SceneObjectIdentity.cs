using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Scene identities are assigned before gameplay mutates the hierarchy and are
    // retained when objects are reparented, collected, or their siblings disappear.
    internal static class SceneObjectIdentity
    {
        private sealed class Entry { public Transform Transform; public string Scene; public string Path; public bool InitialActive; public uint TransformKey; }
        private static readonly Dictionary<int, Entry> byInstance = new Dictionary<int, Entry>();
        private static readonly Dictionary<string, Entry> byPath = new Dictionary<string, Entry>(StringComparer.Ordinal);

        internal static bool IsCurrentScene(string identity)
        {
            var active = SceneManager.GetActiveScene();
            return active.IsValid() && LevelSceneReadinessPolicy.MatchesCurrentScene(identity,
                SceneHelper.CurrentScene, active.name);
        }

        internal static void PrimeScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return;
            Core.SceneQuery.Invalidate();
            var removed = new List<int>();
            foreach (var pair in byInstance) if (pair.Value.Scene == scene.name || pair.Value.Transform == null) removed.Add(pair.Key);
            foreach (var id in removed)
            {
                var entry = byInstance[id];
                byPath.Remove(entry.Scene + "|" + entry.Path);
                byInstance.Remove(id);
            }
            var roots = scene.GetRootGameObjects();
            var occurrences = Siblings(0);
            string sceneName = scene.name;
            foreach (var root in roots)
            {
                string name = root.name;
                int ordinal; occurrences.TryGetValue(name, out ordinal);
                occurrences[name] = ordinal + 1;
                RegisterTree(root.transform, sceneName, StableHierarchyPath.EncodeSegment(name, ordinal), 1);
            }
            foreach (var checkpoint in Core.SceneQuery.Find<CheckPoint>(true))
                if (checkpoint != null && checkpoint.gameObject.scene == scene) RegisterCheckpointRooms(checkpoint, false);
            FraudTvPassage.Prime(scene);
        }

        internal static void RegisterCheckpointRooms(CheckPoint checkpoint) => RegisterCheckpointRooms(checkpoint, true);
        private static void RegisterCheckpointRooms(CheckPoint checkpoint, bool forgetDestroyed)
        {
            if (checkpoint == null || checkpoint.defaultRooms == null || checkpoint.newRooms == null) return;
            if (forgetDestroyed) ForgetDestroyed();
            for (var i = 0; i < Math.Min(checkpoint.defaultRooms.Count, checkpoint.newRooms.Count); i++)
            {
                var template = checkpoint.defaultRooms[i]; var live = checkpoint.newRooms[i];
                if (template == null || live == null || template == live) continue;
                string templatePath;
                if (!TryBuildPath(template.transform, out templatePath)) continue;
                string checkpointPath;
                if (!TryBuildPath(checkpoint.transform, out checkpointPath)) continue;
                // Virtual identity resolves through byPath, not Transform.Find.
                // Preserve the distinction from the inactive authored template.
                var checkpointKey = Enemies.EnemyIdentityKey.HashPath(checkpointPath);
                RegisterTree(live.transform, live.scene.name, templatePath + "/" + StableHierarchyPath.EncodeCheckpointLiveSegment(checkpointKey, i), 0);
            }
            FraudTvPassage.RegisterCheckpointRooms(checkpoint);
        }

        private static void ForgetDestroyed()
        {
            // Repeated native resets destroy entire live trees. Do not retain
            // every previous generation through these identity dictionaries.
            var removed = new List<int>();
            foreach (var pair in byInstance) if (pair.Value.Transform == null) removed.Add(pair.Key);
            foreach (var id in removed)
            {
                var previous = byInstance[id];
                var key = previous.Scene + "|" + previous.Path;
                if (byPath.TryGetValue(key, out var current) && ReferenceEquals(current, previous)) byPath.Remove(key);
                byInstance.Remove(id);
            }
        }

        // One name counter per depth, reused by every parent at that depth.
        private static readonly List<Dictionary<string, int>> siblings = new List<Dictionary<string, int>>();
        private static Dictionary<string, int> Siblings(int depth)
        {
            while (siblings.Count <= depth) siblings.Add(new Dictionary<string, int>(StringComparer.Ordinal));
            siblings[depth].Clear();
            return siblings[depth];
        }

        private static void RegisterTree(Transform target, string scene, string path, int depth)
        {
            Register(target, scene, path);
            int children = target.childCount;
            if (children == 0) return;
            var occurrences = Siblings(depth);
            for (var i = 0; i < children; i++)
            {
                var child = target.GetChild(i);
                string name = child.name;
                int ordinal; occurrences.TryGetValue(name, out ordinal);
                occurrences[name] = ordinal + 1;
                RegisterTree(child, scene, path + "/" + StableHierarchyPath.EncodeSegment(name, ordinal), depth + 1);
            }
        }

        private static void Register(Transform target, string scene, string path)
        {
            if (byInstance.TryGetValue(target.GetInstanceID(), out var previous))
            {
                var key = previous.Scene + "|" + previous.Path;
                if (byPath.TryGetValue(key, out var current) && ReferenceEquals(current, previous)) byPath.Remove(key);
            }
            var entry = new Entry { Transform = target, Scene = scene, Path = path,
                InitialActive = previous != null && previous.Transform == target ? previous.InitialActive : target.gameObject.activeSelf };
            byInstance[target.GetInstanceID()] = entry;
            byPath[scene + "|" + path] = entry;
        }

        internal static void AssignPath(Transform target, string scene, string path) => Register(target, scene, path);

        internal static void CollectActivationDifferences(List<Transform> targets)
        {
            targets.Clear();
            var scene = SceneManager.GetActiveScene().name;
            foreach (var entry in byInstance.Values)
                if (entry.Scene == scene && entry.Transform != null && entry.Transform.gameObject.activeSelf != entry.InitialActive)
                    targets.Add(entry.Transform);
        }

        internal static bool HasPrimedIdentity(Transform target)
        {
            if (target == null) return false;
            Entry entry;
            return byInstance.TryGetValue(target.GetInstanceID(), out entry) && entry.Transform == target;
        }

        internal static bool IsCheckpointBackup(Transform target)
        {
            // Native CheckPoint.Start keeps original rooms inactive as templates
            // and runs cloned newRooms. A snapshot must never awaken a template.
            for (var parent = target; parent != null; parent = parent.parent)
            {
                var zone = parent.GetComponent<GoreZone>();
                if (zone != null && zone.checkpoint != null && zone.checkpoint.defaultRooms != null &&
                    zone.checkpoint.defaultRooms.Contains(parent.gameObject)) return true;
            }
            return false;
        }

        private static readonly List<Component> ordinalScratch = new List<Component>();
        internal static bool TryBuild<T>(T component, out string sceneName, out string path, out byte componentIndex) where T : Component
        {
            sceneName = null; path = null; componentIndex = 0;
            if (component == null || !component.gameObject.scene.IsValid()) return false;
            if (!TryBuildPath(component.transform, out path)) return false;
            Entry identity;
            sceneName = byInstance.TryGetValue(component.transform.GetInstanceID(), out identity) ? identity.Scene : component.gameObject.scene.name;
            // Callers typed as Component must not count unrelated/runtime components.
            component.GetComponents(component.GetType(), ordinalScratch);
            var found = ordinalScratch.IndexOf(component);
            ordinalScratch.Clear();
            if (found < 0 || found > byte.MaxValue) return false;
            componentIndex = (byte)found;
            return true;
        }

        internal static bool TryBuildPath(Transform target, out string path)
        {
            path = null;
            if (target == null || !target.gameObject.scene.IsValid()) return false;
            Entry known;
            if (byInstance.TryGetValue(target.GetInstanceID(), out known) && known.Transform == target)
            { path = known.Path; return true; }
            var segments = new Stack<string>();
            // Object.name allocates: read each ancestor's once.
            for (Transform item = target, parent; item != null; item = parent)
            {
                parent = item.parent;
                var name = item.name; var ordinal = 0;
                if (parent != null)
                {
                    for (int i = 0, before = item.GetSiblingIndex(); i < before; i++) if (parent.GetChild(i).name == name) ordinal++;
                }
                else
                {
                    foreach (var root in RootsOf(item.gameObject.scene))
                    { if (root.transform == item) break; if (root.name == name) ordinal++; }
                    rootScratch.Clear();
                }
                segments.Push(StableHierarchyPath.EncodeSegment(name, ordinal));
            }
            path = string.Join("/", segments.ToArray());
            Register(target, target.gameObject.scene.name, path);
            return true;
        }

        internal static uint GetStableKey(Component component)
        {
            string scene, path; byte index;
            return TryBuild(component, out scene, out path, out index) ? HashStableIdentity(scene, path + "@" + component.GetType().FullName, index) : 0;
        }

        internal static uint GetStableTransformKey(Transform target)
        {
            string path;
            if (target == null || !TryBuildPath(target, out path)) return 0;
            Entry identity;
            if (!byInstance.TryGetValue(target.GetInstanceID(), out identity))
                return HashStableIdentity(target.gameObject.scene.name, path, 0);
            // Scene and path of an entry never change (Register replaces the
            // entry), so its key is computed once. Enemy snapshots, identity
            // indexing and damage resolution ask for it several times a second.
            if (identity.TransformKey == 0 && ReferenceEquals(identity.Path, path))
                identity.TransformKey = HashStableIdentity(identity.Scene, path, 0);
            return ReferenceEquals(identity.Path, path) ? identity.TransformKey : HashStableIdentity(identity.Scene, path, 0);
        }

        // Allocation-free; identical to FNV-1a over UTF8(scene + "/" + path + "#" + index).
        internal static uint HashStableIdentity(string scene, string path, byte index) => StableIdentityHash.Compute(scene, path, index);

        private static readonly List<GameObject> rootScratch = new List<GameObject>();
        private static List<GameObject> RootsOf(Scene scene)
        {
            if (rootScratch.Capacity < scene.rootCount) rootScratch.Capacity = scene.rootCount;
            scene.GetRootGameObjects(rootScratch);
            return rootScratch;
        }

        private static class ComponentScratch<T> where T : Component { internal static readonly List<T> List = new List<T>(); }
        // Every replicated record resolves its target here: no array per lookup.
        private static T ComponentOf<T>(Transform target, byte index) where T : Component
        {
            if (typeof(T) == typeof(Transform)) return index == 0 ? (T)(Component)target : null;
            var list = ComponentScratch<T>.List;
            target.GetComponents(list);
            var found = index < list.Count ? list[index] : null;
            list.Clear();
            return found;
        }

        internal static T Resolve<T>(string sceneName, string path, byte index) where T : Component
        {
            if (string.IsNullOrEmpty(sceneName) || string.IsNullOrEmpty(path)) return null;
            Entry entry;
            if (byPath.TryGetValue(sceneName + "|" + path, out entry))
            {
                return entry.Transform == null ? null : ComponentOf<T>(entry.Transform, index);
            }
            var scene = SceneManager.GetSceneByName(sceneName);
            if (!scene.IsValid() && IsCurrentScene(sceneName)) scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return null;
            Transform current = null;
            foreach (var segment in path.Split('/'))
            {
                string name; int ordinal;
                if (!StableHierarchyPath.TryDecodeSegment(segment, out name, out ordinal)) return null;
                var seen = 0;
                Transform found = null;
                if (current == null)
                {
                    foreach (var root in RootsOf(scene)) if (root.name == name && seen++ == ordinal) { found = root.transform; break; }
                    rootScratch.Clear();
                }
                else for (int i = 0, children = current.childCount; i < children; i++)
                { var child = current.GetChild(i); if (child.name == name && seen++ == ordinal) { found = child; break; } }
                if (found == null) return null;
                current = found;
            }
            if (current == null) return null;
            Register(current, sceneName, path);
            return ComponentOf<T>(current, index);
        }

        internal static T ResolveNear<T>(string sceneName, string path, byte index, Vector3 position) where T : Component
        {
            var exact = Resolve<T>(sceneName, path, index);
            if (exact != null) return exact;
            Entry known;
            if (byPath.TryGetValue(sceneName + "|" + path, out known)) return null;
            var segment = path.Substring(path.LastIndexOf('/') + 1);
            string name; int ordinal;
            if (!StableHierarchyPath.TryDecodeSegment(segment, out name, out ordinal)) return null;
            T best = null; var distance = 1f;
            foreach (var candidate in Resources.FindObjectsOfTypeAll<T>())
            {
                if (candidate == null || candidate.name != name) continue;
                if (candidate.gameObject.scene.name != sceneName &&
                    !(IsCurrentScene(sceneName) && IsCurrentScene(candidate.gameObject.scene.name))) continue;
                var squared = (candidate.transform.position - position).sqrMagnitude;
                if (squared < distance) { distance = squared; best = candidate; }
            }
            return best;
        }
    }
}
