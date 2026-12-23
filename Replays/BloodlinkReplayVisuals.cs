using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Networking;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        [Serializable]
        private sealed class ReplayVisual
        {
            // kind: 1 mesh, 2 skinned mesh, 3 line, 4 sprite (meshName = sprite),
            // 5 trail (drawn from recorded points). color: sprite/trail tint (format 12).
            public string path, meshName, meshFile, root; public int kind, meshVertices, meshSubmeshes; public string[] materials, bones; public Color color = Color.white;
        }
        [Serializable]
        private sealed class ReplayMesh
        {
            public Vector3[] vertices, normals; public Vector2[] uv; public Vector4[] tangents; public Color[] colors;
            public ReplayTriangles[] submeshes; public BoneWeight[] weights; public Matrix4x4[] bindposes;
        }
        [Serializable] private sealed class ReplayTriangles { public int[] indices; }
        [Serializable]
        private struct ReplayParticle
        {
            public Vector3 p, v, size; public Color color; public float rotation, life, start; public uint seed;
        }
        [Serializable]
        private sealed class ReplayParticles
        {
            public string path; public Vector3 position, scale; public Quaternion rotation; public int space, mode;
            public string material, mesh; public ReplayParticle[] particles;
            // Recording reuses the array: only the first `used` entries count.
            internal int used;
            // Playback keeps this instead of the array (PackReplayParticles).
            internal byte[] packed;
        }
        [Serializable] private sealed class ReplayLine { public string path; public Vector3[] points; public bool world; public float start, end; public Color a, b; }
        private readonly Dictionary<int, ReplayVisual> replayVisualDefinitions = new Dictionary<int, ReplayVisual>();
        private readonly Dictionary<int, string> replaySavedMeshes = new Dictionary<int, string>();
        private readonly Dictionary<string, Mesh> replayMeshResources = new Dictionary<string, Mesh>();
        private readonly Dictionary<string, Material> replayMaterialResources = new Dictionary<string, Material>();
        private readonly Dictionary<string, Sprite> replaySpriteResources = new Dictionary<string, Sprite>();

        // renderer.material copies are named "<asset> (Instance)" (explosion
        // spheres, chainsaw blades) and do not exist in the playback session;
        // the asset they were copied from usually does.
        internal static string ReplayMaterialAssetName(string name)
        {
            const string suffix = " (Instance)";
            if (name == null) return "";
            while (name.EndsWith(suffix, StringComparison.Ordinal)) name = name.Substring(0, name.Length - suffix.Length);
            return name;
        }
        private Material ReplayMaterial(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (replayMaterialResources.TryGetValue(name, out var exact)) return exact;
            replayMaterialResources.TryGetValue(ReplayMaterialAssetName(name), out var asset);
            return asset;
        }
        private readonly Dictionary<string, Mesh> replayLoadedMeshes = new Dictionary<string, Mesh>();
        private readonly Dictionary<string, ParticleSystem> replayParticleSystems = new Dictionary<string, ParticleSystem>();
        private readonly List<GameObject> replayProxyObjects = new List<GameObject>();
        // Every object built for the recording, also those under scene objects:
        // a seek hides the ones that do not exist yet at the target time.
        private readonly Dictionary<GameObject, string> replayProxyPaths = new Dictionary<GameObject, string>();
        private string replayAssetDirectory, replayPlaybackDirectory;
        private readonly HashSet<string> replayActiveParticlePaths = new HashSet<string>(StringComparer.Ordinal);
        private int replayParticleInterpolationIndex = -1, replayParticleDrawnIndex = -1;
        private float replayParticleDrawnBlend = -1f;
        private ParticleSystem.Particle[] replayParticleBuffer = new ParticleSystem.Particle[8192];
        private float nextReplayMeshQueueWarningAt;
        private int suppressedReplayMeshQueueWarnings;
        private void WarnReplayMeshQueueFull()
        {
            if (Time.unscaledTime < nextReplayMeshQueueWarningAt) { suppressedReplayMeshQueueWarnings++; return; }
            Logger.LogWarning("Replay mesh queue is full; using native mesh resources" +
                (suppressedReplayMeshQueueWarnings > 0 ? " (" + suppressedReplayMeshQueueWarnings + " meshes since the last warning)." : "."));
            suppressedReplayMeshQueueWarnings = 0; nextReplayMeshQueueWarningAt = Time.unscaledTime + 30f;
        }
        // Returns "" when playback should use the native resource by name, null
        // when the copy is deferred to a later frame, or the queued file name.
        private string SaveReplayMesh(Mesh mesh)
        {
            if (mesh == null) return ""; int id = mesh.GetInstanceID();
            if (replaySavedMeshes.TryGetValue(id, out var file)) return file;
            // Asset meshes (positive instance ids) exist in the playback scene and
            // are resolved by name/vertex count; only runtime-generated meshes
            // need a copy, and only with FULL FX capture.
            if (replayDetailedCapture == null || !replayDetailedCapture.Value || id > 0 || !mesh.isReadable || mesh.vertexCount > 65535)
            { replaySavedMeshes[id] = ""; return ""; }
            // Copying vertices/normals/uv allocates managed arrays per mesh. When
            // the disk queue is saturated that work was discarded, which caused
            // allocation stutter in large scenes and one log line per mesh.
            if (replayWriter == null || replayWriter.MeshQueueFull) { replaySavedMeshes[id] = ""; WarnReplayMeshQueueFull(); return ""; }
            if (replayMeshCopyFrame == Time.frameCount) return null;
            replayMeshCopyFrame = Time.frameCount;
            file = replaySavedMeshes.Count.ToString() + ".json";
            try
            {
                var submeshes = new ReplayTriangles[mesh.subMeshCount];
                for (int i = 0; i < submeshes.Length; i++) submeshes[i] = new ReplayTriangles { indices = mesh.GetTriangles(i) };
                var data = new ReplayMesh { vertices = mesh.vertices, normals = mesh.normals, uv = mesh.uv, tangents = mesh.tangents, colors = mesh.colors, weights = mesh.boneWeights, bindposes = mesh.bindposes, submeshes = submeshes };
                long estimate = (long)data.vertices.Length * 12 + (long)data.normals.Length * 12 + (long)data.uv.Length * 8 +
                    (long)data.tangents.Length * 16 + (long)data.colors.Length * 16 + (long)data.weights.Length * 32 + (long)data.bindposes.Length * 64;
                foreach (var submesh in data.submeshes) estimate += (long)submesh.indices.Length * 4;
                if (replayWriter.TryWriteMesh(file, data, value => ULTRAKILL.Bloodlink.Replays.ReplayJson.ToJson(value), estimate)) { replaySavedMeshes[id] = file; return file; }
                WarnReplayMeshQueueFull();
            }
            catch (Exception e) { Logger.LogWarning("Replay mesh uses game resource: " + mesh.name + " / " + e.Message); }
            replaySavedMeshes[id] = ""; return "";
        }
        private ReplayVisual DescribeReplayVisual(Renderer renderer)
        {
            if (replayVisualDefinitions.TryGetValue(renderer.GetInstanceID(), out var descriptor)) return descriptor;
            Mesh mesh = null; int kind = 0; string spriteName = null; Color color = Color.white;
            if (renderer is SkinnedMeshRenderer skinned) { kind = 2; mesh = skinned.sharedMesh; }
            else if (renderer is LineRenderer) kind = 3;
            else if (renderer is MeshRenderer) { kind = 1; var filter = renderer.GetComponent<MeshFilter>(); mesh = filter != null ? filter.sharedMesh : null; }
            // Muzzle flashes, enemy projectile cores, fire/glow sprites and the
            // trails of nails, coins and projectiles were never described, so
            // their spawned objects had poses but nothing to draw.
            else if (renderer is SpriteRenderer sprite) { kind = 4; spriteName = sprite.sprite != null ? sprite.sprite.name : ""; color = sprite.color; }
            else if (renderer is TrailRenderer trail) { kind = 5; color = trail.startColor; }
            var meshFile = SaveReplayMesh(mesh);
            if (meshFile == null) return null;
            var materials = renderer.sharedMaterials; var names = new string[materials.Length];
            for (int i = 0; i < materials.Length; i++) names[i] = materials[i] != null ? materials[i].name : "";
            descriptor = new ReplayVisual { path = ReplayRecordPath(renderer.transform), materials = names, kind = kind, meshFile = meshFile, color = color };
            if (renderer is SkinnedMeshRenderer skin)
            {
                var bones = skin.bones; descriptor.bones = new string[bones.Length];
                for (int i = 0; i < bones.Length; i++) descriptor.bones[i] = bones[i] != null ? ReplayRecordPath(bones[i]) : "";
                descriptor.root = skin.rootBone != null ? ReplayRecordPath(skin.rootBone) : "";
            }
            descriptor.meshVertices = mesh != null ? mesh.vertexCount : 0; descriptor.meshSubmeshes = mesh != null ? mesh.subMeshCount : 0;
            descriptor.meshName = mesh != null ? mesh.name : spriteName ?? "";
            replayVisualDefinitions[renderer.GetInstanceID()] = descriptor; return descriptor;
        }
        private void PrepareReplayVisualResources(string directory)
        {
            replayAssetDirectory = Path.Combine(directory, "meshes"); replayMeshResources.Clear(); replayMaterialResources.Clear(); replayParticleSystems.Clear(); replaySpriteResources.Clear();
            foreach (var sprite in Resources.FindObjectsOfTypeAll<Sprite>()) if (sprite != null && !replaySpriteResources.ContainsKey(sprite.name)) replaySpriteResources[sprite.name] = sprite;
            foreach (var mesh in Resources.FindObjectsOfTypeAll<Mesh>()) if (mesh != null)
            { if (!replayMeshResources.ContainsKey(mesh.name)) replayMeshResources[mesh.name] = mesh; replayMeshResources[ReplayMeshResourceKey(mesh.name, mesh.vertexCount, mesh.subMeshCount)] = mesh; }
            foreach (var material in Resources.FindObjectsOfTypeAll<Material>()) if (material != null && !replayMaterialResources.ContainsKey(material.name)) replayMaterialResources[material.name] = material;
            // Built here, behind the loading screen: the first explosion, beam or
            // trail of the recording used to pay for these scans mid-playback.
            ReplayParticleTemplate("-", 0); ReplayLineTemplate("-"); ReplayTrailTemplate("-");
        }
        private Transform EnsureReplayTransform(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (replayTargets.TryGetValue(path, out var target) && target != null) return target;
            int slash = path.LastIndexOf('/'); string segment = slash >= 0 ? path.Substring(slash + 1) : path;
            if (!StableHierarchyPath.TryDecodeSegment(segment, out var name, out var ordinal)) return null;
            var parent = slash >= 0 ? EnsureReplayTransform(path.Substring(0, slash)) : null;
            var go = new GameObject(name); go.SetActive(false); go.transform.SetParent(parent, false); replayTargets[path] = go.transform;
            if (parent == null) replayProxyObjects.Add(go);
            replayProxyPaths[go] = path;
            replayTargetsGeneration++;
            return go.transform;
        }
        private static string ReplayMeshResourceKey(string name, int vertices, int submeshes) => (name ?? "") + "#" + vertices + "#" + submeshes;
        private Mesh LoadReplayMesh(ReplayVisual descriptor)
        {
            if (!string.IsNullOrEmpty(descriptor.meshFile))
            {
                if (replayLoadedMeshes.TryGetValue(descriptor.meshFile, out var loaded)) return loaded;
                if (Path.GetFileName(descriptor.meshFile) != descriptor.meshFile) return null;
                var path = Path.Combine(replayAssetDirectory, descriptor.meshFile);
                if (File.Exists(path))
                {
                    var data = ULTRAKILL.Bloodlink.Replays.ReplayJson.FromJson<ReplayMesh>(File.ReadAllText(path)); if (data.vertices == null || data.vertices.Length > 1000000) throw new InvalidDataException("Invalid replay mesh size.");
                    var mesh = new Mesh { name = "Replay " + descriptor.meshName, indexFormat = data.vertices.Length > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                    mesh.vertices = data.vertices; if (data.normals?.Length == data.vertices.Length) mesh.normals = data.normals; if (data.uv?.Length == data.vertices.Length) mesh.uv = data.uv;
                    if (data.tangents?.Length == data.vertices.Length) mesh.tangents = data.tangents; if (data.colors?.Length == data.vertices.Length) mesh.colors = data.colors;
                    if (data.weights?.Length == data.vertices.Length) mesh.boneWeights = data.weights; if (data.bindposes != null) mesh.bindposes = data.bindposes;
                    mesh.subMeshCount = data.submeshes?.Length ?? 0; for (int i = 0; i < mesh.subMeshCount; i++) mesh.SetTriangles(data.submeshes[i].indices, i); mesh.RecalculateBounds(); replayLoadedMeshes[descriptor.meshFile] = mesh; return mesh;
                }
            }
            var name = descriptor.meshName ?? "";
            if (descriptor.meshVertices <= 0) { replayMeshResources.TryGetValue(name, out var resource); return resource; }
            if (replayMeshResources.TryGetValue(ReplayMeshResourceKey(name, descriptor.meshVertices, descriptor.meshSubmeshes), out var exact)) return exact;
            // renderer.mesh copies are named "<asset> Instance" and do not exist
            // in another session; the asset they were copied from usually does.
            const string instanceSuffix = " Instance";
            while (name.EndsWith(instanceSuffix, StringComparison.Ordinal))
            {
                name = name.Substring(0, name.Length - instanceSuffix.Length);
                if (replayMeshResources.TryGetValue(ReplayMeshResourceKey(name, descriptor.meshVertices, descriptor.meshSubmeshes), out exact)) return exact;
            }
            return null;
        }
        private void EnsureReplayVisualList(ReplayVisual[] visuals)
        {
            if (visuals == null) return;
            foreach (var descriptor in visuals)
            {
                if (descriptor == null || descriptor.kind <= 0) continue;
                var target = EnsureReplayTransform(descriptor.path); if (target == null) continue;
                if (target.TryGetComponent<Renderer>(out var present)) { ApplyReplayLook(descriptor, present); continue; }
                Renderer renderer;
                if (descriptor.kind == 2)
                {
                    var mesh = LoadReplayMesh(descriptor); if (mesh == null) continue; var skin = target.gameObject.AddComponent<SkinnedMeshRenderer>(); skin.sharedMesh = mesh;
                    var bones = descriptor.bones ?? Array.Empty<string>(); var boneTargets = new Transform[bones.Length];
                    for (int i = 0; i < bones.Length; i++) boneTargets[i] = EnsureReplayTransform(bones[i]);
                    skin.bones = boneTargets; skin.rootBone = EnsureReplayTransform(descriptor.root); skin.updateWhenOffscreen = true; renderer = skin;
                }
                else if (descriptor.kind == 3)
                {
                    var line = target.gameObject.AddComponent<LineRenderer>(); renderer = line;
                    // Chain/beam look (tiling, caps, alignment) from the native
                    // line that uses the same material; points come from the file.
                    var template = ReplayLineTemplate(descriptor.materials != null && descriptor.materials.Length > 0 ? descriptor.materials[0] : null);
                    if (template != null)
                    {
                        line.textureMode = template.textureMode; line.alignment = template.alignment; line.numCapVertices = template.numCapVertices;
                        line.numCornerVertices = template.numCornerVertices; line.shadowCastingMode = template.shadowCastingMode; line.receiveShadows = template.receiveShadows;
                        line.generateLightingData = template.generateLightingData; line.textureScale = template.textureScale; target.gameObject.layer = template.gameObject.layer;
                    }
                }
                else if (descriptor.kind == 4)
                {
                    var sprite = target.gameObject.AddComponent<SpriteRenderer>(); renderer = sprite;
                    if (!string.IsNullOrEmpty(descriptor.meshName) && replaySpriteResources.TryGetValue(descriptor.meshName, out var asset)) sprite.sprite = asset;
                    sprite.color = descriptor.color;
                }
                else if (descriptor.kind == 5)
                {
                    // Trail: a world-space line fed with the recorded points.
                    var line = target.gameObject.AddComponent<LineRenderer>(); renderer = line;
                    line.useWorldSpace = true; line.positionCount = 0; replayTrailProxies.Add(line);
                    var template = ReplayTrailTemplate(descriptor.materials != null && descriptor.materials.Length > 0 ? descriptor.materials[0] : null);
                    if (template != null)
                    {
                        line.textureMode = template.textureMode; line.alignment = template.alignment; line.numCapVertices = template.numCapVertices;
                        line.numCornerVertices = template.numCornerVertices; line.shadowCastingMode = template.shadowCastingMode; line.receiveShadows = template.receiveShadows;
                        line.generateLightingData = template.generateLightingData; line.textureScale = template.textureScale; target.gameObject.layer = template.gameObject.layer;
                    }
                }
                else if (descriptor.kind == 1) { var mesh = LoadReplayMesh(descriptor); if (mesh == null) continue; target.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh; renderer = target.gameObject.AddComponent<MeshRenderer>(); }
                else continue;
                var names = descriptor.materials ?? Array.Empty<string>(); var materials = new Material[names.Length];
                for (int i = 0; i < names.Length; i++) materials[i] = ReplayMaterial(names[i]);
                if (descriptor.kind == 4 && materials.Length > 0 && materials[0] == null) { } // keep the sprite default material
                else renderer.sharedMaterials = materials;
                // A binding cached before this renderer existed must pick it up.
                if (replayBindings.TryGetValue(descriptor.path, out var binding)) { binding.Found = false; binding.Target = null; }
                replayTargetsGeneration++;
                replayAppliedLooks[descriptor.path] = descriptor;
            }
        }

        // A second description of the same renderer carries a new look (enrage,
        // sand, a flash). Seeks list every renderer of the level, so the last
        // applied description is remembered and equal ones cost one lookup.
        private static bool WearsReplayMesh(Mesh mesh, ReplayVisual descriptor) =>
            descriptor.meshVertices <= 0 || mesh != null && mesh.vertexCount == descriptor.meshVertices && mesh.subMeshCount == descriptor.meshSubmeshes &&
            string.Equals(ReplayMeshAssetName(mesh.name), ReplayMeshAssetName(descriptor.meshName), StringComparison.Ordinal);
        internal static string ReplayMeshAssetName(string name)
        {
            name = name ?? "";
            if (name.StartsWith("Replay ", StringComparison.Ordinal)) name = name.Substring(7);
            while (name.EndsWith(" Instance", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 9);
            return name;
        }
        private readonly Dictionary<string, ReplayVisual> replayAppliedLooks = new Dictionary<string, ReplayVisual>(StringComparer.Ordinal);
        private void ApplyReplayLook(ReplayVisual descriptor, Renderer renderer)
        {
            if (replayAppliedLooks.TryGetValue(descriptor.path, out var applied) && ReferenceEquals(applied, descriptor)) return;
            replayAppliedLooks[descriptor.path] = descriptor;
            if (renderer is SpriteRenderer sprite && descriptor.kind == 4)
            {
                sprite.color = descriptor.color;
                if (!string.IsNullOrEmpty(descriptor.meshName) && (sprite.sprite == null || sprite.sprite.name != descriptor.meshName) &&
                    replaySpriteResources.TryGetValue(descriptor.meshName, out var asset)) sprite.sprite = asset;
            }
            // Generated meshes may share name and size: their files tell them apart.
            if (descriptor.kind == 2 && renderer is SkinnedMeshRenderer skin && (applied != null && (applied.meshFile ?? "") != (descriptor.meshFile ?? "") || !WearsReplayMesh(skin.sharedMesh, descriptor)))
            { var mesh = LoadReplayMesh(descriptor); if (mesh != null && skin.sharedMesh != mesh) skin.sharedMesh = mesh; }
            if (renderer is ParticleSystemRenderer || descriptor.materials == null) return;
            var current = renderer.sharedMaterials; bool changed = current.Length != descriptor.materials.Length;
            var next = new Material[descriptor.materials.Length];
            for (int i = 0; i < next.Length; i++)
            {
                var existing = i < current.Length ? current[i] : null; next[i] = existing;
                if (existing != null && string.Equals(ReplayMaterialAssetName(existing.name), ReplayMaterialAssetName(descriptor.materials[i]), StringComparison.Ordinal)) continue;
                var wanted = ReplayMaterial(descriptor.materials[i]);
                // Unknown in this session: what is on screen beats a pink object.
                if (wanted == null) { if (existing == null && !string.IsNullOrEmpty(descriptor.materials[i])) return; continue; }
                next[i] = wanted; changed = true;
            }
            if (changed) renderer.sharedMaterials = next;
        }
        // Trail proxies draw only the points of the current sample: a pooled
        // projectile reused later must not show its previous trail.
        private readonly HashSet<LineRenderer> replayTrailProxies = new HashSet<LineRenderer>();
        // Lines only change at sample boundaries.
        private void ApplyReplayLines(ReplayFrame frame)
        {
            foreach (var trail in replayTrailProxies) if (trail != null && trail.positionCount != 0) trail.positionCount = 0;
            foreach (var line in frame.lines ?? Array.Empty<ReplayLine>())
            {
                if (!replayTargets.TryGetValue(line.path, out var target) || target == null) continue; var renderer = target.GetComponent<LineRenderer>(); if (renderer == null) continue;
                renderer.useWorldSpace = line.world; renderer.positionCount = line.points.Length; renderer.SetPositions(line.points);
                // The recorded widths already contain the multiplier.
                if (renderer.widthMultiplier != 1f) renderer.widthMultiplier = 1f;
                renderer.startWidth = line.start; renderer.endWidth = line.end; renderer.startColor = line.a; renderer.endColor = line.b;
            }
        }
        private void ApplyReplayVisualEffects(ReplayFrame frame, ReplayFrame next, float blend)
        {
            if (replayParticleInterpolationIndex != replayIndex)
            {
                replayParticleInterpolationIndex = replayIndex;
                PoseReplayParticles(frame, next);
                replayActiveParticlePaths.Clear();
                foreach (var state in frame.particles ?? Array.Empty<ReplayParticles>()) replayActiveParticlePaths.Add(state.path);
                foreach (var pair in replayParticleSystems)
                    if (pair.Value != null && !replayActiveParticlePaths.Contains(pair.Key) && pair.Value.particleCount != 0) pair.Value.Clear();
            }
            // Paused (or between two rendered frames of the same instant): the
            // systems still hold exactly these particles.
            if (replayParticleDrawnIndex == replayIndex && replayParticleDrawnBlend == blend) return;
            replayParticleDrawnIndex = replayIndex; replayParticleDrawnBlend = blend;
            float span = ReferenceEquals(frame, next) ? 0f : Mathf.Max(.001f, next.t - frame.t);
            foreach (var pose in replayParticlePoses)
            {
                var state = pose.State;
                if (!replayParticleSystems.TryGetValue(state.path, out var system) || system == null)
                    replayParticleSystems[state.path] = system = CreateReplayParticleProxy(state);
                // Flames of a flying rocket live in its space: they move with it
                // between two samples, not once per sample.
                var after = pose.Next;
                if (after != null)
                {
                    system.transform.SetPositionAndRotation(Vector3.Lerp(state.position, after.position, blend), Quaternion.Slerp(state.rotation, after.rotation, blend));
                    system.transform.localScale = Vector3.Lerp(state.scale, after.scale, blend);
                }
                else { system.transform.SetPositionAndRotation(state.position, state.rotation); system.transform.localScale = state.scale; }
                var space = state.space == (int)ParticleSystemSimulationSpace.World ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
                var settings = system.main; if (settings.simulationSpace != space) settings.simulationSpace = space;
                bool stretched = replayParticleStretched.Contains(system);
                int count = pose.Count;
                for (int i = 0; i < count; i++)
                {
                    ref var p = ref pose.From[i]; bool paired = pose.Followed && pose.Paired[i];
                    ref var b = ref (paired ? ref pose.To[i] : ref p);
                    // Stretched billboards take their length from the velocity;
                    // posed particles have none, so derive it from the pairing.
                    var velocity = stretched && paired && span > 0f ? (b.p - p.p) / span : Vector3.zero;
                    replayParticleBuffer[i] = new ParticleSystem.Particle { position = paired ? Vector3.Lerp(p.p, b.p, blend) : p.p, velocity = velocity,
                        startSize3D = paired ? Vector3.Lerp(p.size, b.size, blend) : p.size, startColor = paired ? Color.Lerp(p.color, b.color, blend) : p.color,
                        rotation = paired ? Mathf.LerpAngle(p.rotation, b.rotation, blend) : p.rotation, remainingLifetime = Mathf.Max(.05f, p.life),
                        startLifetime = Mathf.Max(.05f, Mathf.Max(p.start, p.life)), randomSeed = p.seed };
                }
                system.SetParticles(replayParticleBuffer, count);
            }
        }

        // A posed particle proxy. It must be PLAYING: a stopped system drops
        // or never draws the particles handed to SetParticles. Playback runs at
        // timeScale 0, so a playing system with emission off renders exactly
        // the recorded particles without simulating them.
        private readonly HashSet<ParticleSystem> replayParticleStretched = new HashSet<ParticleSystem>();
        private Dictionary<string, ParticleSystemRenderer> replayParticleTemplates;
        private Dictionary<string, LineRenderer> replayLineTemplates;
        private ParticleSystem CreateReplayParticleProxy(ReplayParticles state)
        {
            var go = new GameObject("Replay particles");
            go.SetActive(false);
            replayProxyObjects.Add(go);
            var system = go.AddComponent<ParticleSystem>();
            var main = system.main;
            main.playOnAwake = false; main.loop = true; main.maxParticles = 8192; main.startSize3D = true; main.gravityModifier = 0f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate; main.scalingMode = ParticleSystemScalingMode.Local; main.useUnscaledTime = false;
            var emission = system.emission; emission.enabled = false;
            var shape = system.shape; shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = (ParticleSystemRenderMode)state.mode;
            if (!string.IsNullOrEmpty(state.mesh) && replayMeshResources.TryGetValue(state.mesh, out var particleMesh)) renderer.mesh = particleMesh;
            var material = ReplayMaterial(state.material); if (material != null) renderer.sharedMaterial = material;
            var template = ReplayParticleTemplate(state.material, state.mode);
            if (template != null) CopyReplayParticleLook(template, system, renderer);
            if (renderer.renderMode == ParticleSystemRenderMode.Stretch) replayParticleStretched.Add(system);
            go.SetActive(true);
            system.Play(false);
            return system;
        }

        private ParticleSystemRenderer ReplayParticleTemplate(string material, int mode)
        {
            if (string.IsNullOrEmpty(material)) return null;
            if (replayParticleTemplates == null)
            {
                // One pass over the loaded native renderers (scene and prefab
                // assets) the first time a proxy is needed.
                replayParticleTemplates = new Dictionary<string, ParticleSystemRenderer>(StringComparer.Ordinal);
                foreach (var candidate in Resources.FindObjectsOfTypeAll<ParticleSystemRenderer>())
                {
                    if (candidate == null || candidate.sharedMaterial == null || candidate.transform.IsChildOf(transform)) continue;
                    string key = candidate.sharedMaterial.name + "#" + (int)candidate.renderMode;
                    if (!replayParticleTemplates.ContainsKey(key)) replayParticleTemplates[key] = candidate;
                    if (!replayParticleTemplates.ContainsKey(candidate.sharedMaterial.name)) replayParticleTemplates[candidate.sharedMaterial.name] = candidate;
                }
            }
            if (replayParticleTemplates.TryGetValue(material + "#" + mode, out var exact) || replayParticleTemplates.TryGetValue(material, out exact)) return exact;
            material = ReplayMaterialAssetName(material);
            return replayParticleTemplates.TryGetValue(material + "#" + mode, out exact) ? exact : replayParticleTemplates.TryGetValue(material, out var any) ? any : null;
        }

        // The recorded particles carry position/size/color/rotation; the look
        // (alignment, sorting, vertex streams, texture sheet) comes from the
        // native renderer that uses the same material.
        private static void CopyReplayParticleLook(ParticleSystemRenderer template, ParticleSystem system, ParticleSystemRenderer renderer)
        {
            try
            {
                renderer.renderMode = template.renderMode; renderer.alignment = template.alignment; renderer.sortMode = template.sortMode;
                renderer.sortingFudge = template.sortingFudge; renderer.minParticleSize = template.minParticleSize; renderer.maxParticleSize = template.maxParticleSize;
                renderer.lengthScale = template.lengthScale; renderer.velocityScale = template.velocityScale; renderer.cameraVelocityScale = template.cameraVelocityScale;
                renderer.normalDirection = template.normalDirection; renderer.pivot = template.pivot; renderer.flip = template.flip; renderer.allowRoll = template.allowRoll;
                renderer.shadowCastingMode = template.shadowCastingMode; renderer.receiveShadows = template.receiveShadows;
                renderer.sortingLayerID = template.sortingLayerID; renderer.sortingOrder = template.sortingOrder;
                if (template.renderMode == ParticleSystemRenderMode.Mesh && template.mesh != null) renderer.mesh = template.mesh;
                if (template.sharedMaterial != null) renderer.sharedMaterial = template.sharedMaterial;
                var streams = new List<ParticleSystemVertexStream>(); template.GetActiveVertexStreams(streams); renderer.SetActiveVertexStreams(streams);
                system.gameObject.layer = template.gameObject.layer;
                var source = template.GetComponent<ParticleSystem>();
                if (source == null) return;
                var sheet = source.textureSheetAnimation;
                if (sheet.enabled && sheet.mode == ParticleSystemAnimationMode.Grid)
                {
                    var target = system.textureSheetAnimation;
                    target.enabled = true; target.mode = ParticleSystemAnimationMode.Grid; target.numTilesX = sheet.numTilesX; target.numTilesY = sheet.numTilesY;
                    target.animation = sheet.animation; target.rowMode = sheet.rowMode; target.rowIndex = sheet.rowIndex;
                    target.frameOverTime = sheet.frameOverTime; target.startFrame = sheet.startFrame; target.cycleCount = sheet.cycleCount;
                }
            }
            catch (Exception) { }
        }

        private LineRenderer ReplayLineTemplate(string material)
        {
            if (string.IsNullOrEmpty(material)) return null;
            if (replayLineTemplates == null)
            {
                replayLineTemplates = new Dictionary<string, LineRenderer>(StringComparer.Ordinal);
                foreach (var candidate in Resources.FindObjectsOfTypeAll<LineRenderer>())
                    if (candidate != null && candidate.sharedMaterial != null && !candidate.transform.IsChildOf(transform) && !replayLineTemplates.ContainsKey(candidate.sharedMaterial.name))
                        replayLineTemplates[candidate.sharedMaterial.name] = candidate;
            }
            return replayLineTemplates.TryGetValue(material, out var template) || replayLineTemplates.TryGetValue(ReplayMaterialAssetName(material), out template) ? template : null;
        }

        private Dictionary<string, TrailRenderer> replayTrailTemplates;
        private TrailRenderer ReplayTrailTemplate(string material)
        {
            if (string.IsNullOrEmpty(material)) return null;
            if (replayTrailTemplates == null)
            {
                replayTrailTemplates = new Dictionary<string, TrailRenderer>(StringComparer.Ordinal);
                foreach (var candidate in Resources.FindObjectsOfTypeAll<TrailRenderer>())
                    if (candidate != null && candidate.sharedMaterial != null && !candidate.transform.IsChildOf(transform) && !replayTrailTemplates.ContainsKey(candidate.sharedMaterial.name))
                        replayTrailTemplates[candidate.sharedMaterial.name] = candidate;
            }
            return replayTrailTemplates.TryGetValue(material, out var template) || replayTrailTemplates.TryGetValue(ReplayMaterialAssetName(material), out template) ? template : null;
        }

        // Chains and beams: recorded at 20 Hz, drawn per frame between the two
        // samples. A line under a 60 Hz projectile (the Chainsaw chain) ends at
        // that projectile's interpolated position, not at the 20 Hz point.
        private sealed class ReplayLinePair { internal LineRenderer Renderer; internal ReplayLine From, To; internal Transform Follow; internal Vector3[] Scratch; }
        private readonly List<ReplayLinePair> replayLinePairs = new List<ReplayLinePair>();
        private readonly Stack<ReplayLinePair> replayLinePairPool = new Stack<ReplayLinePair>();
        private readonly Dictionary<string, ReplayLine> replayNextLines = new Dictionary<string, ReplayLine>(StringComparer.Ordinal);
        private readonly HashSet<Transform> replayMotionRoots = new HashSet<Transform>();
        private int replayLinePairIndex = -1;
        private void UpdateReplayLineInterpolation(float blend)
        {
            if (replayLinePairIndex != replayIndex)
            {
                replayLinePairIndex = replayIndex;
                foreach (var used in replayLinePairs) { used.Renderer = null; used.From = used.To = null; used.Follow = null; replayLinePairPool.Push(used); }
                replayLinePairs.Clear(); replayNextLines.Clear(); replayMotionRoots.Clear();
                foreach (var binding in replayMotionBindings) if (binding.Target != null) replayMotionRoots.Add(binding.Target);
                if (!ReferenceEquals(replayA, replayB)) foreach (var line in replayB.lines ?? Array.Empty<ReplayLine>()) if (line?.path != null) replayNextLines[line.path] = line;
                foreach (var line in replayA.lines ?? Array.Empty<ReplayLine>())
                {
                    if (line?.path == null || line.points == null || !replayTargets.TryGetValue(line.path, out var target) || target == null) continue;
                    var renderer = target.GetComponent<LineRenderer>(); if (renderer == null) continue;
                    replayNextLines.TryGetValue(line.path, out var to);
                    if (to != null && (to.points == null || to.points.Length != line.points.Length || to.world != line.world)) to = null;
                    Transform follow = null;
                    if (line.world && line.points.Length >= 2)
                        // The outermost 60 Hz ancestor is the projectile root
                        // (Chainsaw.transform), where the native chain ends.
                        for (var item = target; item != null; item = item.parent) if (replayMotionRoots.Contains(item)) follow = item;
                    if (to == null && follow == null) continue;
                    var pair = replayLinePairPool.Count > 0 ? replayLinePairPool.Pop() : new ReplayLinePair();
                    pair.Renderer = renderer; pair.From = line; pair.To = to; pair.Follow = follow;
                    if (pair.Scratch == null || pair.Scratch.Length != line.points.Length) pair.Scratch = new Vector3[line.points.Length];
                    replayLinePairs.Add(pair);
                }
            }
            foreach (var pair in replayLinePairs)
            {
                if (pair.Renderer == null) continue;
                var from = pair.From.points; var to = pair.To?.points;
                for (int i = 0; i < from.Length; i++) pair.Scratch[i] = to != null ? Vector3.LerpUnclamped(from[i], to[i], blend) : from[i];
                if (pair.Follow != null && pair.Follow.gameObject.activeInHierarchy) pair.Scratch[pair.Scratch.Length - 1] = pair.Follow.position;
                if (pair.Renderer.positionCount != pair.Scratch.Length) pair.Renderer.positionCount = pair.Scratch.Length;
                pair.Renderer.SetPositions(pair.Scratch);
                if (pair.To != null) { pair.Renderer.startWidth = Mathf.Lerp(pair.From.start, pair.To.start, blend); pair.Renderer.endWidth = Mathf.Lerp(pair.From.end, pair.To.end, blend); }
            }
        }
        private void ClearReplayVisualResources()
        {
            foreach (var go in replayProxyObjects) if (go != null) Destroy(go); replayProxyObjects.Clear(); replayProxyPaths.Clear(); replayParticleSystems.Clear(); ClearReplayParticlePoses(); replayParticleInterpolationIndex = replayParticleDrawnIndex = -1;
            replayParticleStretched.Clear(); replayParticleTemplates = null; replayLineTemplates = null; replayTrailTemplates = null; replaySpriteResources.Clear(); replayTrailProxies.Clear();
            replayLinePairs.Clear(); replayLinePairPool.Clear(); replayNextLines.Clear(); replayMotionRoots.Clear(); replayLinePairIndex = -1;
            replayMeshResources.Clear(); replayMaterialResources.Clear(); replayAppliedLooks.Clear(); ClearReplayStains();
            foreach (var mesh in replayLoadedMeshes.Values) if (mesh != null) Destroy(mesh); replayLoadedMeshes.Clear();
        }
    }
}
