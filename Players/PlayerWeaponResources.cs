using System;
using System.Collections.Generic;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Players
{
    // Third-person PlayerAnimations weapons are visual models, not functional
    // first-person gun controllers. Read only prefab references from native
    // loaded guns; never attach those controllers to the remote avatar.
    // Only weapons the LOCAL player has loaded are found; every caller must
    // treat a null result as "presentation unavailable" and skip quietly.
    internal static class PlayerWeaponResources
    {
        private static class Cache<T> where T : Component
        {
            internal static readonly Dictionary<int, T> Values = new Dictionary<int, T>();
            internal static float NextSearch;
        }
        internal static T Find<T>(byte variation, bool alternate = false) where T : Component
        {
            int key = variation + (alternate ? 256 : 0);
            if (Cache<T>.Values.TryGetValue(key, out var found) && found != null) return found;
            if (Time.unscaledTime < Cache<T>.NextSearch) return null;
            Cache<T>.NextSearch = Time.unscaledTime + 1f;
            foreach (var candidate in Core.AssetCatalog.Get<T>(true))
            {
                if (candidate == null || candidate.GetComponentInParent<RemotePlayerVisual>(true) != null) continue;
                int index; bool alt;
                if (candidate is Revolver revolver) { index = revolver.gunVariation; alt = revolver.altVersion; }
                else if (candidate is Nailgun nails) { index = nails.variation; alt = nails.altVersion; }
                else if (candidate is Shotgun shotgun) { index = shotgun.variation; alt = false; }
                else if (candidate is ShotgunHammer hammer) { index = hammer.variation; alt = true; }
                else if (candidate is RocketLauncher rockets) { index = rockets.variation; alt = false; }
                else if (candidate is Railcannon rail) { index = rail.variation; alt = false; }
                else continue;
                if (index < 0 || index > 7) continue;
                Cache<T>.Values[index + (alt ? 256 : 0)] = candidate;
            }
            return Cache<T>.Values.TryGetValue(key, out found) && found != null ? found : null;
        }

        // Native prefab roots by name ("Revolver Beam", "Explosion Super"...).
        // Built from loaded prefab assets only (scene objects are rejected), so
        // a remote name can only ever select a shipped native effect.
        private sealed class PrefabIndex<T> where T : Component
        {
            private readonly Dictionary<string, GameObject> roots = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            private readonly Dictionary<string, float> misses = new Dictionary<string, float>(StringComparer.Ordinal);
            private float nextScan;

            internal GameObject Find(string name)
            {
                if (string.IsNullOrEmpty(name)) return null;
                if (roots.TryGetValue(name, out var root) && root != null) return root;
                if (misses.TryGetValue(name, out var retry) && Time.unscaledTime < retry) return null;
                if (Time.unscaledTime >= nextScan)
                {
                    // FindObjectsOfTypeAll<T> walks the loaded instances of one
                    // component type; never per shot (5 s throttle + miss cache).
                    nextScan = Time.unscaledTime + 5f;
                    foreach (var candidate in Core.AssetCatalog.Get<T>(true))
                    {
                        if (candidate == null || candidate.gameObject.scene.IsValid()) continue;
                        var prefab = candidate.transform.root.gameObject;
                        if (!roots.TryGetValue(prefab.name, out var known) || known == null) roots[prefab.name] = prefab;
                    }
                    if (roots.TryGetValue(name, out root) && root != null) return root;
                }
                if (misses.Count < 512) misses[name] = Time.unscaledTime + 30f;
                return null;
            }

            internal void Clear() { roots.Clear(); misses.Clear(); nextScan = 0f; }
        }

        private static readonly PrefabIndex<RevolverBeam> beamPrefabs = new PrefabIndex<RevolverBeam>();
        private static readonly PrefabIndex<Explosion> explosionPrefabs = new PrefabIndex<Explosion>();
        internal static GameObject FindBeamPrefab(string name) => beamPrefabs.Find(name);
        internal static GameObject FindExplosionPrefab(string name) => explosionPrefabs.Find(name);

        // "Revolver Beam(Clone)(Clone)" -> "Revolver Beam". Ricochet and coin
        // copies are Instantiate(copy-of-prefab), so suffixes can stack.
        internal static string NativePrefabName(string name)
        {
            const string suffix = "(Clone)";
            if (string.IsNullOrEmpty(name)) return string.Empty;
            while (name.EndsWith(suffix, StringComparison.Ordinal)) name = name.Substring(0, name.Length - suffix.Length).TrimEnd();
            return name;
        }

        private static void Clear<T>() where T : Component { Cache<T>.Values.Clear(); Cache<T>.NextSearch = 0f; }
        internal static void Reset()
        {
            Clear<Revolver>(); Clear<Shotgun>(); Clear<ShotgunHammer>(); Clear<Nailgun>(); Clear<RocketLauncher>(); Clear<Railcannon>();
            beamPrefabs.Clear(); explosionPrefabs.Clear();
            Combat.LocalWeaponEffectCapture.Reset();
            RemotePlayerVisual.ClearProjectileTemplates();
        }
    }
}
