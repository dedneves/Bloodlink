using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Train;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Host owns track traversal. Clients follow the same authored spline and
    // route control-panel requests to it; no generic prop authority owns a tram.
    internal static class TramSync
    {
        private sealed class Remote
        {
            internal TramStateData State;
            internal float Received;
            internal uint Applied;
            internal float ResolveAt;
            internal bool RouteResolved;
        }
        private static readonly Dictionary<string,Remote> remote=new Dictionary<string,Remote>(StringComparer.Ordinal);
        private static readonly ReliableEventSequenceTracker requests=new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter rate=new DamageRequestRateLimiter(12,16);
        private static Tram[] trams=Array.Empty<Tram>();
        private static TramControl[] controls=Array.Empty<TramControl>();
        private static uint revision,sequence;
        private static float discoverAt,publishAt;
        private static BloodlinkPlugin Plugin=>BloodlinkPlugin.Instance;
        private static bool Connected=>Plugin!=null&&Plugin.IsConnected;
        private static bool Ready=>Connected&&Plugin.Network.SceneSnapshotSyncReady&&!SceneLoadPatch.BlocksSharedWorldSimulation;
        internal static void Reset()
        {remote.Clear();published.Clear();requests.Clear();rate.Clear();trams=Array.Empty<Tram>();controls=Array.Empty<TramControl>();revision=sequence=0;discoverAt=publishAt=0;discoverStage=0;}
        private static int discoverStage;
        // Periodic discovery takes one native scan per frame (SceneScanGate);
        // a join snapshot (force) still needs both arrays immediately.
        private static void Discover(bool force=false)
        {
            if(Time.unscaledTime<discoverAt)return;
            if(force){trams=SceneQuery.Find<Tram>(true);controls=SceneQuery.Find<TramControl>(true);discoverStage=0;discoverAt=Time.unscaledTime+5;return;}
            if(discoverStage==0)
            {
                if(!SceneQuery.TryFindPeriodic<Tram>(true,out var foundTrams))return;
                trams=foundTrams;discoverStage=1;return;
            }
            if(!SceneQuery.TryFindPeriodic<TramControl>(true,out var foundControls))return;
            controls=foundControls;discoverStage=0;discoverAt=Time.unscaledTime+5;
        }
        private static string Path(Component c)
        {string path;return c!=null&&SceneObjectIdentity.TryBuildPath(c.transform,out path)?path:"";}
        private static TramStateData Capture(Tram tram)
        {
            string scene,path;byte index;
            if(!SceneObjectIdentity.TryBuild(tram,out scene,out path,out index))return null;
            if(++revision==0)revision=1;
            var p=tram.transform.position;var q=tram.transform.rotation;
            return new TramStateData {Scene=scene,Path=path,Index=index,Revision=revision,X=p.x,Y=p.y,Z=p.z,Qx=q.x,Qy=q.y,Qz=q.z,Qw=q.w,
                Powered=tram.poweredOn,Speed=tram.speed,Zap=tram.zapAmount,SpeedStep=tram.controller!=null?tram.controller.currentSpeedStep:0,
                Point=Path(tram.currentPoint),Start=Path(tram.currentPath?.start),End=Path(tram.currentPath?.end),Distance=tram.currentPath?.distanceTravelled??0};
        }
        // A parked tram is repeated twice per second (a lost packet heals), a
        // moving or recharging one twenty times.
        private struct Published{internal Vector3 Position;internal bool Powered;internal float Speed,Zap,NextAt;internal int Step;}
        private static readonly Dictionary<int,Published> published=new Dictionary<int,Published>();
        private static bool Moving(Tram tram)
        {
            int id=tram.GetInstanceID();var position=tram.transform.position;int step=tram.controller!=null?tram.controller.currentSpeedStep:0;
            if(published.TryGetValue(id,out var last)&&tram.speed==0&&last.Speed==0&&(last.Position-position).sqrMagnitude<1e-6f&&last.Powered==tram.poweredOn&&last.Zap==tram.zapAmount&&last.Step==step&&Time.unscaledTime<last.NextAt)return false;
            published[id]=new Published{Position=position,Powered=tram.poweredOn,Speed=tram.speed,Zap=tram.zapAmount,Step=step,NextAt=Time.unscaledTime+.5f};
            return true;
        }
        internal static void Update()
        {
            if(!Connected)return;
            if(Plugin.IsHost&&Plugin.Network.Players.Count<=1){discoverAt=0;return;}
            Discover();
            if(!Ready||!Plugin.IsHost||Time.unscaledTime<publishAt)return;
            publishAt=Time.unscaledTime+.05f;
            foreach(var tram in trams)
            {
                if(tram==null||!tram.gameObject.activeInHierarchy||!SceneObjectIdentity.IsCurrentScene(tram.gameObject.scene.name)||!Moving(tram))continue;
                var s=Capture(tram);if(s!=null)Plugin.Network.BroadcastUnreliable(MessageType.TramState,TramStateCodec.Encode(s));
            }
        }
        internal static void SendCurrent(uint player)
        {
            if(!Connected||!Plugin.IsHost)return;discoverAt=0;Discover(true);
            foreach(var tram in trams)
            {
                if(tram==null||!SceneObjectIdentity.IsCurrentScene(tram.gameObject.scene.name))continue;
                var s=Capture(tram);if(s!=null)Plugin.Network.SendToPlayer(player,MessageType.TramState,TramStateCodec.Encode(s));
            }
        }
        internal static void Receive(uint sender,byte[] payload)
        {
            if(!Connected||Plugin.IsHost||sender!=1)return;
            var s=TramStateCodec.Decode(payload);if(!SceneObjectIdentity.IsCurrentScene(s.Scene))return;
            string key=s.Path+"|"+s.Index;
            if(!remote.TryGetValue(key,out var r))
            {if(remote.Count>=128)return;r=new Remote();remote[key]=r;}
            if(r.State!=null&&unchecked((int)(s.Revision-r.State.Revision))<=0)return;
            r.State=s;r.Received=Time.unscaledTime;
        }
        internal static bool Simulate(Tram tram)
        {
            if(!Connected||Plugin.IsHost)return true;
            if(!Ready)return false;
            string scene,path;byte index;
            if(!SceneObjectIdentity.TryBuild(tram,out scene,out path,out index)||!remote.TryGetValue(path+"|"+index,out var r))return false;
            var s=r.State;if(s==null)return false;
            tram.speed=s.Speed;tram.zapAmount=s.Zap;
            if(tram.poweredOn!=s.Powered){if(s.Powered)tram.TurnOn();else tram.ShutDown();}
            bool newState=r.Applied!=s.Revision;
            if(newState||(!r.RouteResolved&&Time.unscaledTime>=r.ResolveAt))
            {
                r.ResolveAt=Time.unscaledTime+.2f;
                r.RouteResolved=true;
                tram.currentPoint=string.IsNullOrEmpty(s.Point)?null:SceneObjectIdentity.Resolve<TrainTrackPoint>(s.Scene,s.Point,0);
                if(!string.IsNullOrEmpty(s.Start)&&!string.IsNullOrEmpty(s.End))
                {
                    var start=SceneObjectIdentity.Resolve<TrainTrackPoint>(s.Scene,s.Start,0);
                    var end=SceneObjectIdentity.Resolve<TrainTrackPoint>(s.Scene,s.End,0);
                    if(start==null||end==null){r.RouteResolved=false;tram.currentPath=null;}
                    else if(tram.currentPath==null||tram.currentPath.start!=start||tram.currentPath.end!=end)
                    {tram.currentPath=new TramPath(start,end);tram.currentPath.distanceTravelled=s.Distance;}
                }
                else tram.currentPath=null;
                foreach(var control in controls)if(control!=null&&control.targetTram==tram)
                {control.currentSpeedStep=s.SpeedStep;control.zapAmount=s.Zap;control.UpdateSpeedIndicators();}
                r.Applied=s.Revision;
            }
            if(tram.currentPath!=null)
            {
                float target=TramPlaybackPolicy.PredictDistance(s.Distance,tram.computedSpeed,
                    Time.unscaledTime-r.Received,Time.timeScale,tram.currentPath.DistanceTotal);
                // Corrections are along the rail, not straight through geometry.
                float current=tram.currentPath.distanceTravelled;
                tram.currentPath.distanceTravelled=Mathf.Abs(current-target)>10?target:Mathf.Lerp(current,target,1-Mathf.Exp(-35*Time.fixedUnscaledDeltaTime));
                tram.UpdateWorldPosition();tram.UpdateWorldRotation();
            }
            else
            {
                var position=new Vector3(s.X,s.Y,s.Z);var rotation=new Quaternion(s.Qx,s.Qy,s.Qz,s.Qw);
                if(tram.rb!=null){tram.rb.MovePosition(position);tram.rb.MoveRotation(rotation);}
                else tram.transform.SetPositionAndRotation(position,rotation);
            }
            // Every ConnectedTram has its own Tram and authoritative sample.
            if(tram.deathZones!=null)tram.deathZones.SetActive(s.Speed!=0);
            return false;
        }
        internal static bool Control(TramControl c,int direction,int amount)
        {
            if(!Connected||Plugin.IsHost)return true;
            if(!Ready||c==null||amount<1||amount>16||direction < -1||direction > 1||(direction==0&&amount!=1))return false;
            string scene,path;byte index;
            if(!SceneObjectIdentity.TryBuild(c,out scene,out path,out index))return false;
            if(++sequence==0)sequence=1;
            Plugin.Network.SendToHost(MessageType.TramCommand,TramCommandCodec.Encode(new TramCommandData
                {Scene=scene,Path=path,Index=index,Sequence=sequence,Direction=direction,Amount=amount}));
            return false;
        }
        internal static void ReceiveCommand(uint sender,byte[] payload)
        {
            if(!Ready||!Plugin.IsHost)return;
            var command=TramCommandCodec.Decode(payload);
            {
                string scene=command.Scene,path=command.Path;byte index=command.Index;int direction=command.Direction,amount=command.Amount;
                if(!SceneObjectIdentity.IsCurrentScene(scene)||!SceneLoadPatch.CanDriveMechanisms(sender)||
                    !Plugin.Network.HasFreshPlayerSnapshot(sender,1f)||!rate.TryAccept(sender,Time.unscaledTime)||!requests.TryAccept(sender,command.Sequence))return;
                if(!Plugin.Network.Players.TryGetValue(sender,out var player)||player.Health==0||(player.MovementFlags&4)!=0)return;
                var control=SceneObjectIdentity.Resolve<TramControl>(scene,path,index);
                if(control==null||!control.isActiveAndEnabled||control.targetTram==null||(control.transform.position-player.Position).sqrMagnitude>30*30)return;
                control.targetTram.controller=control;
                if(direction==0)control.Zap();
                else if(amount==1){if(direction==1)control.SpeedUp();else control.SpeedDown();}
                else if(direction==1)control.SpeedUp(amount);else control.SpeedDown(amount);
                publishAt=0;
            }
        }
        internal static bool CheckDistance(TramControl c)
        {
            if(!Connected)return true;
            if(!Plugin.IsHost)return false;
            if(c.maxPlayerDistance<=0)return false;
            foreach(var player in Plugin.Network.Players.Values)
                if(player!=null&&player.Health>0&&(player.MovementFlags&4)==0&&
                    (player.PlayerId==Plugin.Network.LocalPlayerId||Plugin.Network.HasFreshPlayerSnapshot(player.PlayerId,1f))&&
                    (player.Position-c.transform.position).sqrMagnitude<=c.maxPlayerDistance*c.maxPlayerDistance)return false;
            c.currentSpeedStep=0;return false;
        }
    }
    [HarmonyPatch(typeof(Tram),"FixedUpdate")]
    internal static class TramSimulationPatch{private static bool Prefix(Tram __instance)=>TramSync.Simulate(__instance);}
    [HarmonyPatch(typeof(ConnectedTram),nameof(ConnectedTram.UpdateTram))]
    internal static class ConnectedTramSimulationPatch{private static bool Prefix()=>BloodlinkPlugin.Instance==null||!BloodlinkPlugin.Instance.IsConnected||BloodlinkPlugin.Instance.IsHost;}
    [HarmonyPatch(typeof(TramControl),"FixedUpdate")]
    internal static class TramDistancePatch{private static bool Prefix(TramControl __instance)=>TramSync.CheckDistance(__instance);}
    [HarmonyPatch(typeof(TramControl),"LateUpdate")]
    internal static class TramControlPresentationPatch
    {private static bool Prefix(TramControl __instance){var p=BloodlinkPlugin.Instance;if(p==null||!p.IsConnected||p.IsHost)return true;__instance.UpdateZapEffects();return false;}}
    [HarmonyPatch(typeof(TramControl),nameof(TramControl.SpeedUp),new Type[0])]
    internal static class TramUpButtonPatch{private static bool Prefix(TramControl __instance)=>TramSync.Control(__instance,1,1);}
    [HarmonyPatch(typeof(TramControl),nameof(TramControl.SpeedDown),new Type[0])]
    internal static class TramDownButtonPatch{private static bool Prefix(TramControl __instance)=>TramSync.Control(__instance,-1,1);}
    [HarmonyPatch(typeof(TramControl),nameof(TramControl.SpeedUp),new[]{typeof(int)})]
    internal static class TramUpAmountPatch{private static bool Prefix(TramControl __instance,int amount,ref bool __result){bool run=TramSync.Control(__instance,1,amount);if(!run)__result=false;return run;}}
    [HarmonyPatch(typeof(TramControl),nameof(TramControl.SpeedDown),new[]{typeof(int)})]
    internal static class TramDownAmountPatch{private static bool Prefix(TramControl __instance,int amount,ref bool __result){bool run=TramSync.Control(__instance,-1,amount);if(!run)__result=false;return run;}}
    [HarmonyPatch(typeof(TramControl),nameof(TramControl.Zap))]
    internal static class TramZapPatch{private static bool Prefix(TramControl __instance)=>TramSync.Control(__instance,0,1);}
}
