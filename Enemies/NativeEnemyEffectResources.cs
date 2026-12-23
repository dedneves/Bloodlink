using System;
using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal static partial class NativeEnemyEffectResources
    {
        private interface IEntry
        {
            byte Kind { get; }
            bool Attached { get; }
            GameObject Read(MonoBehaviour actor);
            GameObject Resolve(EnemyIdentifier owner);
        }
        private sealed class Entry<T> : IEntry where T : MonoBehaviour
        {
            public byte Kind { get; }
            public bool Attached { get; }
            private readonly Func<T, GameObject> read;
            internal Entry(byte kind, Func<T, GameObject> read, bool attached) { Kind = kind; this.read = read; Attached = attached; }
            public GameObject Read(MonoBehaviour actor) => actor is T typed ? read(typed) : null;
            public GameObject Resolve(EnemyIdentifier owner)
            {
                if (owner == null) return null;
                var actor = Source<T>(owner); return actor != null ? read(actor) : null;
            }
        }
        private static readonly Dictionary<byte, IEntry> byKind = new Dictionary<byte, IEntry>();
        private static readonly Dictionary<Type, List<IEntry>> byType = new Dictionary<Type, List<IEntry>>();
        private static readonly Dictionary<object, AsyncOperationHandle<GameObject>> loads = new Dictionary<object, AsyncOperationHandle<GameObject>>();
        private static readonly Dictionary<object, float> retries = new Dictionary<object, float>();
        private static readonly List<IEntry> attached = new List<IEntry>();
        private static readonly HashSet<GameObject> attachedRoots = new HashSet<GameObject>();
        private static readonly Dictionary<byte, GameObject> resolvedPrefabs = new Dictionary<byte, GameObject>();
        private static readonly Dictionary<EnemyIdentifier, float> nextAttachment = new Dictionary<EnemyIdentifier, float>();
        private static readonly HashSet<EnemyIdentifier> prewarmed = new HashSet<EnemyIdentifier>();
        private static readonly List<MonoBehaviour> actorScratch = new List<MonoBehaviour>();
        static NativeEnemyEffectResources() => Build();

        private static void Add<T>(NativeEnemyEffectKind kind, Func<T, GameObject> read, bool isAttached) where T : MonoBehaviour
        {
            var entry = new Entry<T>((byte)kind, read, isAttached); byKind.Add(entry.Kind, entry);
            if (!byType.TryGetValue(typeof(T), out var list)) byType[typeof(T)] = list = new List<IEntry>();
            list.Add(entry); if (isAttached) attached.Add(entry);
        }
        private static T Source<T>(EnemyIdentifier owner) where T : MonoBehaviour
        {
            var direct = owner.GetComponent<T>(); if (direct != null) return direct;
            var child = owner.GetComponentInChildren<T>(true);
            return child != null && child.GetComponentInParent<EnemyIdentifier>(true) == owner ? child : null;
        }
        private static GameObject Item(GameObject[] values, int index) => values != null && index < values.Length ? values[index] : null;
        private static T Part<T>(object value) where T : Component
        { var go = Prefab(value); return go != null ? go.GetComponent<T>() ?? go.GetComponentInChildren<T>(true) : null; }
        private static GameObject Prefab(object value)
        {
            if (value is GameObject go) return go;
            if (value is Component component) return component != null ? component.gameObject : null;
            if (!(value is AssetReference reference) || !reference.RuntimeKeyIsValid()) return null;
            if (reference.Asset is GameObject asset) return asset;
            var key = reference.RuntimeKey;
            if (retries.TryGetValue(key, out var retry) && Time.unscaledTime < retry) return null;
            if (!loads.TryGetValue(key, out var handle))
            { if (loads.Count >= 128) return null; handle = Addressables.LoadAssetAsync<GameObject>(key); loads[key] = handle; }
            if (!handle.IsValid() || handle.IsDone && handle.Status != AsyncOperationStatus.Succeeded)
            {
                if (handle.IsValid()) Addressables.Release(handle);
                loads.Remove(key); retries[key] = Time.unscaledTime + 5f; return null;
            }
            return handle.IsDone ? handle.Result : null;
        }
        private static GameObject Default(byte kind)
        {
            var resources = MonoSingleton<DefaultReferenceManager>.Instance; if (resources == null) return null;
            return kind == 32 ? resources.parryableFlash : kind == 33 ? resources.unparryableFlash : kind == 34 ? resources.enrageEffect : null;
        }
        internal static byte Identify(MonoBehaviour actor, GameObject prefab)
        {
            if (actor == null || prefab == null) return 0;
            if (byType.TryGetValue(actor.GetType(), out var list))
                foreach (var entry in list) if (!entry.Attached && entry.Read(actor) == prefab) return entry.Kind;
            if (actor is MinosPrime || actor is SisyphusPrime || actor is MaliciousFace) return 0;
            // Default flashes are shared by most enemy controllers, not guessed
            // from names or renderer appearance.
            for (byte kind = 32; kind <= 34; kind++) if (Default(kind) == prefab) return kind;
            // One boss can be several scripts: Gabriel spawns GabrielBase's dash and
            // LeviathanHead/Tail spawn the controller's splash. The prefab then
            // belongs to another controller of the same enemy.
            var owner = actor.GetComponentInParent<EnemyIdentifier>(true); if (owner == null) return 0;
            owner.GetComponents(actorScratch);
            byte result = 0;
            foreach (var sibling in actorScratch)
            {
                if (sibling == null || sibling == actor || !byType.TryGetValue(sibling.GetType(), out var entries)) continue;
                foreach (var entry in entries) if (!entry.Attached && entry.Read(sibling) == prefab) { result = entry.Kind; break; }
                if (result != 0) break;
            }
            actorScratch.Clear();
            return result;
        }
        // Gabriel's hand weapons: parented to a hand bone and toggled, so clients
        // hang them on their own replica's hand instead of chasing world poses.
        internal static bool IsHandWeapon(byte kind) => kind >= (byte)NativeEnemyEffectKind.GabrielSword && kind <= (byte)NativeEnemyEffectKind.GabrielGlaive;
        internal static Transform Hand(EnemyIdentifier owner, bool left)
        {
            var gabriel = owner != null ? owner.GetComponent<Gabriel>() : null;
            return gabriel == null ? null : left ? gabriel.leftHand : gabriel.rightHand;
        }
        internal static GameObject Resolve(EnemyIdentifier owner, byte kind)
        {
            var prefab = kind >= 32 && kind <= 34 ? Default(kind) : byKind.TryGetValue(kind, out var entry) ? entry.Resolve(owner) : null;
            if (prefab != null && !IsAttached(kind)) resolvedPrefabs[kind] = prefab;
            if (prefab == null && owner == null && !IsAttached(kind)) resolvedPrefabs.TryGetValue(kind, out prefab);
            return prefab;
        }
        internal static bool IsAttached(byte kind) => byKind.TryGetValue(kind, out var entry) && entry.Attached;
        internal static void Prewarm(EnemyIdentifier owner)
        {
            if (owner == null || !prewarmed.Add(owner)) return;
            owner.GetComponents(actorScratch);
            foreach (var actor in actorScratch)
                if (actor != null && byType.TryGetValue(actor.GetType(), out var entries))
                    foreach (var entry in entries)
                    {
                        var prefab = entry.Read(actor);
                        if (prefab != null && !entry.Attached) resolvedPrefabs[entry.Kind] = prefab;
                    }
            actorScratch.Clear();
        }
        internal static void ObserveAttached(EnemyIdentifier owner)
        {
            if (owner == null || owner.enemyType != EnemyType.Leviathan && owner.enemyType != EnemyType.Idol) return;
            if (nextAttachment.TryGetValue(owner, out var next) && Time.unscaledTime < next) return;
            nextAttachment[owner] = Time.unscaledTime + 2f;
            foreach (var entry in attached)
            {
                var root = entry.Resolve(owner);
                if (root == null || root.transform == owner.transform || !root.gameObject.scene.IsValid() || attachedRoots.Contains(root)) continue;
                if (FraudAttackSync.RegisterNativeEffect(owner, root, root, entry.Kind)) attachedRoots.Add(root);
            }
        }
        internal static Transform[] AttachedNodes(GameObject root)
        {
            var list = new List<Transform>();
            foreach (var target in root.GetComponentsInChildren<Transform>(true))
                if (target == root.transform || Levels.SceneObjectIdentity.HasPrimedIdentity(target)) list.Add(target);
            return list.ToArray();
        }
        internal static void Reset()
        {
            foreach (var handle in loads.Values) if (handle.IsValid()) Addressables.Release(handle);
            loads.Clear(); retries.Clear(); attachedRoots.Clear(); nextAttachment.Clear(); resolvedPrefabs.Clear(); prewarmed.Clear(); actorScratch.Clear();
        }
    }
}
