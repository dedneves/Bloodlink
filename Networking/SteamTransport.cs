using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Steamworks;
using Steamworks.Data;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal sealed class SteamTransport : IOnlineTransport
    {
        private const int Port = 4261;
        // Close codes both sides understand; anything else means the line dropped.
        private const int ReasonClosed = 1001, ReasonRemoved = 1002, ReasonAbandoned = 1003;
        private const double MembershipGrace = 8, HandshakeLimit = 30;
        private sealed class Peer
        {
            public int Id; public Connection Connection; public SteamId User; public double Started;
            public bool Ready, MultipleLanes, PasswordAccepted;
            public PeerOutbox Outbox;
            private readonly TimedLatencyCache ping = new TimedLatencyCache();
            private readonly Func<int> readPing;
            public Peer() { readPing = ReadNativePing; }
            private int ReadNativePing() => Connection.QuickStatus().Ping;
            internal int Ping(double now) => ping.Read(now, readPing);
        }
        // The transport admits at most three remote peers. A value snapshot
        // preserves the original callback-safe iteration without an array per
        // packet, including if a Send/Remove callback changes the live roster.
        private struct PeerSnapshot
        {
            private Peer first, second, third;
            internal int Count;
            internal void Add(Peer peer)
            {
                switch (Count++) { case 0: first = peer; break; case 1: second = peer; break; case 2: third = peer; break; default: throw new InvalidOperationException("Steam peer capacity exceeded."); }
            }
            internal Peer this[int index] => index == 0 ? first : index == 1 ? second : third;
        }
        private readonly object gate = new object();
        private readonly SteamRuntime runtime;
        private readonly SteamLobbyService lobby;
        private readonly bool host;
        private readonly string key;
        private readonly SteamId owner;
        private readonly Dictionary<uint, Peer> peers = new Dictionary<uint, Peer>();
        private readonly SteamPacketAssembler assembler = new SteamPacketAssembler();
        private HostSocket socket;
        private GuestConnection client;
        private int nextPeer = 2;
        private bool disposed, failedSend;
        private Exception failure;
        private double started, nextMembership;
        public int PeerCount { get { lock (gate) { int count = 0; foreach (var peer in peers.Values) if (peer.Ready) count++; return count; } } }
        private PeerSnapshot CapturePeers()
        { var snapshot = new PeerSnapshot(); foreach (var peer in peers.Values) snapshot.Add(peer); return snapshot; }
        private Peer FindPeer(int id, bool readyOnly = false)
        { foreach (var peer in peers.Values) if (peer.Id == id && (!readyOnly || peer.Ready)) return peer; return null; }
        private bool HasReadyPeer()
        { foreach (var peer in peers.Values) if (peer.Ready) return true; return false; }
        public event Action<int> PeerConnected;
        public event Action<int, DisconnectCause> PeerDisconnected;
        public event Action<int, byte[]> PacketReceived;

        public SteamTransport(SteamRuntime runtime, SteamLobbyService lobby, bool host, string key)
        {
            this.runtime = runtime; this.lobby = lobby; this.host = host; this.key = key; owner = lobby.Owner;
            started = runtime.Seconds;
            try
            {
                if (host)
                {
                    socket = SteamNetworkingSockets.CreateRelaySocket<HostSocket>(Port); socket.Transport = this;
                    if ((uint)socket.Socket == 0) throw new InvalidOperationException("Steam could not open the P2P listening socket.");
                }
                else
                {
                    client = SteamNetworkingSockets.ConnectRelay<GuestConnection>(owner, Port); client.Transport = this;
                    if (client.Connection.Id == 0) throw new InvalidOperationException("Steam could not connect to the room host.");
                }
            }
            catch { Dispose(); throw; }
        }
        private bool Allowed(SteamId user) => user != SteamClient.SteamId && lobby.Contains(user) && (host || user == owner);
        private void Connecting(Connection connection, ConnectionInfo info)
        {
            lock (gate)
            {
                var user = info.Identity.SteamId;
                // Steam authenticates the socket identity. Lobby membership can
                // reach the host's cache slightly after the connect notification.
                if (disposed || user.Value == 0 || user == SteamClient.SteamId || (!host && user != owner) || lobby.IsBanned(user))
                { connection.Close(false, ReasonRemoved, "Not an eligible room member"); return; }
                // A guest whose line dropped comes back before Steam times the dead
                // connection out. Steam vouches for the identity: the new one wins.
                foreach (var stale in peers.Values) if (stale.User == user) { Remove(stale.Connection, DisconnectCause.Lost); break; }
                if (peers.Count >= 3) { connection.Close(false, ReasonRemoved, "Room is full"); return; }
                var peer = new Peer { Id = host ? nextPeer++ : 1, Connection = connection, User = user, Started = runtime.Seconds };
                peer.Outbox = new PeerOutbox((fragment, reliable, lane) => SendFragment(peer, fragment, reliable, lane));
                peers[connection.Id] = peer;
                if (host && connection.Accept() != Result.OK) Remove(connection, DisconnectCause.Lost);
            }
        }
        private void Connected(Connection connection, ConnectionInfo info)
        {
            lock (gate)
            {
                if (!host && !peers.ContainsKey(connection.Id)) Connecting(connection, info);
                if (!peers.ContainsKey(connection.Id)) { connection.Close(); return; }
                peers[connection.Id].MultipleLanes = connection.ConfigureConnectionLanes(new[] { 20, 10, 0 }, new ushort[] { 1, 1, 1 }) == Result.OK;
                if (!host) Control(connection, 1, key);
            }
        }
        private void Control(Connection connection, byte kind, string text = "")
        {
            var content = Encoding.UTF8.GetBytes(text); var bytes = new byte[content.Length + 1]; bytes[0] = kind;
            Buffer.BlockCopy(content, 0, bytes, 1, content.Length);
            if (connection.SendMessage(bytes, SendType.Reliable | SendType.NoNagle) != Result.OK)
            { if (host) Remove(connection, DisconnectCause.Lost); else failedSend = true; }
        }
        // Filled and emptied under the gate: the assembler copies what it keeps.
        private readonly byte[] received = new byte[SteamPacketAssembler.PacketSize + 1];
        private void Message(Connection connection, IntPtr data, int size)
        {
            lock (gate)
            {
                if (disposed || size < 1 || size > SteamPacketAssembler.PacketSize + 1 || !peers.TryGetValue(connection.Id, out var peer)) return;
                byte kind = Marshal.ReadByte(data);
                if (kind == 1 && host && !peer.Ready)
                {
                    var credential = size == 1 ? Array.Empty<byte>() : new byte[size - 1];
                    if (credential.Length != 0) Marshal.Copy(IntPtr.Add(data, 1), credential, 0, credential.Length);
                    if (Encoding.UTF8.GetString(credential) != key)
                    { Control(connection, 4); connection.Close(true, ReasonRemoved, "Wrong password or unauthorized member"); Remove(connection, DisconnectCause.Removed); return; }
                    peer.PasswordAccepted = true; Authorize(peer); return;
                }
                if (kind == 2 && !host && !peer.Ready)
                { peer.Ready = true; PeerConnected?.Invoke(peer.Id); return; }
                if (kind == 4 && !host) { failure = new RoomClosedException("The Steam room password is incorrect."); return; }
                if (kind != 3 || !peer.Ready || size == 1) return;
                // Read the one-byte envelope first, then copy its payload once.
                // Previously every gameplay fragment allocated/copied a whole
                // envelope array and a second payload array before reassembly.
                Marshal.Copy(IntPtr.Add(data, 1), received, 0, size - 1);
                var frame = assembler.Accept(peer.Id, received, size - 1, runtime.Seconds);
                if (frame != null) PacketReceived?.Invoke(peer.Id, frame);
            }
        }
        private void Authorize(Peer peer)
        {
            if (!host || peer.Ready || !peer.PasswordAccepted || !Allowed(peer.User)) return;
            Control(peer.Connection, 2); if (!peers.ContainsKey(peer.Connection.Id)) return; peer.Ready = true; PeerConnected?.Invoke(peer.Id);
        }
        private void Disconnected(Connection connection, ConnectionInfo info)
        {
            int reason = (int)info.EndReason;
            Remove(connection, reason == ReasonClosed ? DisconnectCause.Closed : reason == ReasonRemoved ? DisconnectCause.Removed : DisconnectCause.Lost);
        }
        private void Remove(Connection connection, DisconnectCause cause)
        {
            lock (gate)
            {
                if (!peers.TryGetValue(connection.Id, out var peer)) return;
                peers.Remove(connection.Id); assembler.RemovePeer(peer.Id); peer.Outbox.Clear();
                connection.Close(false, cause == DisconnectCause.Removed ? ReasonRemoved : ReasonAbandoned, "Peer removed");
                if (peer.Ready) PeerDisconnected?.Invoke(peer.Id, cause);
                if (host || disposed || failure != null) return;
                failure = cause == DisconnectCause.Lost ? new InvalidOperationException("The P2P connection to the host dropped.") :
                    new RoomClosedException(cause == DisconnectCause.Closed ? "The host closed the room." : "The host removed you from the room.");
            }
        }
        public void Update()
        {
            lock (gate)
            {
                if (disposed) return;
                if (!runtime.IsReady) throw new InvalidOperationException("Steam connection is unavailable.");
                if (failure != null) throw failure;
                if (failedSend) throw new InvalidOperationException("Steam send queue is full or the connection failed.");
                // Steam reports no owner while its matchmaking servers restart; the P2P line survives that.
                var roomOwner = host ? owner : lobby.Owner;
                if (roomOwner.Value != 0 && roomOwner != owner) throw new RoomClosedException("The Steam room host has left.");
                if (runtime.Seconds >= nextMembership)
                {
                    nextMembership = runtime.Seconds + 0.5;
                    var snapshot = CapturePeers();
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        var peer = snapshot[i];
                        if (peer.Ready) continue;
                        if (Allowed(peer.User)) Authorize(peer);
                        else if (runtime.Seconds - peer.Started > MembershipGrace) Remove(peer.Connection, DisconnectCause.Removed);
                    }
                }
                socket?.Receive(128, false); client?.Receive(128, false);
                var pending = CapturePeers();
                for (int i = 0; i < pending.Count; i++)
                    if (!pending[i].Ready && runtime.Seconds - pending[i].Started > HandshakeLimit) Remove(pending[i].Connection, DisconnectCause.Lost);
                if (!host && !HasReadyPeer() && runtime.Seconds - started > 35)
                    throw new TimeoutException("Steam P2P connection timed out.");
                pending = CapturePeers();
                for (int i = 0; i < pending.Count; i++)
                    if (pending[i].Ready && !pending[i].Outbox.Flush(runtime.Seconds)) Fail(pending[i]);
                assembler.Prune(runtime.Seconds);
            }
        }
        private FragmentResult SendFragment(Peer peer, byte[] fragment, bool reliable, int lane)
        {
            var result = peer.Connection.SendMessage(fragment, (reliable ? SendType.Reliable : SendType.Unreliable) | SendType.NoNagle, (ushort)(peer.MultipleLanes ? lane : 0));
            return result == Result.OK ? FragmentResult.Sent : result == Result.LimitExceeded ? FragmentResult.Congested : reliable ? FragmentResult.Failed : FragmentResult.Dropped;
        }
        // Reliable data was refused: only that peer's session is lost.
        private void Fail(Peer peer) { if (host) Remove(peer.Connection, DisconnectCause.Lost); else failedSend = true; }
        public bool Send(int id, byte[] bytes, DeliveryMethod delivery)
        {
            lock (gate)
            {
                if (disposed || bytes == null || bytes.Length == 0 || bytes.Length > SteamPacketAssembler.MaximumFrame) return false;
                var peer = FindPeer(id, true); if (peer == null) return false;
                if (peer.Outbox.TryEnqueue(bytes, delivery, runtime.Seconds)) return true;
                if (!PeerOutbox.IsRealtime(delivery)) Fail(peer);
                return false;
            }
        }
        public int SendToAll(byte[] bytes, DeliveryMethod delivery)
        { lock (gate) { var count = 0; var snapshot = CapturePeers(); for (int i = 0; i < snapshot.Count; i++) { var peer = snapshot[i]; if (peer.Ready && Send(peer.Id, bytes, delivery)) count++; } return count; } }
        public int Ping(int id)
        { lock (gate) { var peer = FindPeer(id, true); return peer == null ? 0 : peer.Ping(runtime.Seconds); } }
        internal ulong UserId(int id)
        { lock (gate) { var peer = FindPeer(id, true); return peer?.User.Value ?? 0; } }
        public void Disconnect(int id, bool ban = false)
        { lock (gate) { var peer = FindPeer(id); if (peer == null) return; if (host && ban) lobby.Ban(peer.User); Remove(peer.Connection, DisconnectCause.Removed); } }
        public void Dispose() => Shutdown(ReasonClosed);
        public void Abandon() => Shutdown(ReasonAbandoned);
        private void Shutdown(int reason)
        {
            lock (gate)
            {
                if (disposed) return; disposed = true;
                foreach (var peer in peers.Values) { peer.Outbox.Clear(); peer.Connection.Close(false, reason, "Session ended"); }
                peers.Clear(); client?.Close(); socket?.Close(); lobby.Close();
            }
        }
        // Managers are constructed by Facepunch and dispatch into this instance.
        public sealed class HostSocket : SocketManager
        {
            internal SteamTransport Transport;
            public override void OnConnecting(Connection connection, ConnectionInfo info) => Transport?.Connecting(connection, info);
            public override void OnConnected(Connection connection, ConnectionInfo info) { base.OnConnected(connection, info); Transport?.Connected(connection, info); }
            public override void OnDisconnected(Connection connection, ConnectionInfo info) => Transport?.Disconnected(connection, info);
            public override void OnMessage(Connection connection, NetIdentity identity, IntPtr data, int size, long number, long time, int channel) => Transport?.Message(connection, data, size);
        }
        public sealed class GuestConnection : ConnectionManager
        {
            internal SteamTransport Transport;
            public override void OnConnected(ConnectionInfo info) => Transport?.Connected(Connection, info);
            public override void OnDisconnected(ConnectionInfo info) => Transport?.Disconnected(Connection, info);
            public override void OnMessage(IntPtr data, int size, long number, long time, int channel) => Transport?.Message(Connection, data, size);
        }
    }
}
