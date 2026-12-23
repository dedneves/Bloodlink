using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    internal static class SceneQuery
    {
        // Synchronization consults the same small component sets from several
        // systems and from enemy pose ticks. Cache each native scan briefly so
        // hosting does not repeat a full-scene FindObjectsByType pass several
        // times per second (and does not allocate a fresh array per caller).
        private const float CacheSeconds = .5f;
        private sealed class Entry { internal Array Value; internal float Expires; }
        private static readonly Dictionary<Type, Entry> active = new Dictionary<Type, Entry>();
        private static readonly Dictionary<Type, Entry> inactive = new Dictionary<Type, Entry>();
        private sealed class SceneEntry<T> where T : Component
        {
            internal readonly List<GameObject> Roots = new List<GameObject>();
            internal readonly List<T> Scratch = new List<T>(), Results = new List<T>();
            internal T[] Value;
            internal int Scene;
            internal float Expires;
        }
        private static readonly Dictionary<Type, object> sceneActive = new Dictionary<Type, object>();
        private static readonly Dictionary<Type, object> sceneInactive = new Dictionary<Type, object>();
        private static readonly SceneScanGate gate = new SceneScanGate();
        internal static int DeferredScans => gate.Deferred;
        internal static int TakeDeferredScans() => gate.TakeDeferred();

        private static T[] Scan<T>(bool includeInactive) where T : UnityEngine.Object
        {
            gate.Note(Time.frameCount);
            using (PerformanceTrace.Measure(PerformanceStage.SceneScan))
                return UnityEngine.Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        }

        private static bool CachedInActiveScene<T>(bool includeInactive, out T[] value) where T : Component
        {
            value = null;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) { value = Array.Empty<T>(); return true; }
            var cache = includeInactive ? sceneInactive : sceneActive;
            if (!cache.TryGetValue(typeof(T), out var stored)) return false;
            var entry = (SceneEntry<T>)stored;
            if (entry.Value == null || entry.Scene != scene.handle || Time.unscaledTime >= entry.Expires) return false;
            value = entry.Value; return true;
        }

        private static bool Cached<T>(bool includeInactive, out T[] value) where T : UnityEngine.Object
        {
            var cache = includeInactive ? inactive : active;
            if (cache.TryGetValue(typeof(T), out var entry) && Time.unscaledTime < entry.Expires) { value = (T[])entry.Value; return true; }
            value = null; return false;
        }

        // Periodic discovery: returns false (and leaves result null) when the
        // result is not cached and another native scan already ran this frame.
        // The caller keeps its previous array and asks again next frame.
        internal static bool TryFindPeriodic<T>(bool includeInactive, out T[] result) where T : UnityEngine.Object
        {
            if (SceneIndex.TryGet(includeInactive, false, out result)) return true;
            if (Cached(includeInactive, out result)) return true;
            if (gate.UsedIn(Time.frameCount)) { gate.Defer(); result = null; return false; }
            result = Find<T>(includeInactive); return true;
        }

        internal static bool TryFindInActiveScenePeriodic<T>(bool includeInactive, out T[] result) where T : Component
        {
            if (SceneIndex.TryGet(includeInactive, false, out result)) return true;
            if (CachedInActiveScene(includeInactive, out result)) return true;
            if (gate.UsedIn(Time.frameCount)) { gate.Defer(); result = null; return false; }
            result = FindInActiveScene<T>(includeInactive); return true;
        }

        // Callers that already reject other scenes need not search every loaded
        // object. Traverse only current scene roots, with reusable native lists.
        // The separate cache prevents a restricted result leaking into Find<T>.
        internal static T[] FindInActiveScene<T>(bool includeInactive = false) where T : Component
        {
            var scene = SceneManager.GetActiveScene();
            // BepInEx can run plugin Awake before the first scene exists.
            // Do not cache this empty result or ask Unity for scene roots.
            if (!scene.IsValid() || !scene.isLoaded) return Array.Empty<T>();
            if (SceneIndex.TryGet<T>(includeInactive, true, out var indexed)) return indexed;
            var cache = includeInactive ? sceneInactive : sceneActive;
            if (!cache.TryGetValue(typeof(T), out var value)) cache[typeof(T)] = value = new SceneEntry<T>();
            var entry = (SceneEntry<T>)value;
            if (entry.Value != null && entry.Scene == scene.handle && Time.unscaledTime < entry.Expires) return entry.Value;
            entry.Results.Clear(); entry.Roots.Clear();
            // Unity's per-type object index instead of a recursive GetComponentsInChildren
            // over every root: the recursive walk visited every transform of large maps
            // (Fraud, 4-4) and showed up as 15-30 ms spikes in several callers
            // (FinalRank, doors, arenas, pickups, mechanisms). Same semantics: scene
            // objects of the active scene, inactive ones only when requested.
            var all = Scan<T>(includeInactive);
            for (int i = 0; i < all.Length; i++)
            {
                var component = all[i];
                if (component != null && component.gameObject.scene.handle == scene.handle) entry.Results.Add(component);
            }
            entry.Value = entry.Results.ToArray(); entry.Scene = scene.handle; entry.Expires = Time.unscaledTime + CacheSeconds;
            entry.Roots.Clear(); entry.Results.Clear(); entry.Scratch.Clear();
            return entry.Value;
        }

        internal static T[] Find<T>(bool includeInactive = false) where T : UnityEngine.Object
        {
            if (SceneIndex.TryGet<T>(includeInactive, true, out var indexed)) return indexed;
            var cache = includeInactive ? inactive : active;
            Entry entry;
            if (cache.TryGetValue(typeof(T), out entry) && Time.unscaledTime < entry.Expires)
                return (T[])entry.Value;
            var result = Scan<T>(includeInactive);
            if (entry == null) cache[typeof(T)] = entry = new Entry();
            entry.Value = result; entry.Expires = Time.unscaledTime + CacheSeconds;
            return result;
        }

        internal static void Invalidate()
        {
            active.Clear();
            inactive.Clear();
            sceneActive.Clear(); sceneInactive.Clear();
        }

        internal static void Invalidate<T>() where T : UnityEngine.Object
        {
            active.Remove(typeof(T));
            inactive.Remove(typeof(T));
            sceneActive.Remove(typeof(T)); sceneInactive.Remove(typeof(T));
        }
    }
}

