using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ULTRAKILL.Bloodlink.Core
{
    // Live index of the active scene's scripts. One FindObjectsByType pass costs
    // 12-18 ms in the large maps (playtest log, 8-1) and a dozen systems asked for
    // one every few seconds; validating a client's damage asked for up to 18 at once
    // (100-250 ms host freezes). The index is filled by a continuous walk with a small
    // per-frame budget, and objects born in combat report themselves on creation.
    // An entry only leaves when its object is destroyed, so a walk that misses a
    // moving child can delay a discovery but never makes a known object disappear.
    internal static class SceneIndex
    {
        private abstract class Slot
        {
            internal int PrimedAfterPass;
            internal abstract void Add(Component component);
            internal abstract void Clear();
            internal abstract void Prune();
        }
        private sealed class Slot<T> : Slot where T : UnityEngine.Object
        {
            internal readonly List<T> Items = new List<T>();
            private readonly HashSet<int> known = new HashSet<int>();
            private static readonly Predicate<T> destroyed = item => item == null;
            // The arrays handed out last time, given again while nothing changed:
            // a dozen systems ask several times per second and never modify them.
            private T[] every, active;
            internal override void Add(Component component)
            { if (component is T item && known.Add(component.GetInstanceID())) { Items.Add(item); every = null; } }
            internal override void Clear() { Items.Clear(); known.Clear(); every = active = null; }
            internal override void Prune()
            {
                if (Items.RemoveAll(destroyed) == 0) return;
                every = null; known.Clear(); foreach (var item in Items) known.Add(item.GetInstanceID());
            }
            internal T[] Every() => every ?? (every = Items.ToArray());
            internal T[] Active()
            {
                int count = 0; bool same = active != null;
                foreach (var item in Items)
                {
                    if (!((Component)(object)item).gameObject.activeInHierarchy) continue;
                    if (same && (count >= active.Length || !ReferenceEquals(active[count], item))) same = false;
                    count++;
                }
                if (same && count == active.Length) return active;
                active = new T[count]; count = 0;
                foreach (var item in Items) if (((Component)(object)item).gameObject.activeInHierarchy) active[count++] = item;
                return active;
            }
        }

        private const double WalkMs = .25, PrimeMs = 3.0;
        // Creation reports itself: the walk only picks up what a clone brought along.
        private const float IdleSeconds = 4f;
        private static readonly Dictionary<Type, Slot> slots = new Dictionary<Type, Slot>();
        private static readonly Dictionary<Type, Slot[]> interested = new Dictionary<Type, Slot[]>();
        private static readonly List<Slot> sweep = new List<Slot>();
        private static int sweepAt;
        private static readonly List<MonoBehaviour> scratch = new List<MonoBehaviour>(16);
        private static readonly List<Transform> roots = new List<Transform>();
        private static readonly List<GameObject> rootObjects = new List<GameObject>();
        private static readonly IncrementalTreeWalk<Transform> walk =
            new IncrementalTreeWalk<Transform>(t => t != null, t => t.childCount, (t, i) => t.GetChild(i), Visit);
        private static int sceneHandle, completedPasses, freshAfterPass;
        private static bool walking;
        private static Slot bodies;
        private static float nextPassAt;

        private static Slot<T> SlotOf<T>() where T : UnityEngine.Object
        {
            if (slots.TryGetValue(typeof(T), out var existing)) return (Slot<T>)existing;
            // A pass already in progress may have visited this type's objects.
            var slot = new Slot<T> { PrimedAfterPass = completedPasses + (walking ? 2 : 1) };
            slots[typeof(T)] = slot; sweep.Add(slot); interested.Clear(); nextPassAt = 0f;
            if (typeof(T) == typeof(Rigidbody)) bodies = slot;
            return slot;
        }

        // Ask in advance: the next walk already collects this type.
        internal static void Want<T>() where T : Component { if (Indexed(typeof(T))) SlotOf<T>(); }
        // Physics bodies are native components: looked up on their own, once asked for.
        private static bool Indexed(Type type) => typeof(MonoBehaviour).IsAssignableFrom(type) || type == typeof(Rigidbody);

        private static void Dispatch(Component component)
        {
            if (component == null) return;
            var type = component.GetType();
            if (!interested.TryGetValue(type, out var targets))
                interested[type] = targets = slots.Where(pair => pair.Key.IsAssignableFrom(type)).Select(pair => pair.Value).ToArray();
            for (int i = 0; i < targets.Length; i++) targets[i].Add(component);
        }

        private static void Visit(Transform t)
        {
            t.GetComponents(scratch);
            for (int i = 0; i < scratch.Count; i++) Dispatch(scratch[i]);
            scratch.Clear();
            if (bodies != null && t.TryGetComponent<Rigidbody>(out var body)) bodies.Add(body);
        }

        // Called by the creation patches below: immediate, no walk involved.
        internal static void Note(MonoBehaviour component)
        {
            if (component != null && slots.Count != 0 && component.gameObject.scene.handle == sceneHandle) Dispatch(component);
        }

        // Rooms were cloned: known objects stay valid, but on-demand callers must not
        // assume the index already contains the new ones.
        internal static void MarkStale() { freshAfterPass = completedPasses + (walking ? 2 : 1); nextPassAt = 0f; }

        internal static void Tick()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return;
            if (scene.handle != sceneHandle) BeginScene(scene.handle);
            if (!walking)
            {
                if (Time.unscaledTime < nextPassAt)
                {
                    // Shots and projectiles nobody asks about must not pile up here
                    // for the rest of a long level: one type per frame lets go.
                    if (sweep.Count != 0) sweep[sweepAt = (sweepAt + 1) % sweep.Count].Prune();
                    return;
                }
                roots.Clear(); scene.GetRootGameObjects(rootObjects);
                foreach (var root in rootObjects) if (root != null) roots.Add(root.transform);
                rootObjects.Clear(); walk.Begin(roots); walking = true;
            }
            bool behind = completedPasses < freshAfterPass || completedPasses == 0;
            if (!walk.Advance(int.MaxValue, FrameWorkBudget.Start(behind ? PrimeMs : WalkMs, 32))) return;
            walking = false; completedPasses++;
            nextPassAt = completedPasses < freshAfterPass ? 0f : Time.unscaledTime + IdleSeconds;
        }

        // What the synchronisation asks for in every level. Known before the first
        // walk, so that one walk answers all of them; a type first asked for later
        // costs a native search of the whole scene.
        private static bool registered;
        private static void RegisterCommonTypes()
        {
            registered = true;
            Want<EnemyIdentifier>(); Want<Door>(); Want<GoreZone>(); Want<CheckPoint>(); Want<ActivateArena>(); Want<ActivateNextWave>(); Want<ActivateNextWaveHP>();
            Want<ObjectActivator>(); Want<ObjectActivationCheck>(); Want<MovingPlatform>(); Want<Elevator>(); Want<SecretCode>(); Want<TerribleTasteBook>();
            Want<LimboSwitch>(); Want<LimboSwitchLock>(); Want<ControllerPointer>(); Want<HookPoint>(); Want<ChangeMaterials>(); Want<PortalFlipper>(); Want<Piston>();
            Want<Train.Tram>(); Want<TramControl>(); Want<PuzzleController>(); Want<BloodFiller>(); Want<FinalPit>(); Want<FinalRank>();
            Want<TeleportPlayer>(); Want<TeleportFinalPit>(); Want<ImageFadeIn>(); Want<JumpPad>(); Want<ULTRAKILL.Portal.Portal>();
            Want<WeaponPickUp>(); Want<AltPickUp>(); Want<Drone>(); Want<Deathcatcher>(); Want<Projectile>();
        }

        private static void BeginScene(int handle)
        {
            if (!registered) RegisterCommonTypes();
            sceneHandle = handle; completedPasses = 0; freshAfterPass = 1; walking = false; nextPassAt = 0f; walk.Clear();
            foreach (var slot in slots.Values) { slot.Clear(); slot.PrimedAfterPass = 1; }
        }

        private static bool Usable<T>(bool requireFresh, out Slot<T> slot) where T : UnityEngine.Object
        {
            slot = null;
            if (!Indexed(typeof(T)) || SceneManager.GetActiveScene().handle != sceneHandle) return false;
            slot = SlotOf<T>();
            return completedPasses >= slot.PrimedAfterPass && (!requireFresh || completedPasses >= freshAfterPass);
        }

        // requireFresh: on-demand callers (join snapshots, resolves) that need the
        // complete list now. Periodic callers accept a discovery that arrives later.
        internal static bool TryGet<T>(bool includeInactive, bool requireFresh, out T[] result) where T : UnityEngine.Object
        {
            result = null;
            if (!Usable<T>(requireFresh, out var slot)) return false;
            slot.Prune();
            result = includeInactive ? slot.Every() : slot.Active();
            return true;
        }

        // Shared list, inactive objects included. Read it immediately; do not keep it.
        internal static bool TryLive<T>(out List<T> items, bool requireFresh = false) where T : MonoBehaviour
        {
            items = null;
            if (!Usable<T>(requireFresh, out var slot)) return false;
            slot.Prune(); items = slot.Items; return true;
        }
    }

    // Everything that can hurt or heal a player, plus the enemies themselves, is
    // indexed on the frame it is created.
    [HarmonyPatch]
    internal static class SceneIndexCreationPatch
    {
        internal static readonly Type[] Types =
        {
            typeof(EnemyIdentifier), typeof(HurtZone), typeof(FireZone), typeof(DeathZone), typeof(Nail), typeof(MassSpear),
            typeof(BlackHoleProjectile), typeof(Water), typeof(Wicked), typeof(ContinuousBeam), typeof(BeamgunBeam), typeof(RevolverBeam),
            typeof(ThrownSword), typeof(VirtueInsignia), typeof(PhysicalShockwave), typeof(Bloodsplatter), typeof(Bonus), typeof(SwingCheck2),
            typeof(ActivateNextWave), typeof(ActivateArena), typeof(Door), typeof(V2)
        };
        private static MethodBase CreationMethod(Type type)
        {
            foreach (var name in new[] { "Awake", "OnEnable", "Start" })
            { var method = AccessTools.DeclaredMethod(type, name, Type.EmptyTypes); if (method != null) return method; }
            return null;
        }
        private static IEnumerable<MethodBase> TargetMethods() => Types.Select(CreationMethod).Where(method => method != null);
        private static void Postfix(MonoBehaviour __instance) => SceneIndex.Note(__instance);
    }
}
