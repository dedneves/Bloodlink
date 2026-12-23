using System;
using System.Collections.Generic;
using System.IO;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class SteamPacketAssembler
    {
        internal const int PacketSize = 1170, Header = 14, ChunkSize = PacketSize - Header;
        internal const int MaximumFrame = NetworkMessage.MaximumPayloadLength + NetworkMessage.HeaderLength;
        private sealed class Pending
        {
            internal byte[] Data;
            internal bool[] Received;
            internal int Count;
            internal double Started;
        }
        private readonly Dictionary<(int, uint), Pending> frames = new Dictionary<(int, uint), Pending>();
        private readonly List<(int, uint)> expired = new List<(int, uint)>(32);
        private int allocated;
        internal int BufferedBytes => allocated;
        internal static IEnumerable<byte[]> Split(uint sequence, byte[] frame)
        {
            var count = CountFor(sequence, frame);
            for (var index = 0; index < count; index++) yield return Fragment(sequence, frame, index, count, 0);
        }
        internal static int CountFor(uint sequence, byte[] frame)
        {
            if (sequence == 0 || frame == null || frame.Length == 0 || frame.Length > MaximumFrame)
                throw new InvalidDataException("Invalid Steam frame.");
            return (frame.Length + ChunkSize - 1) / ChunkSize;
        }
        // `room` bytes are left free in front for the transport's own envelope.
        internal static byte[] Fragment(uint sequence, byte[] frame, int index, int count, int room)
        {
            var length = Math.Min(ChunkSize, frame.Length - index * ChunkSize);
            var packet = new byte[room + Header + length]; packet[room] = 0xD3; packet[room + 1] = 1;
            Write32(packet, room + 2, sequence);
            Write16(packet, room + 6, (ushort)index);
            Write16(packet, room + 8, (ushort)count);
            Write32(packet, room + 10, (uint)frame.Length);
            Buffer.BlockCopy(frame, index * ChunkSize, packet, room + Header, length);
            return packet;
        }
        private static void Write16(byte[] destination, int offset, ushort value)
        { destination[offset] = (byte)value; destination[offset + 1] = (byte)(value >> 8); }
        private static void Write32(byte[] destination, int offset, uint value)
        {
            destination[offset] = (byte)value; destination[offset + 1] = (byte)(value >> 8);
            destination[offset + 2] = (byte)(value >> 16); destination[offset + 3] = (byte)(value >> 24);
        }
        private int FramesForPeer(int peer)
        {
            int count = 0;
            foreach (var key in frames.Keys) if (key.Item1 == peer) count++;
            return count;
        }
        internal byte[] Accept(int peer, byte[] packet, double now) => Accept(peer, packet, packet?.Length ?? 0, now);
        // The buffer may be larger than the packet and reused by the caller.
        internal byte[] Accept(int peer, byte[] packet, int length, double now)
        {
            Prune(now);
            if (packet == null || length <= Header || length > PacketSize || length > packet.Length || packet[0] != 0xD3 || packet[1] != 1) return null;
            var sequence = BitConverter.ToUInt32(packet, 2); var index = BitConverter.ToUInt16(packet, 6);
            var count = BitConverter.ToUInt16(packet, 8); var total = BitConverter.ToInt32(packet, 10);
            if (sequence == 0 || total < 1 || total > MaximumFrame || count != (total + ChunkSize - 1) / ChunkSize || index >= count ||
                length != Header + Math.Min(ChunkSize, total - index * ChunkSize)) return null;
            if (count == 1)
            { var complete = new byte[total]; Buffer.BlockCopy(packet, Header, complete, 0, total); return complete; }
            var key = (peer, sequence);
            if (!frames.TryGetValue(key, out var frame))
            {
                if (allocated + total > MaximumFrame * 4 || frames.Count >= 32 || FramesForPeer(peer) >= 8) return null;
                frame = new Pending { Data = new byte[total], Received = new bool[count], Started = now };
                frames.Add(key, frame); allocated += total;
            }
            if (frame.Data.Length != total || frame.Received.Length != count || frame.Received[index]) return null;
            Buffer.BlockCopy(packet, Header, frame.Data, index * ChunkSize, length - Header);
            frame.Received[index] = true;
            if (++frame.Count != count) return null;
            frames.Remove(key); allocated -= total; return frame.Data;
        }
        internal void Prune(double now)
        {
            if (frames.Count == 0) return;
            expired.Clear();
            foreach (var pair in frames) if (now - pair.Value.Started > 10) expired.Add(pair.Key);
            RemoveSelected();
        }
        internal void RemovePeer(int peer)
        {
            if (frames.Count == 0) return;
            expired.Clear();
            foreach (var pair in frames) if (pair.Key.Item1 == peer) expired.Add(pair.Key);
            RemoveSelected();
        }
        private void RemoveSelected()
        {
            foreach (var key in expired) { allocated -= frames[key].Data.Length; frames.Remove(key); }
            expired.Clear();
        }
        internal void Clear() { frames.Clear(); expired.Clear(); allocated = 0; }
    }
}
