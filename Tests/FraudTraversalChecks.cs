using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
using UnityEngine.Events;

// Engine-free component graph fixtures. The classification and portal geometry
// are compiled from production sources; these fixtures do not validate Unity
// rendering, native callbacks, portal physics or a multiplayer session.
namespace UnityEngine
{
    public class Object { }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform => gameObject.transform;
        public T GetComponent<T>() where T : Component => gameObject.GetComponent<T>();
        public T GetComponentInChildren<T>(bool includeInactive) where T : Component => gameObject.GetComponentsInChildren<T>(includeInactive).FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool includeInactive) where T : Component => gameObject.GetComponentsInChildren<T>(includeInactive);
        public T GetComponentInParent<T>(bool includeInactive) where T : Component => gameObject.GetComponent<T>();
    }
    public class Transform : Component { }
    public class MonoBehaviour : Component { }
    public class Renderer : Component { }
    public class AudioSource : Component { }
    public class Collider : Component { }
    public class Canvas : Component { }
    public class GameObject : Object
    {
        private readonly List<Component> components = new List<Component>();
        public readonly List<GameObject> Children = new List<GameObject>();
        public bool Primed = true, Backup;
        public UnityEngine.SceneManagement.Scene scene;
        public Transform transform;
        public GameObject() { transform = Add<Transform>(); }
        public T Add<T>() where T : Component, new() { var c = new T { gameObject = this }; components.Add(c); return c; }
        public T GetComponent<T>() where T : Component => components.OfType<T>().FirstOrDefault();
        public T GetComponentInChildren<T>(bool inactive) where T : Component => GetComponentsInChildren<T>(inactive).FirstOrDefault();
        public T[] GetComponentsInChildren<T>(bool inactive) where T : Component => components.OfType<T>().Concat(Children.SelectMany(x => x.GetComponentsInChildren<T>(inactive))).ToArray();
    }
}
namespace UnityEngine.Events
{
    public class UnityEvent
    {
        private readonly List<(UnityEngine.Object target, string method)> calls = new List<(UnityEngine.Object, string)>();
        public void Add(UnityEngine.Object target, string method) => calls.Add((target, method));
        public int GetPersistentEventCount() => calls.Count;
        public UnityEngine.Object GetPersistentTarget(int index) => calls[index].target;
        public string GetPersistentMethodName(int index) => calls[index].method;
    }
}
namespace UnityEngine.SceneManagement
{
    public struct Scene { public int handle; public string name; }
    public static class SceneManager { public static int Handle = 1; public static Scene GetActiveScene() => new Scene { handle = Handle }; }
}
public class UltrakillEvent { public GameObject[] toActivateObjects, toDisActivateObjects; public UnityEvent onActivate = new UnityEvent(), onDisActivate = new UnityEvent(); }
public class ObjectActivator : MonoBehaviour { public bool forEnemies; public UltrakillEvent events = new UltrakillEvent(); }
public class OnCameraVisible : MonoBehaviour { public UltrakillEvent onVisible = new UltrakillEvent(); }
public class PlayOnAwakeTracker : MonoBehaviour { }
public class FadeOut : MonoBehaviour { }
public class MusicManager : MonoBehaviour { }
public class CopyPositionAndRotation : MonoBehaviour { }
public class MovingPlatform : MonoBehaviour { }
public class Screenshaker : MonoBehaviour { }
public static class SceneHelper { public static string CurrentScene = ""; }
public class PuzzleFixture : MonoBehaviour { }
namespace ULTRAKILL.Portal { public class Portal : UnityEngine.MonoBehaviour { public UnityEngine.Transform entry, exit; } }
namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class SceneObjectIdentity
    {
        internal static bool HasPrimedIdentity(Transform t) => t.gameObject.Primed;
        internal static bool IsCheckpointBackup(Transform t) => t.gameObject.Backup;
    }
}
internal static class FraudTraversalChecks
{
    private static int checks;
    private static void Check(bool value, string name) { checks++; if (!value) throw new Exception(name); }
    private static void Reject(Action action, string name)
    {
        try { action(); } catch (InvalidDataException) { checks++; return; } catch (EndOfStreamException) { checks++; return; }
        throw new Exception("Accepted invalid claim: " + name);
    }
    private static OnCameraVisible View()
    {
        var go = new GameObject(); go.Add<Renderer>(); var view = go.Add<OnCameraVisible>();
        view.onVisible.onDisActivate.Add(go, "SetActive"); view.onVisible.onDisActivate.Add(view, "set_enabled"); return view;
    }
    private static ObjectActivator Controller(OnCameraVisible view)
    {
        var a = new GameObject().Add<ObjectActivator>(); a.events.onActivate.Add(view, "set_enabled"); return a;
    }
    private static GameObject AudioRoot()
    {
        var root = new GameObject(); var sound = new GameObject(); root.Children.Add(sound); var audio = sound.Add<AudioSource>(); sound.Add<PlayOnAwakeTracker>();
        var bell = new GameObject(); root.Children.Add(bell); var activate = bell.Add<ObjectActivator>(); activate.events.onActivate.Add(audio, "Play"); return root;
    }
    private static void Main()
    {
        Check(PortalWarpPolicy.CrossesWithFlips(0,0,1,0,0,1,4,8,3,true,false),"camera-flipped entrance keeps the same valid doorway");
        Check(!PortalWarpPolicy.CrossesWithFlips(0,0,1,0,0,1,4,8,3,false,false),"non-flipping geometry cannot gain alternate orientations");
        Check(PortalWarpPolicy.CrossesWithFlips(0,0,1,0,0,-1,4,8,3,true,true),"both local camera flips preserve native travel");
        Check(!PortalWarpPolicy.CrossesWithFlips(10,0,1,10,0,1,4,8,3,true,true),"camera flip cannot bypass portal aperture");
        var surface=new GameObject();surface.Add<Renderer>();var preservedView=surface.Add<OnCameraVisible>();
        preservedView.onVisible.onDisActivate.Add(surface,"SetActive");
        Check(LocalViewCulling.PreserveSurface(preservedView),"only structurally cosmetic self-retiring TV surfaces are preserved");
        preservedView.onVisible.onActivate.Add(new GameObject().Add<PuzzleFixture>(),"Activate");LocalViewCulling.Reset();
        Check(!LocalViewCulling.PreserveSurface(preservedView),"progression graph cannot be overridden by TV preservation");
        Check(PortalWarpPolicy.Crosses(0,0,-1,0,0,1,4,8,3), "forward authored door crossing");
        Check(!PortalWarpPolicy.Crosses(0,0,1,0,0,-1,4,8,3), "backface cannot invent a crossing");
        Check(!PortalWarpPolicy.Crosses(0,0,-1,0,0,300,4,8,3), "unrelated destination exceeds movement budget after unfolding");
        Check(!PortalWarpPolicy.Crosses(10,0,-1,10,0,1,4,8,3), "another door aperture is not authorized");
        Check(!PortalWarpPolicy.Crosses(0,20,-1,0,20,1,4,8,3), "outside authored height");
        Check(!PortalWarpPolicy.Crosses(0,0,-1,0,0,1,4,8,0), "zero movement budget");
        Check(!PortalWarpPolicy.Crosses(0,0,3,0,0,4,4,8,3), "both samples beyond entrance");
        Check(PortalWarpPolicy.Crosses(0,-3,-1,0,-3,1,4,4,3), "camera/root capsule offset");
        foreach (float invalid in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity})
        {
            Check(!PortalWarpPolicy.Crosses(invalid,0,-1,0,0,1,4,8,3), "nonfinite start");
            Check(!PortalWarpPolicy.Crosses(0,0,-1,invalid,0,1,4,8,3), "nonfinite end");
            Check(!PortalWarpPolicy.Crosses(0,0,-1,0,0,1,invalid,8,3), "nonfinite aperture");
            Check(!PortalWarpPolicy.Crosses(0,0,-1,0,0,1,4,8,invalid), "nonfinite budget");
        }
        for (int x=-20;x<=20;x++)
            Check(PortalWarpPolicy.Crosses(x,0,-1,x,0,1,4,8,3)==(Math.Abs(x)<=2), "aperture rejects side offsets");
        LocalViewCulling.Reset(); var view=View(); var controller=Controller(view);
        controller.events.onActivate.Add(new GameObject().Add<MusicManager>(),"StartMusic");
        controller.events.toDisActivateObjects = new[]{AudioRoot()};
        Check(LocalViewCulling.OwnsActivator(controller), "native ScreenDeactivator-shaped graph stays local");
        Check(LocalViewCulling.OwnsActivation(view.gameObject), "camera quad retirement is not shared state");
        var puzzleView=View(); puzzleView.onVisible.onActivate.Add(new GameObject().Add<PuzzleFixture>(),"Activate");
        Check(!LocalViewCulling.OwnsActivation(puzzleView.gameObject), "camera event with gameplay listener stays shared");
        Check(!LocalViewCulling.OwnsActivator(Controller(puzzleView)), "unknown nested callback cannot become local");
        var room=Controller(View()); var geometry=new GameObject(); geometry.Add<Renderer>(); room.events.toActivateObjects=new[]{geometry};
        Check(!LocalViewCulling.OwnsActivator(room), "room/portal geometry changes are not cosmetic culling");
        var strangeAudio=AudioRoot(); strangeAudio.Add<PuzzleFixture>(); var unknown=Controller(View()); unknown.events.toDisActivateObjects=new[]{strangeAudio};
        Check(!LocalViewCulling.OwnsActivator(unknown), "audio subtree with unknown script stays shared");
        var ordinary=new GameObject().Add<ObjectActivator>();
        Check(!LocalViewCulling.OwnsActivator(ordinary), "ordinary mechanism stays shared");
        // 8-1 lobby door zones: only CopyPositionAndRotation.set_target -> per-player route.
        var routedExit=new GameObject(); var copy=routedExit.Add<CopyPositionAndRotation>();
        var route=new GameObject().Add<ObjectActivator>(); route.events.onActivate.Add(copy,"set_target");
        Check(LocalViewCulling.OwnsActivator(route), "door route zone (set_target only) stays local per player");
        var door=new GameObject().Add<ULTRAKILL.Portal.Portal>(); door.exit=routedExit.transform; door.entry=new GameObject().transform;
        Check(LocalViewCulling.IsPlayerRoutedPortal(door), "portal whose exit follows a route target is player-routed");
        var plainDoor=new GameObject().Add<ULTRAKILL.Portal.Portal>(); plainDoor.exit=new GameObject().transform; plainDoor.entry=new GameObject().transform;
        Check(!LocalViewCulling.IsPlayerRoutedPortal(plainDoor), "ordinary portal is not player-routed");
        var mixed=new GameObject().Add<ObjectActivator>(); mixed.events.onActivate.Add(copy,"set_target"); mixed.events.toActivateObjects=new[]{new GameObject()};
        Check(!LocalViewCulling.OwnsActivator(mixed), "route zone that also toggles objects stays shared");
        // 8-1 hotel hallway: PortalMover enables the platform carrying the TV's destination portal.
        SceneHelper.CurrentScene="Level 8-1";
        var hallway=new GameObject(); var mover=hallway.Add<MovingPlatform>(); var hallwayPortal=hallway.Add<ULTRAKILL.Portal.Portal>();
        var shaker=new GameObject(); shaker.Add<Screenshaker>();
        var portalMover=new GameObject().Add<ObjectActivator>(); portalMover.events.onActivate.Add(mover,"set_enabled"); portalMover.events.toActivateObjects=new[]{shaker};
        Check(LocalViewCulling.IsLocalPortalMover(mover), "Fraud platform carrying a portal is per-player");
        Check(LocalViewCulling.OwnsActivator(portalMover), "PortalMover (enable portal platform + shake) stays local");
        Check(LocalViewCulling.IsPlayerRoutedPortal(hallwayPortal), "portal on a per-player mover is player-routed");
        var plainPlatform=new GameObject().Add<MovingPlatform>();
        var lift=new GameObject().Add<ObjectActivator>(); lift.events.onActivate.Add(plainPlatform,"set_enabled");
        Check(!LocalViewCulling.OwnsActivator(lift), "ordinary moving platform activator stays shared");
        SceneHelper.CurrentScene="Level 4-4";
        Check(!LocalViewCulling.IsLocalPortalMover(mover), "portal movers outside Fraud stay shared");
        // 8-1 ScreenDeactivator arms the camera trigger of hallway portal Quad (1), which has no Renderer.
        var hallQuad=new GameObject(); hallQuad.Add<ULTRAKILL.Portal.Portal>(); var hallView=hallQuad.Add<OnCameraVisible>();
        hallView.onVisible.onActivate.Add(hallQuad,"SetActive"); hallView.onVisible.onActivate.Add(hallView,"set_enabled");
        var screenDeactivator=new GameObject().Add<ObjectActivator>(); screenDeactivator.events.onActivate.Add(hallView,"set_enabled"); screenDeactivator.events.onActivate.Add(new GameObject().Add<MusicManager>(),"StartMusic");
        Check(LocalViewCulling.OwnsActivator(screenDeactivator), "arming a renderer-less portal retirement trigger stays local (8-1 TV)");
        var armedGameplayView=new GameObject().Add<OnCameraVisible>(); armedGameplayView.onVisible.toActivateObjects=new[]{ new GameObject() };
        var gameplayArm=new GameObject().Add<ObjectActivator>(); gameplayArm.events.onActivate.Add(armedGameplayView,"set_enabled");
        Check(!LocalViewCulling.OwnsActivator(gameplayArm), "arming a camera trigger with gameplay effects stays shared");
        SceneHelper.CurrentScene="";
        var unprimed=Controller(View()); unprimed.gameObject.Primed=false;
        Check(!LocalViewCulling.OwnsActivator(unprimed), "unprimed runtime object stays outside the local classifier");
        var backup=Controller(View()); backup.gameObject.Backup=true;
        Check(!LocalViewCulling.OwnsActivator(backup), "checkpoint backup stays excluded");
        var enemies=Controller(View()); enemies.forEnemies=true;
        Check(!LocalViewCulling.OwnsActivator(enemies), "enemy trigger stays shared");
        // Cached rules must not leak across world generations or scenes.
        view.onVisible.onActivate.Add(new GameObject().Add<PuzzleFixture>(),"Activate");
        LocalViewCulling.Reset(); Check(!LocalViewCulling.OwnsActivation(view.gameObject), "reset invalidates cached graph verdict");
        var sceneView=View(); Check(LocalViewCulling.OwnsActivation(sceneView.gameObject),"new scene view");
        sceneView.onVisible.onActivate.Add(new GameObject().Add<PuzzleFixture>(),"Activate");
        UnityEngine.SceneManagement.SceneManager.Handle++;
        Check(!LocalViewCulling.OwnsActivation(sceneView.gameObject),"scene handle invalidates graph cache");
        // Fraud's 8-1 TV audio root carries FadeOut in addition to
        // PlayOnAwakeTracker. It is still a cosmetic audio branch; treating it
        // as gameplay disabled the TV quad on the other participant.
        LocalViewCulling.Reset();
        var tvAudio = new GameObject(); tvAudio.Add<AudioSource>(); tvAudio.Add<FadeOut>(); tvAudio.Add<PlayOnAwakeTracker>();
        var tvView = View(); tvView.onVisible.onDisActivate.Add(tvAudio, "SetActive");
        Check(LocalViewCulling.OwnsActivator(Controller(tvView)), "TV culling controller with FadeOut audio target stays local");
        Check(LocalViewCulling.OwnsActivation(tvView.gameObject), "TV quad retirement stays local");
        Check(LocalViewCulling.OwnsObject(tvAudio), "TV audio target is cosmetic presentation, not shared state");
        var portalQuad = new GameObject(); portalQuad.Add<ULTRAKILL.Portal.Portal>();
        Check(LocalViewCulling.OwnsObject(portalQuad), "portal quad is local camera/passage presentation, not shared SetActive state");
        var gameplay = new GameObject(); gameplay.Add<Renderer>(); gameplay.Add<PuzzleFixture>();
        var gameplayView = View(); gameplayView.onVisible.onDisActivate.Add(gameplay, "SetActive");
        Check(!LocalViewCulling.OwnsObject(gameplay), "gameplay target remains shared even when a view exists");
        Check(SharedMechanismPolicy.KeepNativeAuthority(true, true, 1), "solo host keeps native single-player activators");
        Check(!SharedMechanismPolicy.KeepNativeAuthority(true, true, 2), "host with a client drives shared activators");
        Check(!SharedMechanismPolicy.KeepNativeAuthority(false, true, 2), "client defers shared activators to the host");
        Check(SharedMechanismPolicy.KeepNativeAuthority(false, false, 0), "offline native authority");
        Check(RoomStreamingPolicy.KeepActive(true, false, false), "party interest keeps room loaded");
        Check(RoomStreamingPolicy.KeepActive(false, true, false), "physical occupancy keeps room loaded");
        Check(RoomStreamingPolicy.KeepActive(false, false, true), "a room shown by a passage in use stays loaded");
        Check(!RoomStreamingPolicy.KeepActive(false, false, false), "an unrelated empty room may unload, portal ends or not");
        Check(RoomStreamingPolicy.Holds(false, true, 100, 0), "a room nobody closed behind this player is held while in reach");
        Check(!RoomStreamingPolicy.Holds(true, true, 100, 100), "a player who left through its door no longer holds the room");
        Check(RoomStreamingPolicy.Holds(false, false, 100, 100 - RoomStreamingPolicy.LingerSeconds + 1), "walking away does not drop the room at once");
        Check(!RoomStreamingPolicy.Holds(false, false, 100, 100 - RoomStreamingPolicy.LingerSeconds), "a player warped ahead stops holding the room behind");
        Check(!RoomStreamingPolicy.Shows(true, true, false, false, false, false), "a room loaded only for a teammate is not drawn");
        Check(RoomStreamingPolicy.Shows(false, true, false, false, false, false) && RoomStreamingPolicy.Shows(true, false, false, false, false, false) &&
            RoomStreamingPolicy.Shows(true, true, true, false, false, false) && RoomStreamingPolicy.Shows(true, true, false, true, false, false) &&
            RoomStreamingPolicy.Shows(true, true, false, false, true, false) && RoomStreamingPolicy.Shows(true, true, false, false, false, true), "any single reason to see a room draws it");
        Check(!RoomStreamingPolicy.MayHide(RoomStreamingPolicy.HideAfterSeconds - .1f) && RoomStreamingPolicy.MayHide(RoomStreamingPolicy.HideAfterSeconds), "a room is hidden only after a quiet while");
        Check(PropRepairPolicy.Interval(0f, true) == 1f && PropRepairPolicy.Interval(PropRepairPolicy.SettleSeconds, true) == 1f && PropRepairPolicy.Interval(PropRepairPolicy.SettleSeconds + .1f, true) == PropRepairPolicy.RestSeconds, "where a prop came to rest is repeated every second at first");
        Check(PropRepairPolicy.Interval(60f, false) == 1f, "a prop that is not asleep keeps being checked");
        Check(!PropRepairPolicy.Repeats(0, .5f) && PropRepairPolicy.Repeats(0, 1f) && PropRepairPolicy.Repeats(2, 1f) && !PropRepairPolicy.Repeats(PropRepairPolicy.Times, 60f), "a loose body's last pose is repeated a few times, not forever");
        Check(RoomStreamingPolicy.MayReload(true, true) && !RoomStreamingPolicy.MayReload(false, true) && !RoomStreamingPolicy.MayReload(true, false),
            "only a room this session unloaded returns, and only for a player who still has it");
        var claim = new TraversalClaim { Sequence = 7, Scene = "campaign_scenes_level8-1", Kind = TraversalClaimKind.Portal,
            Path = "Inside/2 - TV Room/Portal", Index = 1, BeforeX = 1, BeforeY = 2, BeforeZ = 3, AfterX = 40, AfterY = 5, AfterZ = 60,
            HasCamera = true, CameraBeforeX = 1, CameraBeforeY = 3, CameraBeforeZ = 3, CameraAfterX = 40, CameraAfterY = 6, CameraAfterZ = 60,
            VelocityX = 10, VelocityY = 0, VelocityZ = 2 };
        var claimBytes = TraversalClaimCodec.Encode(claim);
        var claimBack = TraversalClaimCodec.Decode(claimBytes);
        Check(claimBack.Sequence == 7 && claimBack.Kind == TraversalClaimKind.Portal && claimBack.Path == claim.Path &&
              claimBack.AfterX == 40 && claimBack.HasCamera && claimBack.CameraAfterZ == 60 && claimBack.VelocityX == 10,
            "authored traversal claim round-trips its stable source and exact result");
        claim.ChainCount = 2; claim.ChainPaths = new[] { "Inside/A", "Inside/B" }; claim.ChainIndexes = new byte[] { 0, 1 }; claim.ChainSides = new byte[] { 1, 1 };
        var chainBack = TraversalClaimCodec.Decode(TraversalClaimCodec.Encode(claim));
        Check(chainBack.ChainCount == 2 && chainBack.ChainPaths[1] == "Inside/B" && chainBack.ChainSides[0] == 1,
            "chained Fraud portal claim preserves every authored link");
        claim.ChainCount = 0; claim.ChainPaths = Array.Empty<string>(); claim.ChainIndexes = Array.Empty<byte>(); claim.ChainSides = Array.Empty<byte>();
        claimBytes = TraversalClaimCodec.Encode(claim);
        for (int n = 0; n < claimBytes.Length; n++) Reject(() => TraversalClaimCodec.Decode(claimBytes.Take(n).ToArray()), "truncated traversal claim");
        var zero = claim; zero.Sequence = 0; Reject(() => TraversalClaimCodec.Encode(zero), "zero traversal sequence");
        claim.Sequence = 7; claim.AfterY = float.NaN; Reject(() => TraversalClaimCodec.Encode(claim), "non-finite traversal result");
        claim.AfterY = 5; claim.AfterQw = 0; Reject(() => TraversalClaimCodec.Encode(claim), "zero traversal rotation"); claim.AfterQw = 1;
        claim.Kind = (TraversalClaimKind)99; Reject(() => TraversalClaimCodec.Encode(claim), "unknown traversal kind");
        claim.Kind = TraversalClaimKind.Portal; claim.ChainCount = 9; claim.ChainPaths = new string[9]; claim.ChainIndexes = new byte[9]; claim.ChainSides = new byte[9];
        for (int i = 0; i < 9; i++) { claim.ChainPaths[i] = "P" + i; claim.ChainSides[i] = 1; }
        Reject(() => TraversalClaimCodec.Encode(claim), "traversal chain budget");
        Console.WriteLine("PASS: "+checks+" production portal geometry/local-view/policy/traversal-claim checks with engine-free fixtures. Unity and Steam were not launched.");
    }
}
