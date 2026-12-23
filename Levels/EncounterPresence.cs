using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Levels
{
    // What the floor under a player says about the encounter's room.
    internal enum EncounterFloor : byte { Unknown, Same, Other }

    // Who is really locked out of an encounter. Nobody walks through a closed door,
    // so the question is asked once per player: whoever was seen inside stays inside
    // until the encounter changes or that player dies. The doors alone cannot answer
    // it. In an arena with buildings and portals the straight line and the walkable
    // route to its centre cross closed doors from almost everywhere, and players in
    // the middle of the fight were pulled back to the same spot again and again.
    internal sealed class EncounterPresence
    {
        internal const float Confirm = .75f, Settle = 2f, Gap = 1.5f;
        internal const int MostRecoveries = 2;
        private sealed class Entry { internal bool Inside; internal float Outside = -1f, Clear = -1f, Seen = -1f; internal int Recoveries; }
        private readonly Dictionary<uint, Entry> players = new Dictionary<uint, Entry>();

        internal void Clear() => players.Clear();
        internal void Forget(uint player) => players.Remove(player);
        internal bool IsInside(uint player) => players.TryGetValue(player, out var entry) && entry.Inside;

        // Behind a closed gate, as far as the geometry can tell. Rooms joined by
        // portals are not next to each other: there only the floor counts.
        internal static bool Behind(EncounterFloor floor, bool crossesGate, bool portals) =>
            crossesGate && floor != EncounterFloor.Same && (!portals || floor == EncounterFloor.Other);

        // True when this player should be brought in now.
        internal bool Observe(uint player, EncounterFloor floor, bool behind, float time)
        {
            if (!players.TryGetValue(player, out var entry)) players[player] = entry = new Entry();
            if (entry.Seen < 0f || time - entry.Seen > Gap) entry.Outside = entry.Clear = -1f;
            entry.Seen = time;
            if (entry.Inside) return false;
            if (floor == EncounterFloor.Same) { entry.Inside = true; return false; }
            if (behind)
            {
                entry.Clear = -1f;
                if (entry.Outside < 0f) entry.Outside = time;
                return time - entry.Outside >= Confirm && entry.Recoveries < MostRecoveries;
            }
            entry.Outside = -1f;
            if (floor == EncounterFloor.Other) { entry.Clear = -1f; return false; }
            if (entry.Clear < 0f) entry.Clear = time;
            if (time - entry.Clear >= Settle) entry.Inside = true;
            return false;
        }

        internal void Recovered(uint player)
        {
            if (!players.TryGetValue(player, out var entry)) players[player] = entry = new Entry();
            entry.Recoveries++; entry.Outside = entry.Clear = -1f;
        }
    }
}
