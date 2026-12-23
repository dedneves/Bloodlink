using System;
using System.Collections.Generic;
using ULTRAKILL.Portal;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // The room a point stands in. Levels are built as "20 - Arena / 20 Stuff" and
    // "20 - Arena / 20 Nonstuff": the first carries a GoreZone and is cloned by
    // checkpoints, the second holds the walls and floors. Their parent is the room.
    internal static class EncounterRoom
    {
        private const float Reach = 60f;
        private const int MostChildren = 256;
        private static readonly Dictionary<int, Transform> known = new Dictionary<int, Transform>();
        private static int ground;

        internal static void Clear() => known.Clear();
        internal static bool HasPortals => MonoSingleton<PortalManagerV2>.TryGetInstance(out var portals) && portals.portalCount > 0;

        internal static Transform At(Vector3 position)
        {
            if (ground == 0) ground = LayerMask.GetMask("Environment", "Outdoors", "EnvironmentBaked", "OutdoorsBaked");
            return Physics.Raycast(position + Vector3.up * .5f, Vector3.down, out var floor, Reach, ground, QueryTriggerInteraction.Ignore) && floor.collider != null
                ? Of(floor.collider) : null;
        }

        private static Transform Of(Collider floor)
        {
            int id = floor.GetInstanceID();
            // A destroyed room compares as null: look again.
            if (known.TryGetValue(id, out var cached) && (ReferenceEquals(cached, null) || cached != null)) return cached;
            Transform room = null;
            for (var at = floor.transform; at != null; at = at.parent)
                if (HoldsOneRoom(at) || room == null && at.TryGetComponent<GoreZone>(out _)) room = at;
            if (known.Count >= 1024) known.Clear();
            known[id] = room;
            return room;
        }

        // The copies a checkpoint makes carry the name of the original.
        private static bool HoldsOneRoom(Transform holder)
        {
            int count = holder.childCount;
            if (count == 0 || count > MostChildren) return false;
            string name = null;
            for (int i = 0; i < count; i++)
            {
                var child = holder.GetChild(i);
                if (!child.TryGetComponent<GoreZone>(out _)) continue;
                string own = child.name.Replace("(Clone)", "");
                if (name == null) name = own;
                else if (!string.Equals(name, own, StringComparison.Ordinal)) return false;
            }
            return name != null;
        }

        internal static EncounterFloor Compare(Vector3 position, Transform room)
        {
            if (room == null) return EncounterFloor.Unknown;
            var own = At(position);
            return own == null ? EncounterFloor.Unknown : own == room ? EncounterFloor.Same : EncounterFloor.Other;
        }
    }
}
