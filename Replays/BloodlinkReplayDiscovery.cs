using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Players;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private const double ReplayInitialScanMs = 1.5, ReplayRescanMs = .2, ReplayRoomScanMs = 1;
        private const float ReplayRescanSeconds = 15f;
        private const byte ReplayWalkExcluded = 1, ReplayWalkDynamic = 2;
        private struct ReplayWalkInfo { internal byte Flags; internal ReplayEnemyRecord Enemy; }
        private IncrementalTreeWalk<Transform> replayDiscovery;
        private int replayDiscoveryScene;
        private bool replayInitialDiscoveryDone, replayDiscoveryStarted;
        private float replayNextDiscoveryScan;
        // Classification inherited top-down during a walk (pre-order: parents
        // are always visited before their children), so a node never walks its
        // ancestors with GetComponentInParent.
        private readonly Dictionary<int, ReplayWalkInfo> replayWalkInfo = new Dictionary<int, ReplayWalkInfo>();
        private readonly HashSet<int> replayVisitedExcluded = new HashSet<int>();

        private void ResetReplayDiscovery()
        {
            replayDiscovery?.Clear(); replayInitialDiscoveryDone = false; replayDiscoveryStarted = false; replayNextDiscoveryScan = 0f;
            replayWalkInfo.Clear(); replayVisitedExcluded.Clear(); replayNewRooms.Clear(); replayRoomScan = false;
        }

        // A checkpoint replaced its rooms with fresh copies: thousands of new
        // objects at once, walked over a few frames ahead of the slow rescan.
        private readonly List<Transform> replayNewRooms = new List<Transform>();
        private bool replayRoomScan;
        internal void TrackReplayRooms(CheckPoint checkpoint)
        {
            if (replayWriter == null || replayActive || checkpoint == null || checkpoint.newRooms == null) return;
            foreach (var room in checkpoint.newRooms) if (room != null && !replayNewRooms.Contains(room.transform)) replayNewRooms.Add(room.transform);
        }

        private ReplayWalkInfo InheritedReplayWalkInfo(Transform parent)
        {
            if (parent == null) return default;
            if (replayWalkInfo.TryGetValue(parent.GetInstanceID(), out var known)) return known;
            // Only reached for roots of a partial walk; computed once per root.
            var info = new ReplayWalkInfo();
            if (!IsReplayWorldObject(parent)) info.Flags |= ReplayWalkExcluded;
            var enemy = parent.GetComponentInParent<EnemyIdentifier>(true);
            if (enemy != null) { info.Flags |= ReplayWalkDynamic; info.Enemy = EnsureReplayEnemy(enemy); }
            if (parent.GetComponentInParent<Door>(true) != null || parent.GetComponentInParent<Breakable>(true) != null || parent.GetComponentInParent<Rigidbody>(true) != null ||
                parent.GetComponentInParent<Animator>(true) != null || parent.GetComponentInParent<Projectile>(true) != null) info.Flags |= ReplayWalkDynamic;
            return info;
        }

        private void VisitReplayDiscovery(Transform target)
        {
            if (target == null) return;
            var parent = target.parent;
            if (parent == null && target.gameObject.scene.handle != replayDiscoveryScene) return;
            int id = target.GetInstanceID();
            // Known nodes keep their classification; a rescan only descends.
            if (replayNodes.TryGetValue(id, out var known) && known.T == target && known.Visited)
            {
                replayWalkInfo[id] = new ReplayWalkInfo { Flags = known.WalkFlags, Enemy = known.Enemy };
                return;
            }
            var info = InheritedReplayWalkInfo(parent);
            if ((info.Flags & ReplayWalkExcluded) != 0 && replayVisitedExcluded.Contains(id)) { replayWalkInfo[id] = info; return; }
            bool detailed = replayDetailedCapture != null && replayDetailedCapture.Value;
            bool hot = replayInitialDiscoveryDone;
            target.GetComponents(replayComponentBuffer);
            bool trackSelf = false;
            foreach (var part in replayComponentBuffer)
            {
                if (part == null) continue;
                if (part is NewMovement || part is RemotePlayerVisual || part is Camera) info.Flags |= ReplayWalkExcluded;
                else if (part is Canvas canvas) { if (canvas.renderMode != RenderMode.WorldSpace) info.Flags |= ReplayWalkExcluded; }
                else if (part is EnemyIdentifier enemy) { info.Flags |= ReplayWalkDynamic; info.Enemy = EnsureReplayEnemy(enemy); trackSelf = true; }
                else if (part is Door || part is Breakable || part is Rigidbody || part is Animator || part is Projectile || part is Nail || part is Coin ||
                    part is Grenade || part is Cannonball || part is GasolineProjectile) info.Flags |= ReplayWalkDynamic;
            }
            bool world = (info.Flags & ReplayWalkExcluded) == 0;
            ReplayNodeRecord node = null;
            if (world)
            {
                node = EnsureReplayNode(target, true, hot, replayComponentBuffer);
                node.Visited = true; node.WalkFlags = info.Flags;
                if (info.Enemy != null && node.Enemy == null) { node.Enemy = info.Enemy; info.Enemy.Nodes.Add(node); }
            }
            else replayVisitedExcluded.Add(id);
            foreach (var part in replayComponentBuffer)
            {
                if (part == null) continue;
                if (node != null && IsReplayMover(part)) TrackReplayMover(node);
                if (part is AudioSource audio) EnsureReplayAudio(audio);
                else if (part is Light light) { EnsureReplayLight(light, hot); trackSelf = true; }
                else if (part is ParticleSystem particles) EnsureReplayParticles(particles, false);
                else if (part is Renderer renderer && world)
                {
                    if (renderer is LineRenderer line) EnsureReplayLine(line);
                    else if (renderer is TrailRenderer trail) EnsureReplayTrail(trail);
                    // Static scenery stays in the object registry; animated or
                    // physical geometry also gets pose tracks (FULL FX: all).
                    if (!detailed && (info.Flags & ReplayWalkDynamic) == 0) continue;
                    if (renderer is ParticleSystemRenderer) continue;
                    QueueReplayVisual(renderer); trackSelf = true;
                    if (renderer is SkinnedMeshRenderer skin)
                        foreach (var bone in skin.bones) if (bone != null) MarkReplayTrackChain(bone, hot);
                }
            }
            replayComponentBuffer.Clear();
            if (trackSelf) MarkReplayTrackChain(target, hot);
            replayWalkInfo[id] = info;
        }

        private bool TickReplayDiscovery()
        {
            if (replayDiscovery == null)
                replayDiscovery = new IncrementalTreeWalk<Transform>(t => t != null, t => t.childCount, (t, i) => t.GetChild(i), VisitReplayDiscovery);
            if (replayNewRooms.Count != 0 && replayInitialDiscoveryDone)
            {
                replayDiscovery.Clear(); replayWalkInfo.Clear();
                replayDiscoveryScene = SceneManager.GetActiveScene().handle;
                replayDiscovery.Begin(replayNewRooms); replayNewRooms.Clear(); replayRoomScan = true;
            }
            if (!replayDiscovery.Active)
            {
                if (replayDiscoveryStarted && Time.unscaledTime < replayNextDiscoveryScan) return replayInitialDiscoveryDone;
                var scene = SceneManager.GetActiveScene();
                replayDiscoveryScene = scene.handle; replayDiscoveryStarted = true; replayWalkInfo.Clear();
                var roots = scene.GetRootGameObjects(); var transforms = new Transform[roots.Length];
                for (int i = 0; i < roots.Length; i++) transforms[i] = roots[i].transform;
                replayDiscovery.Begin(transforms);
            }
            if (!replayDiscovery.Advance(4096, FrameWorkBudget.Start(!replayInitialDiscoveryDone ? ReplayInitialScanMs : replayRoomScan ? ReplayRoomScanMs : ReplayRescanMs, 8))) return replayInitialDiscoveryDone;
            replayRoomScan = false;
            replayNextDiscoveryScan = Time.unscaledTime + ReplayRescanSeconds;
            replayWalkInfo.Clear();
            replayInitialDiscoveryDone = true;
            return true;
        }
    }
}
