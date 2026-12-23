using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private readonly Dictionary<string, List<string>> replayPrefabKeys = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> replayRequiredAssets = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<AsyncOperationHandle<GameObject>> replayResourceLoads = new List<AsyncOperationHandle<GameObject>>();
        private bool replayPrefabIndexReady;

        private static string ReplayPrefabName(string name)
        {
            name = (name ?? "").Replace("(Clone)", "").Replace("(Bloodlink replica)", "");
            return new string(name.Where(char.IsLetterOrDigit).ToArray());
        }
        private void IndexReplayPrefabKeys()
        {
            if (replayPrefabIndexReady) return;
            foreach (var locator in Addressables.ResourceLocators)
                foreach (var key in locator.Keys.OfType<string>())
                {
                    if (!key.StartsWith("Assets/", StringComparison.Ordinal) || !key.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase) || key.IndexOf("/Enemies/", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string name = ReplayPrefabName(Path.GetFileNameWithoutExtension(key));
                    if (!replayPrefabKeys.TryGetValue(name, out var keys)) { keys = new List<string>(); replayPrefabKeys[name] = keys; }
                    if (!keys.Contains(key)) keys.Add(key);
                }
            replayPrefabIndexReady = true;
        }
        private void RememberReplayEnemyAssets(EnemyType type, string name)
        {
            IndexReplayPrefabKeys();
            foreach (var candidate in new[] { ReplayPrefabName(type.ToString()), ReplayPrefabName(name) })
                if (replayPrefabKeys.TryGetValue(candidate, out var keys)) foreach (var key in keys) replayRequiredAssets.Add(key);
        }
        private string[] CaptureReplayAssetManifest() => replayRequiredAssets.OrderBy(key => key, StringComparer.Ordinal).ToArray();
        private void BeginReplayResourceLoads()
        {
            ReleaseReplayResourceLoads();
            var keys = new HashSet<string>(replayInfo.assets ?? Array.Empty<string>(), StringComparer.Ordinal);
            // Legacy recordings have no manifest. Their initial enemy list can
            // still identify native resources without running a spawn script.
            if (replayInfo.format < 9)
            {
                var recordingAssets = replayRequiredAssets.ToArray();
                replayRequiredAssets.Clear();
                foreach (var enemy in ReadReplayFrame(0).enemies ?? Array.Empty<ReplayEnemy>()) RememberReplayEnemyAssets((EnemyType)enemy.type, enemy.name);
                keys.UnionWith(replayRequiredAssets); replayRequiredAssets.Clear(); replayRequiredAssets.UnionWith(recordingAssets);
            }
            if (keys.Count > 256) throw new InvalidDataException("Replay resource manifest exceeds its asset limit.");
            foreach (var key in keys)
            {
                if (string.IsNullOrEmpty(key) || !key.StartsWith("Assets/", StringComparison.Ordinal) || !key.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Replay contains an invalid native prefab address.");
                replayResourceLoads.Add(Addressables.LoadAssetAsync<GameObject>(key));
            }
        }
        private bool ReplayResourcesAreReady()
        {
            foreach (var handle in replayResourceLoads)
            {
                if (!handle.IsDone) return false;
                if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                    throw new InvalidOperationException("A recorded native resource could not be loaded: " + handle.OperationException?.Message);
            }
            return true;
        }
        private void ReleaseReplayResourceLoads()
        {
            foreach (var handle in replayResourceLoads) if (handle.IsValid()) Addressables.Release(handle);
            replayResourceLoads.Clear();
        }
    }
}
