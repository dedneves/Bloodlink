using System;

namespace ULTRAKILL.Bloodlink.Networking
{
    // Lost keeps the player's seat for a while; the other two give it up.
    internal enum DisconnectCause { Lost, Closed, Removed }

    internal interface IOnlineTransport : IDisposable
    {
        int PeerCount { get; }
        event Action<int> PeerConnected;
        event Action<int, DisconnectCause> PeerDisconnected;
        event Action<int, byte[]> PacketReceived;
        void Update();
        bool Send(int peer, byte[] bytes, DeliveryMethod delivery);
        int SendToAll(byte[] bytes, DeliveryMethod delivery);
        int Ping(int peer);
        // A banned peer cannot come back to this room.
        void Disconnect(int peer, bool ban = false);
        // Dispose tells the other side the player left on purpose; Abandon does not.
        void Abandon();
    }

    // Raised by a transport whose room no longer exists: retrying is pointless.
    internal sealed class RoomClosedException : InvalidOperationException { internal RoomClosedException(string message) : base(message) { } }
}
