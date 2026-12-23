using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // PuzzlePanel wires runtime listeners in Start; persistent-UnityEvent routing
    // cannot see them. Use the real PuzzleController and serialize its path.
    internal static class SharedPuzzleSync
    {
        private static uint sequence,revision;
        private static int applying;
        private static float refreshAt,publishAt;
        private static PuzzleController[] controllers=Array.Empty<PuzzleController>();
        private static readonly List<string> completedScratch=new List<string>();
        private static readonly Dictionary<string,PuzzleStateData> pending=new Dictionary<string,PuzzleStateData>(StringComparer.Ordinal);
        private static readonly Dictionary<string,uint> applied=new Dictionary<string,uint>(StringComparer.Ordinal);
        private static readonly ReliableEventSequenceTracker requests=new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter rate=new DamageRequestRateLimiter(30,40);
        private static BloodlinkPlugin Plugin=>BloodlinkPlugin.Instance;
        private static bool Ready=>Plugin!=null&&Plugin.IsConnected&&Plugin.Network.SceneSnapshotSyncReady&&!SceneLoadPatch.BlocksSharedWorldSimulation;
        private static bool Eligible(PuzzleController c)=>c!=null&&SceneObjectIdentity.IsCurrentScene(c.gameObject.scene.name)&&SceneObjectIdentity.HasPrimedIdentity(c.transform)&&!SceneObjectIdentity.IsCheckpointBackup(c.transform);
        internal static void Reset(){controllers=Array.Empty<PuzzleController>();pending.Clear();applied.Clear();requests.Clear();rate.Clear();sequence=revision=0;applying=0;refreshAt=publishAt=0;}
        internal static bool Route(PuzzleController c,byte action,PuzzlePanel panel)
        {
            if(applying>0||Plugin==null||!Plugin.IsConnected||!Eligible(c)||Plugin.IsHost)return true;
            if(!Ready)return false;
            string scene,path,panelPath="";byte index;
            if(!SceneObjectIdentity.TryBuild(c,out scene,out path,out index))return false;
            if(panel!=null&&!SceneObjectIdentity.TryBuildPath(panel.transform,out panelPath))return false;
            if(++sequence==0)sequence=1;
            Plugin.Network.SendToHost(MessageType.PuzzleRequest,PuzzleStateCodec.Encode(new PuzzleStateData{Scene=scene,Path=path,Index=index,Revision=sequence,Action=action,Panel=panelPath}));
            return false;
        }
        internal static void Publish(PuzzleController c,uint? recipient=null)
        {
            if(Plugin==null||!Plugin.IsConnected||!Plugin.IsHost||!Eligible(c)||applying>0||(!recipient.HasValue&&!Ready))return;
            string scene,path;byte index;if(!SceneObjectIdentity.TryBuild(c,out scene,out path,out index))return;
            var paths=new List<string>();var colors=new List<byte>();
            for(int i=0;i<Math.Min(c.activatedPanels.Count,c.activatedColors.Count);i++)
            {
                string cell;if(c.activatedPanels[i]!=null&&SceneObjectIdentity.TryBuildPath(c.activatedPanels[i].transform,out cell))
                {paths.Add(cell);colors.Add((byte)c.activatedColors[i]);}
            }
            if(++revision==0)revision=1;
            var data=new PuzzleStateData{Scene=scene,Path=path,Index=index,Revision=revision,Flags=(byte)((c.solved?1:0)|(c.puzzleInProgress?2:0)|(Failed(c)?4:0)),Panels=paths.ToArray(),Colors=colors.ToArray()};
            var bytes=PuzzleStateCodec.Encode(data);
            if(recipient.HasValue)Plugin.Network.SendToPlayer(recipient.Value,MessageType.PuzzleState,bytes);
            else Plugin.Network.BroadcastReliable(MessageType.PuzzleState,bytes);
        }
        internal static void Update()
        {
            if(!Ready)return;
            if(Plugin.IsHost&&Plugin.Network.Players.Count<=1){refreshAt=0;return;}
            if(Time.unscaledTime>=refreshAt&&SceneQuery.TryFindPeriodic<PuzzleController>(true,out var found)){refreshAt=Time.unscaledTime+5;controllers=found;}
            if(Plugin.IsHost)
            {
                if(Time.unscaledTime<publishAt)return;publishAt=Time.unscaledTime+1;
                foreach(var c in controllers)if(c!=null&&c.isActiveAndEnabled)Publish(c);
            }
            else
            {
                if(pending.Count==0)return;
                var complete=completedScratch;complete.Clear();
                foreach(var p in pending)if(Apply(p.Value))complete.Add(p.Key);
                foreach(var key in complete)pending.Remove(key);
                complete.Clear();
            }
        }
        internal static void SendCurrent(uint player)
        {if(Plugin==null||!Plugin.IsConnected||!Plugin.IsHost)return;foreach(var c in SceneQuery.Find<PuzzleController>(true))Publish(c,player);}
        internal static void Receive(uint sender,byte[] bytes,bool command)
        {
            if(Plugin==null||!Plugin.IsConnected||command&&!Ready)return;var s=PuzzleStateCodec.Decode(bytes);if(!SceneObjectIdentity.IsCurrentScene(s.Scene))return;
            if(command)
            {
                if(!Plugin.IsHost||s.Action==0||!Plugin.Network.HasFreshPlayerSnapshot(sender,1f)||!rate.TryAccept(sender,Time.unscaledTime)||!requests.TryAccept(sender,s.Revision))return;
                if(!Plugin.Network.Players.TryGetValue(sender,out var player)||player.Health==0||(player.MovementFlags&4)!=0)return;
                var c=SceneObjectIdentity.Resolve<PuzzleController>(s.Scene,s.Path,s.Index);
                if(!Eligible(c)||!c.isActiveAndEnabled||(c.transform.position-player.Position).sqrMagnitude>20*20)return;
                var cell=string.IsNullOrEmpty(s.Panel)?null:SceneObjectIdentity.Resolve<PuzzlePanel>(s.Scene,s.Panel,0);
                if(s.Action<3&&(cell==null||cell.GetComponentInParent<PuzzleController>(true)!=c))return;
                applying++;
                try
                {
                    if(s.Action==1)c.Clicked(cell);
                    else if(s.Action==2)c.Hovered(cell);
                    else if(c.puzzleInProgress&&c.checkForHold<=0&&c.activatedPanels.Count>0)c.Clicked(c.activatedPanels[c.activatedPanels.Count-1]);
                }
                finally{applying--;}
                Publish(c);
            }
            else
            {
                if(Plugin.IsHost||sender!=1||s.Action!=0)return;
                string key=s.Path+"|"+s.Index;
                if(applied.TryGetValue(key,out var old)&&unchecked((int)(s.Revision-old))<=0)return;
                if(pending.TryGetValue(key,out var waiting)&&unchecked((int)(s.Revision-waiting.Revision))<=0)return;
                if(Ready&&Apply(s))pending.Remove(key);else if(pending.Count<128||pending.ContainsKey(key))pending[key]=s;
            }
        }
        // PuzzleController.Failure paints the board red and lets it fade.
        private static bool Failed(PuzzleController c)=>!c.backOnBlack&&c.img!=null&&c.img.color==Color.red;
        private static bool Apply(PuzzleStateData s)
        {
            var c=SceneObjectIdentity.Resolve<PuzzleController>(s.Scene,s.Path,s.Index);
            if(!Eligible(c)||c.panels==null)return false;
            var selected=new PuzzlePanel[s.Panels.Length];
            for(int i=0;i<selected.Length;i++)
            {selected[i]=SceneObjectIdentity.Resolve<PuzzlePanel>(s.Scene,s.Panels[i],0);if(selected[i]==null||selected[i].img==null)return false;}
            foreach(var cell in c.panels)if(cell==null||cell.img==null||cell.pl==null)return false;
            foreach(var cell in c.panels){cell.DeActivate();cell.pl.Hide();}
            c.activatedPanels.Clear();c.activatedColors.Clear();
            for(int i=0;i<selected.Length;i++)
            {var color=(TileColor)s.Colors[i];selected[i].Activate(color);
                if(i>0&&selected[i].tileType!=TileType.Start)selected[i].pl.DrawLine(selected[i].transform.localPosition,selected[i-1].transform.localPosition,color);
                c.activatedPanels.Add(selected[i]);c.activatedColors.Add(color);}
            bool wasSolved=c.solved;c.solved=(s.Flags&1)!=0;c.puzzleInProgress=(s.Flags&2)!=0;
            if(c.img!=null&&c.solved&&!wasSolved){c.img.color=Color.green;c.backOnBlack=true;}
            else if(c.img!=null&&((s.Flags&4)!=0||wasSolved&&!c.solved)){c.img.color=(s.Flags&4)!=0?Color.red:c.img.color;c.backOnBlack=false;}
            applied[s.Path+"|"+s.Index]=s.Revision;return true;
        }
    }
    [HarmonyPatch(typeof(PuzzleController),nameof(PuzzleController.Clicked))]
    internal static class SharedPuzzleClickPatch
    {private static bool Prefix(PuzzleController __instance,PuzzlePanel other)=>SharedPuzzleSync.Route(__instance,1,other);private static void Postfix(PuzzleController __instance)=>SharedPuzzleSync.Publish(__instance);}
    [HarmonyPatch(typeof(PuzzleController),nameof(PuzzleController.Hovered))]
    internal static class SharedPuzzleHoverPatch
    {private static bool Prefix(PuzzleController __instance,PuzzlePanel other)=>SharedPuzzleSync.Route(__instance,2,other);private static void Postfix(PuzzleController __instance)=>SharedPuzzleSync.Publish(__instance);}
    [HarmonyPatch(typeof(PuzzleController),nameof(PuzzleController.Unclicked))]
    internal static class SharedPuzzleReleasePatch
    {private static bool Prefix(PuzzleController __instance)=>SharedPuzzleSync.Route(__instance,3,null);private static void Postfix(PuzzleController __instance)=>SharedPuzzleSync.Publish(__instance);}
}
