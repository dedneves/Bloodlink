using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static void EosPacketChecks()
    {
        foreach (var length in new[] { 1, 256, EosPacketAssembler.ChunkSize, EosPacketAssembler.ChunkSize + 1, 8192, EosPacketAssembler.MaximumFrame })
        {
            var payload = Enumerable.Range(0, length).Select(index => (byte)(index % 251)).ToArray();
            var packets = EosPacketAssembler.Split(1, payload).ToArray();
            Assert(packets.All(packet => packet.Length <= 1170), "EOS packet respects native 1170-byte limit");
            var assembler = new EosPacketAssembler();
            byte[] received = null;
            foreach (var packet in packets.Reverse()) received = assembler.Accept(2, packet, 0) ?? received;
            Assert(received != null && received.SequenceEqual(payload), "EOS reassembles frame out of order: " + length);
            Assert(assembler.BufferedBytes == 0, "completed EOS frame frees reassembly memory");
        }
        var split = EosPacketAssembler.Split(2, new byte[5000]).ToArray();
        var bounded = new EosPacketAssembler();
        Assert(bounded.Accept(2, split[0], 0) == null && bounded.Accept(2, split[0], 0) == null, "duplicate fragment does not complete a frame");
        foreach (var packet in split.Skip(1).Take(split.Length - 2)) Assert(bounded.Accept(2, packet, 0) == null, "incomplete EOS frame stays pending");
        Assert(bounded.Accept(3, split.Last(), 0) == null, "fragments from different peers cannot merge");
        Assert(bounded.Accept(2, split.Last(), 0)?.Length == 5000, "duplicate-safe EOS frame eventually completes");
        bounded.Prune(11);
        Assert(bounded.BufferedBytes == 0, "missing fragments expire and release memory");
        foreach (var packet in new[] { new byte[0], new byte[13], new byte[1171], new byte[14] })
            Assert(bounded.Accept(2, packet, 0) == null, "invalid fragment sizes rejected");
        var hostile = (byte[])split[0].Clone();
        Array.Copy(BitConverter.GetBytes(int.MaxValue), 0, hostile, 10, 4);
        Assert(bounded.Accept(2, hostile, 0) == null && bounded.BufferedBytes == 0, "oversized fragment header cannot allocate memory");
        var huge = new byte[EosPacketAssembler.MaximumFrame];
        for (uint index = 1; index <= 12; index++) bounded.Accept(2, EosPacketAssembler.Split(index, huge).First(), 0);
        Assert(bounded.BufferedBytes <= EosPacketAssembler.MaximumFrame * 4, "EOS reassembly has a strict global memory bound");
        bounded.RemovePeer(2);
        Assert(bounded.BufferedBytes == 0, "disconnect releases partial EOS frames");
        foreach (var bad in new[] { new byte[0], new byte[EosPacketAssembler.MaximumFrame + 1] })
        {
            var rejected = false;
            try { EosPacketAssembler.Split(1, bad).ToArray(); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid outbound frames rejected");
        }
    }
}
