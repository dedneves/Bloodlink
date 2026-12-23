using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    internal sealed class RemotePrimeEffectMarker : MonoBehaviour
    {
        private float remaining=10f;
        private void Update()
        {
            bool suspended=MonoSingleton<OptionsManager>.TryGetInstance(out var options)&&options!=null&&
                RemoteExplosionLifetimePolicy.SuspendCleanup(options.paused,options.pauseMenu!=null&&options.pauseMenu.activeInHierarchy);
            remaining-=RemoteExplosionLifetimePolicy.CleanupStep(Time.deltaTime,Time.unscaledDeltaTime,suspended);
            if(remaining<=0)Destroy(gameObject);
        }
    }
    internal static class PrimeAttackEffectSync
    {
        private sealed class Effect {internal uint Enemy,Sequence;internal byte Kind;internal int Limb;internal Vector3 Point,From;internal float Duration,Received;}
        private static readonly OrderedEffectQueue<Effect> pending=new OrderedEffectQueue<Effect>(128);
        private static readonly Func<Effect,bool> applyPending=TryApply;
        private static float nextFailureWarning;
        private static readonly Dictionary<uint,List<GameObject>> snakes=new Dictionary<uint,List<GameObject>>();
        private static readonly Dictionary<uint,GameObject> charges=new Dictionary<uint,GameObject>();
        private static readonly Dictionary<uint,GameObject> explosionCharges=new Dictionary<uint,GameObject>();
        private static uint sequence,lastReceived;
        internal static void Reset()
        {
            foreach(var list in snakes.Values)foreach(var go in list)if(go!=null)UnityEngine.Object.Destroy(go);
            foreach(var go in charges.Values)if(go!=null)UnityEngine.Object.Destroy(go);
            foreach(var go in explosionCharges.Values)if(go!=null)UnityEngine.Object.Destroy(go);
            snakes.Clear();charges.Clear();explosionCharges.Clear();pending.Clear();sequence=lastReceived=0;
        }
        // Runs inside native boss methods: a presentation failure must not abort them.
        internal static void Publish(MonoBehaviour boss,byte kind,int limb=0,Vector3 point=default,Vector3 from=default)
        {
            try { PublishEffect(boss,kind,limb,point,from); }
            catch(Exception error)
            {
                if(Time.unscaledTime<nextFailureWarning)return;nextFailureWarning=Time.unscaledTime+5f;
                BloodlinkPlugin.Instance?.LogPresentationWarning("Prime effect "+kind+" not sent: "+error.Message);
            }
        }
        private static void PublishEffect(MonoBehaviour boss,byte kind,int limb,Vector3 point,Vector3 from)
        {
            var p=BloodlinkPlugin.Instance;if(p==null||!p.IsConnected||!p.IsHost||p.Network.Players.Count<=1||boss==null)return;
            var enemy=boss.GetComponent<EnemyIdentifier>();if(enemy==null)return;
            var enemyId=p.GetEnemyNetworkId(enemy);if(enemyId==0)return;
            if(++sequence==0)sequence=1;
            float duration=.75f;var sisyphus=boss as SisyphusPrime;var activator=sisyphus!=null&&sisyphus.sparkleExplosion!=null?sisyphus.sparkleExplosion.GetComponent<ObjectActivator>():null;
            if(activator!=null)duration=Mathf.Clamp(activator.delay/Mathf.Max(.01f,enemy.totalSpeedModifier),.05f,15);
            p.Network.BroadcastReliable(MessageType.PrimeAttackEffect, PrimeAttackEffectCodec.Encode(new PrimeAttackEffectData
            {Sequence=sequence,Enemy=enemyId,Kind=kind,Limb=limb,
                X=point.x,Y=point.y,Z=point.z,FromX=from.x,FromY=from.y,FromZ=from.z,Duration=duration}));
        }
        internal static void Receive(uint sender,byte[] bytes)
        {
            var p=BloodlinkPlugin.Instance;if(p==null||!p.IsConnected||p.IsHost||sender!=1)return;
            var value=PrimeAttackEffectCodec.Decode(bytes);
            var e=new Effect{Sequence=value.Sequence,Enemy=value.Enemy,Kind=value.Kind,Limb=value.Limb,
                Point=new Vector3(value.X,value.Y,value.Z),From=new Vector3(value.FromX,value.FromY,value.FromZ),Duration=value.Duration,Received=Time.unscaledTime};
            if(lastReceived!=0&&unchecked((int)(e.Sequence-lastReceived))<=0)return;lastReceived=e.Sequence;
            pending.Enqueue(e.Enemy,e,Time.unscaledTime);
        }
        internal static void Update()
        {
            var p=BloodlinkPlugin.Instance;if(p==null||!p.IsConnected||p.IsHost)return;
            pending.Process(Time.unscaledTime,1f,16,applyPending);
        }
        private static bool TryApply(Effect e)
        {
            try { return Apply(e); }
            catch (Exception error)
            {
                if (Time.unscaledTime >= nextFailureWarning)
                {
                    nextFailureWarning=Time.unscaledTime+5f;
                    BloodlinkPlugin.Instance?.LogPresentationWarning("Prime effect discarded after presentation failure: "+error.Message);
                }
                return true;
            }
        }
        private static GameObject Visual(GameObject prefab,Vector3 position,Quaternion rotation,Transform parent=null,bool keepPhysics=false)
        {
            if(prefab==null)return null;
            var guard=new GameObject("Bloodlink inactive Prime effect");guard.SetActive(false);
            try
            {
                var go=UnityEngine.Object.Instantiate(prefab,guard.transform,false);go.AddComponent<RemotePrimeEffectMarker>();
                go.transform.SetPositionAndRotation(position,rotation);
                foreach(var explosion in go.GetComponentsInChildren<Explosion>(true))
                {
                    explosion.enabled=false;explosion.harmless=true;explosion.damage=0;
                    foreach(var renderer in explosion.GetComponentsInChildren<Renderer>(true))renderer.enabled=false;
                }
                if(!keepPhysics)foreach(var col in go.GetComponentsInChildren<Collider>(true))col.enabled=false;
                foreach(var swing in go.GetComponentsInChildren<SwingCheck2>(true)){swing.damaging=false;swing.enabled=false;}
                foreach(var activation in go.GetComponentsInChildren<ObjectActivator>(true)){activation.onAwake=false;activation.dontActivateOnEnable=true;activation.reactivateOnEnable=false;activation.activateOnDisable=false;activation.CancelInvoke();activation.enabled=false;}
                foreach(var wave in go.GetComponentsInChildren<PhysicalShockwave>(true))wave.enabled=false;
                foreach(var projectile in go.GetComponentsInChildren<Projectile>(true))projectile.enabled=false;
                // Host world-audio events already carry these one-shots. Keep
                // authored loops, but do not play and relay a second copy.
                foreach(var audio in go.GetComponentsInChildren<AudioSource>(true))
                    if(!audio.loop){audio.playOnAwake=false;audio.Stop();audio.enabled=false;}
                go.transform.SetParent(parent,true);go.SetActive(true);Core.BloodlinkPlugin.Instance?.TrackReplaySpawn(go.transform);return go;
            }
            finally{UnityEngine.Object.Destroy(guard);}
        }
        private static Quaternion FaceCamera(Vector3 position)
        {
            var camera=MonoSingleton<CameraController>.Instance;
            var forward=camera!=null?camera.transform.position-position:Vector3.forward;
            return forward.sqrMagnitude>.0001f?Quaternion.LookRotation(forward):Quaternion.identity;
        }
        private static Quaternion FlatRotation(Vector3 direction,Quaternion fallback)
        {
            direction.y=0f;
            return direction.sqrMagnitude>.0001f?Quaternion.LookRotation(direction.normalized,Vector3.up):fallback;
        }
        private static bool Apply(Effect e)
        {
            var p=BloodlinkPlugin.Instance;if(p==null||!p.Network.SceneSnapshotSyncReady)return false;
            var enemy=p.FindNetworkEnemy(e.Enemy);if(enemy==null)return false;
            var boss=enemy.GetComponent<SisyphusPrime>();
            var minos=enemy.GetComponent<MinosPrime>();
            if(boss==null&&minos==null)return true;
            var pivot=boss!=null?boss.aimingBone:minos.aimingBone;
            var limbs=boss!=null?boss.swingLimbs:minos.swingLimbs;
            var snake=boss!=null?boss.swingSnake:minos.swingSnake;
            var charge=boss!=null?boss.projectileCharge:minos.projectileCharge;
            var attackTrail=boss!=null?boss.attackTrail:minos.attackTrail;
            var rubble=boss!=null?boss.rubble:minos.rubble;
            var bigRubble=boss!=null?boss.bigRubble:minos.bigRubble;
            var parryFlash=boss!=null?boss.parryableFlash:minos.parryableFlash;
            var warningFlash=boss!=null?boss.warningFlash:minos.warningFlash;
            int chargeHand=minos!=null?0:1;
            if(e.Kind==1&&boss!=null)
            {
                var go=Visual(boss.sparkleExplosion,e.Point,Quaternion.identity);
                if(go!=null){var line=go.GetComponentInChildren<LineRenderer>(true);if(line!=null){line.positionCount=2;line.SetPosition(0,e.Point);line.SetPosition(1,e.From);}UnityEngine.Object.Destroy(go,Mathf.Max(.05f,e.Duration-(Time.unscaledTime-e.Received))+.15f);}
            }
            else if((e.Kind==2||e.Kind==13)&&limbs!=null&&e.Limb<limbs.Length&&pivot!=null)
            {
                var go=Visual(snake,pivot.position+enemy.transform.forward*4,Quaternion.identity,enemy.transform);
                if(go!=null)
                {
                    if(minos!=null&&go.transform.childCount>0)
                    {
                        var child=go.transform.GetChild(0);
                        if(e.Kind==13)child.rotation=Quaternion.LookRotation(Vector3.up);
                        else if((e.From-child.position).sqrMagnitude>.0001f)child.LookAt(e.From);
                    }
                    var trail=go.GetComponentInChildren<AttackTrail>(true);
                    if(trail!=null&&e.Kind!=13){trail.target=limbs[e.Limb];trail.pivot=pivot;}
                    if(!snakes.TryGetValue(e.Enemy,out var list))snakes[e.Enemy]=list=new List<GameObject>();
                    if(list.Count>=16){UnityEngine.Object.Destroy(list[0]);list.RemoveAt(0);}list.Add(go);UnityEngine.Object.Destroy(go,4);
                }
            }
            else if(e.Kind==3)
            {if(snakes.TryGetValue(e.Enemy,out var list)){foreach(var go in list)if(go!=null)UnityEngine.Object.Destroy(go,.1f);snakes.Remove(e.Enemy);}}
            else if(e.Kind==4)
            {
                if(charges.TryGetValue(e.Enemy,out var old)&&old!=null)UnityEngine.Object.Destroy(old);
                if(limbs!=null&&limbs.Length>chargeHand&&limbs[chargeHand]!=null){var hand=limbs[chargeHand];var go=Visual(charge,hand.position,hand.rotation,hand);if(go!=null){charges[e.Enemy]=go;UnityEngine.Object.Destroy(go,5);}}
            }
            else if(e.Kind==5)
            {if(charges.TryGetValue(e.Enemy,out var go)&&go!=null)UnityEngine.Object.Destroy(go);charges.Remove(e.Enemy);}
            else if(e.Kind==6)
            {
                var go=minos==null?Visual(attackTrail,e.From,Quaternion.identity):null;
                if(go!=null){var line=go.GetComponentInChildren<LineRenderer>();if(line!=null){line.positionCount=2;line.SetPosition(0,e.From);line.SetPosition(1,e.Point);}UnityEngine.Object.Destroy(go,.5f);}
                var debris=rubble;
                var distance=Vector3.Distance(e.From,e.Point);
                if(debris!=null&&distance>.01f)
                {
                    for(float travelled=0f;travelled<distance;travelled+=3f)
                    {
                        var sample=Vector3.Lerp(e.From,e.Point,travelled/distance);
                        if(Physics.Raycast(sample+Vector3.up,Vector3.down,out var hit,3f,LayerMaskDefaults.Get(LMD.Environment)))
                            Visual(debris,hit.point,Quaternion.Euler(0f,UnityEngine.Random.Range(0,360),0f),null,true);
                    }
                }
                var camera=MonoSingleton<CameraController>.Instance;if(camera!=null)camera.CameraShake(.5f);
            }
            else if(e.Kind==7&&boss!=null)
            {
                if(explosionCharges.TryGetValue(e.Enemy,out var old)&&old!=null)UnityEngine.Object.Destroy(old);
                var bone=pivot;
                var go=Visual(boss.explosionChargeEffect,bone!=null?bone.position:enemy.transform.position,bone!=null?bone.rotation:enemy.transform.rotation);
                if(go!=null){explosionCharges[e.Enemy]=go;UnityEngine.Object.Destroy(go,5);}
            }
            else if(e.Kind==8)
            {
                if(explosionCharges.TryGetValue(e.Enemy,out var go)&&go!=null)UnityEngine.Object.Destroy(go);
                explosionCharges.Remove(e.Enemy);
            }
            else if(e.Kind==9)
            {
                var go=Visual(parryFlash,e.Point,FaceCamera(e.Point));
                if(go!=null)go.transform.localScale*=minos!=null?10f:30f;
            }
            else if(e.Kind==10)
            {
                var go=Visual(warningFlash,e.Point,FaceCamera(e.Point));
                if(go!=null)go.transform.localScale*=minos!=null?5f:15f;
            }
            else if(e.Kind==11)
            {
                Visual(bigRubble,e.Point,FlatRotation(e.From,enemy.transform.rotation),null,true);
            }
            else if(e.Kind==12)
            {
                var trail=Visual(attackTrail,e.From,Quaternion.identity);
                if(trail!=null){var line=trail.GetComponentInChildren<LineRenderer>(true);if(line!=null){line.positionCount=2;line.SetPosition(0,e.From);line.SetPosition(1,e.Point);}UnityEngine.Object.Destroy(trail,.5f);}
                Visual(bigRubble,e.Point,FlatRotation(e.Point-e.From,enemy.transform.rotation),null,true);
            }
            if (e.Kind == 14)
            {
                var go=Visual(attackTrail,e.From,Quaternion.identity);
                if(go!=null)
                {
                    var line=go.GetComponentInChildren<LineRenderer>(true);
                    if(line!=null){line.useWorldSpace=true;line.positionCount=2;line.SetPosition(0,e.From);line.SetPosition(1,e.Point);}
                    UnityEngine.Object.Destroy(go,.5f);
                }
            }
            else if(e.Kind==15) Visual(bigRubble,e.Point,Quaternion.Euler(e.From),null,true);
            return true;
        }
    }
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.DelayedExplosion))]
    internal static class SisyphusDelayedTelegraphPatch{private static void Postfix(SisyphusPrime __instance,Vector3 target)=>PrimeAttackEffectSync.Publish(__instance,1,0,target,__instance.swingLimbs!=null&&__instance.swingLimbs.Length>1&&__instance.swingLimbs[1]!=null?__instance.swingLimbs[1].position:__instance.transform.position);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.SnakeSwingStart))]
    internal static class SisyphusSnakeVisualPatch{private static void Postfix(SisyphusPrime __instance,int limb)=>PrimeAttackEffectSync.Publish(__instance,2,limb);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.DamageStop))]
    internal static class SisyphusSnakeStopVisualPatch{private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,3);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.ProjectileCharge))]
    internal static class SisyphusChargeVisualPatch{private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,4);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.ProjectileShoot))]
    internal static class SisyphusChargeStopVisualPatch{private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,5);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Teleport))]
    internal static class SisyphusTeleportVisualPatch
    {private static void Prefix(SisyphusPrime __instance,out Vector3 __state){__state=__instance.aimingBone!=null?__instance.aimingBone.position:__instance.transform.position;}private static void Postfix(SisyphusPrime __instance,Vector3 __state)=>PrimeAttackEffectSync.Publish(__instance,6,0,__instance.transform.position,__state);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Vibrate))]
    internal static class SisyphusExplosionChargeVisualPatch
    {private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,7,0,__instance.aimingBone!=null?__instance.aimingBone.position:__instance.transform.position);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Explosion))]
    internal static class SisyphusExplosionChargeStopPatch
    {private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,8);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.GotParried))]
    internal static class SisyphusParriedChargeStopPatch
    {private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,8);}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Parryable))]
    internal static class SisyphusParryableFlashPatch
    {private static void Postfix(SisyphusPrime __instance){var eid=__instance.GetComponent<EnemyIdentifier>();PrimeAttackEffectSync.Publish(__instance,9,0,eid!=null&&eid.weakPoint!=null?eid.weakPoint.transform.position:__instance.transform.position);}}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Unparryable))]
    internal static class SisyphusUnparryableFlashPatch
    {private static void Postfix(SisyphusPrime __instance){var eid=__instance.GetComponent<EnemyIdentifier>();PrimeAttackEffectSync.Publish(__instance,10,0,eid!=null&&eid.weakPoint!=null?eid.weakPoint.transform.position:__instance.transform.position);}}
    [HarmonyPatch(typeof(SisyphusPrime),nameof(SisyphusPrime.Rubble))]
    internal static class SisyphusRubbleVisualPatch
    {private static void Postfix(SisyphusPrime __instance)=>PrimeAttackEffectSync.Publish(__instance,11,0,__instance.transform.position+__instance.transform.forward,__instance.transform.forward);}
}
