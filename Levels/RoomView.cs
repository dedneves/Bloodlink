using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // A room this player's own doors already turned off stays loaded while a
    // teammate is still in it: the floor, the colliders and the enemies have to
    // exist. Its scenery does not have to be drawn here, and in the original game
    // it would not be. Only Renderer.forceRenderingOff is touched, which nothing
    // in the game reads or writes and which a cloned checkpoint room never copies.
    internal static class RoomView
    {
        private sealed class View
        {
            internal GameObject Room;
            internal readonly List<Renderer> Scenery = new List<Renderer>();
            internal int Next;
            internal float QuietSince = -1f;
            internal bool Hidden;
        }
        private static readonly Dictionary<GameObject, View> views = new Dictionary<GameObject, View>();
        private static readonly List<View> pending = new List<View>();
        internal static bool Enabled = true;
        internal static int HiddenRooms { get; private set; }
        internal static bool IsHidden(GameObject room) => HiddenRooms != 0 && room != null && views.TryGetValue(room, out var view) && view.Hidden;

        /// <summary>Called four times a second with whether the original game would show the room to this player.</summary>
        internal static void Wants(GameObject room, bool visible)
        {
            if (room == null) return;
            views.TryGetValue(room, out var view);
            if (visible || !Enabled) { if (view != null) Show(view); return; }
            if (view == null) views[room] = view = new View { Room = room };
            if (view.Hidden) return;
            if (view.QuietSince < 0f) { view.QuietSince = Time.unscaledTime; return; }
            if (!RoomStreamingPolicy.MayHide(Time.unscaledTime - view.QuietSince)) return;
            view.Hidden = true; HiddenRooms++; view.Next = 0;
            view.Scenery.Clear(); room.GetComponentsInChildren(true, view.Scenery);
            pending.Add(view);
        }

        internal static void Show(GameObject room)
        { if (HiddenRooms != 0 && room != null && views.TryGetValue(room, out var view)) Show(view); }

        private static void Show(View view)
        {
            view.QuietSince = -1f;
            if (!view.Hidden) return;
            view.Hidden = false; HiddenRooms--; pending.Remove(view);
            for (int i = 0; i < view.Next; i++)
                if (view.Scenery[i] is Renderer scenery && scenery != null) scenery.forceRenderingOff = false;
            view.Scenery.Clear(); view.Next = 0;
        }

        // Hiding may take its time; showing is immediate.
        internal static void Update()
        {
            if (pending.Count == 0) return;
            var budget = FrameWorkBudget.Start(.3, 16);
            int done = 0;
            while (pending.Count != 0 && budget.Allows(done))
            {
                var view = pending[pending.Count - 1];
                if (view.Next >= view.Scenery.Count) { pending.RemoveAt(pending.Count - 1); continue; }
                int index = view.Next++; done++;
                var renderer = view.Scenery[index];
                if (renderer != null && Scenery(renderer)) renderer.forceRenderingOff = true;
                else view.Scenery[index] = null;
            }
        }

        // Whatever can leave the room under its own power stays visible.
        private static bool Scenery(Renderer renderer)
        {
            if (renderer.isPartOfStaticBatch) return true;
            if (!(renderer is MeshRenderer) && !(renderer is ParticleSystemRenderer)) return false;
            return renderer.GetComponentInParent<Rigidbody>(true) == null && renderer.GetComponentInParent<EnemyIdentifier>(true) == null &&
                renderer.GetComponentInParent<Door>(true) == null && renderer.GetComponentInParent<ItemIdentifier>(true) == null &&
                renderer.GetComponentInParent<ULTRAKILL.Portal.Portal>(true) == null;
        }

        // A checkpoint replaces whole rooms, hidden ones as well.
        private static readonly List<GameObject> destroyed = new List<GameObject>();
        internal static void PruneDestroyed()
        {
            if (views.Count == 0) return;
            foreach (var room in views.Keys) if (room == null) destroyed.Add(room);
            foreach (var room in destroyed) { Show(views[room]); views.Remove(room); }
            destroyed.Clear();
        }

        internal static void Reset()
        {
            foreach (var view in views.Values) Show(view);
            views.Clear(); pending.Clear(); HiddenRooms = 0;
        }
    }
}
