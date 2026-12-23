using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // Trees in 7-3 and authored blood mechanisms in Fraud consume the HOST's
    // native blood, including client hits replayed by damage authority.
    internal static class BloodFillerSync
    {
        private sealed class State {internal string Scene,Path;internal byte Index;internal uint Revision;internal float Fill;internal bool Full,Initial;}
        private static BloodFiller[] fillers=Array.Empty<BloodFiller>();
        private static readonly List<string> completedScratch=new List<string>();
        private static readonly Dictionary<BloodFiller,float> lastFill=new Dictionary<BloodFiller,float>();
        private static readonly Dictionary<BloodFiller,bool> lastFull=new Dictionary<BloodFiller,bool>();
        private static readonly Dictionary<string,State> pending=new Dictionary<string,State>(StringComparer.Ordinal);
        private static readonly Dictionary<string,uint> applied=new Dictionary<string,uint>(StringComparer.Ordinal);
        private static float discoverAt,publishAt;
        private static uint revision;
        private static BloodlinkPlugin Plugin=>BloodlinkPlugin.Instance;
        internal static void Reset(){fillers=Array.Empty<BloodFiller>();lastFill.Clear();lastFull.Clear();pending.Clear();applied.Clear();discoverAt=publishAt=0;revision=0;}
        internal static bool CanFill=>Plugin==null||!Plugin.IsConnected||Plugin.IsHost;
        private static bool Eligible(BloodFiller f)=>f!=null&&SceneObjectIdentity.IsCurrentScene(f.gameObject.scene.name)&&SceneObjectIdentity.HasPrimedIdentity(f.transform)&&!SceneObjectIdentity.IsCheckpointBackup(f.transform);
        private static void Publish(BloodFiller f,uint? player=null)
        {
            if(!Eligible(f))return;string scene,path;byte index;if(!SceneObjectIdentity.TryBuild(f,out scene,out path,out index))return;
            if(++revision==0)revision=1;
            using(var m=new MemoryStream())using(var w=new BinaryWriter(m))
            {
                w.Write(scene);w.Write(path);w.Write(index);w.Write(revision);w.Write(f.fillAmount);w.Write(f.fullyFilled);w.Write(player.HasValue);
                if(player.HasValue)Plugin.Network.SendToPlayer(player.Value,MessageType.BloodFillerState,m.ToArray());
                else Plugin.Network.BroadcastReliable(MessageType.BloodFillerState,m.ToArray());
            }
            // What one joining player was told says nothing about the others.
            if(!player.HasValue){lastFill[f]=f.fillAmount;lastFull[f]=f.fullyFilled;}
        }
        internal static void Update()
        {
            if(Plugin==null||!Plugin.IsConnected||!Plugin.Network.SceneSnapshotSyncReady||SceneLoadPatch.BlocksSharedWorldSimulation)return;
            if(Plugin.IsHost&&Plugin.Network.Players.Count<=1){discoverAt=0;return;}
            if(Plugin.IsHost)
            {
                if(Time.unscaledTime<publishAt)return;publishAt=Time.unscaledTime+.1f;
                if(Time.unscaledTime>=discoverAt&&SceneQuery.TryFindPeriodic<BloodFiller>(true,out var found)){discoverAt=Time.unscaledTime+5;fillers=found;}
                foreach(var f in fillers)
                    if(Eligible(f)&&(!lastFill.TryGetValue(f,out var before)||Mathf.Abs(f.fillAmount-before)>.002f||!lastFull.TryGetValue(f,out var full)||full!=f.fullyFilled))Publish(f);
            }
            else if(pending.Count>0)
            {
                var complete=completedScratch;complete.Clear();foreach(var p in pending)if(Apply(p.Value))complete.Add(p.Key);
                foreach(var key in complete)pending.Remove(key);
                complete.Clear();
            }
        }
        internal static void SendCurrent(uint player)
        {if(Plugin==null||!Plugin.IsConnected||!Plugin.IsHost)return;foreach(var f in SceneQuery.Find<BloodFiller>(true))Publish(f,player);}
        internal static void Receive(uint sender,byte[] bytes)
        {
            if(Plugin==null||!Plugin.IsConnected||Plugin.IsHost||sender!=1||bytes==null||bytes.Length>4096)return;
            using(var m=new MemoryStream(bytes,false))using(var r=new BinaryReader(m))
            {
                var s=new State{Scene=r.ReadString(),Path=r.ReadString(),Index=r.ReadByte(),Revision=r.ReadUInt32(),Fill=r.ReadSingle(),Full=r.ReadBoolean(),Initial=r.ReadBoolean()};
                if(m.Position!=m.Length||s.Revision==0||s.Scene.Length>128||s.Path.Length>3072||float.IsNaN(s.Fill)||float.IsInfinity(s.Fill)||s.Fill<0||s.Fill>10000)throw new InvalidDataException("Blood filler state.");
                if(!SceneObjectIdentity.IsCurrentScene(s.Scene))return;string key=s.Path+"|"+s.Index;
                if(applied.TryGetValue(key,out var rev)&&unchecked((int)(s.Revision-rev))<=0)return;
                if(pending.TryGetValue(key,out var waiting)&&unchecked((int)(s.Revision-waiting.Revision))<=0)return;
                if(Plugin.Network.SceneSnapshotSyncReady&&Apply(s))pending.Remove(key);else if(pending.Count<256||pending.ContainsKey(key))pending[key]=s;
            }
        }
        private static bool Apply(State s)
        {
            var f=SceneObjectIdentity.Resolve<BloodFiller>(s.Scene,s.Path,s.Index);
            if(!Eligible(f)||f.propBlock==null||f.rend==null)return false;
            bool wasFull=f.fullyFilled;f.fillAmount=s.Fill;f.fullyFilled=s.Full;
            f.propBlock.SetFloat("_FillAmount",s.Fill);f.rend.SetPropertyBlock(f.propBlock);
            if(s.Full&&!wasFull&&!s.Initial)
            {
                ItemSync.BeginScenario();
                try{f.onFullyFilled?.Invoke();}
                finally{ItemSync.EndScenario(null);}
            }
            applied[s.Path+"|"+s.Index]=s.Revision;return true;
        }
    }
    [HarmonyPatch(typeof(BloodFiller),nameof(BloodFiller.FillBloodSlider))]
    internal static class HostBloodFillerDamagePatch{private static bool Prefix()=>BloodFillerSync.CanFill;}
    [HarmonyPatch(typeof(BloodFiller),nameof(BloodFiller.InstaFill))]
    internal static class HostBloodFillerInstantPatch{private static bool Prefix()=>BloodFillerSync.CanFill;}
}
