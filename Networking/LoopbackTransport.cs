using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Temporary local test transport: never binds a LAN/public interface.
    internal sealed class LoopbackTransport : IOnlineTransport
    {
        internal const int Port = 4262;
        private sealed class Peer
        {
            internal int Id, HeaderRead, Read, Write, Queued;
            internal Socket Socket;
            internal readonly byte[] Header = new byte[4];
            internal byte[] Body;
            internal readonly Queue<byte[]> Outgoing = new Queue<byte[]>();
        }
        private readonly object gate = new object();
        private readonly List<Peer> peers = new List<Peer>();
        private TcpListener listener;
        private bool disposed, announce;
        private int nextId = 2;
        public event Action<int> PeerConnected;
        public event Action<int, DisconnectCause> PeerDisconnected;
        public event Action<int, byte[]> PacketReceived;
        public int PeerCount { get { lock (gate) return peers.Count; } }
        internal LoopbackTransport(bool host)
        {
            if (host)
            {
                listener = new TcpListener(IPAddress.Loopback, Port);
                try { listener.Start(3); }
                catch { listener.Stop(); throw; }
            }
            else
            {
                var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try { socket.Connect(IPAddress.Loopback, Port); Configure(socket); peers.Add(new Peer { Id = 1, Socket = socket }); announce = true; }
                catch { socket.Dispose(); throw; }
            }
        }
        private static void Configure(Socket socket) { socket.NoDelay = true; socket.Blocking = false; }
        public void Update()
        {
            lock (gate)
            {
                if (disposed) return;
                if (announce) { announce = false; PeerConnected?.Invoke(1); }
                if (listener != null && listener.Pending())
                {
                    var socket = listener.AcceptSocket(); Configure(socket);
                    if (peers.Count >= 3) socket.Dispose();
                    else { var peer = new Peer { Id = nextId++, Socket = socket }; peers.Add(peer); PeerConnected?.Invoke(peer.Id); }
                }
                foreach (var peer in peers.ToArray())
                {
                    try
                    {
                        if (peer.Socket.Poll(0, SelectMode.SelectRead) && peer.Socket.Available == 0) { Remove(peer); continue; }
                        int budget = 256 * 1024, frames = 0;
                        while (peer.Socket.Available > 0 && budget > 0 && frames < 128)
                        {
                            if (peer.Body == null)
                            {
                                int count = peer.Socket.Receive(peer.Header, peer.HeaderRead, 4 - peer.HeaderRead, SocketFlags.None);
                                if (count == 0) { Remove(peer); break; } peer.HeaderRead += count; budget -= count;
                                if (peer.HeaderRead != 4) continue;
                                int length = BitConverter.ToInt32(peer.Header, 0);
                                if (length < 1 || length > NetworkMessage.MaximumPayloadLength + NetworkMessage.HeaderLength) { Remove(peer); break; }
                                peer.Body = new byte[length]; peer.Read = 0;
                            }
                            else
                            {
                                int count = peer.Socket.Receive(peer.Body, peer.Read, Math.Min(peer.Body.Length - peer.Read, budget), SocketFlags.None);
                                if (count == 0) { Remove(peer); break; } peer.Read += count; budget -= count;
                                if (peer.Read != peer.Body.Length) continue;
                                var bytes = peer.Body; peer.Body = null; peer.HeaderRead = 0; frames++; PacketReceived?.Invoke(peer.Id, bytes);
                            }
                        }
                        budget = 256 * 1024;
                        while (peer.Outgoing.Count > 0 && budget > 0)
                        {
                            var frame = peer.Outgoing.Peek();
                            int count = peer.Socket.Send(frame, peer.Write, Math.Min(frame.Length - peer.Write, budget), SocketFlags.None);
                            peer.Write += count; budget -= count;
                            if (peer.Write == frame.Length) { peer.Outgoing.Dequeue(); peer.Queued -= frame.Length; peer.Write = 0; }
                            if (count == 0) break;
                        }
                    }
                    catch (SocketException error) when (error.SocketErrorCode == SocketError.WouldBlock) { }
                    catch (SocketException) { Remove(peer); }
                    catch (ObjectDisposedException) { Remove(peer); }
                }
            }
        }
        public bool Send(int id, byte[] bytes, DeliveryMethod delivery)
        {
            lock (gate)
            {
                if (disposed || bytes == null || bytes.Length == 0 || bytes.Length > NetworkMessage.MaximumPayloadLength + NetworkMessage.HeaderLength) return false;
                var peer = peers.Find(p => p.Id == id); if (peer == null) return false;
                if (peer.Queued + bytes.Length + 4 > 8 * 1024 * 1024) { Remove(peer); return false; }
                var frame = new byte[bytes.Length + 4]; Buffer.BlockCopy(BitConverter.GetBytes(bytes.Length), 0, frame, 0, 4);
                Buffer.BlockCopy(bytes, 0, frame, 4, bytes.Length); peer.Outgoing.Enqueue(frame); peer.Queued += frame.Length; return true;
            }
        }
        public int SendToAll(byte[] bytes, DeliveryMethod delivery)
        { lock (gate) { int sent = 0; foreach (var peer in peers.ToArray()) if (Send(peer.Id, bytes, delivery)) sent++; return sent; } }
        private void Remove(Peer peer)
        { if (!peers.Remove(peer)) return; peer.Socket.Dispose(); peer.Outgoing.Clear(); PeerDisconnected?.Invoke(peer.Id, DisconnectCause.Lost); }
        public int Ping(int id) => 0;
        public void Abandon() => Dispose();
        public void Disconnect(int id, bool ban = false) { lock (gate) { var peer = peers.Find(p => p.Id == id); if (peer != null) Remove(peer); } }
        public void Dispose()
        { lock (gate) { disposed = true; listener?.Stop(); foreach (var peer in peers) peer.Socket.Dispose(); peers.Clear(); } }
    }
}
