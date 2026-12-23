using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Players;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    // Incremental world recorder. Every tracked object is a record that keeps
    // its last observed values; only records that changed produce a DTO.
    //  * hot records (recent changes, spawns, active enemies) are polled on
    //    every sample;
    //  * everything else is polled round-robin under a per-frame time budget;
    //  * the disk worker rebuilds keyframes from the deltas it receives.
    // No sample allocates or scans in proportion to the size of the scene.
    public sealed partial class BloodlinkPlugin
    {
        // Host log showed up to 8.7 ms/frame while the baseline was built. The
        // start-of-level sweep stays bounded; nothing is recorded until it is done.
        private const double ReplayColdSweepMs = .25, ReplayBaselineSweepMs = 1.5, ReplaySpawnMs = .3, ReplayVisualMs = .2;
        private const float ReplayKeyframeSeconds = 10f, ReplayHotSeconds = 2f;
        private const int ReplayBasicParticleBudget = 1024, ReplayDetailedParticleBudget = 4096, ReplayParticlesPerSystem = 512;
        // A dead enemy keeps falling/ragdolling and shedding limbs after
        // EnemyIdentifier.dead is set; its rig stays on the per-sample poll
        // this long instead of dropping to the slow round-robin sweep.
        private const float ReplayCorpseSeconds = 6f;
        private const int ReplayTrailPointBudget = 4096, ReplayTrailPointsPerTrail = 48;

        private abstract class ReplayRecord
        {
            internal int HotUntil = int.MinValue, Id;
            internal bool InHot, Dirty, Dead;
            // True when the observed state changed and a pending DTO is ready.
            internal abstract bool Poll();
            internal virtual void Collect(ReplayDelta delta) { }
            internal virtual void Commit() { }
        }

        private sealed class ReplayDelta
        {
            internal readonly List<ReplayPose> Poses = new List<ReplayPose>();
            internal readonly List<ReplayObjectState> Objects = new List<ReplayObjectState>();
            internal readonly List<ReplayLight> Lights = new List<ReplayLight>();
            internal readonly List<ReplayEnemy> Enemies = new List<ReplayEnemy>();
            internal void Clear() { Poses.Clear(); Objects.Clear(); Lights.Clear(); Enemies.Clear(); }
        }

        private sealed class ReplayNodeRecord : ReplayRecord
        {
            internal Transform T; internal GameObject G; internal string Path, Name;
            internal bool Track, World, Visited, Force; internal byte WalkFlags;
            // The Cyber Grind draws its resting blocks as one mesh built at run
            // time. Recorded is the arrangement: every block shown, that mesh not.
            internal bool Merged, Merges;
            // Parent observed when the path was assigned / last pose emitted.
            // Native code re-parents limbs, gibs and debris (EnemyIdentifier.
            // DestroyLimb, Breakable.Break, GoreZone); the local pose is then
            // relative to the new parent, which the pose names (format 12).
            internal BloodlinkPlugin Owner; internal Transform ParentRef; internal string ParentPath;
            internal Renderer Renderer; internal Renderer[] Renderers = Array.Empty<Renderer>();
            internal ReplayEnemyRecord Enemy;
            private bool observed, active, visible;
            private int look; private bool lookKnown;
            private Vector3 p, s = Vector3.one; private Quaternion r = Quaternion.identity;
            private bool[] flags = Array.Empty<bool>();
            internal ReplayPose PendingPose; internal ReplayObjectState PendingObject;

            internal override bool Poll()
            {
                if (T == null)
                {
                    Dead = true;
                    if (!observed || !active) return false;
                    // Destroyed objects become inactive in the recording.
                    if (Track) SetPendingPose(p, r, s, false, false);
                    if (World) PendingObject = new ReplayObjectState { path = Path, active = false, renderers = Array.Empty<bool>(), r = Quaternion.identity, s = Vector3.one };
                    active = false;
                    return true;
                }
                bool reparented = false;
                var parent = T.parent;
                if (!ReferenceEquals(parent, ParentRef))
                {
                    ParentRef = parent; reparented = true;
                    ParentPath = Owner.ReplayParentPathFor(Path, parent);
                    // The new parent chain must exist at playback, and the
                    // re-parented object needs a pose track to carry it.
                    if (parent != null) Owner.MarkReplayTrackChain(parent, true);
                    Track = true;
                }
                bool nowActive = G.activeSelf && !Merges;
                if (nowActive && !ReferenceEquals(Renderer, null)) PollLook();
                T.GetLocalPositionAndRotation(out var position, out var rotation);
                var scale = T.localScale;
                bool nowVisible = Renderer == null || Renderer.enabled || Merged;
                bool moved = !observed || position != p || scale != s || Mathf.Abs(Quaternion.Dot(rotation, r)) < .999999f;
                bool poseChanged = Force || reparented || moved || nowActive != active || nowVisible != visible;
                bool stateChanged = Force || !observed || nowActive != active;
                bool[] nowFlags = flags;
                if (World)
                {
                    bool differ = flags.Length != Renderers.Length;
                    for (int i = 0; !differ && i < Renderers.Length; i++) differ = flags[i] != (Renderers[i] != null && (Renderers[i].enabled || Merged));
                    if (differ)
                    {
                        nowFlags = Renderers.Length == 0 ? Array.Empty<bool>() : new bool[Renderers.Length];
                        for (int i = 0; i < Renderers.Length; i++) nowFlags[i] = Renderers[i] != null && (Renderers[i].enabled || Merged);
                        stateChanged = true;
                    }
                }
                if (!poseChanged && !stateChanged) return false;
                observed = true; Force = false; active = nowActive; visible = nowVisible; p = position; r = rotation; s = scale; flags = nowFlags;
                bool emitted = false;
                if (Track && poseChanged)
                { SetPendingPose(position, rotation, scale, nowActive, nowVisible); emitted = true; }
                if (World && (stateChanged || (!Track && poseChanged)))
                {
                    // The flag array is never mutated after it is handed out.
                    PendingObject = Track
                        ? new ReplayObjectState { path = Path, active = nowActive, pose = false, r = Quaternion.identity, s = Vector3.one, renderers = nowFlags }
                        : new ReplayObjectState { path = Path, active = nowActive, pose = true, p = position, r = rotation, s = scale, renderers = nowFlags };
                    emitted = true;
                }
                return emitted;
            }
            private void SetPendingPose(Vector3 position, Quaternion rotation, Vector3 scale, bool nowActive, bool nowVisible)
            {
                // One not committed yet was never handed to the writer: update it.
                var pose = PendingPose ?? Owner.replayPools.Poses.Take();
                pose.path = Path; pose.name = Name; pose.parent = ParentPath; pose.p = position; pose.r = rotation; pose.s = scale;
                pose.active = nowActive; pose.visible = nowVisible; PendingPose = pose;
            }
            // Enrage, sandification, blessing and charge glows swap the material
            // (or tint the sprite) of a renderer that was already described.
            private void PollLook()
            {
                if (Renderer == null || Renderer is ParticleSystemRenderer) return;
                int now = Owner.ReplayLookKey(Renderer, Enemy != null);
                if (lookKnown && now != look) Owner.RedescribeReplayVisual(Renderer);
                look = now; lookKnown = true;
            }
            internal override void Collect(ReplayDelta delta)
            { if (PendingPose != null) delta.Poses.Add(PendingPose); if (PendingObject != null) delta.Objects.Add(PendingObject); }
            internal override void Commit() { PendingPose = null; PendingObject = null; }
        }

        private sealed class ReplayLightRecord : ReplayRecord
        {
            internal Light L; internal GameObject G; internal string Path; internal int Type;
            private bool observed, enabled; private Color color; private float intensity, range, spot;
            internal ReplayLight Pending;
            internal override bool Poll()
            {
                if (L == null) { Dead = true; return false; }
                bool nowEnabled = L.enabled && G.activeInHierarchy;
                var nowColor = L.color; float nowIntensity = L.intensity, nowRange = L.range, nowSpot = L.spotAngle;
                if (observed && nowEnabled == enabled && nowColor == color && nowIntensity == intensity && nowRange == range && nowSpot == spot) return false;
                observed = true; enabled = nowEnabled; color = nowColor; intensity = nowIntensity; range = nowRange; spot = nowSpot;
                Pending = new ReplayLight { path = Path, enabled = nowEnabled, color = nowColor, intensity = nowIntensity, range = nowRange, spot = nowSpot, type = Type };
                return true;
            }
            internal override void Collect(ReplayDelta delta) { if (Pending != null) delta.Lights.Add(Pending); }
            internal override void Commit() => Pending = null;
        }

        private sealed class ReplayEnemyRecord : ReplayRecord
        {
            internal EnemyIdentifier E; internal Transform T; internal GameObject G; internal string Path, Name; internal int Type;
            internal readonly List<ReplayNodeRecord> Nodes = new List<ReplayNodeRecord>();
            internal bool Active, Sand; internal float DeadAt = -1f;
            private bool observed; private Vector3 p; private Quaternion r;
            internal ReplayEnemy Pending;
            internal override bool Poll()
            {
                if (E == null || T == null) { Dead = true; Active = false; return false; }
                Active = G.activeInHierarchy;
                T.GetPositionAndRotation(out var position, out var rotation);
                if (observed && position == p && Mathf.Abs(Quaternion.Dot(rotation, r)) >= .999999f) return false;
                observed = true; p = position; r = rotation;
                Pending = new ReplayEnemy { path = Path, name = Name, type = Type, p = position, r = rotation };
                return true;
            }
            internal override void Collect(ReplayDelta delta) { if (Pending != null) delta.Enemies.Add(Pending); }
            internal override void Commit() => Pending = null;
        }

        // Looping ambience. Polled by the cold sweep only to learn whether it
        // plays; the few playing sources are sampled on every capture.
        private sealed class ReplayAudioRecord : ReplayRecord
        {
            internal AudioSource A; internal GameObject G; internal string Path; internal bool Voice, Playing;
            internal List<ReplayAudioRecord> PlayingList;
            internal AudioClip Clip; internal string ClipName;
            internal override bool Poll()
            {
                if (A == null) { Dead = true; return false; }
                // Listed until CaptureReplayLoops finds the source silent.
                if (!Playing && !Voice && A.enabled && A.loop && G.activeInHierarchy && A.isPlaying && A.clip != null) { Playing = true; PlayingList.Add(this); }
                return false;
            }
        }

        private sealed class ReplayParticleRecord
        {
            internal ParticleSystem S; internal Transform T; internal string Path, Material, Mesh; internal int Mode, Id; internal bool Spawned;
        }
        private sealed class ReplayLineRecord
        {
            internal LineRenderer L; internal TrailRenderer Trail; internal GameObject G; internal string Path;
            internal bool WidthKnown; internal float RawStart, RawEnd, CurveStart, CurveEnd;
        }
        private sealed class ReplayFastRecord { internal Transform T; internal GameObject G; internal string Path; }

        private readonly Dictionary<int, ReplayNodeRecord> replayNodes = new Dictionary<int, ReplayNodeRecord>();
        private readonly Dictionary<int, ReplayEnemyRecord> replayEnemyById = new Dictionary<int, ReplayEnemyRecord>();
        private readonly List<ReplayEnemyRecord> replayEnemyRecords = new List<ReplayEnemyRecord>();
        private readonly Dictionary<int, ReplayRecord> replayAuxById = new Dictionary<int, ReplayRecord>();
        private readonly List<ReplayRecord> replayRecords = new List<ReplayRecord>();
        private readonly List<ReplayRecord> replayHotRecords = new List<ReplayRecord>();
        private readonly List<ReplayRecord> replayDirtyRecords = new List<ReplayRecord>();
        private readonly List<ReplayAudioRecord> replayPlayingLoops = new List<ReplayAudioRecord>();
        private readonly List<ReplayParticleRecord> replaySceneParticles = new List<ReplayParticleRecord>();
        private readonly List<ReplayParticleRecord> replaySpawnParticles = new List<ReplayParticleRecord>();
        private readonly Dictionary<int, ReplayParticleRecord> replayParticleById = new Dictionary<int, ReplayParticleRecord>();
        private readonly List<ReplayLineRecord> replayLineRecords = new List<ReplayLineRecord>();
        private readonly HashSet<int> replayLineIds = new HashSet<int>();
        private readonly List<ReplayFastRecord> replayFastRecords = new List<ReplayFastRecord>();
        private readonly HashSet<int> replayFastIds = new HashSet<int>();
        private readonly Queue<Renderer> replayVisualQueue = new Queue<Renderer>();
        // Spawned objects have no scene counterpart at playback; describe them first.
        private readonly Queue<Renderer> replaySpawnVisualQueue = new Queue<Renderer>();
        private readonly HashSet<int> replayVisualIds = new HashSet<int>();
        private readonly List<ReplayVisual> replayPendingVisuals = new List<ReplayVisual>();
        private readonly Queue<Component> replaySpawnQueue = new Queue<Component>();
        private readonly Dictionary<int, List<ReplayNodeRecord>> replaySpawnGroups = new Dictionary<int, List<ReplayNodeRecord>>();
        private readonly HashSet<string> replayRememberedEnemyKinds = new HashSet<string>(StringComparer.Ordinal);
        private readonly ReplayDelta replayDelta = new ReplayDelta();
        private readonly List<Component> replayComponentBuffer = new List<Component>();
        private readonly List<Transform> replayTransformBuffer = new List<Transform>();
        private readonly List<Renderer> replayRendererBuffer = new List<Renderer>();
        private readonly ReplaySampleClock replaySampleClock = new ReplaySampleClock(20);
        private readonly ReplaySampleClock replayMotionClock = new ReplaySampleClock(60);
        private ReplayRecordingEncoder replayEncoder;
        private ReplayChunkEncoder replayEncodeDelegate;
        private int replaySampleIndex, replayColdCursor, replayBaselineRemaining = -1, replaySecondLook, replayMeshCopyFrame = -1;
        private ReplayEnvironment replayLastEnvironment;
        private ParticleSystem.Particle[] replayCaptureParticleBuffer;
        private int ReplayHotSamples => Mathf.Max(2, Mathf.CeilToInt(ReplayHotSeconds / (float)replaySampleClock.Interval));

        private void ResetReplayCapture()
        {
            replayNodes.Clear(); replayEnemyById.Clear(); replayEnemyRecords.Clear(); replayAuxById.Clear();
            replayRecords.Clear(); replayHotRecords.Clear(); replayDirtyRecords.Clear(); replayPlayingLoops.Clear();
            replaySceneParticles.Clear(); replaySpawnParticles.Clear(); replayParticleById.Clear(); replayLineRecords.Clear(); replayLineIds.Clear();
            replayFastRecords.Clear(); replayFastIds.Clear(); replayVisualQueue.Clear(); replaySpawnVisualQueue.Clear(); replayVisualIds.Clear(); replayPendingVisuals.Clear();
            replaySpawnQueue.Clear(); replaySpawnGroups.Clear(); replaySpawnGroupLimit = 8192; replayDelta.Clear(); replayComponentBuffer.Clear(); replayTransformBuffer.Clear(); replayRendererBuffer.Clear();
            replaySampleIndex = 0; replayColdCursor = 0; replayBaselineRemaining = -1; replayLastEnvironment = null;
            replaySampleClock.Reset(); replayMotionClock.Reset(); replayEncoder = null; replayEncodeDelegate = null;
            replayVisualDefinitions.Clear(); replaySavedMeshes.Clear(); ResetReplayStainCapture(); ResetReplayRecordPaths(); ResetReplayStates();
        }

        private ReplayCapturePools replayPools = new ReplayCapturePools();
        private void StartReplayCapture()
        {
            ResetReplayCapture();
            replayCyberGrind = string.Equals(replayScene, ReplayCapturePolicy.CyberGrind, StringComparison.OrdinalIgnoreCase);
            replaySampleClock.SetRate(replayCaptureRate != null ? replayCaptureRate.Value : 20);
            replayPools = new ReplayCapturePools();
            var encoder = new ReplayRecordingEncoder(ReplayKeyframeSeconds) { Pools = replayPools };
            replayEncoder = encoder; replayEncodeDelegate = encoder.Encode;
            StartReplayStainCapture();
        }

        // ---------------------------------------------------------------- records

        // parts: the components of target when the caller has just read them.
        private ReplayNodeRecord EnsureReplayNode(Transform target, bool world, bool hot, List<Component> parts = null)
        {
            int id = target.GetInstanceID();
            if (replayNodes.TryGetValue(id, out var node) && node.T == target)
            {
                if (world && !node.World) { node.World = true; node.Force = true; RefreshReplayNodeRenderers(node, parts); if (hot) MarkReplayHot(node, replaySampleIndex + 1); }
                return node;
            }
            node = new ReplayNodeRecord { T = target, G = target.gameObject, Id = id, Path = ReplayRecordPath(target), Name = target.name, World = world, Owner = this, ParentRef = target.parent };
            RefreshReplayNodeRenderers(node, parts);
            if (replayCyberGrind && node.Renderer is MeshRenderer) ClassifyReplayGridPiece(node);
            replayNodes[id] = node; replayRecords.Add(node);
            if (hot) MarkReplayHot(node, replaySampleIndex + ReplayHotSamples);
            // A scene object first reached after native code moved it (a limb
            // detached before discovery got there) keeps its load-time path;
            // its pose must name the parent it is actually under.
            node.ParentPath = ReplayParentPathFor(node.Path, node.ParentRef);
            if (node.ParentPath != null) { MarkReplayTrackChain(target, hot); if (node.ParentRef != null) MarkReplayTrackChain(node.ParentRef, hot); }
            return node;
        }

        private bool replayCyberGrind;
        private static void ClassifyReplayGridPiece(ReplayNodeRecord node)
        {
            var cube = node.T.GetComponentInParent<EndlessCube>(true);
            if (cube != null) { node.Merged = ReferenceEquals(cube.MeshRenderer, node.Renderer); return; }
            var stairs = node.T.GetComponentInParent<EndlessStairs>(true);
            if (stairs != null) { node.Merged = ReferenceEquals(stairs.PrimaryMeshRenderer, node.Renderer) || ReferenceEquals(stairs.SecondaryMeshRenderer, node.Renderer); return; }
            node.Merges = MonoSingleton<EndlessGrid>.TryGetInstance(out var grid) && grid != null && ReferenceEquals(grid.combinedGridStaticObject, node.G);
        }

        private void RefreshReplayNodeRenderers(ReplayNodeRecord node, List<Component> parts = null)
        {
            if (parts == null) node.T.GetComponents(replayRendererBuffer);
            else foreach (var part in parts) if (part is Renderer renderer && renderer != null) replayRendererBuffer.Add(renderer);
            node.Renderer = replayRendererBuffer.Count > 0 ? replayRendererBuffer[0] : null;
            node.Renderers = node.World && replayRendererBuffer.Count > 0 ? replayRendererBuffer.ToArray() : Array.Empty<Renderer>();
            replayRendererBuffer.Clear();
        }

        // A track records local pose; the chain up to the root is tracked so a
        // proxy hierarchy can be rebuilt for objects absent from the playback scene.
        private void MarkReplayTrackChain(Transform target, bool hot)
        {
            for (var item = target; item != null; item = item.parent)
            {
                var node = EnsureReplayNode(item, false, hot);
                if (node.Track) { if (hot) MarkReplayHot(node, replaySampleIndex + ReplayHotSamples); break; }
                node.Track = true; node.Force = true;
                // Before the baseline sweep the cold sweep observes it anyway.
                if (hot) MarkReplayHot(node, replaySampleIndex + ReplayHotSamples);
            }
        }

        private ReplayEnemyRecord EnsureReplayEnemy(EnemyIdentifier enemy)
        {
            int id = enemy.GetInstanceID();
            if (replayEnemyById.TryGetValue(id, out var record) && record.E == enemy) return record;
            record = new ReplayEnemyRecord { Id = id, E = enemy, T = enemy.transform, G = enemy.gameObject, Path = ReplayRecordPath(enemy.transform), Name = enemy.name, Type = (int)enemy.enemyType };
            replayEnemyById[id] = record; replayEnemyRecords.Add(record);
            RememberReplayEnemyKind(enemy.enemyType, record.Name);
            return record;
        }

        private void RememberReplayEnemyKind(EnemyType type, string name)
        {
            if (replayRememberedEnemyKinds.Add(type.ToString() + "|" + name)) RememberReplayEnemyAssets(type, name);
        }

        private void EnsureReplayLight(Light light, bool hot)
        {
            int id = light.GetInstanceID();
            if (replayAuxById.ContainsKey(id)) return;
            var record = new ReplayLightRecord { Id = id, L = light, G = light.gameObject, Path = ReplayRecordPath(light.transform), Type = (int)light.type };
            replayAuxById[id] = record; replayRecords.Add(record);
            if (hot) MarkReplayHot(record, replaySampleIndex + ReplayHotSamples);
        }

        private readonly List<AudioSource> replayAudioBuffer = new List<AudioSource>();
        private void EnsureReplayAudio(AudioSource source, bool spawned = false)
        {
            int id = source.GetInstanceID();
            if (replayAuxById.TryGetValue(id, out var known))
            {
                // A pooled/spawned loop (Chainsaw whirr and grind) starts with
                // its object: poll it on the next samples instead of waiting a
                // full cold-sweep lap, which can outlast the projectile.
                if (spawned) MarkReplayHot(known, replaySampleIndex + ReplayHotSamples);
                return;
            }
            // Two loops on one object (engine and siren) are two sounds.
            source.GetComponents(replayAudioBuffer); int ordinal = replayAudioBuffer.IndexOf(source); replayAudioBuffer.Clear();
            var record = new ReplayAudioRecord { Id = id, A = source, G = source.gameObject, Path = ReplayRecordPath(source.transform) + (ordinal > 0 ? "|" + ordinal : ""), Voice = source.GetComponent<Voice.VoiceAudioMarker>() != null, PlayingList = replayPlayingLoops };
            replayAuxById[id] = record; replayRecords.Add(record);
            if (spawned) MarkReplayHot(record, replaySampleIndex + ReplayHotSamples);
        }

        private void EnsureReplayParticles(ParticleSystem system, bool spawned)
        {
            int id = system.GetInstanceID();
            if (replayParticleById.TryGetValue(id, out var known))
            {
                // Pooled effects (blood) already exist in the scene at load: the
                // first spawn promotes them to the always-recorded list.
                if (spawned && !known.Spawned) { known.Spawned = true; replaySpawnParticles.Add(known); }
                return;
            }
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            var record = new ReplayParticleRecord { Id = id, Spawned = spawned, S = system, T = system.transform, Path = ReplayRecordPath(system.transform),
                Mode = renderer != null ? (int)renderer.renderMode : 0,
                Material = renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial.name : "",
                Mesh = renderer != null && renderer.mesh != null ? renderer.mesh.name : "" };
            replayParticleById[id] = record;
            (spawned ? replaySpawnParticles : replaySceneParticles).Add(record);
        }

        private void EnsureReplayLine(LineRenderer line)
        {
            if (!replayLineIds.Add(line.GetInstanceID())) return;
            replayLineRecords.Add(new ReplayLineRecord { L = line, G = line.gameObject, Path = ReplayRecordPath(line.transform) });
        }

        // Projectile, nail and coin trails: recorded as world-space points and
        // drawn as a line at playback (a TrailRenderer would not age at
        // timeScale 0 and has no recorded history after a seek).
        private void EnsureReplayTrail(TrailRenderer trail)
        {
            if (!replayLineIds.Add(trail.GetInstanceID())) return;
            replayLineRecords.Add(new ReplayLineRecord { Trail = trail, G = trail.gameObject, Path = ReplayRecordPath(trail.transform) });
        }

        private void QueueReplayVisual(Renderer renderer, bool spawned = false)
        {
            if (renderer is ParticleSystemRenderer || !replayVisualIds.Add(renderer.GetInstanceID())) return;
            (spawned ? replaySpawnVisualQueue : replayVisualQueue).Enqueue(renderer);
        }

        private readonly List<Material> replayLookMaterials = new List<Material>();
        private int ReplayLookKey(Renderer renderer, bool everySlot)
        {
            int key = 17;
            if (everySlot)
            {
                renderer.GetSharedMaterials(replayLookMaterials);
                foreach (var material in replayLookMaterials) key = unchecked(key * 31 + (ReferenceEquals(material, null) ? 0 : material.GetInstanceID()));
                replayLookMaterials.Clear();
            }
            else { var material = renderer.sharedMaterial; key = ReferenceEquals(material, null) ? 0 : material.GetInstanceID(); }
            // A dying Power, a Mindflayer and the Minotaur change the mesh, not the material.
            if (renderer is SkinnedMeshRenderer skin) { var mesh = skin.sharedMesh; key = unchecked(key * 31 + (ReferenceEquals(mesh, null) ? 0 : mesh.GetInstanceID())); }
            else if (renderer is SpriteRenderer sprite)
            {
                // Coarse steps: a fading sprite must not write a definition per sample.
                var color = sprite.color;
                int tint = ReplayColorStep(color.r) | ReplayColorStep(color.g) << 5 | ReplayColorStep(color.b) << 10 | ReplayColorStep(color.a) << 15;
                key = unchecked((key * 31 + tint) * 31 + (sprite.sprite != null ? sprite.sprite.GetInstanceID() : 0));
            }
            return key;
        }
        private static int ReplayColorStep(float value) => Mathf.Clamp(Mathf.RoundToInt(value * 15f), 0, 31);
        private void RedescribeReplayVisual(Renderer renderer)
        {
            int id = renderer.GetInstanceID();
            // Not described yet: the queued description reads the current look.
            if (!replayVisualDefinitions.Remove(id)) return;
            replaySpawnVisualQueue.Enqueue(renderer);
        }

        private void MarkReplayHot(ReplayRecord record, int until)
        {
            if (record.Dead) return;
            if (until > record.HotUntil) record.HotUntil = until;
            if (!record.InHot) { record.InHot = true; replayHotRecords.Add(record); }
        }

        private void PollReplayRecord(ReplayRecord record, bool promote = true)
        {
            if (record.Dead) return;
            if (record.Poll())
            {
                if (!record.Dirty) { record.Dirty = true; replayDirtyRecords.Add(record); }
                if (promote) MarkReplayHot(record, replaySampleIndex + ReplayHotSamples);
            }
            if (record.Dead) ForgetReplayRecord(record);
        }

        private void ForgetReplayRecord(ReplayRecord record)
        {
            if (record is ReplayNodeRecord) { if (replayNodes.TryGetValue(record.Id, out var node) && ReferenceEquals(node, record)) replayNodes.Remove(record.Id); }
            else if (record is ReplayEnemyRecord) { if (replayEnemyById.TryGetValue(record.Id, out var enemy) && ReferenceEquals(enemy, record)) replayEnemyById.Remove(record.Id); }
            else if (replayAuxById.TryGetValue(record.Id, out var aux) && ReferenceEquals(aux, record)) replayAuxById.Remove(record.Id);
        }

        // Round-robin budgeted poll of every record that is not already hot.
        private void SweepReplayRecords(double milliseconds)
        {
            var budget = FrameWorkBudget.Start(milliseconds, 16);
            int visited = 0, lap = replayRecords.Count;
            while (visited < lap && replayRecords.Count > 0 && budget.Allows(visited))
            {
                if (replayColdCursor >= replayRecords.Count) replayColdCursor = 0;
                var record = replayRecords[replayColdCursor];
                if (record.Dead && !record.Dirty)
                {
                    int last = replayRecords.Count - 1;
                    replayRecords[replayColdCursor] = replayRecords[last]; replayRecords.RemoveAt(last);
                    lap--; continue;
                }
                // The first look at a record is not a change. Counting it as one made
                // the first sample read the whole level again in a single frame.
                if (!record.InHot) PollReplayRecord(record, replayBaselineRemaining <= 0);
                replayColdCursor++; visited++;
                if (replayBaselineRemaining > 0) replayBaselineRemaining--;
                else if (replaySecondLook > 0) replaySecondLook--;
            }
        }

        private void PollReplayHotRecords()
        {
            for (int i = replayHotRecords.Count - 1; i >= 0; i--)
            {
                var record = replayHotRecords[i];
                PollReplayRecord(record);
                if (record.Dead || record.HotUntil < replaySampleIndex)
                {
                    record.InHot = false;
                    int last = replayHotRecords.Count - 1;
                    replayHotRecords[i] = replayHotRecords[last]; replayHotRecords.RemoveAt(last);
                }
            }
        }

        // ---------------------------------------------------------------- spawns

        internal void TrackReplaySpawn(Component component)
        {
            if (replayWriter == null || replayActive || component == null) return;
            int id = component.GetInstanceID();
            // Pooled effects (blood, projectiles) re-enable the same objects.
            if (replaySpawnGroups.TryGetValue(id, out var group))
            {
                foreach (var node in group) MarkReplayHot(node, replaySampleIndex + ReplayHotSamples);
                return;
            }
            if (replaySpawnQueue.Count < 4096) replaySpawnQueue.Enqueue(component);
        }

        private int replaySpawnGroupLimit = 8192;
        private readonly List<int> replayDeadSpawnGroups = new List<int>();

        private void ProcessReplaySpawns()
        {
            if (replaySpawnQueue.Count == 0) return;
            if (replaySpawnGroups.Count > replaySpawnGroupLimit)
            {
                // Long levels spawn thousands of projectiles; forget finished ones.
                replayDeadSpawnGroups.Clear();
                foreach (var pair in replaySpawnGroups)
                {
                    bool alive = false;
                    foreach (var node in pair.Value) if (!node.Dead) { alive = true; break; }
                    if (!alive) replayDeadSpawnGroups.Add(pair.Key);
                }
                foreach (var id in replayDeadSpawnGroups) replaySpawnGroups.Remove(id);
                replayDeadSpawnGroups.Clear();
                replaySpawnGroupLimit = Math.Max(8192, replaySpawnGroups.Count * 2);
                PruneReplayRecordPaths();
            }
            var budget = FrameWorkBudget.Start(ReplaySpawnMs, 1);
            int done = 0; int scene = SceneManager.GetActiveScene().handle;
            while (replaySpawnQueue.Count > 0 && budget.Allows(done))
            {
                var component = replaySpawnQueue.Dequeue(); done++;
                if (component == null) continue;
                int id = component.GetInstanceID();
                if (replaySpawnGroups.ContainsKey(id)) continue;
                var root = ReplaySpawnRoot(component.transform);
                if (root.gameObject.scene.handle != scene || !IsReplayWorldObject(root)) { replaySpawnGroups[id] = new List<ReplayNodeRecord>(); continue; }
                var group = new List<ReplayNodeRecord>();
                replaySpawnGroups[id] = group;
                if (component is EnemyIdentifier spawnedEnemy) EnsureReplayEnemy(spawnedEnemy);
                // A scene enemy enabling usually means its room just activated.
                for (var ancestor = root.parent; ancestor != null; ancestor = ancestor.parent)
                    if (replayNodes.TryGetValue(ancestor.GetInstanceID(), out var ancestorNode) && ancestorNode.T == ancestor) MarkReplayHot(ancestorNode, replaySampleIndex + ReplayHotSamples);
                root.GetComponentsInChildren(true, replayTransformBuffer);
                foreach (var target in replayTransformBuffer)
                {
                    if (target == null) continue;
                    target.GetComponents(replayComponentBuffer);
                    bool excluded = false;
                    foreach (var part in replayComponentBuffer)
                        if (part is Camera || part is NewMovement || part is RemotePlayerVisual || (part is Canvas canvas && canvas.renderMode != RenderMode.WorldSpace)) excluded = true;
                    if (excluded) continue;
                    var node = EnsureReplayNode(target, true, true, replayComponentBuffer);
                    var parentNode = target != root && target.parent != null && replayNodes.TryGetValue(target.parent.GetInstanceID(), out var parentRecord) ? parentRecord : null;
                    ReplayEnemyRecord enemy = parentNode?.Enemy;
                    foreach (var part in replayComponentBuffer)
                    {
                        if (part == null) continue;
                        if (IsReplayMover(part)) TrackReplayMover(node);
                        if (part is EnemyIdentifier childEnemy) enemy = EnsureReplayEnemy(childEnemy);
                        else if (part is ParticleSystem particles) EnsureReplayParticles(particles, true);
                        else if (part is Light light) EnsureReplayLight(light, true);
                        else if (part is AudioSource audio) EnsureReplayAudio(audio, true);
                        else if (part is Renderer renderer)
                        {
                            if (renderer is LineRenderer line) EnsureReplayLine(line);
                            else if (renderer is TrailRenderer trail) EnsureReplayTrail(trail);
                            QueueReplayVisual(renderer, true);
                            if (renderer is SkinnedMeshRenderer skin)
                                foreach (var bone in skin.bones) if (bone != null) MarkReplayTrackChain(bone, true);
                        }
                    }
                    if (enemy != null && node.Enemy == null) { node.Enemy = enemy; enemy.Nodes.Add(node); }
                    MarkReplayTrackChain(target, true);
                    group.Add(node);
                }
                replayComponentBuffer.Clear(); replayTransformBuffer.Clear();
                RegisterReplayFastMotion(component);
            }
        }

        // A hook often fires on a component below the prefab instance root
        // (Explosion on the sphere child, RevolverBeam/Projectile parts): the
        // sibling sprites, lights and particles of that instance would never
        // be walked. Promote to the outermost "(Clone)" ancestor within a few
        // levels; stop at the first recorded or scene-primed one (scene
        // containers, checkpoint live rooms, enemies) so a hook can never walk
        // a whole level, even before the initial discovery has finished.
        private Transform ReplaySpawnRoot(Transform root)
        {
            var result = root; int depth = 0;
            for (var ancestor = root.parent; ancestor != null && depth < 4; ancestor = ancestor.parent, depth++)
            {
                if (replayNodes.TryGetValue(ancestor.GetInstanceID(), out var known) && ReferenceEquals(known.T, ancestor)) break;
                if (Levels.SceneObjectIdentity.HasPrimedIdentity(ancestor)) break;
                if (ancestor.name.EndsWith("(Clone)", StringComparison.Ordinal)) result = ancestor;
            }
            return result;
        }

        private static bool IsReplayFastProjectile(Component component) =>
            component is CosmeticProjectileFlight || component is Enemies.RemoteEnemyProjectile || component is Nail || component is Chainsaw || component is Projectile || component is Coin ||
            component is Grenade || component is Cannonball || component is GasolineProjectile || component is Harpoon || component is Landmine;

        private void RegisterReplayFastMotion(Component component)
        {
            // Remote saws/projectiles are registered by their root Transform
            // (RemotePlayerVisual.CreateSawVisual): classify by the components
            // on that root so they get the 60 Hz track like native ones.
            if (!IsReplayFastProjectile(component))
            {
                if (!(component is Transform root)) return;
                root.GetComponents(replayComponentBuffer);
                bool fast = false;
                foreach (var part in replayComponentBuffer) if (part != null && IsReplayFastProjectile(part)) { fast = true; break; }
                replayComponentBuffer.Clear();
                if (!fast) return;
            }
            AddReplayFastRecord(component.transform);
            component.GetComponentsInChildren(true, replayRendererBuffer);
            foreach (var renderer in replayRendererBuffer)
                for (var target = renderer.transform; target != null; target = target.parent)
                { AddReplayFastRecord(target); if (target == component.transform) break; }
            replayRendererBuffer.Clear();
        }

        private void AddReplayFastRecord(Transform target)
        {
            if (!replayFastIds.Add(target.GetInstanceID())) return;
            replayFastRecords.Add(new ReplayFastRecord { T = target, G = target.gameObject, Path = ReplayRecordPath(target) });
        }

        // ---------------------------------------------------------------- visuals

        private void ProcessReplayVisualQueue()
        {
            if (replayVisualQueue.Count == 0 && replaySpawnVisualQueue.Count == 0) return;
            var budget = FrameWorkBudget.Start(ReplayVisualMs, 1);
            int done = 0;
            DrainReplayVisualQueue(replaySpawnVisualQueue, budget, ref done);
            DrainReplayVisualQueue(replayVisualQueue, budget, ref done);
        }

        private void DrainReplayVisualQueue(Queue<Renderer> queue, FrameWorkBudget budget, ref int done)
        {
            int deferred = 0, pending = queue.Count;
            while (queue.Count > 0 && deferred < pending && budget.Allows(done))
            {
                var renderer = queue.Dequeue();
                if (renderer == null) { done++; pending--; continue; }
                var descriptor = DescribeReplayVisual(renderer);
                // Deferred: one runtime mesh copy per frame (FULL FX only).
                if (descriptor == null) { queue.Enqueue(renderer); deferred++; continue; }
                if (descriptor.kind > 0) replayPendingVisuals.Add(descriptor);
                done++; pending--;
            }
        }

        // Called by the activation/door hooks: the touched objects are polled on
        // the next sample instead of waiting for the budgeted sweep.
        internal void MarkReplayObjectsChanged(GameObject[] objects)
        {
            if (replayWriter == null || replayActive || objects == null) return;
            foreach (var item in objects)
                if (item != null && replayNodes.TryGetValue(item.transform.GetInstanceID(), out var node) && node.G == item)
                    MarkReplayHot(node, replaySampleIndex + ReplayHotSamples);
        }

        internal void MarkReplaySubtreeChanged(Transform root)
        {
            if (replayWriter == null || replayActive || root == null) return;
            root.GetComponentsInChildren(true, replayTransformBuffer);
            foreach (var item in replayTransformBuffer)
                if (item != null && replayNodes.TryGetValue(item.GetInstanceID(), out var node) && node.T == item)
                    MarkReplayHot(node, replaySampleIndex + ReplayHotSamples);
            replayTransformBuffer.Clear();
        }

        // ---------------------------------------------------------------- tick

        private void TickReplayCapture()
        {
            ProcessReplaySpawns();
            bool discovered = TickReplayDiscovery();
            ProcessReplayVisualQueue();
            if (!discovered) return;
            if (replayBaselineRemaining < 0) { replayBaselineRemaining = replaySecondLook = replayRecords.Count; replayColdCursor = 0; }
            // Until every record has been observed once, sweep faster and do
            // not write: the first keyframe must contain the whole baseline.
            // The second lap finds what moved during the first: those are read again
            // right before the keyframe, instead of the whole level.
            SweepReplayRecords(replayBaselineRemaining > 0 || replaySecondLook > 0 ? ReplayBaselineSweepMs : ReplayColdSweepMs);
            if (replayBaselineRemaining > 0 || replaySecondLook > 0) return;
            CaptureReplayFastMotion(); CaptureReplayRigs();
            if (!replaySampleClock.Due(Time.unscaledTimeAsDouble)) return;
            CaptureReplaySample();
        }

        private void CaptureReplaySample()
        {
            replaySampleIndex++;
            int hotUntil = replaySampleIndex + 1;
            for (int i = replayEnemyRecords.Count - 1; i >= 0; i--)
            {
                var enemy = replayEnemyRecords[i];
                PollReplayRecord(enemy);
                if (enemy.Dead && !enemy.Dirty) { replayEnemyRecords.RemoveAt(i); continue; }
                // Active enemies animate every sample: poll their whole rig. A
                // fresh corpse (ragdoll, detached limbs) keeps it for a while.
                bool dead = enemy.E.dead;
                if (dead && enemy.DeadAt < 0f) enemy.DeadAt = Time.unscaledTime;
                if (enemy.Active && (!dead || Time.unscaledTime - enemy.DeadAt < ReplayCorpseSeconds))
                    foreach (var node in enemy.Nodes) if (!node.Dead) MarkReplayHot(node, hotUntil);
            }
            PollReplayHotRecords();
            CaptureReplayStates();

            var players = CaptureReplayPlayers(); foreach (var p in players) replayParticipants.Add(p.PlayerName ?? "PLAYER");
            float recordedScale = Time.timeScale;
            if (float.IsNaN(recordedScale) || float.IsInfinity(recordedScale) || recordedScale < 0f) recordedScale = 1f;
            replayDelta.Clear();
            foreach (var record in replayDirtyRecords) record.Collect(replayDelta);
            var frame = new ReplayFrame
            {
                t = Time.unscaledTime - replayStarted, clock = Time.unscaledTime, timescale = recordedScale, players = players,
                poses = replayDelta.Poses.ToArray(), objects = replayDelta.Objects.ToArray(), lights = replayDelta.Lights.ToArray(), enemies = replayDelta.Enemies.ToArray(),
                visuals = replayPendingVisuals.ToArray(), events = TakeReplayEvents(), motion = replayPendingMotion.ToArray()
            };
            replayDelta.Clear();
            CaptureReplayLoops(frame); CaptureReplayLines(frame); CaptureReplayParticleStates(frame);
            var environment = new ReplayEnvironment { fog = RenderSettings.fog, fogColor = RenderSettings.fogColor, fogDensity = RenderSettings.fogDensity, ambient = RenderSettings.ambientLight };
            if (replayLastEnvironment == null || replayLastEnvironment.fog != environment.fog || replayLastEnvironment.fogColor != environment.fogColor ||
                replayLastEnvironment.fogDensity != environment.fogDensity || replayLastEnvironment.ambient != environment.ambient) replayLastEnvironment = environment;
            frame.environment = replayLastEnvironment;
            var povCamera = localPlayer != null && localPlayer.cc != null ? localPlayer.cc.cam : null;
            if (povCamera != null) replaySharedViews[network.LocalPlayerId] = new ReplayView { player = network.LocalPlayerId, position = povCamera.transform.position, rotation = povCamera.transform.rotation, fov = povCamera.fieldOfView, received = Time.unscaledTime, hud = CaptureReplayHudStats() };
            if (replaySharedViews.TryGetValue(network.LocalPlayerId, out var localView)) CaptureReplayNativeHudPose(localView);
            var views = new List<ReplayView>(replaySharedViews.Count);
            foreach (var view in replaySharedViews.Values) if (network.Players.ContainsKey(view.player) && Time.unscaledTime - view.received < 1f) views.Add(view);
            frame.views = views.ToArray();

            if (replayWriter.TryWrite(frame.t, frame, replayEncodeDelegate))
            {
                replayLastAcceptedTime = frame.t; replayQueuedFrames++;
                replayPendingEvents.Clear(); replayPendingStains.Clear(); replayPendingMotion.Clear(); replayPendingVisuals.Clear();
                foreach (var record in replayDirtyRecords) { record.Commit(); record.Dirty = false; }
                replayDirtyRecords.Clear();
            }
            else
            {
                // Nothing is lost: dirty records stay pending for the next sample.
                replayPools.Particles.Give(frame.particles);
                replayInfo.droppedFrames++;
                AddSystemChat("replay-overload", "Replay recorder is skipping samples to preserve gameplay performance.", "O replay esta pulando amostras para preservar o desempenho do jogo.", 30f);
            }
            if (frame.t - replayLastMetadata >= 2f)
            {
                replayLastMetadata = frame.t; replayInfo.duration = replayLastAcceptedTime; replayInfo.players = ToArray(replayParticipants); replayInfo.identities = CaptureReplayIdentities(); replayInfo.assets = CaptureReplayAssetManifest();
                QueueReplayMetadata();
            }
        }

        private static string[] ToArray(HashSet<string> values) { var result = new string[values.Count]; values.CopyTo(result); return result; }

        private void CaptureReplayLoops(ReplayFrame frame)
        {
            List<ReplayLoop> loops = null;
            for (int i = replayPlayingLoops.Count - 1; i >= 0; i--)
            {
                var record = replayPlayingLoops[i];
                if (record.Dead || record.A == null || !record.A.isActiveAndEnabled || !record.A.isPlaying)
                {
                    record.Playing = false;
                    int last = replayPlayingLoops.Count - 1; replayPlayingLoops[i] = replayPlayingLoops[last]; replayPlayingLoops.RemoveAt(last);
                    continue;
                }
                var source = record.A; var clip = source.clip;
                // A platform swaps its moving loop for the stop sound on the same
                // source: that one is already an event, and the loop may come back.
                if (!source.loop || clip == null) continue;
                if (!ReferenceEquals(clip, record.Clip)) { record.Clip = clip; record.ClipName = clip.name; }
                (loops ?? (loops = new List<ReplayLoop>())).Add(new ReplayLoop { path = record.Path, clip = record.ClipName, position = source.transform.position, time = source.time, volume = source.volume, pitch = source.GetPitch(), spatial = source.GetSpatialBlend() });
            }
            frame.loops = loops != null ? loops.ToArray() : Array.Empty<ReplayLoop>();
        }

        private void CaptureReplayLines(ReplayFrame frame)
        {
            List<ReplayLine> lines = null;
            int trailBudget = ReplayTrailPointBudget;
            for (int i = replayLineRecords.Count - 1; i >= 0; i--)
            {
                var record = replayLineRecords[i];
                if (ReferenceEquals(record.L, null))
                {
                    if (record.Trail == null) { int gone = replayLineRecords.Count - 1; replayLineRecords[i] = replayLineRecords[gone]; replayLineRecords.RemoveAt(gone); continue; }
                    var trailLine = CaptureReplayTrail(record, ref trailBudget);
                    if (trailLine != null) (lines ?? (lines = new List<ReplayLine>())).Add(trailLine);
                    continue;
                }
                if (record.L == null) { int last = replayLineRecords.Count - 1; replayLineRecords[i] = replayLineRecords[last]; replayLineRecords.RemoveAt(last); continue; }
                var line = record.L;
                if (!line.enabled || !record.G.activeInHierarchy) continue;
                var points = new Vector3[line.positionCount]; line.GetPositions(points);
                ReplayLineWidths(record, line, out float startWidth, out float endWidth);
                (lines ?? (lines = new List<ReplayLine>())).Add(new ReplayLine { path = record.Path, points = points, world = line.useWorldSpace, start = startWidth, end = endWidth, a = line.startColor, b = line.endColor });
            }
            CaptureReplayPortalRope(ref lines);
            frame.lines = lines != null ? lines.ToArray() : Array.Empty<ReplayLine>();
        }

        // Beams fade by shrinking widthMultiplier, which scales the width curve.
        // Reading the curve allocates, so it is read again only when it changes.
        private static void ReplayLineWidths(ReplayLineRecord record, LineRenderer line, out float start, out float end)
        {
            float a = line.startWidth, b = line.endWidth, scale = line.widthMultiplier;
            if (!record.WidthKnown || a != record.RawStart || b != record.RawEnd)
            {
                record.WidthKnown = true; record.RawStart = a; record.RawEnd = b;
                var curve = line.widthCurve; int keys = curve != null ? curve.length : 0;
                record.CurveStart = keys > 0 ? curve[0].value : a; record.CurveEnd = keys > 0 ? curve[keys - 1].value : b;
            }
            start = Mathf.Max(0f, record.CurveStart * scale); end = Mathf.Max(0f, record.CurveEnd * scale);
        }

        private Vector3[] replayTrailScratch = new Vector3[256];
        private ReplayLine CaptureReplayTrail(ReplayLineRecord record, ref int budget)
        {
            var trail = record.Trail;
            if (!trail.enabled || !record.G.activeInHierarchy || budget <= 1) return null;
            int count = trail.positionCount;
            if (count < 2) return null;
            if (replayTrailScratch.Length < count) replayTrailScratch = new Vector3[Math.Max(count, replayTrailScratch.Length * 2)];
            count = trail.GetPositions(replayTrailScratch);
            if (count < 2) return null;
            int keep = ReplayTrailKeep(count, budget);
            var points = new Vector3[keep];
            for (int n = 0; n < keep; n++) points[n] = replayTrailScratch[ReplayTrailSourceIndex(n, keep, count)];
            budget -= keep;
            // TrailRenderer vertices run from the oldest point (the tail) to the
            // newest (the head, at the object); its start width/colour belong
            // to the head, so they are written as the line's end.
            return new ReplayLine { path = record.Path, points = points, world = true, start = trail.endWidth, end = trail.startWidth, a = trail.endColor, b = trail.startColor };
        }

        // Long trails are subsampled to a bounded point count, keeping both ends.
        internal static int ReplayTrailKeep(int count, int budget) => Math.Max(0, Math.Min(Math.Min(count, ReplayTrailPointsPerTrail), budget));
        internal static int ReplayTrailSourceIndex(int n, int keep, int count) => keep >= count || keep < 2 ? n : (int)Math.Round(n * (count - 1) / (double)(keep - 1));

        // Blood, explosions and projectile trails are always recorded from the
        // spawned systems; ambient scene particles only with FULL FX capture.
        private void CaptureReplayParticleStates(ReplayFrame frame)
        {
            bool detailed = replayDetailedCapture != null && replayDetailedCapture.Value;
            int budget = detailed ? ReplayDetailedParticleBudget : ReplayBasicParticleBudget;
            if (replayCaptureParticleBuffer == null) replayCaptureParticleBuffer = new ParticleSystem.Particle[ReplayParticlesPerSystem];
            List<ReplayParticles> result = null;
            CaptureReplayParticleList(replaySpawnParticles, false, ref budget, ref result);
            if (detailed) CaptureReplayParticleList(replaySceneParticles, true, ref budget, ref result);
            frame.particles = result != null ? result.ToArray() : Array.Empty<ReplayParticles>();
        }

        private void CaptureReplayParticleList(List<ReplayParticleRecord> records, bool scene, ref int budget, ref List<ReplayParticles> result)
        {
            for (int index = records.Count - 1; index >= 0; index--)
            {
                var record = records[index]; var system = record.S;
                bool promoted = scene && record.Spawned;
                if (system == null || promoted)
                {
                    if (!promoted && replayParticleById.TryGetValue(record.Id, out var known) && ReferenceEquals(known, record)) replayParticleById.Remove(record.Id);
                    int last = records.Count - 1; records[index] = records[last]; records.RemoveAt(last); continue;
                }
                if (budget <= 0) continue;
                if (system.particleCount == 0) continue;
                int count = system.GetParticles(replayCaptureParticleBuffer);
                count = Math.Min(count, budget); if (count <= 0) continue;
                budget -= count;
                var main = system.main;
                var space = main.simulationSpace;
                var custom = space == ParticleSystemSimulationSpace.Custom ? main.customSimulationSpace : null;
                var captured = replayPools.Particles.Take();
                var particles = captured.particles;
                if (particles == null || particles.Length < count) captured.particles = particles = new ReplayParticle[Math.Min(ReplayParticlesPerSystem, Math.Max(count, 32))];
                for (int i = 0; i < count; i++)
                {
                    var p = replayCaptureParticleBuffer[i];
                    particles[i] = new ReplayParticle { p = custom != null ? custom.TransformPoint(p.position) : p.position, v = p.velocity, size = p.GetCurrentSize3D(system), color = p.GetCurrentColor(system),
                        rotation = p.rotation, life = p.remainingLifetime, start = p.startLifetime, seed = p.randomSeed };
                }
                var transform = record.T;
                captured.path = record.Path; captured.position = transform.position; captured.rotation = transform.rotation; captured.scale = transform.lossyScale;
                captured.space = space == ParticleSystemSimulationSpace.Custom ? (int)ParticleSystemSimulationSpace.World : (int)space;
                captured.mode = record.Mode; captured.material = record.Material; captured.mesh = record.Mesh; captured.used = count;
                (result ?? (result = new List<ReplayParticles>())).Add(captured);
            }
        }
    }
}
