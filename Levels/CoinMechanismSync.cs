using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class CoinMechanismSync
    {
        private sealed class Event
        {internal string Scene,Path;internal byte Index;internal uint Sequence,Owner;internal Vector3 Position;internal bool Initial;}
        private static readonly List<string> completedScratch=new List<string>();
        private static readonly ReliableEventSequenceTracker requests=new ReliableEventSequenceTracker();
        private static readonly RequestReceiptJournal receipts=new RequestReceiptJournal();
        private static readonly DamageRequestRateLimiter rate=new DamageRequestRateLimiter(8,12);
        private static readonly Dictionary<string,Event> completed=new Dictionary<string,Event>(StringComparer.Ordinal);
        private static readonly Dictionary<string,Event> pending=new Dictionary<string,Event>(StringComparer.Ordinal);
        private static readonly Dictionary<string,uint> applied=new Dictionary<string,uint>(StringComparer.Ordinal);
        private static uint sequence,revision;
        private static BloodlinkPlugin Plugin=>BloodlinkPlugin.Instance;
        private static bool Ready=>Plugin!=null&&Plugin.IsConnected&&Plugin.Network.SceneSnapshotSyncReady&&!SceneLoadPatch.BlocksSharedWorldSimulation;
        private static bool Eligible(CoinActivated c)=>c!=null&&SceneObjectIdentity.IsCurrentScene(c.gameObject.scene.name)&&SceneObjectIdentity.HasPrimedIdentity(c.transform)&&!SceneObjectIdentity.IsCheckpointBackup(c.transform);
        private static string Key(Event e)=>e.Path+"|"+e.Index;
        internal static void Reset(){requests.Clear();receipts.Clear();rate.Clear();completed.Clear();pending.Clear();applied.Clear();sequence=revision=0;}
        private static byte[] Encode(Event e)
        {
            using(var m=new MemoryStream())using(var w=new BinaryWriter(m))
            {w.Write(e.Scene);w.Write(e.Path);w.Write(e.Index);w.Write(e.Sequence);w.Write(e.Owner);w.Write(e.Position.x);w.Write(e.Position.y);w.Write(e.Position.z);w.Write(e.Initial);return m.ToArray();}
        }
        private static Event Decode(byte[] bytes)
        {
            if(bytes==null||bytes.Length>4096||bytes.Length<24)throw new InvalidDataException("Coin mechanism payload.");
            using(var m=new MemoryStream(bytes,false))using(var r=new BinaryReader(m))
            {
                var e=new Event{Scene=r.ReadString(),Path=r.ReadString(),Index=r.ReadByte(),Sequence=r.ReadUInt32(),Owner=r.ReadUInt32(),Position=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()),Initial=r.ReadBoolean()};
                if(m.Position!=m.Length||e.Sequence==0||e.Owner==0||e.Scene.Length>128||e.Path.Length>3072||!Finite(e.Position.x)||!Finite(e.Position.y)||!Finite(e.Position.z)||e.Position.sqrMagnitude>1e10f)throw new InvalidDataException("Coin mechanism identity.");return e;
            }
        }
        private static bool Finite(float v)=>!float.IsNaN(v)&&!float.IsInfinity(v);
        internal static bool Before(CoinActivated c,Collider coin,out bool capture)
        {
            capture=false;
            if(Plugin==null||!Plugin.IsConnected||!Eligible(c)||coin==null||!coin.CompareTag("Coin"))return true;
            if(Plugin.IsHost){capture=true;return true;}
            if(!Ready)return false;
            string scene,path;byte index;if(!SceneObjectIdentity.TryBuild(c,out scene,out path,out index))return false;
            if(++sequence==0)sequence=1;
            var e=new Event{Scene=scene,Path=path,Index=index,Sequence=sequence,Owner=Plugin.Network.LocalPlayerId,Position=coin.transform.position};
            if(Plugin.Network.SendToHost(MessageType.CoinMechanismRequest,Encode(e))&&c.disableCoin)coin.gameObject.SetActive(false);
            return false;
        }
        internal static void After(CoinActivated c,bool capture)
        {
            if(!capture||Plugin==null||!Plugin.IsConnected||!Plugin.IsHost||!Eligible(c))return;
            string scene,path;byte index;if(!SceneObjectIdentity.TryBuild(c,out scene,out path,out index))return;
            Commit(c,new Event{Scene=scene,Path=path,Index=index,Owner=Plugin.Network.LocalPlayerId,Position=c.transform.position});
        }
        private static byte[] Commit(CoinActivated c,Event e)
        {
            if(++revision==0)revision=1;e.Sequence=revision;
            var bytes=Encode(e);Plugin.Network.BroadcastReliable(MessageType.CoinMechanismCommit,bytes);
            if(c.oneTime)completed[Key(e)]=e;
            return bytes;
        }
        internal static void Receive(uint sender,byte[] bytes,bool request)
        {
            if(Plugin==null||!Plugin.IsConnected)return;var e=Decode(bytes);if(!SceneObjectIdentity.IsCurrentScene(e.Scene))return;
            if(request)
            {
                if(!Ready||!Plugin.IsHost||sender!=e.Owner||!Plugin.Network.HasFreshPlayerSnapshot(sender,1f)||!Plugin.Network.Players.TryGetValue(sender,out var player)||player.Health==0||(player.MovementFlags&4)!=0)return;
                if(receipts.TryGet(sender,e.Sequence,out var receipt)){Plugin.Network.SendToPlayer(sender,MessageType.CoinMechanismCommit,receipt);return;}
                if(!rate.TryAccept(sender,Time.unscaledTime)||!requests.TryAccept(sender,e.Sequence))return;
                var c=SceneObjectIdentity.Resolve<CoinActivated>(e.Scene,e.Path,e.Index);var trigger=c!=null?c.GetComponent<Collider>():null;
                if(!Eligible(c)||!c.isActiveAndEnabled||trigger==null||!trigger.enabled||
                    (trigger.ClosestPoint(e.Position)-e.Position).sqrMagnitude>9f||(player.Position-e.Position).sqrMagnitude>180*180)return;
                uint requestSequence=e.Sequence;
                ItemSync.BeginScenario();try{c.events?.Invoke();if(c.oneTime)trigger.enabled=false;}finally{ItemSync.EndScenario(null);}
                var response=Commit(c,e);receipts.Record(sender,requestSequence,response);
            }
            else
            {
                if(Plugin.IsHost||sender!=1)return;string key=Key(e);
                if(applied.TryGetValue(key,out var last)&&unchecked((int)(e.Sequence-last))<=0)return;
                if(pending.TryGetValue(key,out var old)&&unchecked((int)(e.Sequence-old.Sequence))<=0)return;
                if(Ready&&Apply(e))pending.Remove(key);else if(pending.Count<256||pending.ContainsKey(key))pending[key]=e;
            }
        }
        private static bool Apply(Event e)
        {
            var c=SceneObjectIdentity.Resolve<CoinActivated>(e.Scene,e.Path,e.Index);if(!Eligible(c))return false;
            if(!e.Initial){ItemSync.BeginScenario();try{c.events?.Invoke();}finally{ItemSync.EndScenario(null);}}
            if(c.oneTime){var trigger=c.GetComponent<Collider>();if(trigger!=null)trigger.enabled=false;}
            applied[Key(e)]=e.Sequence;return true;
        }
        internal static void Update()
        {
            if(!Ready||Plugin.IsHost||pending.Count==0)return;
            var done=completedScratch;done.Clear();foreach(var p in pending)if(Apply(p.Value))done.Add(p.Key);foreach(var key in done)pending.Remove(key);done.Clear();
        }
        internal static void SendCurrent(uint player)
        {
            if(Plugin==null||!Plugin.IsConnected||!Plugin.IsHost)return;
            foreach(var e in completed.Values){e.Initial=true;try{Plugin.Network.SendToPlayer(player,MessageType.CoinMechanismCommit,Encode(e));}finally{e.Initial=false;}}
        }
    }
    [HarmonyPatch(typeof(CoinActivated),"OnTriggerEnter")]
    internal static class SharedCoinMechanismPatch
    {private static bool Prefix(CoinActivated __instance,Collider other,out bool __state)=>CoinMechanismSync.Before(__instance,other,out __state);private static void Postfix(CoinActivated __instance,bool __state)=>CoinMechanismSync.After(__instance,__state);}
}
