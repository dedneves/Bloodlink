using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ULTRAKILL.Bloodlink.Networking;

// An in-process stand-in for the Steam sockets. It runs the mod's real send queue
// and packet assembler over a line with delay, loss, reordering and cuts.
internal static class SessionLink
{
    internal sealed class Conditions { internal double Loss, MinimumDelay, MaximumDelay; internal Conditions(double loss = 0, double min = 0, double max = 0) { Loss = loss; MinimumDelay = min / 1000; MaximumDelay = max / 1000; } }
    private static readonly ConcurrentDictionary<int, Transport> Rooms = new ConcurrentDictionary<int, Transport>();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    internal static double Now => Clock.Elapsed.TotalSeconds;

    private static int nextRoom = 1000;
    internal static int FreePort() => Interlocked.Increment(ref nextRoom);
    internal static void StartHost(this NetworkService service, int port, int limit, string name, string password = "", bool isPublic = true, string bindAddress = null)
    { service.IsPublic = isPublic; service.StartWithTransport(() => new Transport(port, password), true, name, limit, password); }
    internal static void StartClient(this NetworkService service, string address, int port, string name, string password = "", string resume = null, Conditions line = null) =>
        service.StartWithTransport(() => new Transport(port, password, line ?? new Conditions()), false, name, 4, password, resume);
    // Pulls the cable: neither side says goodbye.
    internal static void Cut(int port) => Rooms[port].CutAll();
    internal static int Lanes(int port) => Rooms[port].Peers;

    private sealed class Wire
    {
        private sealed class Item { internal double At; internal byte[] Data; }
        private readonly Conditions line; private readonly Random random;
        private readonly Queue<Item>[] ordered = { new Queue<Item>(), new Queue<Item>(), new Queue<Item>() };
        private readonly List<Item> loose = new List<Item>();
        private readonly double[] last = new double[3];
        internal Wire(Conditions line, int seed) { this.line = line; random = new Random(seed); }
        internal void Send(byte[] data, bool reliable, int lane)
        {
            var delay = line.MinimumDelay + random.NextDouble() * (line.MaximumDelay - line.MinimumDelay);
            if (!reliable) { if (random.NextDouble() >= line.Loss) loose.Add(new Item { At = Now + delay, Data = data }); return; }
            // A lost reliable fragment comes back after a round trip and holds its lane.
            while (random.NextDouble() < line.Loss) delay += line.MaximumDelay * 2 + .01;
            last[lane] = Math.Max(last[lane], Now + delay);
            ordered[lane].Enqueue(new Item { At = last[lane], Data = data });
        }
        internal IEnumerable<byte[]> Receive()
        {
            var now = Now;
            foreach (var queue in ordered) while (queue.Count > 0 && queue.Peek().At <= now) yield return queue.Dequeue().Data;
            foreach (var item in loose.Where(i => i.At <= now).OrderBy(i => i.At).ToArray()) { loose.Remove(item); yield return item.Data; }
        }
    }
    private sealed class Peer { internal int Id; internal Transport Remote; internal Peer Other; internal Wire Incoming; internal PeerOutbox Outbox; }

    internal sealed class Transport : IOnlineTransport
    {
        private readonly List<Peer> peers = new List<Peer>();
        private readonly HashSet<string> banned = new HashSet<string>();
        private readonly SteamPacketAssembler assembler = new SteamPacketAssembler();
        private readonly string password; private readonly int port; private readonly bool host;
        private int nextId = 2; private bool disposed, announced; private Exception failure;
        internal int Peers => peers.Count;
        public int PeerCount => peers.Count;
        public event Action<int> PeerConnected;
        public event Action<int, DisconnectCause> PeerDisconnected;
        public event Action<int, byte[]> PacketReceived;

        internal Transport(int port, string password) { this.port = port; this.password = password; host = true; Rooms[port] = this; }
        internal Transport(int port, string password, Conditions line)
        {
            this.port = port; this.password = password;
            if (!Rooms.TryGetValue(port, out var room)) throw new InvalidOperationException("No room.");
            if (room.password != password) { failure = new RoomClosedException("The room password is incorrect."); return; }
            var mine = new Peer { Id = 1, Remote = room, Incoming = new Wire(line, 9041) };
            var theirs = new Peer { Id = room.nextId++, Remote = this, Incoming = new Wire(line, 7183), Other = mine };
            mine.Other = theirs;
            mine.Outbox = new PeerOutbox((data, reliable, lane) => { theirs.Incoming.Send(data, reliable, lane); return FragmentResult.Sent; });
            theirs.Outbox = new PeerOutbox((data, reliable, lane) => { mine.Incoming.Send(data, reliable, lane); return FragmentResult.Sent; });
            peers.Add(mine); room.peers.Add(theirs); room.PeerConnected?.Invoke(theirs.Id);
        }
        public void Update()
        {
            if (failure != null) throw failure;
            if (!host && !announced) { announced = true; PeerConnected?.Invoke(1); }
            foreach (var peer in peers.ToArray())
            {
                foreach (var fragment in peer.Incoming.Receive().ToArray())
                {
                    var frame = assembler.Accept(peer.Id, fragment.Skip(1).ToArray(), Now);
                    if (frame != null) PacketReceived?.Invoke(peer.Id, frame);
                }
                peer.Outbox.Flush(Now);
            }
        }
        public bool Send(int id, byte[] bytes, DeliveryMethod delivery) { var peer = peers.Find(p => p.Id == id); return !disposed && peer != null && peer.Outbox.TryEnqueue(bytes, delivery, Now); }
        public int SendToAll(byte[] bytes, DeliveryMethod delivery) => peers.ToArray().Count(peer => Send(peer.Id, bytes, delivery));
        public int Ping(int id) => 20;
        private void Remove(Peer peer, DisconnectCause here, DisconnectCause there)
        {
            if (!peers.Remove(peer)) return;
            assembler.RemovePeer(peer.Id); PeerDisconnected?.Invoke(peer.Id, here);
            peer.Remote.Remove(peer.Other, there, here);
        }
        internal void CutAll() { foreach (var peer in peers.ToArray()) Remove(peer, DisconnectCause.Lost, DisconnectCause.Lost); }
        public void Disconnect(int id, bool ban = false) { var peer = peers.Find(p => p.Id == id); if (peer != null) Remove(peer, DisconnectCause.Removed, DisconnectCause.Removed); }
        public void Dispose() => Shutdown(DisconnectCause.Closed);
        public void Abandon() => Shutdown(DisconnectCause.Lost);
        private void Shutdown(DisconnectCause cause)
        {
            if (disposed) return; disposed = true;
            PeerConnected = null; PeerDisconnected = null; PacketReceived = null;
            foreach (var peer in peers.ToArray()) Remove(peer, cause, cause);
            if (host && Rooms.TryGetValue(port, out var room) && room == this) Rooms.TryRemove(port, out _);
        }
    }
}
