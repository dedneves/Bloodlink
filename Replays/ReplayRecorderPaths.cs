using System;
using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Core
{
    // Recorder-side identity of a Transform. A recorded path is fixed for the
    // lifetime of its object and is never shared by two live objects:
    //  * scene objects keep the path playback resolves: the identity primed at
    //    scene load (SceneObjectIdentity, including the virtual paths of
    //    checkpoint live rooms), else the natural "ordinal:name" path;
    //  * a spawned object whose natural path is still owned by another live
    //    (or not yet retired) object gets a unique ordinal instead. Before this,
    //    concurrent pooled/spawned objects with the same name (nails, muzzle
    //    flashes, enemy projectiles, gibs) shared one path, so playback drew
    //    them on a single proxy that jumped between them, and the death of one
    //    hid the other;
    //  * a child path derives from its parent's recorded path, so the whole
    //    hierarchy stays consistent after the parent is re-parented.
    public sealed partial class BloodlinkPlugin
    {
        internal const int ReplayUniqueOrdinalBase = 1000000;
        private sealed class ReplayPathEntry { internal Transform T; internal string Path; }
        private readonly Dictionary<int, ReplayPathEntry> replayRecordPaths = new Dictionary<int, ReplayPathEntry>();
        private readonly Dictionary<string, Transform> replayPathOwners = new Dictionary<string, Transform>(StringComparer.Ordinal);
        private readonly List<GameObject> replayRootScratch = new List<GameObject>();
        private readonly List<int> replayPathScratch = new List<int>();
        private readonly List<string> replayPathOwnerScratch = new List<string>();
        private int replayPathSerial, replayPathPruneLimit = 32768;

        private void ResetReplayRecordPaths()
        {
            replayRecordPaths.Clear(); replayPathOwners.Clear(); replayRootScratch.Clear(); replayPathSerial = 0; replayPathPruneLimit = 32768;
        }

        private string ReplayRecordPath(Transform target)
        {
            int id = target.GetInstanceID();
            if (replayRecordPaths.TryGetValue(id, out var entry) && ReferenceEquals(entry.T, target)) return entry.Path;
            var parent = target.parent;
            string prefix = parent != null ? ReplayRecordPath(parent) + "/" : "";
            string name = target.name;
            string path = Levels.SceneObjectIdentity.HasPrimedIdentity(target) && Levels.SceneObjectIdentity.TryBuildPath(target, out var primed) && !string.IsNullOrEmpty(primed)
                ? primed : prefix + StableHierarchyPath.EncodeSegment(name, ReplaySameNameOrdinal(target, parent, name));
            if (replayPathOwners.TryGetValue(path, out var owner) && !ReferenceEquals(owner, target) && ReplayPathOwnerHolds(owner))
                path = prefix + StableHierarchyPath.EncodeSegment(name, ReplayUniqueOrdinalBase + ++replayPathSerial);
            replayPathOwners[path] = target;
            replayRecordPaths[id] = new ReplayPathEntry { T = target, Path = path };
            return path;
        }

        // A destroyed owner still holds its path until its record has emitted
        // the final inactive pose (the record leaves replayNodes when it dies).
        private bool ReplayPathOwnerHolds(Transform owner) =>
            owner != null || (replayNodes.TryGetValue(owner.GetInstanceID(), out var node) && ReferenceEquals(node.T, owner));

        private int ReplaySameNameOrdinal(Transform target, Transform parent, string name)
        {
            int ordinal = 0;
            if (parent != null)
            {
                int index = target.GetSiblingIndex();
                for (int i = 0; i < index; i++) if (parent.GetChild(i).name == name) ordinal++;
                return ordinal;
            }
            var scene = target.gameObject.scene;
            if (!scene.IsValid()) return 0;
            scene.GetRootGameObjects(replayRootScratch);
            foreach (var root in replayRootScratch) { if (root == null) continue; if (root.transform == target) break; if (root.name == name) ordinal++; }
            replayRootScratch.Clear();
            return ordinal;
        }

        // The parent value a pose carries: null while the object is under the
        // parent its path implies, "/" at the scene root, else the parent path.
        private string ReplayParentPathFor(string path, Transform parent)
        {
            int slash = path.LastIndexOf('/');
            string implied = slash >= 0 ? path.Substring(0, slash) : null;
            if (parent == null) return implied == null ? null : "/";
            string actual = ReplayRecordPath(parent);
            return string.Equals(actual, implied, StringComparison.Ordinal) ? null : actual;
        }

        // Long levels spawn tens of thousands of objects; forget destroyed ones
        // whose record has already retired. Bounded, amortised work.
        private void PruneReplayRecordPaths()
        {
            if (replayRecordPaths.Count < replayPathPruneLimit) return;
            replayPathScratch.Clear(); replayPathOwnerScratch.Clear();
            foreach (var pair in replayRecordPaths) if (!ReplayPathOwnerHolds(pair.Value.T)) replayPathScratch.Add(pair.Key);
            foreach (var pair in replayPathOwners) if (!ReplayPathOwnerHolds(pair.Value)) replayPathOwnerScratch.Add(pair.Key);
            foreach (var id in replayPathScratch) replayRecordPaths.Remove(id);
            foreach (var path in replayPathOwnerScratch) replayPathOwners.Remove(path);
            replayPathScratch.Clear(); replayPathOwnerScratch.Clear();
            replayPathPruneLimit = Math.Max(32768, replayRecordPaths.Count * 2);
        }
    }
}
