using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class PartyRestartBarrier
    {
        private readonly HashSet<uint> participants = new HashSet<uint>();
        private readonly HashSet<uint> ready = new HashSet<uint>();

        internal uint Epoch { get; private set; }
        internal int Count => participants.Count;
        internal int ReadyCount => ready.Count;
        internal bool AllReady => participants.Count > 0 && participants.SetEquals(ready);
        internal bool Contains(uint player) => participants.Contains(player);

        internal void Begin(uint epoch, IEnumerable<uint> players, uint localPlayerId)
        {
            if (epoch == 0) throw new ArgumentOutOfRangeException(nameof(epoch));
            if (players == null) throw new ArgumentNullException(nameof(players));
            if (localPlayerId == 0) throw new ArgumentOutOfRangeException(nameof(localPlayerId));
            var next = new HashSet<uint>();
            foreach (uint player in players)
            {
                if (player == 0) throw new ArgumentOutOfRangeException(nameof(players), "Player IDs must be nonzero.");
                next.Add(player);
            }
            if (!next.Contains(localPlayerId))
                throw new ArgumentException("The restart roster must contain the local player.", nameof(players));
            participants.Clear(); ready.Clear(); Epoch = epoch;
            foreach (uint player in next) participants.Add(player);
        }

        internal bool MarkReady(uint player, uint epoch)
        {
            return epoch != 0 && epoch == Epoch && participants.Contains(player) && ready.Add(player);
        }

        internal void Prune(ICollection<uint> currentIds)
        {
            if (currentIds == null) throw new ArgumentNullException(nameof(currentIds));
            participants.RemoveWhere(player => !currentIds.Contains(player));
            ready.IntersectWith(participants);
        }

        internal void Reset()
        {
            participants.Clear(); ready.Clear(); Epoch = 0;
        }
    }
}
