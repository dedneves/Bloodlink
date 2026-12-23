using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using Train;

// Executes the production route guard, tram coordinator and wire codecs with
// deterministic component/network fixtures. Not a Unity physics/rendering test.
namespace UnityEngine
{
    public struct Vector3
    {
        public float x,y,z; public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public float sqrMagnitude=>x*x+y*y+z*z;
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);
    }
    public struct Quaternion
    {
        public float x,y,z,w; public Quaternion(float x,float y,float z,float w){this.x=x;this.y=y;this.z=z;this.w=w;}
        public static float Angle(Quaternion a,Quaternion b)=>Math.Abs(a.w-b.w)*180;
    }
    public static class Mathf
    {
        public static float Abs(float n)=>Math.Abs(n);public static float Exp(float n)=>MathF.Exp(n);
        public static float Lerp(float a,float b,float t)=>a+(b-a)*Math.Clamp(t,0,1);
    }
    public static class Time { public static float unscaledTime=1,timeScale=1,fixedUnscaledDeltaTime=.02f; }
    public class Component
    {
        public GameObject gameObject;public string name=>gameObject.name;public Transform transform=>gameObject.transform;
        public bool isActiveAndEnabled=>gameObject.activeSelf;public int GetInstanceID()=>System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>();
        public T[] GetComponentsInChildren<T>(bool inactive) where T:Component=>gameObject.GetComponentsInChildren<T>(inactive);
    }
    public class Transform:Component { public Transform parent; public Vector3 position;public Quaternion rotation=new Quaternion(0,0,0,1);public void SetPositionAndRotation(Vector3 p,Quaternion q){position=p;rotation=q;} }
    public class Rigidbody:Component { public void MovePosition(Vector3 p){transform.position=p;}public void MoveRotation(Quaternion q){transform.rotation=q;} }
    public class GameObject
    {
        public static readonly List<GameObject> All=new List<GameObject>();
        private readonly List<Component> components=new List<Component>();public readonly List<GameObject> Children=new List<GameObject>();
        public string name;public bool activeSelf=true,Backup,Primed=true;public Transform transform;public Scene scene=SceneManager.GetActiveScene();
        public bool activeInHierarchy=>activeSelf&&(transform.parent==null||transform.parent.gameObject.activeInHierarchy);
        public GameObject(string name){this.name=name;transform=Add<Transform>();All.Add(this);}
        public T Add<T>() where T:Component,new(){var c=new T{gameObject=this};components.Add(c);return c;}
        public T GetComponent<T>() where T:Component=>components.OfType<T>().FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive) where T:Component=>components.OfType<T>().Concat(Children.SelectMany(x=>x.GetComponentsInChildren<T>(inactive))).ToArray();
        public void SetActive(bool active){if(!FraudTvPassage.TryHandleActivation(this,active,out bool allow)||allow)activeSelf=active;}
        public GameObject Child(string name){var child=new GameObject(name);child.transform.parent=transform;Children.Add(child);return child;}
    }
}
namespace UnityEngine.SceneManagement
{
    public struct Scene:IEquatable<Scene>
    {
        public int handle;public string name;public bool Equals(Scene other)=>handle==other.handle;
        public static bool operator ==(Scene a,Scene b)=>a.Equals(b);public static bool operator !=(Scene a,Scene b)=>!a.Equals(b);
        public override bool Equals(object other)=>other is Scene s&&Equals(s);public override int GetHashCode()=>handle;
    }
    public static class SceneManager{public static int Handle=1;public static Scene GetActiveScene()=>new Scene{handle=Handle,name="Level 8-1"};}
}
namespace HarmonyLib
{
    [AttributeUsage(AttributeTargets.Class,AllowMultiple=true)]public class HarmonyPatch:Attribute
    {public HarmonyPatch(Type t,string m){}public HarmonyPatch(Type t,string m,Type[] a){}}
}
public static class SceneHelper { public static string CurrentScene="Level 8-1"; }
public class FakeEvent {public int Count;public int GetPersistentEventCount()=>Count;}
public class UltrakillEvent {public GameObject[] toActivateObjects,toDisActivateObjects;public FakeEvent onActivate=new FakeEvent(),onDisActivate=new FakeEvent();}
public class ObjectActivator:Component {public UltrakillEvent events=new UltrakillEvent();}
public class NewMovement:Component {public bool dead;}
public static class MonoSingleton<T> where T:Component
{public static T Current;public static bool TryGetInstance(out T value){value=Current;return value!=null;}}
public class CheckPoint:Component {public List<GameObject> newRooms=new List<GameObject>();}
namespace ULTRAKILL.Portal {public class Portal:Component{public Transform entry,exit;public bool mirror;}}
public class TramControl:Component
{
    public Tram targetTram;public int currentSpeedStep,Calls;public float zapAmount,maxPlayerDistance=15;
    public void SpeedUp(){SpeedUp(1);}public void SpeedDown(){SpeedDown(1);}
    public bool SpeedUp(int amount){Calls++;currentSpeedStep+=amount;return true;}public bool SpeedDown(int amount){Calls++;currentSpeedStep-=amount;return true;}
    public void Zap(){Calls++;zapAmount=targetTram.zapAmount=5;}
    public void UpdateSpeedIndicators(){}public void UpdateZapEffects(){}
}
namespace Train
{
    public class TrainTrackPoint:Component{}
    public class TramPath
    {
        public TrainTrackPoint start,end;public float distanceTravelled;public float DistanceTotal=>100;
        public TramPath(TrainTrackPoint a,TrainTrackPoint b){start=a;end=b;}
    }
    public class Tram:Component
    {
        public bool poweredOn=true;public float speed,zapAmount;public float computedSpeed=>speed;
        public TramControl controller;public TrainTrackPoint currentPoint;public TramPath currentPath;public Rigidbody rb;public GameObject deathZones;
        public void TurnOn(){poweredOn=true;}public void ShutDown(){poweredOn=false;}
        public void UpdateWorldPosition(){transform.position=new Vector3(currentPath.distanceTravelled,0,0);}public void UpdateWorldRotation(){}
    }
    public class ConnectedTram:Component{public void UpdateTram(TramPath path){}}
}
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed class FakePlayer {public int Health=100,MovementFlags;public uint PlayerId;public Vector3 Position;}
    public sealed class FakeNetwork
    {
        public bool SceneSnapshotSyncReady=true,Fresh=true;public uint LocalPlayerId=1;public readonly Dictionary<uint,FakePlayer> Players=new Dictionary<uint,FakePlayer>();
        public readonly List<(MessageType Type,byte[] Payload)> Sent=new List<(MessageType,byte[])>();
        public void SendToHost(MessageType t,byte[] b){Sent.Add((t,b));}public void SendToPlayer(uint id,MessageType t,byte[] b){Sent.Add((t,b));}
        public void BroadcastUnreliable(MessageType t,byte[] b){Sent.Add((t,b));}public bool HasFreshPlayerSnapshot(uint id,float seconds)=>Fresh;
    }
    public sealed class BloodlinkPlugin
    {
        public static BloodlinkPlugin Instance=new BloodlinkPlugin();public bool IsConnected=true,IsHost=true;public readonly FakeNetwork Network=new FakeNetwork();
        public readonly System.Collections.Generic.List<string> Warnings=new System.Collections.Generic.List<string>();
        internal void LogPresentationWarning(string message){Warnings.Add(message);}
    }
    public static class SceneQuery {public static T[] Find<T>(bool inactive=false) where T:Component=>GameObject.All.Select(x=>x.GetComponent<T>()).Where(x=>x!=null).ToArray();
        public static bool TryFindPeriodic<T>(bool inactive,out T[] result) where T:Component{result=Find<T>(inactive);return true;}}
}
namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class SceneObjectIdentity
    {
        internal static bool MissingTrack;
        internal static bool HasPrimedIdentity(Transform t)=>t.gameObject.Primed;
        internal static bool IsCheckpointBackup(Transform t)=>t.gameObject.Backup;
        internal static bool IsCurrentScene(string s)=>s=="Level 8-1";
        internal static bool TryBuild(Component c,out string scene,out string path,out byte index){scene="Level 8-1";path=c.name;index=0;return true;}
        internal static bool TryBuildPath(Transform t,out string path){path=t.name;return true;}
        internal static T Resolve<T>(string scene,string path,byte index) where T:Component=>MissingTrack&&typeof(T)==typeof(TrainTrackPoint)?null:GameObject.All.Where(g=>g.name==path).Select(g=>g.GetComponent<T>()).FirstOrDefault(x=>x!=null);
    }
    internal static class SceneLoadPatch {internal static bool BlocksSharedWorldSimulation,Drive=true;internal static bool CanDriveMechanisms(uint id)=>Drive;}
}
internal static class PassageTramChecks
{
    private static int checks;
    private static void Check(bool value,string name){checks++;if(!value)throw new Exception(name);}
    private static void Reject(Action action,string name){try{action();}catch(InvalidDataException){checks++;return;}catch(EndOfStreamException){checks++;return;}throw new Exception("Accepted "+name);}
    private static ULTRAKILL.Portal.Portal Portal(GameObject root,string name,bool active)
    {var go=root.Child(name);go.activeSelf=active;var p=go.Add<ULTRAKILL.Portal.Portal>();p.entry=go.transform;p.exit=new GameObject(name+" exit").transform;return p;}
    // 8-1: the room and the exit surface behind the TV are switched off by the
    // first player who walks on, while the other one is still watching the TV.
    private static void NearbyRooms()
    {
        var plugin=BloodlinkPlugin.Instance;var network=plugin.Network;network.Players.Clear();
        var hall=new GameObject("Hallway");var exit=hall.Child("Quad (1)");
        var start=new GameObject("Start");var set=start.Child("TV");var screen=Portal(set,"TV portal",true);screen.exit=exit.transform;
        var lobby=new GameObject("Lobby");
        var me=new GameObject("Player").Add<NewMovement>();MonoSingleton<NewMovement>.Current=me;
        var guest=new FakePlayer{PlayerId=2,Position=new Vector3(500,0,0)};network.Players[2]=guest;
        void Tick(){Time.unscaledTime+=2;FraudTvPassage.Update();}
        FraudTvPassage.Prime(SceneManager.GetActiveScene());

        exit.SetActive(false);Check(exit.activeSelf,"the exit surface stays while the local player watches the TV");
        hall.SetActive(false);Check(hall.activeSelf,"the room behind the TV stays while the local player watches it");
        Tick();Check(hall.activeSelf&&exit.activeSelf,"small movements near the TV do not release it");
        lobby.SetActive(false);Check(!lobby.activeSelf,"unrelated rooms unload normally");
        me.transform.position=new Vector3(500,0,0);guest.Position=new Vector3(3,0,0);
        Tick();Check(hall.activeSelf,"a teammate near the TV keeps the passage");
        guest.Position=new Vector3(500,0,0);
        Tick();Check(!hall.activeSelf&&!exit.activeSelf,"the authored retirement happens once nobody is near");
        guest.Position=new Vector3(3,0,0);
        Tick();Check(hall.activeSelf&&exit.activeSelf,"a player who comes back finds the TV working");
        network.Fresh=false;Tick();Check(!hall.activeSelf,"a player without fresh data does not hold rooms");network.Fresh=true;
        hall.SetActive(true);exit.SetActive(true);Tick();Check(hall.activeSelf&&exit.activeSelf,"native activation cancels a waiting retirement");
        me.transform.position=new Vector3(1,0,0);start.SetActive(false);hall.SetActive(false);
        me.transform.position=new Vector3(500,0,0);guest.Position=new Vector3(500,0,0);Tick();Tick();
        Check(!start.activeSelf&&!hall.activeSelf,"both ends unload after everyone left");
        me.transform.position=new Vector3(1,0,0);Tick();
        Check(!start.activeSelf&&!hall.activeSelf,"a TV whose own room is off never revives the level behind it");
        MonoSingleton<NewMovement>.Current=null;network.Players.Clear();
    }
    private static void Main()
    {
        var tv=new GameObject("TV");var primary=Portal(tv,"Quad",true);var alternative=Portal(tv,"Quad (Alt)",false);
        var switcher=new GameObject("ChannelChanger").Add<ObjectActivator>();switcher.events.toActivateObjects=new[]{alternative.gameObject};switcher.events.toDisActivateObjects=new[]{primary.gameObject};
        FraudTvPassage.Prime(SceneManager.GetActiveScene());
        alternative.gameObject.SetActive(true);primary.gameObject.SetActive(false);FraudTvPassage.Update();
        Check(primary.gameObject.activeSelf&&!alternative.gameObject.activeSelf,"a leader's channel change cannot consume the follower's original TV");
        FraudTvPassage.Traversed(alternative);FraudTvPassage.Update();
        Check(primary.gameObject.activeSelf,"traversing another route cannot release the original TV guard");
        FraudTvPassage.Traversed(primary);Check(primary.gameObject.activeSelf,"native traversal callback does not tear down the portal while it runs");
        FraudTvPassage.Update();Check(!primary.gameObject.activeSelf&&alternative.gameObject.activeSelf,"after local crossing the pending alternative is selected atomically");
        alternative.gameObject.SetActive(false);FraudTvPassage.Update();Check(alternative.gameObject.activeSelf,"retirement cannot turn off the last selected route");
        tv.SetActive(false);Check(tv.activeSelf,"retiring the TV parent cannot remove both portal routes");
        BloodlinkPlugin.Instance.IsConnected=false;FraudTvPassage.ResetSession();
        primary.gameObject.SetActive(true);alternative.gameObject.SetActive(false);
        primary.gameObject.SetActive(false);alternative.gameObject.SetActive(true);
        BloodlinkPlugin.Instance.IsConnected=true;FraudTvPassage.Update();
        Check(alternative.gameObject.activeSelf&&!primary.gameObject.activeSelf,"starting a host after offline TV progression does not rewind the channel");
        var screen=Portal(new GameObject("TV"),"Single TV",true);FraudTvPassage.Prime(SceneManager.GetActiveScene());
        screen.gameObject.SetActive(false);Check(screen.gameObject.activeSelf,"one-way TV remains usable for remaining participants");
        screen.gameObject.Backup=true;screen.gameObject.SetActive(false);Check(!screen.gameObject.activeSelf,"checkpoint templates may deactivate normally");
        var room=new GameObject("Restored room");var freshTv=room.Child("TV");var restored=Portal(freshTv,"Restored TV",true);
        var cp=new GameObject("Checkpoint").Add<CheckPoint>();cp.newRooms.Add(room);FraudTvPassage.RegisterCheckpointRooms(cp);
        restored.gameObject.SetActive(false);Check(restored.gameObject.activeSelf,"live checkpoint room TV is registered without a full-scene scan");
        cp.newRooms.Add(room);FraudTvPassage.RegisterCheckpointRooms(cp);Check(restored.gameObject.activeSelf,"duplicate checkpoint notification is harmless");
        BloodlinkPlugin.Instance.IsConnected=false;restored.gameObject.SetActive(false);Check(!restored.gameObject.activeSelf,"offline TV retirement stays native");BloodlinkPlugin.Instance.IsConnected=true;
        NearbyRooms();
        for(int direction=-1;direction<=1;direction++)
        {
            var command=new TramCommandData{Scene="Level 8-1",Path="Cart panel",Index=2,Sequence=3,Direction=direction,Amount=direction==0?1:16};
            var bytes=TramCommandCodec.Encode(command);var back=TramCommandCodec.Decode(bytes);
            Check(back.Direction==direction&&back.Amount==command.Amount&&back.Index==2&&back.Sequence==3,"tram command identity and action");
            for(int n=0;n<bytes.Length;n++)Reject(()=>TramCommandCodec.Decode(bytes.Take(n).ToArray()),"truncated tram command");
            Reject(()=>TramCommandCodec.Decode(bytes.Concat(new byte[]{0}).ToArray()),"trailing tram command");
        }
        var bad=new TramCommandData{Scene="Level 8-1",Path="panel",Sequence=1,Direction=2,Amount=1};Reject(()=>TramCommandCodec.Encode(bad),"unknown action");
        bad.Direction=0;bad.Amount=16;Reject(()=>TramCommandCodec.Encode(bad),"arbitrary zap amount");bad.Amount=1;bad.Sequence=0;Reject(()=>TramCommandCodec.Encode(bad),"zero sequence");
        bad.Sequence=1;bad.Path="bad\npath";Reject(()=>TramCommandCodec.Encode(bad),"control characters");
        Check(TramPlaybackPolicy.PredictDistance(10,20,.05f,0,100)==10,"pause does not extrapolate cart");
        Check(Math.Abs(TramPlaybackPolicy.PredictDistance(10,20,.05f,.1f,100)-10.1f)<.001f,"slow motion scales extrapolation");
        Check(TramPlaybackPolicy.PredictDistance(10,-200,4,1,100)==0,"backward extrapolation clamps at rail start");
        Check(TramPlaybackPolicy.PredictDistance(99,200,4,1,100)==100,"extrapolation cannot pass the rail endpoint");
        var plugin=BloodlinkPlugin.Instance;var network=plugin.Network;
        plugin.IsHost=false;SceneLoadPatch.BlocksSharedWorldSimulation=true;
        Check(!TramSync.Control(null,1,1),"loading barrier does not create a cart command");
        SceneLoadPatch.BlocksSharedWorldSimulation=false;plugin.IsHost=true;
        network.Players[1]=new FakePlayer{PlayerId=1,Position=new Vector3(100,0,0)};network.Players[2]=new FakePlayer{PlayerId=2};
        var tram=new GameObject("Cart").Add<Tram>();tram.rb=tram.gameObject.Add<Rigidbody>();tram.speed=25;
        var start=new GameObject("Rail A").Add<TrainTrackPoint>();var end=new GameObject("Rail B").Add<TrainTrackPoint>();tram.currentPath=new TramPath(start,end){distanceTravelled=25};
        var panel=new GameObject("Cart panel").Add<TramControl>();panel.targetTram=tram;tram.controller=panel;
        TramSync.Reset();plugin.IsHost=false;network.Sent.Clear();
        Check(!TramSync.Control(panel,1,1)&&network.Sent.Count==1,"client click sends one command without native local speed authority");
        var click=network.Sent[0].Payload;plugin.IsHost=true;TramSync.ReceiveCommand(2,click);
        Check(panel.currentSpeedStep==1&&panel.Calls==1,"host executes client's speed-up");TramSync.ReceiveCommand(2,click);Check(panel.Calls==1,"duplicate click does not accelerate twice");
        plugin.IsHost=false;network.Sent.Clear();TramSync.Control(panel,0,1);plugin.IsHost=true;TramSync.ReceiveCommand(2,network.Sent[0].Payload);Check(panel.zapAmount==5,"client electrical boost is applied on host");
        var before=panel.Calls;plugin.IsHost=false;network.Sent.Clear();TramSync.Control(panel,-1,1);plugin.IsHost=true;SceneLoadPatch.Drive=false;TramSync.ReceiveCommand(2,network.Sent[0].Payload);SceneLoadPatch.Drive=true;Check(panel.Calls==before,"loading player cannot operate the cart");
        panel.currentSpeedStep=3;TramSync.CheckDistance(panel);Check(panel.currentSpeedStep==3,"remote rider keeps cart moving when host is far away");network.Fresh=false;TramSync.CheckDistance(panel);Check(panel.currentSpeedStep==0,"stale rider cannot retain cart authority");network.Fresh=true;
        network.Sent.Clear();TramSync.SendCurrent(2);var snapshot=network.Sent.Single(x=>x.Type==MessageType.TramState).Payload;
        plugin.IsHost=false;TramSync.Receive(1,snapshot);SceneObjectIdentity.MissingTrack=true;tram.transform.position=new Vector3(999,999,999);
        Check(!TramSync.Simulate(tram)&&tram.transform.position.x==0,"unresolved rail uses recorded authoritative pose instead of freezing outside the map");
        SceneObjectIdentity.MissingTrack=false;Time.unscaledTime+=.3f;TramSync.Simulate(tram);Check(tram.currentPath!=null&&tram.transform.position.x>20,"rail resolution retries and resumes spline playback");
        TramSync.Reset();tram.transform.position=new Vector3(20,0,0);Check(!TramSync.Simulate(tram)&&tram.transform.position.x==20,"new world does not replay an old cart sample");
        plugin.IsHost=true;TramSync.Reset();tram.speed=0;int Sends(int ticks){network.Sent.Clear();for(int i=0;i<ticks;i++){Time.unscaledTime+=.051f;TramSync.Update();}return network.Sent.Count(x=>x.Type==MessageType.TramState);}
        Sends(4);int parked=Sends(40);Check(parked>=2&&parked<=6,"a parked cart is only repeated now and then ("+parked+")");
        tram.speed=5;Check(Sends(20)==20,"a moving cart is sent on every tick");tram.speed=0;Sends(1);tram.zapAmount=3;Check(Sends(1)==1,"a recharging cart is sent at once");
        plugin.IsHost=false;TramSync.Reset();
        plugin.IsConnected=false;Check(TramSync.Simulate(tram),"offline cart simulation stays native");
        Console.WriteLine("PASS: "+checks+" production TV route/tram coordinator/codec checks with deterministic engine-free fixtures. No Unity or Steam launched.");
    }
}
