using System;
using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        // ------------------------------------------------------------ recording

        // Additions wait in their own list: a massacre must not use up the event
        // budget of the sounds and shots recorded in the same sample.
        private const int ReplayStainsPerSample = 2048;
        private readonly List<ReplayEvent> replayPendingStains = new List<ReplayEvent>();
        private readonly Dictionary<int, string> replayStainParents = new Dictionary<int, string>();

        private bool RecordingReplayStains => replayWriter != null && !replayActive && !replayLoading;

        internal void RecordReplayStain(BloodstainParent parent, Vector3 position, Vector3 normal)
        {
            if (!RecordingReplayStains || parent == null || replayPendingStains.Count >= ReplayStainsPerSample) return;
            replayPendingStains.Add(ReplayStainEvent(parent, position, normal, Time.unscaledTime - replayStarted));
        }

        private ReplayEvent ReplayStainEvent(BloodstainParent parent, Vector3 position, Vector3 normal, float time)
        {
            int id = parent.GetInstanceID();
            if (!replayStainParents.TryGetValue(id, out var path)) replayStainParents[id] = path = ReplayRecordPath(parent.transform);
            // A room's gore zone never moves: world coordinates also work when
            // the zone is missing in the playback scene. Doors, platforms and
            // glass keep the stain in their own space.
            bool world = parent.TryGetComponent<GoreZone>(out _);
            if (!world) { position = parent.transform.InverseTransformPoint(position); normal = parent.transform.InverseTransformDirection(normal); }
            return new ReplayEvent { t = time, kind = "stain", clip = path, position = position, end = normal, trace = world };
        }

        // Blood spilt before the recording started: what is on the walls now and
        // what the last checkpoint saved. It is written a few hundred stains per
        // sample, dated before the first one, so the start never hitches.
        private const int ReplayStainSeedPerSample = 512;
        private const float ReplayStainSeedTime = -1f;
        private IEnumerator<ReplayEvent> replayStainSeed;

        private void SeedReplayStains()
        {
            replayStainSeed = null;
            if (!MonoSingleton<BloodsplatterManager>.TryGetInstance(out var manager) || manager == null || !manager.props.IsCreated || manager.parents == null) return;
            var live = CopyReplayStains(manager.props, manager.propIndex, manager.currentBloodCount);
            var saved = manager.checkpointProps.IsCreated ? CopyReplayStains(manager.checkpointProps, manager.checkpointPropIndex, manager.checkpointBloodCount) : Array.Empty<BloodsplatterManager.InstanceProperties>();
            if (live.Length == 0 && saved.Length == 0) return;
            replayStainSeed = ReplayStainSeed(live, (BloodstainParent[])manager.parents.Clone(), saved,
                (BloodstainParent[])(manager.checkpointParentsArray ?? manager.parents).Clone(), manager.usedComputeShadersAtStart);
        }

        // Newest stains in the order they were made (the buffer is circular).
        private static BloodsplatterManager.InstanceProperties[] CopyReplayStains(Unity.Collections.NativeArray<BloodsplatterManager.InstanceProperties> source, int next, int count)
        {
            count = Mathf.Min(count, source.Length, ReplayStainLimit);
            if (count <= 0) return Array.Empty<BloodsplatterManager.InstanceProperties>();
            var result = new BloodsplatterManager.InstanceProperties[count];
            int first = ((next - count) % source.Length + source.Length) % source.Length, head = Mathf.Min(count, source.Length - first);
            Unity.Collections.NativeArray<BloodsplatterManager.InstanceProperties>.Copy(source, first, result, 0, head);
            if (head < count) Unity.Collections.NativeArray<BloodsplatterManager.InstanceProperties>.Copy(source, 0, result, head, count - head);
            return result;
        }

        private IEnumerator<ReplayEvent> ReplayStainSeed(BloodsplatterManager.InstanceProperties[] live, BloodstainParent[] liveParents,
            BloodsplatterManager.InstanceProperties[] saved, BloodstainParent[] savedParents, bool local)
        {
            if (saved.Length > 0)
            {
                foreach (var stain in saved) { var item = ReplaySeedEvent(stain, savedParents, local); if (item != null) yield return item; }
                yield return new ReplayEvent { t = ReplayStainSeedTime, kind = "stain-save" };
                yield return new ReplayEvent { t = ReplayStainSeedTime, kind = "stain-clear" };
            }
            foreach (var stain in live) { var item = ReplaySeedEvent(stain, liveParents, local); if (item != null) yield return item; }
        }

        private ReplayEvent ReplaySeedEvent(BloodsplatterManager.InstanceProperties stain, BloodstainParent[] parents, bool local)
        {
            if (stain.parentIndex <= 0 || stain.parentIndex >= parents.Length) return null;
            var parent = parents[stain.parentIndex];
            // -1 after "clear blood"; another index when the slot was reused.
            if (parent == null || parent.parentIndex != stain.parentIndex) return null;
            // The game keeps the direction into the surface.
            var position = new Vector3(stain.pos.x, stain.pos.y, stain.pos.z); var normal = -new Vector3(stain.norm.x, stain.norm.y, stain.norm.z);
            if (normal.sqrMagnitude < 1e-6f) return null;
            if (local) { position = parent.transform.TransformPoint(position); normal = parent.transform.TransformDirection(normal); }
            return ReplayStainEvent(parent, position, normal, ReplayStainSeedTime);
        }

        // Gasoline is drawn like blood but each spot ends on its own (it burns
        // away), so every spot is its own "parent".
        private readonly List<KeyValuePair<GasolineStain, string>> replayGasoline = new List<KeyValuePair<GasolineStain, string>>();
        private int replayGasolineNext;

        internal void RecordReplayGasoline(GasolineStain stain) => RecordReplayGasoline(stain, Time.unscaledTime - replayStarted);
        private void RecordReplayGasoline(GasolineStain stain, float time)
        {
            if (!RecordingReplayStains || stain == null || replayPendingStains.Count >= ReplayStainsPerSample) return;
            var mesh = MonoSingleton<StainVoxelManager>.TryGetInstance(out var stains) && stains != null ? stains.gasStainMesh : null;
            float extent = mesh != null ? Mathf.Max(mesh.bounds.extents.x, mesh.bounds.extents.y) : .5f;
            // On something that moves the spot is stored in that surface's space.
            var surface = stain.IsStatic ? null : stain.Parent;
            string key = ReplayStainTimeline.TransientPrefix + replayGasolineNext++ + ":" + (surface != null ? ReplayRecordPath(surface) : "");
            replayGasoline.Add(new KeyValuePair<GasolineStain, string>(stain, key));
            Vector3 position = stain.transform.position, normal = -stain.transform.forward;
            if (surface != null) { position = surface.InverseTransformPoint(position); normal = surface.InverseTransformDirection(normal); }
            replayPendingStains.Add(new ReplayEvent { t = time, kind = "stain", clip = key, position = position, end = normal, trace = surface == null,
                volume = Mathf.Clamp(extent * Mathf.Abs(stain.transform.lossyScale.x), .2f, 8f) });
        }

        private void PollReplayGasoline()
        {
            for (int i = replayGasoline.Count - 1; i >= 0; i--)
            {
                if (replayGasoline[i].Key != null) continue;
                replayPendingStains.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = "stain-parent", clip = replayGasoline[i].Value });
                replayGasoline[i] = replayGasoline[replayGasoline.Count - 1]; replayGasoline.RemoveAt(replayGasoline.Count - 1);
            }
        }

        private void StartReplayStainCapture()
        {
            try
            {
                SeedReplayStains();
                foreach (var stain in FindObjectsOfType<GasolineStain>()) if (stain.Parent != null) RecordReplayGasoline(stain, ReplayStainSeedTime);
            }
            catch (Exception error) { replayStainSeed = null; Logger.LogWarning("Replay: existing blood was not recorded: " + error.Message); }
        }

        internal void RecordReplayStainParentCleared(BloodstainParent parent)
        {
            if (!RecordingReplayStains || ReferenceEquals(parent, null)) return;
            int id = parent.GetInstanceID();
            if (!replayStainParents.TryGetValue(id, out var path)) return;
            replayStainParents.Remove(id);
            replayPendingStains.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = "stain-parent", clip = path });
        }

        internal void RecordReplayStainState(string kind)
        {
            if (!RecordingReplayStains) return;
            replayPendingStains.Add(new ReplayEvent { t = Time.unscaledTime - replayStarted, kind = kind });
        }

        private ReplayEvent[] TakeReplayEvents()
        {
            PollReplayGasoline();
            while (replayStainSeed != null && replayPendingStains.Count < ReplayStainSeedPerSample)
            { if (replayStainSeed.MoveNext()) replayPendingStains.Add(replayStainSeed.Current); else replayStainSeed = null; }
            if (replayPendingStains.Count == 0) return replayPendingEvents.ToArray();
            var result = new ReplayEvent[replayPendingEvents.Count + replayPendingStains.Count];
            replayPendingEvents.CopyTo(result, 0); replayPendingStains.CopyTo(result, replayPendingEvents.Count);
            return result;
        }

        private void ResetReplayStainCapture() { replayPendingStains.Clear(); replayStainParents.Clear(); replayGasoline.Clear(); replayGasolineNext = 0; replayStainSeed = null; }

        private static bool TryReplayStainOp(string kind, out ReplayStainOp op)
        {
            op = ReplayStainOp.Add;
            if (kind == null || !kind.StartsWith("stain", StringComparison.Ordinal)) return false;
            switch (kind)
            {
                case "stain": return true;
                case "stain-save": op = ReplayStainOp.Save; return true;
                case "stain-load": op = ReplayStainOp.Load; return true;
                case "stain-clear": op = ReplayStainOp.Clear; return true;
                case "stain-parent": op = ReplayStainOp.ClearParent; return true;
                default: return false;
            }
        }

        // ------------------------------------------------------------- playback

        // The game composites its stain buffer inside its own render targets,
        // which the replay viewport does not use. The same quads (size, spin
        // and splatter shapes of GenerateBloodMeshJob) are drawn as meshes.
        private const int ReplayStainLimit = 24000, ReplayStainsPerChunk = 256, ReplayStainShapes = 5;
        private const float ReplayStainHalfSize = 1.28f, ReplayStainLift = .015f;
        private const double ReplayStainBuildMs = 2.5;

        private sealed class ReplayStainChunk
        {
            internal string Parent; internal GameObject Object; internal Mesh Mesh; internal int Count; internal bool Dirty;
            internal readonly List<Vector3> Vertices = new List<Vector3>(); internal readonly List<Vector2> Uv = new List<Vector2>(); internal readonly List<int> Triangles = new List<int>();
        }
        private ReplayStainTimeline replayStainTimeline; private List<ReplayEvent> replayStainSources;
        private readonly List<ReplayStainChunk> replayStainChunks = new List<ReplayStainChunk>();
        private readonly Dictionary<string, ReplayStainChunk> replayStainOpenChunks = new Dictionary<string, ReplayStainChunk>(StringComparer.Ordinal);
        private readonly Queue<int> replayStainQueue = new Queue<int>();
        private readonly List<int> replayStainAdded = new List<int>(); private readonly List<string> replayStainCleared = new List<string>();
        private Material replayStainMaterial, replayGasolineMaterial; private Texture2D replayStainTexture, replayGasolineTexture; private int replayStainDrawn; private bool replayStainsReady;

        private void PrepareReplayStains()
        {
            ClearReplayStains();
            replayStainTimeline = replayFrames?.Stains; replayStainSources = replayFrames?.StainSources;
            if (replayStainTimeline == null || replayStainTimeline.Count == 0) return;
            replayStainTimeline.Rewind();
            try { replayStainsReady = BuildReplayStainMaterial(); }
            catch (Exception error) { Logger.LogWarning("Replay blood stains disabled: " + error.Message); replayStainsReady = false; }
        }

        private bool BuildReplayStainMaterial()
        {
            if (!MonoSingleton<BloodsplatterManager>.TryGetInstance(out var manager) || manager == null || manager.stainMat == null) return false;
            var atlas = manager.stainMat.HasProperty("_SplatterAtlas") ? manager.stainMat.GetTexture("_SplatterAtlas") : null;
            var shader = Shader.Find("Sprites/Default");
            if (atlas == null || shader == null) return false;
            var tint = manager.stainMat.HasProperty("_Color") ? manager.stainMat.GetColor("_Color") : new Color(.82f, 0f, 0f);
            // The atlas stores shape data, not colour (green = thick centre,
            // alpha = coverage), and is not CPU-readable: read it back once.
            var target = RenderTexture.GetTemporary(atlas.width, atlas.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active; var shapes = new Texture2D(atlas.width, atlas.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(atlas, target); RenderTexture.active = target;
                shapes.ReadPixels(new Rect(0, 0, atlas.width, atlas.height), 0, 0, false);
                var pixels = shapes.GetPixels32();
                (replayStainTexture, replayStainMaterial) = BuildReplayStainLook(pixels, atlas.width, atlas.height, shader, tint, 1f);
                // The slick look of spilt gasoline: near black, letting the floor through.
                (replayGasolineTexture, replayGasolineMaterial) = BuildReplayStainLook(pixels, atlas.width, atlas.height, shader, new Color(.09f, .075f, .1f), .8f);
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(target); Destroy(shapes); }
            return true;
        }

        private static (Texture2D, Material) BuildReplayStainLook(Color32[] shapes, int width, int height, Shader shader, Color tint, float opacity)
        {
            var pixels = new Color32[shapes.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                float shade = Mathf.Lerp(.55f, .9f, shapes[i].g / 255f);
                pixels[i] = new Color(tint.r * shade, tint.g * shade, tint.b * shade, shapes[i].a / 255f * opacity);
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "Bloodlink replay stains", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels); texture.Apply(false, true);
            // Below the default transparent queue: particles and glass draw over it.
            return (texture, new Material(shader) { name = "Bloodlink replay stains", mainTexture = texture, renderQueue = 2990 });
        }

        private void UpdateReplayStains()
        {
            if (!replayStainsReady) return;
            if (!replayStainTimeline.Advance(replayClock, replayStainAdded, replayStainCleared)) RedrawReplayStains();
            else
            {
                foreach (var parent in replayStainCleared) RemoveReplayStainParent(parent);
                foreach (var index in replayStainAdded) replayStainQueue.Enqueue(index);
                if (replayStainDrawn + replayStainQueue.Count > ReplayStainLimit + ReplayStainLimit / 4) RedrawReplayStains();
            }
            if (replayStainQueue.Count > 0)
            {
                var budget = FrameWorkBudget.Start(ReplayStainBuildMs, 8); int done = 0;
                while (replayStainQueue.Count > 0 && budget.Allows(done)) { DrawReplayStain(replayStainQueue.Dequeue()); done++; }
            }
            foreach (var chunk in replayStainChunks)
            {
                if (!chunk.Dirty || chunk.Mesh == null) continue;
                chunk.Dirty = false;
                chunk.Mesh.SetVertices(chunk.Vertices); chunk.Mesh.SetUVs(0, chunk.Uv); chunk.Mesh.SetTriangles(chunk.Triangles, 0, true);
            }
        }

        private void RedrawReplayStains()
        {
            DestroyReplayStainChunks(); replayStainQueue.Clear();
            replayStainTimeline.CopyLive(replayStainAdded, ReplayStainLimit);
            foreach (var index in replayStainAdded) replayStainQueue.Enqueue(index);
            replayStainAdded.Clear();
        }

        private void DrawReplayStain(int index)
        {
            var stain = replayStainSources[index]; string path = stain.clip ?? "";
            bool gasoline = ReplayStainTimeline.IsTransient(path);
            if (gasoline) path = ReplayStainTimeline.TransientSurface(path);
            replayTargets.TryGetValue(path, out var parent);
            if (parent == null && !stain.trace) return;
            Vector3 center = stain.position, normal = stain.end;
            if (!stain.trace) { center = parent.TransformPoint(center); normal = parent.TransformDirection(normal); }
            if (normal.sqrMagnitude < 1e-6f || float.IsNaN(center.sqrMagnitude)) return;
            normal.Normalize();
            // Gasoline spots share their meshes; each one is blanked on its own.
            var chunk = OpenReplayStainChunk(gasoline ? ReplayStainTimeline.TransientPrefix + path : path, parent);
            if (gasoline) replayGasolineSpots[stain.clip] = new KeyValuePair<ReplayStainChunk, int>(chunk, chunk.Vertices.Count);
            var rotation = Quaternion.LookRotation(normal, Mathf.Abs(normal.y) > .99f ? Vector3.forward : Vector3.up) * Quaternion.Euler(0f, 0f, index * 137.5f % 360f);
            float half = stain.volume > 0f ? stain.volume : ReplayStainHalfSize;
            Vector3 right = rotation * Vector3.right * half, up = rotation * Vector3.up * half;
            // Quads drawn at the same depth would flicker against each other.
            center += normal * (ReplayStainLift + index % 16 * .0006f);
            int first = chunk.Vertices.Count; float shape = index % ReplayStainShapes;
            for (int corner = 0; corner < 4; corner++)
            {
                float x = corner == 0 || corner == 3 ? -1f : 1f, y = corner < 2 ? 1f : -1f;
                var reach = right * x + up * y;
                // The game clips stains to the surface. Pull a corner that hangs
                // over an edge back until something is behind it.
                float keep = ReplayStainReach(center, normal, reach);
                var world = center + reach * keep;
                chunk.Vertices.Add(parent != null ? parent.InverseTransformPoint(world) : world);
                chunk.Uv.Add(new Vector2((shape + .5f + x * keep * .5f) / ReplayStainShapes, .5f + y * keep * .5f));
            }
            chunk.Triangles.Add(first); chunk.Triangles.Add(first + 1); chunk.Triangles.Add(first + 2);
            chunk.Triangles.Add(first); chunk.Triangles.Add(first + 2); chunk.Triangles.Add(first + 3);
            chunk.Count++; chunk.Dirty = true; replayStainDrawn++;
            if (chunk.Count >= ReplayStainsPerChunk) replayStainOpenChunks.Remove(chunk.Parent);
        }

        private static float ReplayStainReach(Vector3 center, Vector3 normal, Vector3 reach)
        {
            int mask = LayerMaskDefaults.Get(LMD.Environment);
            for (float keep = 1f; keep > .3f; keep -= .25f)
                if (Physics.Raycast(center + reach * keep + normal * .25f, -normal, .5f, mask, QueryTriggerInteraction.Ignore)) return keep;
            return .3f;
        }

        private ReplayStainChunk OpenReplayStainChunk(string path, Transform parent)
        {
            if (replayStainOpenChunks.TryGetValue(path, out var open) && open.Object != null) return open;
            var chunk = new ReplayStainChunk { Parent = path, Object = new GameObject("Bloodlink replay stains"), Mesh = new Mesh { name = "Bloodlink replay stains" } };
            chunk.Mesh.MarkDynamic();
            if (parent != null) chunk.Object.transform.SetParent(parent, false);
            chunk.Object.AddComponent<MeshFilter>().sharedMesh = chunk.Mesh;
            var renderer = chunk.Object.AddComponent<MeshRenderer>(); renderer.sharedMaterial = ReplayStainTimeline.IsTransient(path) ? replayGasolineMaterial : replayStainMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            replayStainChunks.Add(chunk); replayStainOpenChunks[path] = chunk; return chunk;
        }

        private readonly Dictionary<string, KeyValuePair<ReplayStainChunk, int>> replayGasolineSpots = new Dictionary<string, KeyValuePair<ReplayStainChunk, int>>(StringComparer.Ordinal);
        private void RemoveReplayStainParent(string path)
        {
            if (ReplayStainTimeline.IsTransient(path))
            {
                if (replayGasolineSpots.TryGetValue(path, out var spot))
                {
                    replayGasolineSpots.Remove(path);
                    for (int corner = 1; corner < 4; corner++) spot.Key.Vertices[spot.Value + corner] = spot.Key.Vertices[spot.Value];
                    spot.Key.Dirty = true;
                }
                else if (replayStainQueue.Count > 0) RedrawReplayStains();
                return;
            }
            for (int i = replayStainChunks.Count - 1; i >= 0; i--)
            {
                if (replayStainChunks[i].Parent != path) continue;
                replayStainDrawn -= replayStainChunks[i].Count; DestroyReplayStainChunk(replayStainChunks[i]); replayStainChunks.RemoveAt(i);
            }
            replayStainOpenChunks.Remove(path);
            // Still waiting to be drawn from a seek: rebuild from the live set.
            if (replayStainQueue.Count > 0) RedrawReplayStains();
        }

        private static void DestroyReplayStainChunk(ReplayStainChunk chunk)
        { if (chunk.Object != null) Destroy(chunk.Object); if (chunk.Mesh != null) Destroy(chunk.Mesh); }

        private void DestroyReplayStainChunks()
        {
            foreach (var chunk in replayStainChunks) DestroyReplayStainChunk(chunk);
            replayStainChunks.Clear(); replayStainOpenChunks.Clear(); replayGasolineSpots.Clear(); replayStainDrawn = 0;
        }

        private void ClearReplayStains()
        {
            DestroyReplayStainChunks(); replayStainQueue.Clear(); replayStainAdded.Clear(); replayStainCleared.Clear();
            if (replayStainMaterial != null) Destroy(replayStainMaterial); if (replayStainTexture != null) Destroy(replayStainTexture);
            if (replayGasolineMaterial != null) Destroy(replayGasolineMaterial); if (replayGasolineTexture != null) Destroy(replayGasolineTexture);
            replayStainMaterial = replayGasolineMaterial = null; replayStainTexture = replayGasolineTexture = null; replayStainTimeline = null; replayStainSources = null; replayStainsReady = false;
        }
    }
}
