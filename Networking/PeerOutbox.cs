using System;
using System.Collections.Generic;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum FragmentResult { Sent, Dropped, Congested, Failed }

    // Send queue of one peer. Every peer owns its own, so a guest on a slow line
    // never holds back the packets of the others.
    internal sealed class PeerOutbox
    {
        // Fast lane: shots, hits and positions. Ordered lane: everything that must
        // arrive in order, whatever its size. Bulk lane: large packets with no order.
        internal const int FastLane = 0, OrderedLane = 1, BulkLane = 2;
        internal const double RealtimeLifetime = 0.15, CongestionLimit = 5;
        private const int RealtimeBudget = 48, ReliableBudget = 96;

        private sealed class Packet
        {
            internal byte[] Bytes;
            internal bool Reliable;
            internal int Lane;
            internal double Enqueued;
            // Fragments of a packet that started: which one is next, out of how many.
            internal uint Sequence;
            internal int Next, Count;
            internal byte[] Pending;
        }

        private readonly Func<byte[], bool, int, FragmentResult> send;
        private readonly Queue<Packet> reliable = new Queue<Packet>(), realtime = new Queue<Packet>();
        private readonly int limit;
        private uint sequence;
        private double congestedSince = -1;
        internal int QueuedBytes { get; private set; }
        internal int QueuedPackets => reliable.Count + realtime.Count;

        internal PeerOutbox(Func<byte[], bool, int, FragmentResult> send, int limit = 8 * 1024 * 1024) { this.send = send; this.limit = limit; }

        internal static bool IsRealtime(DeliveryMethod delivery) => delivery == DeliveryMethod.Unreliable || delivery == DeliveryMethod.Sequenced;

        internal bool TryEnqueue(byte[] bytes, DeliveryMethod delivery, double now)
        {
            if (QueuedBytes + bytes.Length > limit) return false;
            var large = bytes.Length > SteamPacketAssembler.ChunkSize;
            var fast = IsRealtime(delivery);
            (fast ? realtime : reliable).Enqueue(new Packet
            {
                Bytes = bytes, Enqueued = now,
                // Losing one fragment loses the whole packet, so split packets are reliable.
                Reliable = !fast || large,
                Lane = delivery == DeliveryMethod.ReliableOrdered ? OrderedLane : large ? BulkLane : FastLane
            });
            QueuedBytes += bytes.Length;
            return true;
        }

        // False when the connection can no longer deliver reliable data.
        internal bool Flush(double now) => Flush(realtime, RealtimeBudget, now) && Flush(reliable, ReliableBudget, now);

        private bool Flush(Queue<Packet> queue, int budget, double now)
        {
            while (budget-- > 0 && queue.Count > 0)
            {
                var packet = queue.Peek();
                // A late position is worse than none; one that already started must finish.
                if (queue == realtime && packet.Count == 0 && now - packet.Enqueued > RealtimeLifetime) { Discard(queue); continue; }
                if (packet.Count == 0)
                {
                    if (++sequence == 0) sequence = 1;
                    packet.Sequence = sequence; packet.Count = SteamPacketAssembler.CountFor(sequence, packet.Bytes);
                }
                if (packet.Pending == null)
                {
                    if (packet.Next == packet.Count) { Discard(queue); continue; }
                    packet.Pending = SteamPacketAssembler.Fragment(packet.Sequence, packet.Bytes, packet.Next++, packet.Count, 1);
                    packet.Pending[0] = 3;
                }
                var result = send(packet.Pending, packet.Reliable, packet.Lane);
                if (result == FragmentResult.Sent || !packet.Reliable) { packet.Pending = null; if (result == FragmentResult.Sent) congestedSince = -1; continue; }
                if (result != FragmentResult.Congested) return false;
                if (congestedSince < 0) congestedSince = now;
                return now - congestedSince < CongestionLimit;
            }
            return true;
        }

        private void Discard(Queue<Packet> queue)
        {
            var packet = queue.Dequeue();
            QueuedBytes -= packet.Bytes.Length;
        }

        internal void Clear() { while (reliable.Count > 0) Discard(reliable); while (realtime.Count > 0) Discard(realtime); }
    }
}
