using System;
using System.Collections.Generic;
using System.Linq;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Enemies;
using UnityEngine;

// Runs the production coordinator against deterministic fixtures. Does not
// emulate Unity physics, rendering, OnEnable, native wave growth or Harmony.
namespace ULTRAKILL.Bloodlink.Core
{
    internal static class AssetCatalog { internal static T[] Get<T>(bool missing=false) where T:UnityEngine.Object=>Resources.FindObjectsOfTypeAll<T>(); }
}
namespace HarmonyLib
{
    public sealed class HarmonyPatch : Attribute { public HarmonyPatch(Type t, string method) { } }
}
namespace UnityEngine
{
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public float sqrMagnitude=>x*x+y*y+z*z;
    }
    public struct Quaternion
    {
        public float x,y,z,w;
        public Quaternion(float x,float y,float z,float w){this.x=x;this.y=y;this.z=z;this.w=w;}
        public static Quaternion identity=>new Quaternion{w=1};
        public static float Dot(Quaternion a,Quaternion b)=>a.x*b.x+a.y*b.y+a.z*b.z+a.w*b.w;
    }
    public struct Scene {public bool Valid;public bool IsValid()=>Valid;}
    public class Object
    {
        public bool Destroyed;
        public static int Created;
        public static bool FailInstantiation;
        public static GameObject Instantiate(GameObject source,Vector3 v,Quaternion q,Transform parent)
        {
            if(FailInstantiation)throw new InvalidOperationException("fixture failure");
            Created++;
            var go=new GameObject(source.name+"(Clone)");go.transform.position=v;go.transform.rotation=q;go.transform.parent=parent;
            go.AddComponent<PhysicalShockwave>();return go;
        }
        public static void Destroy(Object o){if(o!=null)o.Destroyed=true;}
    }
    public class Component:Object
    {
        public GameObject gameObject;
        public Transform transform=>gameObject.transform;
        public string name=>gameObject.name;
        public T GetComponent<T>() where T:Component=>gameObject.GetComponent<T>();
        public T[] GetComponentsInChildren<T>(bool inactive=false) where T:Component=>gameObject.GetComponentsInChildren<T>(inactive);
        public T GetComponentInParent<T>(bool inactive=false) where T:Component
        {for(var t=transform;t!=null;t=t.parent){var c=t.gameObject.GetComponent<T>();if(c!=null)return c;}return null;}
    }
    public class MonoBehaviour:Component {public bool enabled=true;public void CancelInvoke(){} }
    public class Transform:Component
    {
        public Vector3 position,localScale;
        public Quaternion rotation;
        public Transform parent;
        public void SetParent(Transform p,bool keep){parent=p;}
    }
    public class GameObject:Object
    {
        private readonly List<Component> components=new List<Component>();
        public static readonly List<GameObject> All=new List<GameObject>();
        public string name;public bool activeSelf=true;public Scene scene;
        public Transform transform;
        public GameObject(string name){this.name=name;transform=AddComponent<Transform>();All.Add(this);}
        public T AddComponent<T>()where T:Component,new(){var c=new T{gameObject=this};components.Add(c);return c;}
        public T GetComponent<T>()where T:Component=>components.OfType<T>().FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive=false)where T:Component=>components.OfType<T>().ToArray();
        public void SetActive(bool active){activeSelf=active;}
    }
    public class Material:Object{}
    public class Renderer:Component{public void GetSharedMaterials(List<Material> list){} }
    public class Collider:Component{}
    public static class Time{public static float time,unscaledTime;}
    public static class Mathf{public static float Abs(float v)=>Math.Abs(v);public static float Max(float a,float b)=>Math.Max(a,b);}
    public static class Resources
    {
        public static readonly List<Object> Items=new List<Object>();
        public static T[] FindObjectsOfTypeAll<T>()where T:Object=>Items.OfType<T>().ToArray();
    }
}
public enum EnemyType { SisyphusPrime }
public class PhysicalShockwave:MonoBehaviour
{
    public bool enemy=true,ignorePlayerDash,hasHurtPlayer,noDamageToEnemy;
    public float speed,maxSize,force;public int damage;public EnemyType enemyType;public GameObject soundEffect;
}
public class ObjectActivator:MonoBehaviour
{public bool onAwake,dontActivateOnEnable,reactivateOnEnable,activateOnDisable;}
public class ScaleNFade:MonoBehaviour {public Renderer rend;}
public class NewMovement:MonoBehaviour{}
public static class MonoSingleton<T> where T:class {public static T Instance;}
namespace ULTRAKILL.Bloodlink.Networking {public enum MessageType { PhysicalShockwave } }
namespace ULTRAKILL.Bloodlink.Core
{
    public class FakeNetwork
    {
        public readonly List<object> Players=new List<object>{new object(),new object()};
        public bool SceneSnapshotSyncReady=true;public byte[] Sent;
        public void BroadcastReliable(ULTRAKILL.Bloodlink.Networking.MessageType t,byte[] bytes){Sent=bytes;}
    }
    public class BloodlinkPlugin
    {
        public static BloodlinkPlugin Instance=new BloodlinkPlugin();
        public bool IsConnected=true,IsHost;public FakeNetwork Network=new FakeNetwork();public int Warnings;
        public void LogPresentationWarning(string message){Warnings++;}
    }
}
internal static class ShockwaveLifecycleChecks
{
    private static int checks;
    private static void Check(bool value,string why){checks++;if(!value)throw new Exception(why);}
    private static byte[] Event(float speed=10,float maximum=100)
    {
        var p=BloodlinkPlugin.Instance;p.IsHost=true;
        var source=new GameObject("Ground wave").AddComponent<PhysicalShockwave>();
        source.transform.localScale=new Vector3(1,1,1);source.transform.rotation=Quaternion.identity;
        source.speed=speed;source.maxSize=maximum;source.damage=30;
        PhysicalShockwaveSync.Publish(source);p.IsHost=false;return p.Network.Sent;
    }
    private static void Reset()
    {PhysicalShockwaveSync.Reset();Resources.Items.Clear();Time.time=Time.unscaledTime=0;UnityEngine.Object.Created=0;}
    private static void Prefab()
    {var go=new GameObject("Ground wave");Resources.Items.Add(go.AddComponent<PhysicalShockwave>());}
    private static void Main()
    {
        Reset();var packet=Event();PhysicalShockwaveSync.Receive(1,packet);
        Check(UnityEngine.Object.Created==0,"missing asset queues without spawning a substitute");
        Prefab();Time.time=Time.unscaledTime=.6f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==1,"asset becoming available creates the deferred wave");
        var spawned=GameObject.All.Last(x=>x.GetComponent<RemoteShockwaveMarker>()!=null);
        Check(Math.Abs(spawned.transform.localScale.x-7)<.001f,"deferred wave fast-forwards native growth");
        var wave=spawned.GetComponent<PhysicalShockwave>();
        Check(wave.damage==30&&wave.noDamageToEnemy&&wave.enemy,"native local-player damage retained without enemy damage");
        PhysicalShockwaveSync.Receive(1,packet);Check(UnityEngine.Object.Created==1,"duplicate event does not duplicate the wave");
        Reset();packet=Event();PhysicalShockwaveSync.Receive(1,packet);Prefab();Time.time=Time.unscaledTime=2;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==0,"stale missing asset does not create a new attack later");
        Reset();packet=Event(100,10);PhysicalShockwaveSync.Receive(1,packet);Prefab();Time.time=Time.unscaledTime=.6f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==0,"already-expanded ring is not restarted at birth");
        Reset();packet=Event();PhysicalShockwaveSync.Receive(1,packet);PhysicalShockwaveSync.Reset();Prefab();Time.time=Time.unscaledTime=.6f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==0,"world reset discards queued waves");
        Reset();Prefab();packet=Event();PhysicalShockwaveSync.Receive(2,packet);
        Check(UnityEngine.Object.Created==0,"non-host sender cannot create a wave");
        PhysicalShockwaveSync.Receive(1,packet);Check(UnityEngine.Object.Created==1,"valid host event still works");
        Reset();
        for (int i=0;i<5;i++) PhysicalShockwaveSync.Receive(1,Event());
        Prefab();Time.time=Time.unscaledTime=.6f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==4,"retry work is bounded to four spawns per tick");
        Time.time=Time.unscaledTime=.8f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==5,"remaining deferred wave is serviced on the next tick");
        Reset();Prefab();var earlier=Event();var later=Event();
        PhysicalShockwaveSync.Receive(1,later);PhysicalShockwaveSync.Receive(1,earlier);
        Check(UnityEngine.Object.Created==2,"distinct reordered events are retained without global last-sequence loss");
        Reset();Prefab();packet=Event();BloodlinkPlugin.Instance.Network.SceneSnapshotSyncReady=false;
        PhysicalShockwaveSync.Receive(1,packet);Check(UnityEngine.Object.Created==0,"loading barrier defers creation");
        BloodlinkPlugin.Instance.Network.SceneSnapshotSyncReady=true;Time.time=Time.unscaledTime=.1f;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==1,"ready barrier resumes deferred creation");
        Reset();Prefab();packet=Event();UnityEngine.Object.FailInstantiation=true;
        PhysicalShockwaveSync.Receive(1,packet);UnityEngine.Object.FailInstantiation=false;
        Time.time=Time.unscaledTime=1;PhysicalShockwaveSync.Update();
        Check(UnityEngine.Object.Created==0&&BloodlinkPlugin.Instance.Warnings>0,"bad prefab is reported and dropped rather than retried every frame");
        Console.WriteLine("PASS: "+checks+" production shockwave lifecycle checks; no Unity physics/rendering or Steam executed.");
    }
}
