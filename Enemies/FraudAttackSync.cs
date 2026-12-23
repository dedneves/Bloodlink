using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class RemoteFraudAttackMarker : MonoBehaviour { internal uint Id; }
    [DefaultExecutionOrder(2000)]
    internal sealed class FraudHostAttack : MonoBehaviour
    {
        internal EnemyIdentifier Owner;
        internal GameObject Prefab;
        internal uint NetworkOwner;
        internal byte Kind;
        internal uint Id;
        internal Transform[] Nodes;
        internal FraudAttackSync.NodeBinding[] Bindings;
        internal float NextSend, NextError;
        internal bool Published;
        internal readonly FraudBeamHistory BeamHistory = new FraudBeamHistory();
        private void LateUpdate() => FraudAttackSync.Capture(this);
        private void OnDisable()
        {
            if (Id == 0) return;
            if (NativeEnemyEffectResources.IsAttached(Kind) || NativeEnemyEffectResources.IsHandWeapon(Kind)) { NextSend = 0; FraudAttackSync.Capture(this, true); }
            else if (Kind != 8) FraudAttackSync.Remove(this);
        }
        private void OnDestroy() => FraudAttackSync.Remove(this);
    }

    // Geryon's arrows are ScaleTransform/ObjectActivator/HurtZone trees, not
    // Projectile components. Replicate their authored geometry/timing directly;
    // never execute the client's ObjectActivator or native attack selection.
    internal sealed class ReplicaBeamMarker : MonoBehaviour { }
    // The host's beam already breaks glass and wood; the replica's native beam
    // must not request the same break again every physics step.
    [HarmonyPatch(typeof(ContinuousBeam), "FixedUpdate")]
    internal static class ReplicaBeamStepPatch
    {
        internal static bool Running;
        private static void Prefix(ContinuousBeam __instance, out bool __state)
        { __state = Running; Running = __instance.TryGetComponent<ReplicaBeamMarker>(out _); }
        private static System.Exception Finalizer(System.Exception __exception, bool __state)
        { Running = __state; return __exception; }
    }
    internal static class FraudAttackSync
    {
        internal sealed class NodeBinding
        {
            internal Sprite DefaultSprite;
            internal Transform Target; internal Renderer Renderer;internal ParticleSystem Particles;internal Light Light;internal Collider Collider;internal HurtZone Hurt;internal ContinuousBeam Beam;internal bool SafeCollider;internal byte MaterialColorKind;
            internal bool SeparateAuthority;
        }
        private static NodeBinding[] Bind(Transform[] transforms)
        {
            var bindings=new NodeBinding[transforms.Length];
            for(int i=0;i<transforms.Length;i++)
            {
                var t=transforms[i];
                bindings[i]=t==null?new NodeBinding():new NodeBinding{Target=t,Renderer=t.GetComponent<Renderer>(),Particles=t.GetComponent<ParticleSystem>(),Light=t.GetComponent<Light>(),Collider=t.GetComponent<Collider>(),Hurt=t.GetComponent<HurtZone>(),Beam=t.GetComponent<ContinuousBeam>()};
            }
            foreach(var binding in bindings)
            {
                if (binding.Renderer is SpriteRenderer sprite) binding.DefaultSprite = sprite.sprite;
                if(binding.Renderer!=null&&!(binding.Renderer is SpriteRenderer)&&!(binding.Renderer is LineRenderer))
                {
                    var material=binding.Renderer.sharedMaterial;
                    if(material!=null)binding.MaterialColorKind=material.HasProperty("_Color")?(byte)3:material.HasProperty("_Tint")?(byte)4:(byte)0;
                }
                binding.SafeCollider=binding.Collider!=null&&binding.Collider.isTrigger&&binding.Hurt!=null;
                if(!binding.SafeCollider)continue;
                foreach(var script in binding.Target.GetComponents<MonoBehaviour>())
                    if(!(script is HurtZone || script is ParryHelper || script is ULTRAKILL.Portal.PortalAwareRendererIgnore || script is ULTRAKILL.Portal.PortalAwareRendererTarget)) {binding.SafeCollider=false;break;}
            }
            return bindings;
        }
        private sealed class Remote
        {
            // Kind 9: 0 = driven by packets, 1 = a beam, 2 = part of a beam.
            internal byte[] NativeBeamNodes;
            internal float BeamsActiveAt; internal bool BeamsLogged;
            internal FraudAttackState State;
            // Interpolation starts from the pose that is actually on screen at
            // the moment a packet arrives, never from an older transmitted
            // target. The previous implementation jumped one packet backwards
            // every 50 ms, which reads as frozen and misaligned beam segments.
            internal FraudAttackState TransitionFrom;
            internal FraudAttackState DisplayA, DisplayB;
            internal float TransitionAt;
            internal float TransitionInterval = .05f;
            internal float LastReceived;
            internal float Received;
            internal GameObject Root;
            internal Transform[] Nodes;
            internal NodeBinding[] Bindings;
            internal uint AppliedRevision;
            internal bool PoseSettled;

            internal VirtueInsignia Spell;
            internal RemoteInsigniaDamage InsigniaDamage;
            internal bool OwnsRoot;
            internal MaterialPropertyBlock Block;
            internal readonly Dictionary<int,List<LineRenderer>> Lines=new Dictionary<int,List<LineRenderer>>();
            internal float NextBeamDamage, NextPrepare, NextError;
            internal int PrepareFailures;
            internal float PendingRemovalAt;
        }
        private static readonly Dictionary<uint, FraudHostAttack> hosts = new Dictionary<uint, FraudHostAttack>();
        private static readonly Dictionary<uint, Remote> remotes = new Dictionary<uint, Remote>();
        private static readonly AttackRevisionWindow revisions = new AttackRevisionWindow();
        private static readonly List<uint> expired = new List<uint>();
        private static readonly Dictionary<object, AsyncOperationHandle<GameObject>> loadedPincers = new Dictionary<object, AsyncOperationHandle<GameObject>>();
        private static readonly Dictionary<object, float> pincerRetryAt = new Dictionary<object, float>();
        private static float nextPrewarmAt;
        private static int prewarmScene;
        private static readonly List<float> segmentScratch = new List<float>(96);
        private static readonly Dictionary<GameObject, EffectHierarchyLayout> layouts = new Dictionary<GameObject, EffectHierarchyLayout>();
        private static readonly Dictionary<GameObject, NativeAttachedEffectGuard> attachedGuards = new Dictionary<GameObject, NativeAttachedEffectGuard>();
        private static uint nextId, revision;
        private static uint parrySequence;
        private static readonly ReliableEventSequenceTracker waveParries=new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter waveParryRate=new DamageRequestRateLimiter(8,8);
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static bool Host => Plugin != null && Plugin.IsConnected && Plugin.IsHost;
        internal static void Reset()
        {
            foreach (var remote in remotes.Values) ReleaseRemote(remote);
            foreach (var guard in attachedGuards.Values) guard.Restore(); attachedGuards.Clear();
            foreach (var host in hosts.Values) if (host != null) { host.Id = 0; UnityEngine.Object.Destroy(host); }
            hosts.Clear(); remotes.Clear(); revisions.Clear(); expired.Clear(); nextId = revision = 0;
            layouts.Clear();
            foreach(var handle in loadedPincers.Values)if(handle.IsValid())Addressables.Release(handle);loadedPincers.Clear();
            pincerRetryAt.Clear(); prewarmScene = -1; nextPrewarmAt = 0;
            waveParries.Clear();waveParryRate.Clear();parrySequence=0;
            NativeEnemyEffectResources.Reset();
        }
        private static void ReleaseRemote(Remote remote)
        {
            // lines[0] is the prefab's own renderer (owned by Root); destroy only
            // the extra portal-segment renderers created here.
            foreach (var lines in remote.Lines.Values) for (int i = 1; i < lines.Count; i++) if (lines[i] != null) UnityEngine.Object.Destroy(lines[i].gameObject);
            remote.Lines.Clear();
            if (remote.Root == null) return;
            if (remote.OwnsRoot) UnityEngine.Object.Destroy(remote.Root);
            else if (remote.State != null && NativeEnemyEffectResources.IsAttached(remote.State.Kind)) remote.Root.SetActive(false);
        }
        private static byte Kind(MonoBehaviour owner, GameObject prefab)
        {
            if(owner is MirrorReaper reaper&&prefab==reaper.teleportEffect)return 15;
            if(owner is MaliciousFace face)
            {
                if(prefab==face.spiderBeam)return 10;
                if(prefab==face.chargeEffect)return 11;
                if(prefab==face.spark)return 12;
                if(prefab==face.enrageEffect)return 13;
            }
            if (owner is Geryon boss)
            {
                if (prefab == boss.bowUpBeam) return 1;
                if (prefab == boss.bowForwardBeam) return 2;
                if (prefab == boss.bowUpShootParticle) return 3;
                if (prefab == boss.bowForwardShootParticle) return 4;
                if (prefab == boss.clapEffect) return 5;
                if (prefab == boss.dustParticle) return 6;
            }
            if (owner is Deathcatcher catcher && prefab == catcher.respawnEffect) return 7;
            if (owner is Drone && prefab != null && prefab.GetComponent<Pincer>() != null) return 9;
            return 0;
        }
        private static GameObject Prefab(EnemyIdentifier owner, byte kind)
        {
            if (kind >= 32) return NativeEnemyEffectResources.Resolve(owner, kind);
            if (kind == 16)
            {
                var prison = owner.GetComponent<FleshPrison>();
                if (prison != null) return prison.insignia;
                var drone = owner.GetComponent<Drone>();
                if (drone == null || drone.projectile == null || !drone.projectile.RuntimeKeyIsValid()) return null;
                PrewarmAsset(drone.projectile);
                return loadedPincers.TryGetValue(drone.projectile.RuntimeKey, out var loaded) && loaded.IsValid() &&
                    loaded.IsDone && loaded.Status == AsyncOperationStatus.Succeeded ? loaded.Result : null;
            }
            if(kind==15)return owner.GetComponent<MirrorReaper>()?.teleportEffect;
            if(kind==14)return owner.GetComponent<MirrorReaper>()?.groundWave?.gameObject;
            if(kind>=10&&kind<=13)
            {
                var face=owner.GetComponent<MaliciousFace>();if(face==null)return null;
                return kind==10?face.spiderBeam:kind==11?face.chargeEffect:kind==12?face.spark:face.enrageEffect;
            }
            if (kind == 7) return owner.GetComponent<Deathcatcher>()?.respawnEffect;
            if (kind == 9)
            {
                var drone=owner.GetComponent<Drone>();if(drone==null||drone.secondaryProjectile==null||!drone.secondaryProjectile.RuntimeKeyIsValid())return null;
                // A shared prefab is loaded once, not once for every Providence
                // ID spawned during a long level or an Endless session.
                var key=drone.secondaryProjectile.RuntimeKey;
                if(pincerRetryAt.TryGetValue(key,out var retry)&&Time.unscaledTime<retry)return null;
                if(!loadedPincers.TryGetValue(key,out var handle))
                {if(loadedPincers.Count>=256)return null;handle=Addressables.LoadAssetAsync<GameObject>(key);loadedPincers[key]=handle;}
                if(!handle.IsValid()){loadedPincers.Remove(key);pincerRetryAt[key]=Time.unscaledTime+.5f;return null;}
                if(handle.IsValid()&&handle.IsDone&&handle.Status==AsyncOperationStatus.Failed)
                {
                    Addressables.Release(handle);loadedPincers.Remove(key);pincerRetryAt[key]=Time.unscaledTime+5;
                    Plugin.LogPresentationWarning("Providence Pincer asset load failed; retrying asynchronously in five seconds.");
                    return null;
                }
                return handle.IsValid()&&handle.IsDone&&handle.Status==AsyncOperationStatus.Succeeded?handle.Result:null;
            }
            var boss = owner.GetComponent<Geryon>(); if (boss == null) return null;
            switch (kind)
            {
                case 1: return boss.bowUpBeam; case 2: return boss.bowForwardBeam;
                case 3: return boss.bowUpShootParticle; case 4: return boss.bowForwardShootParticle;
                case 5: return boss.clapEffect; case 6: return boss.dustParticle; default: return null;
            }
        }
        internal static void PrewarmScene()
        {
            var p = Plugin;
            if (p == null || !p.IsConnected || p.IsHost || !p.Network.SceneSnapshotSyncReady) return;
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (prewarmScene != scene) { prewarmScene = scene; nextPrewarmAt = 0; }
            if (Time.unscaledTime < nextPrewarmAt) return;
            // Seed enemies already present at connection once. Subsequent native
            // Drone.Start notifications cover streamed rooms and new spawns.
            nextPrewarmAt = float.PositiveInfinity;
            foreach (var drone in SceneQuery.Find<Drone>(true))
            {
                if (drone == null || drone.gameObject.scene.handle!=scene || ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.IsCheckpointBackup(drone.transform)) continue;
                PrewarmAsset(drone.projectile);
                PrewarmAsset(drone.secondaryProjectile);
            }
        }
        internal static void PrewarmDrone(Drone drone)
        {
            var p = Plugin;
            if (p == null || !p.IsConnected || p.IsHost || drone == null ||
                ULTRAKILL.Bloodlink.Levels.SceneObjectIdentity.IsCheckpointBackup(drone.transform)) return;
            PrewarmAsset(drone.projectile);
            PrewarmAsset(drone.secondaryProjectile);
        }
        internal static GameObject PrewarmedProjectile(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return null;
            foreach (var handle in loadedPincers.Values)
            {
                if (!handle.IsValid() || !handle.IsDone || handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null) continue;
                var prefab = handle.Result;
                if (prefab.GetComponent<Projectile>() == null) continue;
                if (EnemyProjectileSync.NormalizePrefabName(prefab.name) == prefabName) return prefab;
            }
            return null;
        }
        private static void PrewarmAsset(AssetReference reference)
        {
            if (reference == null || !reference.RuntimeKeyIsValid()) return;
            var key = reference.RuntimeKey;
            if(pincerRetryAt.TryGetValue(key,out var retry)&&Time.unscaledTime<retry)return;
            if (loadedPincers.TryGetValue(key, out var existing))
            {
                if (!existing.IsValid())loadedPincers.Remove(key);
                else if (existing.IsDone && existing.Status == AsyncOperationStatus.Failed)
                { Addressables.Release(existing); loadedPincers.Remove(key); pincerRetryAt[key]=Time.unscaledTime+5;return; }
                else return;
            }
            if (loadedPincers.Count >= 256) return;
            loadedPincers[key] = Addressables.LoadAssetAsync<GameObject>(key);
        }
        internal static void RegisterInsignia(VirtueInsignia insignia)
        {
            if (!Host || insignia == null) return;
            var marker = insignia.GetComponent<FraudHostAttack>();
            if (marker != null && hosts.TryGetValue(marker.Id, out var registered) && registered == marker) return;
            var drone = insignia.parentDrone;
            if (drone == null && insignia.parentEnemy != null) drone = insignia.parentEnemy.GetComponent<Drone>();
            var owner = drone != null ? drone.GetComponent<EnemyIdentifier>() :
                insignia.otherParent != null ? insignia.otherParent.GetComponent<EnemyIdentifier>() : null;
            if (owner == null) return;
            // Native multi-charge spells clone their live GameObject, including
            // our marker. Give every clone a new identity; never reuse its
            // parent's network ID or cached transforms.
            if (marker == null) marker = insignia.gameObject.AddComponent<FraudHostAttack>();
            marker.Owner = owner; marker.Kind = 16; marker.Nodes = null; marker.Bindings = null;
            marker.Published = false; marker.NetworkOwner = 0; marker.NextSend = marker.NextError = 0;
            marker.Prefab = Prefab(owner, 16) ?? insignia.gameObject;
            if (++nextId == 0) nextId = 1;
            marker.Id = nextId; hosts[marker.Id] = marker;
        }
        internal static void RegisterDronePincer(Drone drone)
        {
            if (!Host || drone == null) return;
            var owner = drone.GetComponent<EnemyIdentifier>(); if (owner == null) return;
            foreach (var pincer in drone.GetComponentsInChildren<Pincer>(true))
            {
                if (pincer == null || pincer.GetComponent<FraudHostAttack>() != null) continue;
                FraudHostAttack marker = null;
                try
                {
                    marker = pincer.gameObject.AddComponent<FraudHostAttack>();
                    marker.Owner = owner; marker.Kind = 9;
                    marker.Prefab = Prefab(owner, 9); if (marker.Prefab == null) marker.Prefab = pincer.gameObject;
                    if (++nextId == 0) nextId = 1;
                    marker.Id = nextId; hosts[marker.Id] = marker;
                }
                catch (Exception error) { Report(marker, error); if (marker != null) UnityEngine.Object.Destroy(marker); }
            }
        }
        internal static GameObject Instantiate(GameObject prefab, Vector3 position, Quaternion rotation, MonoBehaviour owner)
        {
            var instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
            if (instance != null) Plugin?.TrackReplaySpawn(instance.transform);
            if (!Host) return instance;
            FraudHostAttack marker=null;
            try
            {
            byte kind = Kind(owner, prefab); if (kind == 0) return instance;
            var identity = owner.GetComponent<EnemyIdentifier>(); if (identity == null) return instance;
            marker = instance.AddComponent<FraudHostAttack>(); marker.Owner = identity; marker.Kind = kind; marker.Prefab = prefab;
            // Keep an identity for a late join, but defer the hierarchy and
            // component scan until somebody actually needs its snapshot.
            if (++nextId == 0) nextId = 1; marker.Id = nextId; hosts[marker.Id] = marker;
            }
            catch(Exception error)
            {
                Report(marker,error);if(marker!=null)UnityEngine.Object.Destroy(marker);
            }
            return instance;
        }
        internal static void RegisterFaceEffect(MaliciousFace owner,GameObject instance,GameObject prefab)
            =>RegisterNativeEffect(owner,instance,prefab,owner!=null?Kind(owner,prefab):(byte)0);
        internal static bool RegisterNativeEffect(MonoBehaviour owner,GameObject instance,GameObject prefab,byte kind)
        {
            if(!Host||owner==null||instance==null||prefab==null||kind==0)return false;
            var prior = instance.GetComponent<FraudHostAttack>(); if (prior != null) return prior.Id != 0;
            var identity=owner.GetComponent<EnemyIdentifier>() ?? owner.GetComponentInParent<EnemyIdentifier>();if(identity==null)return false;
            var marker=instance.AddComponent<FraudHostAttack>();marker.Owner=identity;marker.Prefab=prefab;marker.Kind=kind;
            marker.NetworkOwner = Plugin.GetEnemyNetworkId(identity);
            if(++nextId==0)nextId=1;marker.Id=nextId;hosts[marker.Id]=marker;
            return true;
        }
        internal static void RequestWaveParry(GroundWave wave)
        {
            var p=Plugin;var marker=wave!=null?wave.GetComponent<RemoteFraudAttackMarker>():null;
            if(p==null||!p.IsConnected||p.IsHost||marker==null||marker.Id==0||p.Network.LocalSnapshotTick==0)return;
            if(++parrySequence==0)parrySequence=1;
            p.Network.SendToHost(MessageType.WaveParryRequest,EnemyProjectileParryCodec.EncodeRequest(parrySequence,p.Network.LocalSnapshotTick,marker.Id));
        }
        internal static void HandleWaveParry(uint sender,byte[] payload)
        {
            if(!Host||!Plugin.Network.SceneSnapshotSyncReady||!Plugin.Network.HasFreshPlayerSnapshot(sender,.5f))return;
            var q=EnemyProjectileParryCodec.DecodeRequest(payload);
            if(!Plugin.Network.Players.TryGetValue(sender,out var current)||current==null||(current.MovementFlags&4)!=0||
                !Plugin.Network.TryGetPlayerSnapshotAtTick(sender,q.SnapshotTick,15,out var player)||player==null||(player.MovementFlags&4)!=0||
                !hosts.TryGetValue(q.ProjectileId,out var marker)||marker==null||marker.Kind!=14||!marker.gameObject.activeInHierarchy)return;
            var wave=marker.GetComponent<GroundWave>();if(wave==null||wave.isParried)return;
            var offset=wave.transform.position-(player.Position+Vector3.up*.9f);
            var aim=player.ViewRotation*Vector3.forward;
            if(offset.sqrMagnitude>4.5f*4.5f||Vector3.Angle(aim,offset)>55f||
                !waveParryRate.TryAccept(sender,Time.unscaledTime)||!waveParries.TryAccept(sender,q.Sequence))return;
            Plugin.ConfirmPredictedParry(sender);
            wave.ChangeVelocity(aim*100f);
        }
        internal static void Register(Deathcatcher catcher)
        {
            if (!Host || catcher == null || catcher.GetComponent<FraudHostAttack>() != null) return;
            FraudHostAttack marker=null;
            try
            {
            marker = catcher.gameObject.AddComponent<FraudHostAttack>(); marker.Owner = catcher.GetComponent<EnemyIdentifier>(); marker.Kind = 8;
            if (++nextId == 0) nextId = 1; marker.Id = nextId; hosts[marker.Id] = marker;
            }
            catch(Exception error){Report(marker,error);if(marker!=null)UnityEngine.Object.Destroy(marker);}

        }
        private static Transform[] DeathcatcherNodes(Deathcatcher catcher)
        {
            var nodes = new List<Transform>();
            nodes.Add(catcher.transform);
            if (catcher.closedModel != null) nodes.Add(catcher.closedModel.transform);
            if (catcher.openingModel != null) nodes.Add(catcher.openingModel.transform);
            if (catcher.openModel != null) nodes.Add(catcher.openModel.transform);
            if (catcher.chargeSphere != null) nodes.Add(catcher.chargeSphere.transform);
            if (catcher.effectsWhenOpen != null) foreach (var effect in catcher.effectsWhenOpen) if (effect != null && !nodes.Contains(effect.transform)) nodes.Add(effect.transform);
            return nodes.ToArray();
        }
        private static void Describe(Transform[] nodes, out string[] names, out int[] parents)
        {
            names = new string[nodes.Length]; parents = new int[nodes.Length];
            var indices = new Dictionary<Transform, int>(nodes.Length);
            for (int i = 0; i < nodes.Length; i++)
            {
                names[i] = nodes[i].name;
                parents[i] = i == 0 ? -1 : indices[nodes[i].parent]; indices[nodes[i]] = i;
            }
        }
        private static Transform[] AuthoredNodes(GameObject prefab, GameObject instance)
        {
            if (!layouts.TryGetValue(prefab, out var layout))
            {
                var authored = prefab.GetComponentsInChildren<Transform>(true);
                Describe(authored, out var names, out var parents);
                layout = new EffectHierarchyLayout(names, parents); layouts[prefab] = layout;
            }
            var live = instance.GetComponentsInChildren<Transform>(true);
            Describe(live, out var liveNames, out var liveParents);
            var mapping = layout.Resolve(liveNames, liveParents); var result = new Transform[mapping.Length];
            for (int i = 0; i < mapping.Length; i++) result[i] = mapping[i] < 0 ? null : live[mapping[i]];
            return result;
        }
        private static FraudAttackState Read(FraudHostAttack marker)
        {
            if (marker == null || marker.Id == 0 || marker.Owner == null && (marker.Kind < 32 || NativeEnemyEffectResources.IsAttached(marker.Kind) || marker.NetworkOwner == 0)) return null;
            if (marker.Nodes == null)
            {
                var nodes = marker.Kind == 8 ? DeathcatcherNodes(marker.Owner.GetComponent<Deathcatcher>()) :
                    NativeEnemyEffectResources.IsAttached(marker.Kind) ? NativeEnemyEffectResources.AttachedNodes(marker.gameObject) : AuthoredNodes(marker.Prefab, marker.gameObject);
                if (nodes.Length == 0 || nodes.Length > FraudAttackCodec.MaximumNodes)
                {
                    marker.NextSend = float.PositiveInfinity;
                    throw new InvalidOperationException("Fraud attack hierarchy exceeds the supported node budget.");
                }
                marker.Nodes = nodes; marker.Bindings = Bind(nodes);
                if (marker.Kind >= 32) foreach (var binding in marker.Bindings)
                    binding.SeparateAuthority = SeparateAuthority(binding.Target, marker.transform);
            }
            var ownerId = marker.Owner != null ? Plugin.GetEnemyNetworkId(marker.Owner) : marker.NetworkOwner; if (ownerId == 0) return null;
            marker.NetworkOwner = ownerId;
            var position = marker.transform.position; var rotation = marker.transform.rotation;
            if (++revision == 0) revision = 1;
            var state = new FraudAttackState { Id = marker.Id, Owner = ownerId, Revision = revision, Kind = marker.Kind,
                X = position.x, Y = position.y, Z = position.z, Qx = rotation.x, Qy = rotation.y, Qz = rotation.z, Qw = rotation.w,
                Nodes = new FraudAttackNode[marker.Nodes.Length] };
            if (marker.Kind == 16)
            {
                var insignia = marker.GetComponent<VirtueInsignia>();
                if (insignia != null) state.Progress = Mathf.Clamp(insignia.damage, 0, 10000) / 10000f;
            }
            var spell = marker.Kind == 16 ? marker.GetComponent<VirtueInsignia>() : null;
            var catcher = marker.Kind == 8 ? marker.Owner.GetComponent<Deathcatcher>() : null;
            if (catcher != null && catcher.respawnDelay > 0) state.Progress = Mathf.Clamp01(catcher.countdownToRespawn / catcher.respawnDelay);
            for (int i = 0; i < marker.Nodes.Length; i++)
            {
                var node = marker.Nodes[i];
                if (node == null || marker.Bindings[i].SeparateAuthority) { state.Nodes[i] = new FraudAttackNode { Flags = 0, Sx = 0, Sy = 0, Sz = 0 }; continue; }
                var p = node.localPosition; var q = node.localRotation; var s = i == 0 && !NativeEnemyEffectResources.IsAttached(marker.Kind) ? node.lossyScale : node.localScale;
                var binding=marker.Bindings[i];var renderer=binding.Renderer;var particles=binding.Particles;
                var light=binding.Light;var collider=binding.Collider;var hurt=binding.Hurt;
                bool active = i == 0 && NativeEnemyEffectResources.IsAttached(marker.Kind) ? node.gameObject.activeInHierarchy : node.gameObject.activeSelf;
                byte flags = (byte)((active ? 1 : 0) | (renderer != null && renderer.enabled ? 2 : 0) |
                    (particles != null && particles.isPlaying ? 4 : 0) | (particles != null && particles.emission.enabled ? 8 : 0) |
                    (light != null && light.enabled ? 16 : 0) | (collider != null && collider.enabled ? 32 : 0) | (hurt != null && hurt.enabled && hurt.affected!=AffectedSubjects.EnemiesOnly ? 64 : 0));
                var snapshot = new FraudAttackNode { Layer=(byte)node.gameObject.layer, LightRange=light!=null?light.range:0, LightIntensity=light!=null?light.intensity:0, Flags = flags, X = p.x, Y = p.y, Z = p.z, Qx = q.x, Qy = q.y, Qz = q.z, Qw = q.w, Sx = s.x, Sy = s.y, Sz = s.z };
                if (hurt != null)
                {
                    snapshot.HurtFlags = (byte)(1 | (hurt.ignoreDashingPlayer ? 2 : 0) | (hurt.ignoreInvincibility ? 4 : 0) | (hurt.trigger ? 8 : 0));
                    snapshot.HurtDamage = Mathf.Clamp(hurt.setDamage, 0, 10000); snapshot.HurtCooldown = Mathf.Clamp(hurt.hurtCooldown, 0, 3600);
                    snapshot.HurtHardDamage = Mathf.Clamp01(hurt.hardDamagePercentage); snapshot.HurtBounce = Mathf.Clamp(hurt.bounceForce, -100000, 100000);
                }
                if(binding.MaterialColorKind!=0&&renderer!=null&&renderer.sharedMaterial!=null)
                {
                    string property=binding.MaterialColorKind==3?"_Color":"_Tint";
                    if(renderer.sharedMaterial.HasProperty(property))
                    {var color=renderer.sharedMaterial.GetColor(property);snapshot.VisualKind=binding.MaterialColorKind;snapshot.R=color.r;snapshot.G=color.g;snapshot.B=color.b;snapshot.A=color.a;}
                }
                if(renderer is SpriteRenderer sprite)
                {snapshot.VisualKind=1;var color=sprite.color;snapshot.R=color.r;snapshot.G=color.g;snapshot.B=color.b;snapshot.A=color.a;
                    if (spell != null)
                    {
                        if (spell.predictiveVersion != null && sprite.sprite == spell.predictiveVersion) snapshot.SpriteVariant = 1;
                        else if (spell.multiVersion != null && sprite.sprite == spell.multiVersion) snapshot.SpriteVariant = 2;
                    }
                }
                if(renderer is LineRenderer line)
                {
                    snapshot.VisualKind=2;var color=line.startColor;snapshot.R=color.r;snapshot.G=color.g;snapshot.B=color.b;snapshot.A=color.a;snapshot.Width=line.widthMultiplier;
                    snapshot.Segments=LineSegments(line);
                    var beam=binding.Beam;
                    if(beam!=null&&beam.isActiveAndEnabled&&beam.canHitPlayer&&!beam.off&&!beam.dying)
                    {snapshot.BeamDamage=Mathf.Clamp(Mathf.RoundToInt(beam.damage),0,10000);snapshot.BeamRadius=Mathf.Clamp(beam.beamWidth,0,100);}
                }
                state.Nodes[i] = snapshot;
            }
            return state;
        }
        private static float[] LineSegments(LineRenderer line)
        {
            FillLineSegments(line);return segmentScratch.ToArray();
        }
        internal static void CopyLineSegments(LineRenderer line, List<float> destination)
        { FillLineSegments(line); destination.Clear(); destination.AddRange(segmentScratch); }
        private static bool SeparateAuthority(Transform target, Transform root)
        {
            for (; target != null; target = target.parent)
            {
                if (target.GetComponent<Projectile>() != null || target.GetComponent<Explosion>() != null || target.GetComponent<PhysicalShockwave>() != null || target.GetComponent<EnemyIdentifier>() != null) return true;
                if (target == root) break;
            }
            return false;
        }
        private static void FillLineSegments(LineRenderer line)
        {
            segmentScratch.Clear();
            var helper=line.GetComponent<LineRendererPortalHelper>();
            if(helper!=null&&helper.enabled&&helper.segmentManager!=null)
                foreach(var segment in helper.segmentManager.renderers)if(segment!=null&&segment.enabled&&segment.gameObject.activeInHierarchy)AppendLine(segment);
            if(segmentScratch.Count==0&&line.enabled&&line.gameObject.activeInHierarchy)AppendLine(line);
        }
        private static void AppendLine(LineRenderer line)
        {
            for(int i=1;i<line.positionCount&&segmentScratch.Count<96;i++)
            {
                var a=line.GetPosition(i-1);var b=line.GetPosition(i);
                if(!line.useWorldSpace){a=line.transform.TransformPoint(a);b=line.transform.TransformPoint(b);}
                segmentScratch.Add(a.x);segmentScratch.Add(a.y);segmentScratch.Add(a.z);segmentScratch.Add(b.x);segmentScratch.Add(b.y);segmentScratch.Add(b.z);
            }
        }
        private static float SegmentDistance(Vector3 point,Vector3 a,Vector3 b)
        {var delta=b-a;float t=delta.sqrMagnitude>.00001f?Mathf.Clamp01(Vector3.Dot(point-a,delta)/delta.sqrMagnitude):0;return (point-a-delta*t).sqrMagnitude;}
        internal static int GetAuthorizedBeamDamage(Vector3 position)
        {
            if(!Host||Time.timeScale<=0||ULTRAKILL.Bloodlink.Levels.SceneLoadPatch.BlocksSharedWorldSimulation)return 0;
            int maximum=0;var center=position+Vector3.up*.9f;float now=Time.unscaledTime;
            foreach(var marker in hosts.Values)
            {
                if(marker==null||!marker.gameObject.activeInHierarchy||marker.Bindings==null)continue;
                for(int index=0;index<marker.Bindings.Length;index++)
                {
                    var binding=marker.Bindings[index];var beam=binding.Beam;var line=binding.Renderer as LineRenderer;
                    bool active=beam!=null&&line!=null&&beam.isActiveAndEnabled&&beam.canHitPlayer&&!beam.off&&!beam.dying&&beam.damage>0&&line.widthMultiplier>.0001f;
                    if(!active)continue;
                    // Current host geometry uses the shared scratch buffer, not
                    // one new float array per client damage authorization.
                    FillLineSegments(line);float radius=Mathf.Clamp(beam.beamWidth+.72f,.75f,3f);
                    for(int j=0;j+5<segmentScratch.Count;j+=6)
                        if(SegmentDistance(center,new Vector3(segmentScratch[j],segmentScratch[j+1],segmentScratch[j+2]),new Vector3(segmentScratch[j+3],segmentScratch[j+4],segmentScratch[j+5]))<=radius*radius)
                            maximum=Math.Max(maximum,Mathf.Clamp(Mathf.RoundToInt(beam.damage),1,200));
                    maximum=Math.Max(maximum,marker.BeamHistory.Authorize(index,true,now,center.x,center.y,center.z));
                }
            }
            return maximum;
        }
        // Drone.ShootSecondary parents the Pincer to the Providence
        // (SetParent(transform, true)) until Pincer.Detach, whose timing depends
        // on difficulty. While attached, world coordinates captured at 20 Hz
        // trail a Providence that dodges with a 750-unit impulse and recoils
        // with -1500 on PincerFired; send the pose in the owner's space.
        private static bool AttachedToOwner(FraudHostAttack marker) =>
            marker.Kind == 9 && marker.Owner != null && marker.transform.parent != null && marker.transform.IsChildOf(marker.Owner.transform);
        private static FraudAttackState WireState(FraudHostAttack marker, FraudAttackState world)
        {
            if (world == null) return world;
            var owner = marker.Owner != null ? marker.Owner.transform : null; float side = world.Progress; bool mounted = false;
            if (NativeEnemyEffectResources.IsHandWeapon(marker.Kind))
            {
                var left = NativeEnemyEffectResources.Hand(marker.Owner, true); var right = NativeEnemyEffectResources.Hand(marker.Owner, false);
                bool isLeft = left != null && marker.transform.IsChildOf(left);
                if (!isLeft && (right == null || !marker.transform.IsChildOf(right))) return world;
                owner = isLeft ? left : right; side = isLeft ? 1f : 0f; mounted = true;
            }
            else if (!AttachedToOwner(marker)) return world;
            var wire = FraudAttackSnapshot.Copy(world, null); wire.OwnerRelative = true; wire.Progress = side;
            if (mounted && wire.Nodes.Length > 0)
            { var scale = marker.transform.localScale; wire.Nodes[0].Sx = scale.x; wire.Nodes[0].Sy = scale.y; wire.Nodes[0].Sz = scale.z; }
            var position = owner.InverseTransformPoint(new Vector3(world.X, world.Y, world.Z));
            var rotation = Quaternion.Inverse(owner.rotation) * new Quaternion(world.Qx, world.Qy, world.Qz, world.Qw);
            wire.X = position.x; wire.Y = position.y; wire.Z = position.z;
            wire.Qx = rotation.x; wire.Qy = rotation.y; wire.Qz = rotation.z; wire.Qw = rotation.w;
            foreach (var node in wire.Nodes)
                for (int j = 0; j + 2 < node.Segments.Length; j += 3)
                {
                    var point = owner.InverseTransformPoint(new Vector3(node.Segments[j], node.Segments[j + 1], node.Segments[j + 2]));
                    node.Segments[j] = point.x; node.Segments[j + 1] = point.y; node.Segments[j + 2] = point.z;
                }
            return wire;
        }
        private static void Report(FraudHostAttack marker,Exception error)
        {
            if(marker==null||Time.unscaledTime<marker.NextError)return;
            marker.NextError=Time.unscaledTime+5;
            Debug.LogWarning("Bloodlink Fraud attack capture deferred: "+marker.Kind+"/"+marker.Id+": "+error.Message);
        }
        internal static void Capture(FraudHostAttack marker, bool reliable = false)
        {
            if (!Host || Plugin.Network.Players.Count <= 1 || marker == null || Time.unscaledTime < marker.NextSend || !Plugin.Network.SceneSnapshotSyncReady) return;
            marker.NextSend = Time.unscaledTime + .05f;
            try
            {
                using (PerformanceTrace.Measure(PerformanceStage.Projectiles))
                {
                    var state = Read(marker); if (state == null) return;
                    // History keeps world geometry for damage authorization;
                    // the wire copy may be owner-relative.
                    var payload=FraudAttackCodec.Encode(WireState(marker,state));marker.BeamHistory.Add(state,Time.unscaledTime);
                    if(reliable || !marker.Published){Plugin.Network.BroadcastReliable(MessageType.FraudAttackState,payload);marker.Published=true;}
                    else Plugin.Network.BroadcastUnreliable(MessageType.FraudAttackState, payload);
                }
            }
            catch(Exception error){Report(marker,error);}
        }
        internal static void Remove(FraudHostAttack marker)
        {
            // Destroy is deferred by Unity. A marker from the previous reset
            // must not remove a newly registered attack reusing the same ID.
            if (marker == null || marker.Id == 0 || !hosts.TryGetValue(marker.Id, out var registered) || registered != marker) return;
            hosts.Remove(marker.Id);
            if (!Host || Plugin.Network.Players.Count <= 1 || marker.NetworkOwner == 0) return;
            try
            {
                // Never walk a dying hierarchy to send its removal: native
                // scripts may already have destroyed a child or the owner.
                if (++revision == 0) revision = 1;
                var state = new FraudAttackState { Id = marker.Id, Owner = marker.NetworkOwner, Kind = marker.Kind,
                    Revision = revision, Removed = true };
                Plugin.Network.BroadcastReliable(MessageType.FraudAttackState, FraudAttackCodec.Encode(state));
            }
            catch(Exception error){Report(marker,error);}
        }
        internal static void SendCurrent(uint player)
        {
            if (!Host) return;
            // Hosting can begin after native Start has already run offline.
            foreach(var catcher in SceneQuery.Find<Deathcatcher>()) Register(catcher);
            foreach (var host in hosts.Values)
            {
                try
                {
                    var state = Read(host);if(state==null)continue;
                    var payload=FraudAttackCodec.Encode(WireState(host,state));host.BeamHistory.Add(state,Time.unscaledTime);
                    Plugin.Network.SendToPlayer(player,MessageType.FraudAttackState,payload);
                }
                catch(Exception error){Report(host,error);}
            }
        }
        internal static void Receive(uint sender, byte[] bytes)
        {
            if (Plugin == null || !Plugin.IsConnected || Plugin.IsHost || sender != 1) return;
            var state = FraudAttackCodec.Decode(bytes);
            // Includes removal revisions: late UDP cannot resurrect a retired
            // effect, and long sessions do not exhaust a lifetime ID dictionary.
            if (!revisions.Accept(state.Id, state.Revision)) return;
            if (state.Removed)
            {
                if(state.Kind==10&&remotes.TryGetValue(state.Id,out var beam)&&beam.Root==null)
                {
                    // Birth and removal can arrive in one pump. Present only
                    // the captured cosmetic ray, without any local raycast damage.
                    beam.PendingRemovalAt=Time.unscaledTime+.05f;return;
                }
                if (remotes.TryGetValue(state.Id, out var removed)) ReleaseRemote(removed);
                remotes.Remove(state.Id); return;
            }
            if (!remotes.TryGetValue(state.Id, out var remote))
            { if (remotes.Count >= 256) return; remotes[state.Id] = remote = new Remote(); }
            float now = Time.unscaledTime;
            remote.TransitionFrom = DisplayState(remote, now);
            remote.TransitionInterval = EffectInterpolation.Interval(now - remote.LastReceived);
            remote.TransitionAt = now;
            remote.LastReceived = now;
            remote.State = state; remote.Received = now;
        }
        private static FraudAttackState DisplayState(Remote remote, float now)
        {
            if (remote.State == null) return null;
            var from = remote.TransitionFrom;
            if (from == null || from.Kind != remote.State.Kind || from.Nodes.Length != remote.State.Nodes.Length || from.OwnerRelative != remote.State.OwnerRelative) return remote.State;
            float fraction = EffectInterpolation.Fraction(now, remote.TransitionAt, remote.TransitionInterval);
            if(fraction>=1)return remote.State; // Already at the target: no deep copy per packet.
            // Alternate two owned buffers: the previous interpolation source
            // must survive while the next displayed pose is being calculated.
            var destination = ReferenceEquals(from, remote.DisplayA) ? remote.DisplayB : remote.DisplayA;
            var display = FraudAttackSnapshot.Copy(remote.State, destination);
            if (ReferenceEquals(from, remote.DisplayA)) remote.DisplayB = display; else remote.DisplayA = display;
            display.X = EffectInterpolation.Component(from.X, remote.State.X, fraction);
            display.Y = EffectInterpolation.Component(from.Y, remote.State.Y, fraction);
            display.Z = EffectInterpolation.Component(from.Z, remote.State.Z, fraction);
            EffectInterpolation.Rotation(from.Qx,from.Qy,from.Qz,from.Qw,display.Qx,display.Qy,display.Qz,display.Qw,fraction,
                out display.Qx,out display.Qy,out display.Qz,out display.Qw);
            for (int i = 0; i < display.Nodes.Length; i++)
            {
                var prior = from.Nodes[i]; var current = display.Nodes[i];
                current.LightRange = EffectInterpolation.Component(prior.LightRange,current.LightRange,fraction);
                current.X = EffectInterpolation.Component(prior.X, current.X, fraction);
                current.Y = EffectInterpolation.Component(prior.Y, current.Y, fraction);
                current.Z = EffectInterpolation.Component(prior.Z, current.Z, fraction);
                EffectInterpolation.Rotation(prior.Qx,prior.Qy,prior.Qz,prior.Qw,current.Qx,current.Qy,current.Qz,current.Qw,fraction,
                    out current.Qx,out current.Qy,out current.Qz,out current.Qw);
                current.Sx = EffectInterpolation.Component(prior.Sx, current.Sx, fraction);
                current.Sy = EffectInterpolation.Component(prior.Sy, current.Sy, fraction);
                current.Sz = EffectInterpolation.Component(prior.Sz, current.Sz, fraction);
                current.LightIntensity=EffectInterpolation.Component(prior.LightIntensity,current.LightIntensity,fraction);
                current.Width=EffectInterpolation.Component(prior.Width,current.Width,fraction);
                current.R=EffectInterpolation.Component(prior.R,current.R,fraction);current.G=EffectInterpolation.Component(prior.G,current.G,fraction);
                current.B=EffectInterpolation.Component(prior.B,current.B,fraction);current.A=EffectInterpolation.Component(prior.A,current.A,fraction);
                if (prior.VisualKind == 2 && current.VisualKind == 2 && prior.Segments.Length == current.Segments.Length)
                    for (int j = 0; j < current.Segments.Length; j++)
                        current.Segments[j] = EffectInterpolation.Component(prior.Segments[j], current.Segments[j], fraction);
            }
            return display;
        }
        private static bool Prepare(Remote remote)
        {
            var state = remote.State; var owner = Plugin.FindNetworkEnemy(state.Owner); if (owner == null && state.Kind < 32) return false;
            if (state.Kind == 8)
            {
                var catcher = owner.GetComponent<Deathcatcher>(); if (catcher == null) return false;
                var nodes=DeathcatcherNodes(catcher);if(nodes.Length!=state.Nodes.Length)throw new InvalidOperationException("Deathcatcher presentation hierarchy differs from host.");
                remote.Nodes=nodes;remote.Bindings=Bind(nodes);remote.Block=new MaterialPropertyBlock();remote.Root=catcher.gameObject;return true;
            }
            var prefab = Prefab(owner, state.Kind); if (prefab == null) return false;
            if (NativeEnemyEffectResources.IsAttached(state.Kind))
            {
                if (!attachedGuards.ContainsKey(prefab)) attachedGuards[prefab] = new NativeAttachedEffectGuard(prefab);
                remote.Root = prefab; remote.Nodes = NativeEnemyEffectResources.AttachedNodes(prefab); remote.Bindings = Bind(remote.Nodes);
                if (remote.Nodes.Length != state.Nodes.Length) throw new InvalidOperationException("Native attached attack hierarchy differs from host.");
                remote.Block = new MaterialPropertyBlock(); Apply(remote, true); return true;
            }
            var guard = new GameObject("Bloodlink inactive Fraud effect"); guard.SetActive(false); GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(prefab, guard.transform, false); instance.AddComponent<RemoteFraudAttackMarker>().Id=state.Id;
                if (state.Kind == 16 && owner.GetComponent<FleshPrison>() != null && instance.GetComponent<Light>() == null)
                {
                    var light = instance.AddComponent<Light>(); light.range = 30f;
                }
                foreach (var activator in instance.GetComponentsInChildren<ObjectActivator>(true))
                { activator.onAwake = false; activator.dontActivateOnEnable = true; activator.reactivateOnEnable = false; activator.activateOnDisable = false; activator.enabled = false; }
                foreach (var body in instance.GetComponentsInChildren<Rigidbody>(true)) { body.isKinematic = true; body.useGravity = false; }
                foreach (var force in instance.GetComponentsInChildren<ConstantForce>(true)) force.enabled = false;
                foreach (var behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour is HurtZone zone) { zone.affected = AffectedSubjects.PlayerOnly; zone.onHitPlayer = new UltrakillEvent(); zone.onHitEnemy = new UltrakillEvent(); }
                    else if (!(behaviour is RemoteFraudAttackMarker || behaviour is ULTRAKILL.Portal.PortalAwareRenderer || behaviour is ULTRAKILL.Portal.PortalAwareParticleSystem || behaviour is PortalAwareLight || behaviour is ULTRAKILL.Portal.PortalAwareRendererIgnore))
                    { behaviour.CancelInvoke(); behaviour.StopAllCoroutines(); behaviour.enabled = false; }
                }
                foreach (var agent in instance.GetComponentsInChildren<UnityEngine.AI.NavMeshAgent>(true))agent.enabled=false;
                foreach (var animator in instance.GetComponentsInChildren<Animator>(true)) { animator.fireEvents = false; animator.applyRootMotion = false; animator.enabled=false; }
                foreach (var particles in instance.GetComponentsInChildren<ParticleSystem>(true))
                { var main = particles.main; main.stopAction = ParticleSystemStopAction.None; }
                foreach (var audio in instance.GetComponentsInChildren<AudioSource>(true))
                    if (!audio.loop) { audio.playOnAwake = false; audio.enabled = false; }
                foreach (var explosion in instance.GetComponentsInChildren<Explosion>(true)) { explosion.harmless = true; explosion.damage = 0; explosion.enabled = false; }
                remote.Nodes = AuthoredNodes(prefab, instance);remote.Bindings=Bind(remote.Nodes);
                if (remote.Nodes.Length != state.Nodes.Length)throw new InvalidOperationException("Fraud attack hierarchy differs from host.");
                foreach(var collider in instance.GetComponentsInChildren<Collider>(true))collider.enabled=false;
                if (state.Kind == 9) PrepareNativeBeams(remote);
                if (state.Kind == 16)
                {
                    var insignia = instance.GetComponent<VirtueInsignia>();
                    if (insignia == null) throw new InvalidOperationException("Insignia asset has no native spell component.");
                    var damage = instance.AddComponent<RemoteInsigniaDamage>();
                    damage.Spell = insignia; remote.Spell = insignia; remote.InsigniaDamage = damage;
                    foreach (var binding in remote.Bindings)
                        if (binding.Collider != null && binding.Collider.isTrigger && binding.Target == insignia.explosion.transform)
                            binding.SafeCollider = true;
                }
                if(state.Kind==14)
                {
                    bool safe=true;
                    foreach(var script in instance.GetComponents<MonoBehaviour>())
                        if(!(script is GroundWave||script is HurtZone||script is RemoteFraudAttackMarker||
                            script is ULTRAKILL.Portal.PortalAwareRenderer||script is ULTRAKILL.Portal.PortalAwareRendererIgnore||
                            script is ULTRAKILL.Portal.PortalAwareRendererTarget)) {safe=false;break;}
                    if(safe)foreach(var binding in remote.Bindings)
                        if(binding.Target==instance.transform&&binding.Collider!=null)
                        {binding.Collider.isTrigger=true;binding.SafeCollider=true;}
                }
                remote.Root = instance; remote.OwnsRoot = true;remote.Block=new MaterialPropertyBlock();
                // Apply the first authored activation state BEFORE any physics
                // callback can see a collider from a future phase of the beam.
                Apply(remote, true);
                if (!NativeEnemyEffectResources.IsHandWeapon(state.Kind) || instance.transform.parent == guard.transform) instance.transform.SetParent(null, true);
                Plugin?.TrackReplaySpawn(instance.transform); return true;
            }
            catch { if (instance != null) UnityEngine.Object.Destroy(instance); throw; }
            finally { UnityEngine.Object.Destroy(guard); }
        }
        internal static void Update()
        {
            if (Plugin == null || !Plugin.IsConnected || Plugin.IsHost || !Plugin.Network.SceneSnapshotSyncReady) return;
            PrewarmScene();
            expired.Clear();
            foreach (var pair in remotes)
            {
                var remote = pair.Value;
                float timeout = remote.State != null ? FraudAttackCodec.PresentationTimeout(remote.State.Kind) : 1.5f;
                if ((remote.PendingRemovalAt>0&&Time.unscaledTime>=remote.PendingRemovalAt)||Time.unscaledTime - remote.Received > timeout) { expired.Add(pair.Key); continue; }
                try
                {
                    if(remote.Root==null)
                    {
                        if(Time.unscaledTime<remote.NextPrepare)continue;
                        remote.NextPrepare=Time.unscaledTime+.1f;
                        if(!Prepare(remote))continue;
                        remote.TransitionFrom=null; remote.TransitionAt=Time.unscaledTime; remote.LastReceived=Time.unscaledTime;
                    }
                    Apply(remote,false);
                }
                catch(Exception error)
                {
                    if(Time.unscaledTime>=remote.NextError)
                    {remote.NextError=Time.unscaledTime+5;Debug.LogWarning("Bloodlink Fraud presentation deferred: "+remote.State.Kind+"/"+pair.Key+": "+error.Message);}
                    ReleaseRemote(remote);
                    remote.Root=null;remote.Nodes=null;remote.Bindings=null;remote.NativeBeamNodes=null;remote.Lines.Clear();
                    remote.NextPrepare=++remote.PrepareFailures>=3?float.PositiveInfinity:Time.unscaledTime+.5f;
                }
            }
            foreach (var id in expired)
            { ReleaseRemote(remotes[id]); remotes.Remove(id); }
        }
        // Providence Pincer. A beam is not a static line: ContinuousBeam extends
        // it at 100 units/s, drags the impact ring along and its emitters leave
        // the trail of rings. Streaming the resulting geometry lost all of that
        // (late emitters, one flat colour instead of the authored gradient). The
        // replica runs the game's own beam from the replicated origin and aim;
        // the host still decides when it exists, where it points and its width.
        private static void PrepareNativeBeams(Remote remote)
        {
            var kinds = new byte[remote.Nodes.Length]; bool any = false;
            for (int i = 0; i < kinds.Length; i++)
            {
                var node = remote.Nodes[i]; if (node == null) continue;
                // The flash shockwave grows 150 units/s and fades in a fifth of a
                // second: four packets cannot describe it, its own script can.
                var flash = node.GetComponent<ScaleNFade>();
                if (flash != null) { flash.enabled = true; any = true; kinds[i] = 2; continue; }
                var beam = node.GetComponentInParent<ContinuousBeam>(true);
                if (beam == null) continue;
                any = true; kinds[i] = beam.transform == node ? (byte)1 : (byte)2;
            }
            if (!any) return;
            foreach (var binding in remote.Bindings)
            {
                if (binding.Beam == null) continue;
                // The host resolves what the beam does to enemies.
                binding.Beam.canHitEnemy = false; binding.Beam.enabled = true;
                foreach (var tracker in binding.Beam.GetComponentsInChildren<PlayOnAwakeTracker>(true)) tracker.enabled = true;
                binding.Beam.gameObject.AddComponent<ReplicaBeamMarker>();
            }
            remote.NativeBeamNodes = kinds;
        }
        private static void ApplyNativeBeam(Remote remote, NodeBinding binding, FraudAttackNode node, FraudAttackNode prior, float fraction)
        {
            var beam = binding.Beam; if (beam == null || !beam.gameObject.activeInHierarchy) return;
            float length = 0f;
            for (int i = 0; i + 5 < node.Segments.Length; i += 6)
                length += Vector3.Distance(new Vector3(node.Segments[i], node.Segments[i + 1], node.Segments[i + 2]), new Vector3(node.Segments[i + 3], node.Segments[i + 4], node.Segments[i + 5]));
            // Joined late or lost the first packets: never shorter than the host's.
            if (beam.maxDistance < length) beam.maxDistance = length;
            // Once the attack is over the Pincer shrinks its beams; the beam's own
            // update always widens back to originalWidth.
            float width = prior != null && prior.VisualKind == 2 ? EffectInterpolation.Component(prior.Width, node.Width, fraction) : node.Width;
            if (node.VisualKind == 2) beam.originalWidth = Mathf.Max(.0001f, width);
            if (binding.Renderer is LineRenderer line && line.widthMultiplier > beam.originalWidth) line.widthMultiplier = beam.originalWidth;
            if (remote.BeamsActiveAt <= 0f) remote.BeamsActiveAt = Time.unscaledTime;
        }
        private static void ApplyLine(Remote remote,int index,LineRenderer template,FraudAttackNode state,FraudAttackNode previous,float fraction,bool applyPose,bool relative,Matrix4x4 space)
        {
            // The first segment is drawn by the prefab's own LineRenderer, with its
            // native material state, alignment, texture tiling and portal-aware
            // components. Rebuilding it as a fresh LineRenderer drew the Providence
            // beam as a wide band with its ring texture stretched along the beam.
            // Extra renderers exist only for additional (portal) segments.
            if(!remote.Lines.TryGetValue(index,out var lines)){remote.Lines[index]=lines=new List<LineRenderer>();lines.Add(template);template.useWorldSpace=true;template.positionCount=2;}
            int count=state.Segments.Length/6;
            while(lines.Count<count)
            {
                var go=new GameObject("Bloodlink authoritative Pincer segment");go.layer=template.gameObject.layer;go.transform.SetParent(remote.Root.transform,false);
                var line=go.AddComponent<LineRenderer>();line.sharedMaterials=template.sharedMaterials;line.widthCurve=template.widthCurve;
                line.numCapVertices=template.numCapVertices;line.numCornerVertices=template.numCornerVertices;line.textureMode=template.textureMode;
                line.alignment=template.alignment;line.sortingLayerID=template.sortingLayerID;line.sortingOrder=template.sortingOrder;
                line.shadowCastingMode=template.shadowCastingMode;line.receiveShadows=template.receiveShadows;
                line.lightProbeUsage=template.lightProbeUsage;line.reflectionProbeUsage=template.reflectionProbeUsage;line.renderingLayerMask=template.renderingLayerMask;
                line.allowOcclusionWhenDynamic=template.allowOcclusionWhenDynamic;line.motionVectorGenerationMode=template.motionVectorGenerationMode;
                line.textureScale=template.textureScale;line.generateLightingData=template.generateLightingData;
                line.useWorldSpace=true;line.positionCount=2;lines.Add(line);
                Plugin?.TrackReplaySpawn(go.transform);
            }
            var player = state.BeamDamage > 0 && Time.unscaledTime >= remote.NextBeamDamage
                ? MonoSingleton<NewMovement>.Instance : null;
            for(int i=0;i<lines.Count;i++)
            {
                var line=lines[i];
                if (applyPose)
                {
                    if(line.gameObject.layer!=template.gameObject.layer)line.gameObject.layer=template.gameObject.layer;
                    line.enabled=i<count&&template.gameObject.activeInHierarchy;
                }
                if(i>=count)continue;int offset=i*6;
                if (!applyPose && player == null) continue;
                var a=new Vector3(state.Segments[offset],state.Segments[offset+1],state.Segments[offset+2]);
                var b=new Vector3(state.Segments[offset+3],state.Segments[offset+4],state.Segments[offset+5]);
                // Segment count changes mark a portal/topology change. Snap
                // that change instead of drawing a diagonal across two rooms.
                if(previous!=null&&previous.VisualKind==2&&previous.Segments.Length==state.Segments.Length)
                {
                    a=Vector3.Lerp(new Vector3(previous.Segments[offset],previous.Segments[offset+1],previous.Segments[offset+2]),a,fraction);
                    b=Vector3.Lerp(new Vector3(previous.Segments[offset+3],previous.Segments[offset+4],previous.Segments[offset+5]),b,fraction);
                }
                if(relative){a=space.MultiplyPoint3x4(a);b=space.MultiplyPoint3x4(b);}
                if (applyPose)
                {
                    line.SetPosition(0,a);line.SetPosition(1,b);
                    line.widthMultiplier=previous!=null&&previous.VisualKind==2?EffectInterpolation.Component(previous.Width,state.Width,fraction):state.Width;
                    var color=previous!=null&&previous.VisualKind==2
                        ?Color.Lerp(new Color(previous.R,previous.G,previous.B,previous.A),new Color(state.R,state.G,state.B,state.A),fraction)
                        :new Color(state.R,state.G,state.B,state.A);
                    // Writing one colour erases the authored gradient: only do it
                    // when the host's line really changed colour.
                    var shown=line.startColor;
                    if(Mathf.Abs(shown.r-color.r)+Mathf.Abs(shown.g-color.g)+Mathf.Abs(shown.b-color.b)+Mathf.Abs(shown.a-color.a)>.02f)line.startColor=line.endColor=color;
                }
                if(!line.enabled||state.Width<=.0001f||(state.Flags&1)==0||state.BeamDamage<=0||Time.timeScale<=0||
                    ULTRAKILL.Bloodlink.Levels.SceneLoadPatch.BlocksSharedWorldSimulation||player==null||player.dead||player.hurtInvincibility>0||Time.unscaledTime<remote.NextBeamDamage)continue;
                float radius=Mathf.Clamp(state.BeamRadius+.72f,.75f,3f);
                if(SegmentDistance(player.transform.position+Vector3.up*.9f,a,b)>radius*radius)continue;
                remote.NextBeamDamage=Time.unscaledTime+.5f;
                player.GetHurt(Mathf.Clamp(state.BeamDamage,1,200),true,1f,false,false,.35f,true);
            }
        }
        private static void Apply(Remote remote, bool initial)
        {
            var state = remote.State;
            if (state.Kind == 16 && remote.Root != null)
            {
                var damage = remote.InsigniaDamage;
                if (damage != null) damage.Damage = Mathf.RoundToInt(state.Progress * 10000f);
            }
            if (remote.Nodes == null || remote.Nodes.Length != state.Nodes.Length) return;
            bool newState=initial||remote.AppliedRevision!=state.Revision;
            var previous = !initial && remote.TransitionFrom!=null && remote.TransitionFrom.Kind==state.Kind && remote.TransitionFrom.Nodes.Length==state.Nodes.Length &&
                remote.TransitionFrom.OwnerRelative==state.OwnerRelative ? remote.TransitionFrom : null;
            float fraction = previous==null?1:EffectInterpolation.Fraction(Time.unscaledTime,remote.TransitionAt,remote.TransitionInterval);
            bool relative = state.OwnerRelative && state.Kind != 8;
            var space = Matrix4x4.identity; var spaceRotation = Quaternion.identity;
            if (relative)
            {
                // Owner-relative poses follow the local replica every frame.
                var owner = Plugin.FindNetworkEnemy(state.Owner);
                if (owner == null) return;
                var anchor = NativeEnemyEffectResources.IsHandWeapon(state.Kind) ? NativeEnemyEffectResources.Hand(owner, state.Progress > .5f) : owner.transform;
                if (anchor == null) return;
                // Real parenting: the hand moves after this update (animation), and a
                // weapon placed by hand every frame would trail it.
                if (anchor != owner.transform && remote.Root.transform.parent != anchor) remote.Root.transform.SetParent(anchor, true);
                space = anchor.localToWorldMatrix; spaceRotation = anchor.rotation;
            }
            bool applyPose = newState || !remote.PoseSettled || relative;
            if (applyPose && state.Kind != 8)
            {
                var rootPosition = previous==null?new Vector3(state.X,state.Y,state.Z):Vector3.Lerp(new Vector3(previous.X,previous.Y,previous.Z),new Vector3(state.X,state.Y,state.Z),fraction);
                var rootRotation = previous==null?new Quaternion(state.Qx,state.Qy,state.Qz,state.Qw):Quaternion.Slerp(new Quaternion(previous.Qx,previous.Qy,previous.Qz,previous.Qw),new Quaternion(state.Qx,state.Qy,state.Qz,state.Qw),fraction);
                if (relative) { rootPosition = space.MultiplyPoint3x4(rootPosition); rootRotation = spaceRotation * rootRotation; }
                remote.Root.transform.SetPositionAndRotation(rootPosition, rootRotation);
            }
            for (int i = state.Kind == 8 ? 1 : 0; i < remote.Nodes.Length; i++)
            {
                var target = remote.Nodes[i]; if (target == null) continue; var node = state.Nodes[i];
                byte nativeBeam = remote.NativeBeamNodes != null ? remote.NativeBeamNodes[i] : (byte)0;
                if (nativeBeam == 2) continue;
                var prior = previous==null?null:previous.Nodes[i];
                if (applyPose)
                {
                    if(target.gameObject.layer!=node.Layer)target.gameObject.layer=node.Layer;
                    if (i != 0)
                    {
                        target.localPosition = prior==null?new Vector3(node.X,node.Y,node.Z):Vector3.Lerp(new Vector3(prior.X,prior.Y,prior.Z),new Vector3(node.X,node.Y,node.Z),fraction);
                        target.localRotation = prior==null?new Quaternion(node.Qx,node.Qy,node.Qz,node.Qw):Quaternion.Slerp(new Quaternion(prior.Qx,prior.Qy,prior.Qz,prior.Qw),new Quaternion(node.Qx,node.Qy,node.Qz,node.Qw),fraction);
                    }
                    target.localScale = prior==null?new Vector3(node.Sx,node.Sy,node.Sz):Vector3.Lerp(new Vector3(prior.Sx,prior.Sy,prior.Sz),new Vector3(node.Sx,node.Sy,node.Sz),fraction);
                    bool active = (node.Flags & 1) != 0;
                    if (target.gameObject.activeSelf != active) target.gameObject.SetActive(active);
                }
                if (nativeBeam == 1) { ApplyNativeBeam(remote, remote.Bindings[i], node, prior, fraction); continue; }
                var binding=remote.Bindings[i];var renderer=binding.Renderer; if (renderer != null && newState) renderer.enabled = (node.Flags & 2) != 0;
                if(newState&&renderer is SpriteRenderer sprite&&node.VisualKind==1)
                {
                    sprite.color=new Color(node.R,node.G,node.B,node.A);
                    // The prison paints its warning flash by the attack that follows, light included.
                    if(state.Kind==(byte)NativeEnemyEffectKind.FleshPrisonAttackWindUp&&binding.Light!=null)binding.Light.color=sprite.color;
                    if (state.Kind == 16 && remote.Spell != null)
                        sprite.sprite = node.SpriteVariant == 1 ? remote.Spell.predictiveVersion :
                            node.SpriteVariant == 2 ? remote.Spell.multiVersion : binding.DefaultSprite;
                }
                if(renderer is LineRenderer line)
                {
                    if(node.VisualKind==2)
                    {
                        ApplyLine(remote,i,line,node,prior,fraction,applyPose,relative,space);
                    }
                    else if(newState&&remote.Lines.TryGetValue(i,out var staleLines))
                        foreach(var stale in staleLines)if(stale!=null)stale.enabled=false;
                }
                // Pincer damage is requested from the authoritative beam
                // history in ApplyLine. Do not also let a native HurtZone on
                // the cosmetic replica submit a second request for the same hit.
                if(renderer!=null&&(node.VisualKind==3||node.VisualKind==4)&&applyPose&&remote.Block!=null)
                {
                    var color=new Color(node.R,node.G,node.B,node.A);
                    if(prior!=null&&prior.VisualKind==node.VisualKind)color=Color.Lerp(new Color(prior.R,prior.G,prior.B,prior.A),color,fraction);
                    renderer.GetPropertyBlock(remote.Block);remote.Block.SetColor(node.VisualKind==3?"_Color":"_Tint",color);renderer.SetPropertyBlock(remote.Block);
                }
                var collider = binding.Collider; if (collider != null && state.Kind != 8 && state.Kind != 9 && newState) collider.enabled = binding.SafeCollider && (node.Flags & 32) != 0;
                var hurt = binding.Hurt; if (hurt != null && state.Kind != 8 && state.Kind != 9 && newState) hurt.enabled = binding.SafeCollider && (node.Flags & 64) != 0;
                if (hurt != null && newState && (node.HurtFlags & 1) != 0)
                {
                    hurt.setDamage = node.HurtDamage; hurt.hurtCooldown = node.HurtCooldown; hurt.hardDamagePercentage = node.HurtHardDamage; hurt.bounceForce = node.HurtBounce;
                    hurt.ignoreDashingPlayer = (node.HurtFlags & 2) != 0; hurt.ignoreInvincibility = (node.HurtFlags & 4) != 0; hurt.trigger = (node.HurtFlags & 8) != 0;
                }
                var particles = binding.Particles;
                if (particles != null && newState)
                {
                    bool playing = (node.Flags & 4) != 0;
                    if (playing && !particles.isPlaying) particles.Play(false); else if (!playing && particles.isPlaying) particles.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                    var emission = particles.emission; emission.enabled = (node.Flags & 8) != 0;
                }
                var light = binding.Light; if(light!=null&&applyPose){if(newState)light.enabled=(node.Flags&16)!=0;light.intensity=prior==null?node.LightIntensity:EffectInterpolation.Component(prior.LightIntensity,node.LightIntensity,fraction);light.range=prior==null?node.LightRange:EffectInterpolation.Component(prior.LightRange,node.LightRange,fraction);}
            }
            // One line per attack, taken while the beams are really out.
            if(remote.BeamsActiveAt>0f&&!remote.BeamsLogged&&Time.unscaledTime-remote.BeamsActiveAt>.4f)
            {
                remote.BeamsLogged=true;
                int playing=0,particles=0,alive=0;float reach=0f,width=0f;
                foreach(var b in remote.Bindings)
                {
                    if(b.Particles!=null){particles++;alive+=b.Particles.particleCount;if(b.Particles.isPlaying)playing++;}
                    if(b.Beam!=null){reach=Mathf.Max(reach,b.Beam.maxDistance);if(b.Renderer is LineRenderer drawn)width=Mathf.Max(width,drawn.widthMultiplier);}
                }
                Plugin.LogPresentationWarning("[Pincer] firing: emitters="+playing+"/"+particles+" particles="+alive+" reach="+reach.ToString("F1")+" width="+width.ToString("F2")+" relative="+state.OwnerRelative);
            }
            remote.AppliedRevision=state.Revision;
            remote.PoseSettled = fraction >= 1f;
            if (state.Kind == 8 && newState)
            {
                var catcher = remote.Root.GetComponent<Deathcatcher>();
                if (catcher != null && catcher.chargeSphere != null && remote.Block != null)
                { catcher.chargeSphere.GetPropertyBlock(remote.Block, 0); remote.Block.SetFloat("_Opacity", 1f - state.Progress); catcher.chargeSphere.SetPropertyBlock(remote.Block, 0); }
            }
        }
    }

    [HarmonyPatch(typeof(Deathcatcher), "Start")]
    internal static class FraudDeathcatcherPresentationPatch
    { private static void Postfix(Deathcatcher __instance) => FraudAttackSync.Register(__instance); }
    [HarmonyPatch(typeof(Drone), nameof(Drone.ShootSecondary))]
    internal static class FraudDroneSecondaryPresentationPatch
    { private static void Postfix(Drone __instance) => FraudAttackSync.RegisterDronePincer(__instance); }

    [HarmonyPatch]
    internal static class FraudAttackInstantiationPatch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var name in new[] { "BowUpShoot", "BowForwardShoot", "WaveClapShoot", "DustHands" }) yield return AccessTools.Method(typeof(Geryon), name);
            yield return AccessTools.EnumeratorMoveNext(AccessTools.Method(typeof(Geryon), "SpawnBeamCoroutine"));
            yield return AccessTools.Method(typeof(Deathcatcher), "Update");
            yield return AccessTools.Method(typeof(Drone), nameof(Drone.ShootSecondary));
            yield return AccessTools.Method(typeof(MaliciousFace),"BeamFire");
            yield return AccessTools.Method(typeof(MaliciousFace),"BeamChargeEnd");
            yield return AccessTools.Method(typeof(MirrorReaper),"Teleport",new[]{typeof(Vector3)});
            yield return AccessTools.Method(typeof(MirrorReaper),nameof(MirrorReaper.TeleportNow));
        }
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var instantiate = AccessTools.Method(typeof(FraudAttackSync), nameof(FraudAttackSync.Instantiate));
            FieldInfo owner = null;
            if (!typeof(MonoBehaviour).IsAssignableFrom(__originalMethod.DeclaringType))
            {
                foreach (var field in AccessTools.GetDeclaredFields(__originalMethod.DeclaringType))
                    if (field.FieldType == typeof(Geryon) || field.FieldType == typeof(Deathcatcher) || field.FieldType == typeof(Drone)) { owner = field; break; }
                if (owner == null) throw new InvalidOperationException("Could not identify native Fraud coroutine owner.");
            }
            return FraudInstantiationInstructions.Rewrite(instructions, typeof(UnityEngine.Object), instantiate, owner);
        }
    }
}
