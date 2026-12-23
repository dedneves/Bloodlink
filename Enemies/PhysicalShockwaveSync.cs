using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class RemoteShockwaveMarker : MonoBehaviour
    {
        private Renderer[] renderers = Array.Empty<Renderer>();
        private readonly List<Material> scratch = new List<Material>();
        private readonly OwnedEffectResources<Material> materials = new OwnedEffectResources<Material>();

        internal void Prepare()
        {
            renderers = GetComponentsInChildren<Renderer>(true);
            foreach (var renderer in renderers)
            {
                scratch.Clear(); renderer.GetSharedMaterials(scratch);
                foreach (var material in scratch) materials.RegisterAuthored(material);
            }
        }
        internal void CaptureMaterials()
        {
            foreach (var renderer in renderers) CaptureMaterial(renderer);
        }
        internal void CaptureMaterial(Renderer renderer)
        {
            if (renderer == null) return;
            scratch.Clear(); renderer.GetSharedMaterials(scratch);
            foreach (var material in scratch) materials.Observe(material);
        }
        private void OnDestroy()
        {
            CaptureMaterials();
            foreach (var material in materials.Owned) if (material != null) Destroy(material);
            materials.Clear(); scratch.Clear();
            PhysicalShockwaveSync.Forget(this);
        }
    }

    internal static class PhysicalShockwaveSync
    {
        private static uint sequence;
        private sealed class PendingWave
        {
            internal string Name;
            internal Vector3 Position, Scale;
            internal Quaternion Rotation;
            internal float Speed, MaxSize, Force, Received, GameReceived;
            internal int Damage;
            internal bool IgnoreDash;
            internal EnemyType Type;
        }
        private static readonly Queue<PendingWave> pending = new Queue<PendingWave>();
        private static readonly AttackRevisionWindow received = new AttackRevisionWindow();
        private static float nextRetry, nextFailureWarning;
        private static float nextLookup;
        private static readonly Dictionary<string,PhysicalShockwave> prefabs=new Dictionary<string,PhysicalShockwave>(StringComparer.Ordinal);
        private static readonly HashSet<RemoteShockwaveMarker> instances = new HashSet<RemoteShockwaveMarker>();
        internal static void Forget(RemoteShockwaveMarker marker) => instances.Remove(marker);
        internal static void Reset()
        {
            foreach (var marker in instances) if (marker != null) UnityEngine.Object.Destroy(marker.gameObject);
            instances.Clear(); sequence=0;nextLookup=nextRetry=0;prefabs.Clear(); pending.Clear(); received.Clear();
        }
        private static string Name(string name)=>name!=null&&name.EndsWith("(Clone)",StringComparison.Ordinal)?name.Substring(0,name.Length-7).TrimEnd():name??"";
        internal static void Publish(PhysicalShockwave wave)
        {
            var p=BloodlinkPlugin.Instance;
            if(p==null||!p.IsConnected||!p.IsHost||p.Network.Players.Count<=1||wave==null||!wave.enemy||wave.GetComponent<RemoteShockwaveMarker>()!=null)return;
            string name=Name(wave.name);if(name.Length>128)return;
            if(++sequence==0)sequence=1;
            using(var m=new MemoryStream())using(var w=new BinaryWriter(m))
            {
                w.Write(sequence);w.Write(name);var v=wave.transform.position;var q=wave.transform.rotation;var s=wave.transform.localScale;
                w.Write(v.x);w.Write(v.y);w.Write(v.z);w.Write(q.x);w.Write(q.y);w.Write(q.z);w.Write(q.w);
                w.Write(s.x);w.Write(s.y);w.Write(s.z);w.Write(wave.speed);w.Write(wave.maxSize);w.Write(wave.force);w.Write(wave.damage);
                w.Write(wave.ignorePlayerDash);w.Write((int)wave.enemyType);
                p.Network.BroadcastReliable(MessageType.PhysicalShockwave,m.ToArray());
            }
        }
        internal static void Receive(uint sender,byte[] bytes)
        {
            var p=BloodlinkPlugin.Instance;
            if(p==null||!p.IsConnected||p.IsHost||sender!=1||bytes==null||bytes.Length>1024)return;
            using(var m=new MemoryStream(bytes,false))using(var r=new BinaryReader(m))
            {
                uint seq=r.ReadUInt32();string name=r.ReadString();
                var v=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());var q=new Quaternion(r.ReadSingle(),r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                var s=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());float speed=r.ReadSingle(),max=r.ReadSingle(),force=r.ReadSingle();
                int damage=r.ReadInt32();bool ignore=r.ReadBoolean();var type=(EnemyType)r.ReadInt32();
                if(seq==0||name.Length>128||m.Position!=m.Length||!Finite(v.x)||!Finite(v.y)||!Finite(v.z)||v.sqrMagnitude>1e10f||
                    !Finite(q.x)||!Finite(q.y)||!Finite(q.z)||!Finite(q.w)||Quaternion.Dot(q,q)<.25f||Quaternion.Dot(q,q)>4f||
                    !Finite(s.x)||!Finite(s.y)||!Finite(s.z)||s.sqrMagnitude>1e8f||!Finite(speed)||Mathf.Abs(speed)>10000||
                    !Finite(max)||max<0||max>100000||!Finite(force)||Mathf.Abs(force)>100000||damage<0||damage>10000||!Enum.IsDefined(typeof(EnemyType),type))
                    throw new InvalidDataException("Invalid physical shockwave.");
                if (!received.Accept(seq, 1)) return;
                var state = new PendingWave { Name = name, Position = v, Rotation = q, Scale = s,
                    Speed = speed, MaxSize = max, Force = force, Damage = damage, IgnoreDash = ignore,
                    Type = type, Received = Time.unscaledTime, GameReceived = Time.time };
                if (!TrySpawn(state) && pending.Count < 64) pending.Enqueue(state);
            }
        }
        internal static void Update()
        {
            var p = BloodlinkPlugin.Instance;
            if (p == null || !p.IsConnected || p.IsHost || !p.Network.SceneSnapshotSyncReady ||
                pending.Count == 0 || Time.unscaledTime < nextRetry) return;
            nextRetry = Time.unscaledTime + .1f;
            int attempts = Math.Min(4, pending.Count);
            while (attempts-- > 0)
            {
                var state = pending.Dequeue();
                if (Time.unscaledTime - state.Received > 1.5f) continue;
                if (!TrySpawn(state)) pending.Enqueue(state);
            }
        }
        private static bool TrySpawn(PendingWave state)
        {
            if (BloodlinkPlugin.Instance == null || !BloodlinkPlugin.Instance.Network.SceneSnapshotSyncReady) return false;
            if (!ShockwaveSpawnTiming.TryAdvance(state.Scale.x, state.Scale.z, state.Speed,
                Mathf.Max(0, Time.time - state.GameReceived), state.MaxSize, out var scaleX, out var scaleZ)) return true;
            if (!prefabs.TryGetValue(state.Name, out var prefab) || prefab == null)
            {
                if (Time.unscaledTime >= nextLookup)
                {
                    nextLookup = Time.unscaledTime + .5f;
                    foreach (var candidate in ULTRAKILL.Bloodlink.Core.AssetCatalog.Get<PhysicalShockwave>(true))
                        if (candidate != null && !candidate.gameObject.scene.IsValid()) prefabs[Name(candidate.name)] = candidate;
                }
                prefabs.TryGetValue(state.Name, out prefab);
            }
            if (prefab == null) return false;
            // Prepare under an inactive parent so authored OnEnable listeners
            // cannot run before the damage/ownership policy has been applied.
            var guard = new GameObject("Bloodlink inactive shockwave"); guard.SetActive(false);
            GameObject go = null;
            try
            {
                go = UnityEngine.Object.Instantiate(prefab.gameObject, state.Position, state.Rotation, guard.transform);
                var marker = go.AddComponent<RemoteShockwaveMarker>(); marker.Prepare(); instances.Add(marker);
                go.transform.localScale = new Vector3(scaleX, state.Scale.y, scaleZ);
                var wave = go.GetComponent<PhysicalShockwave>();
                wave.soundEffect = null;
                wave.speed = state.Speed; wave.maxSize = state.MaxSize; wave.force = state.Force; wave.damage = state.Damage;
                wave.enemy = true; wave.enemyType = state.Type; wave.ignorePlayerDash = state.IgnoreDash;
                wave.hasHurtPlayer = false; wave.noDamageToEnemy = true;
                foreach (var activation in go.GetComponentsInChildren<ObjectActivator>(true))
                {
                    activation.onAwake = false; activation.dontActivateOnEnable = true;
                    activation.reactivateOnEnable = false; activation.activateOnDisable = false;
                    activation.CancelInvoke(); activation.enabled = false;
                }
                go.transform.SetParent(null, true); go.SetActive(true);
                return true;
            }
            catch (Exception error)
            {
                if (go != null) UnityEngine.Object.Destroy(go);
                if (Time.unscaledTime >= nextFailureWarning)
                {
                    nextFailureWarning = Time.unscaledTime + 5f;
                    BloodlinkPlugin.Instance?.LogPresentationWarning("Remote shockwave visual failed: " + error.Message);
                }
                return true; // A malformed prefab is not retried every frame.
            }
            finally { UnityEngine.Object.Destroy(guard); }
        }
        private static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
    }

    [HarmonyPatch(typeof(PhysicalShockwave),"Start")]
    internal static class PhysicalShockwaveSpawnPatch
    {private static void Postfix(PhysicalShockwave __instance)=>PhysicalShockwaveSync.Publish(__instance);}

    // ScaleNFade creates an instance material through Renderer.material in Start.
    // Native fade/destruction does not release that allocation. Capture it while
    // the child is still alive; the wave marker releases only non-authored data.
    [HarmonyPatch(typeof(ScaleNFade),"Start")]
    internal static class RemoteShockwaveMaterialOwnershipPatch
    {
        private static void Postfix(ScaleNFade __instance)
        {
            var plugin=BloodlinkPlugin.Instance;
            if(plugin==null||!plugin.IsConnected||plugin.IsHost)return;
            __instance.GetComponentInParent<RemoteShockwaveMarker>(true)?.CaptureMaterial(__instance.rend);
        }
    }

    [HarmonyPatch(typeof(PhysicalShockwave),"CheckCollision")]
    internal static class RemoteShockwaveCollisionPatch
    {
        private static bool Prefix(PhysicalShockwave __instance,Collider col)
        {
            if(__instance.GetComponent<RemoteShockwaveMarker>()==null)return true;
            var player=MonoSingleton<NewMovement>.Instance;
            // A cosmetic remote wave cannot create a second host damage request
            // against enemies, props or another player's visual representation.
            return col!=null&&player!=null&&col.gameObject==player.gameObject;
        }
    }
}
