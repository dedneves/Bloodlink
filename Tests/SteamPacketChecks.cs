using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static void SteamPacketChecks()
    {
        foreach (var length in new[] { 1, 256, SteamPacketAssembler.ChunkSize, SteamPacketAssembler.ChunkSize + 1, 8192, SteamPacketAssembler.MaximumFrame })
        {
            var payload = Enumerable.Range(0, length).Select(index => (byte)(index % 251)).ToArray();
            var packets = SteamPacketAssembler.Split(1, payload).ToArray();
            Assert(packets.All(packet => packet.Length <= 1170), "Steam packet respects native 1170-byte limit");
            // The sender builds each fragment behind its own one-byte envelope.
            var count = SteamPacketAssembler.CountFor(1, payload); bool same = count == packets.Length;
            for (int index = 0; same && index < count; index++)
                same = SteamPacketAssembler.Fragment(1, payload, index, count, 1).AsSpan(1).SequenceEqual(packets[index]);
            Assert(same, "enveloped fragments carry the same bytes: " + length);
            var assembler = new SteamPacketAssembler();
            byte[] received = null;
            foreach (var packet in packets.Reverse()) received = assembler.Accept(2, packet, 0) ?? received;
            Assert(received != null && received.SequenceEqual(payload), "Steam reassembles frame out of order: " + length);
            Assert(assembler.BufferedBytes == 0, "completed Steam frame frees reassembly memory");
        }
        // The transport receives every packet into the same array.
        var reused = new byte[SteamPacketAssembler.PacketSize + 1]; var noise = new Random(3); var shared = new SteamPacketAssembler();
        foreach (var length in new[] { 1, SteamPacketAssembler.ChunkSize, 5000 })
        {
            var payload = new byte[length]; noise.NextBytes(payload); byte[] complete = null;
            foreach (var packet in SteamPacketAssembler.Split(7, payload))
            {
                noise.NextBytes(reused); Array.Copy(packet, reused, packet.Length);
                complete = shared.Accept(2, reused, packet.Length, 0) ?? complete;
            }
            noise.NextBytes(reused);
            Assert(complete != null && complete.SequenceEqual(payload), "a frame does not change when the receive buffer is used again: " + length);
        }
        Assert(shared.Accept(2, reused, reused.Length + 1, 0) == null && shared.Accept(2, reused, 0, 0) == null, "a length outside the buffer is refused");
        var split = SteamPacketAssembler.Split(2, new byte[5000]).ToArray();
        var bounded = new SteamPacketAssembler();
        Assert(bounded.Accept(2, split[0], 0) == null && bounded.Accept(2, split[0], 0) == null, "duplicate fragment does not complete a frame");
        foreach (var packet in split.Skip(1).Take(split.Length - 2)) Assert(bounded.Accept(2, packet, 0) == null, "incomplete Steam frame stays pending");
        Assert(bounded.Accept(3, split.Last(), 0) == null, "fragments from different peers cannot merge");
        Assert(bounded.Accept(2, split.Last(), 0)?.Length == 5000, "duplicate-safe Steam frame eventually completes");
        bounded.Prune(11);
        Assert(bounded.BufferedBytes == 0, "missing fragments expire and release memory");
        foreach (var packet in new[] { new byte[0], new byte[13], new byte[1171], new byte[14] })
            Assert(bounded.Accept(2, packet, 0) == null, "invalid fragment sizes rejected");
        var hostile = (byte[])split[0].Clone();
        Array.Copy(BitConverter.GetBytes(int.MaxValue), 0, hostile, 10, 4);
        Assert(bounded.Accept(2, hostile, 0) == null && bounded.BufferedBytes == 0, "oversized fragment header cannot allocate memory");
        var huge = new byte[SteamPacketAssembler.MaximumFrame];
        for (uint index = 1; index <= 12; index++) bounded.Accept(2, SteamPacketAssembler.Split(index, huge).First(), 0);
        Assert(bounded.BufferedBytes <= SteamPacketAssembler.MaximumFrame * 4, "Steam reassembly has a strict global memory bound");
        bounded.RemovePeer(2);
        Assert(bounded.BufferedBytes == 0, "disconnect releases partial Steam frames");
        foreach (var bad in new[] { new byte[0], new byte[SteamPacketAssembler.MaximumFrame + 1] })
        {
            var rejected = false;
            try { SteamPacketAssembler.Split(1, bad).ToArray(); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid outbound frames rejected");
        }
        var golden = SteamPacketAssembler.Split(0x78563412, new byte[SteamPacketAssembler.ChunkSize + 1]).ToArray();
        Assert(golden[0].Take(10).SequenceEqual(new byte[] { 0xD3, 1, 0x12, 0x34, 0x56, 0x78, 0, 0, 2, 0 }), "Steam fragment header stays little endian with exact index/count fields");
        Assert(BitConverter.ToInt32(golden[0], 10) == SteamPacketAssembler.ChunkSize + 1 && golden[1][6] == 1 && golden[1][7] == 0, "fragment byte length and second index retain the wire contract");
        var perPeer = new SteamPacketAssembler();
        for (uint i = 1; i <= 8; i++) perPeer.Accept(4, SteamPacketAssembler.Split(i, new byte[3000]).First(), 1);
        int peerBytes = perPeer.BufferedBytes;
        perPeer.Accept(4, SteamPacketAssembler.Split(9, new byte[3000]).First(), 1);
        Assert(peerBytes == 24000 && perPeer.BufferedBytes == peerBytes, "ninth partial frame from one peer is rejected without allocating its frame");
        perPeer.Accept(5, SteamPacketAssembler.Split(10, new byte[3000]).First(), 1);
        perPeer.RemovePeer(4);
        Assert(perPeer.BufferedBytes == 3000, "peer removal preserves another peer's incomplete frame");
        perPeer.Prune(11);
        Assert(perPeer.BufferedBytes == 3000, "expiry boundary remains strictly greater than ten seconds");
        for (int i = 0; i < 100; i++) perPeer.Prune(11);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) perPeer.Prune(11);
        long pruningAllocation = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
        Assert(pruningAllocation == 0, "production reassembly pruning allocates no garbage with pending frames");
        perPeer.Prune(11.001);
        Assert(perPeer.BufferedBytes == 0, "expiry still releases retained memory immediately after the boundary");
        allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) perPeer.Prune(12);
        Assert(GC.GetAllocatedBytesForCurrentThread() == allocatedBefore, "production reassembly pruning allocates no garbage while idle");
    }
}
