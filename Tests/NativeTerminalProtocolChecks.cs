using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

internal static partial class Program
{
    private static void NativeTerminalProtocolChecks()
    {
        const ulong steamId = 76561198135929436;
        PlayerProfileCodec.Decode(PlayerProfileCodec.Encode(2, steamId), out var id, out var account);
        Assert(id == 2 && account == steamId, "Steam profile codec preserves player and account IDs");
        PlayerProfileCodec.Decode(PlayerProfileCodec.Encode(2, 0), out id, out account);
        Assert(account == 0, "Steam-unavailable player retains an offline profile");
        foreach (var invalid in new[] { new byte[0], new byte[11], new byte[13], PlayerProfileCodec.Encode(0, steamId), PlayerProfileCodec.Encode(2, ulong.MaxValue) })
        {
            var rejected = false;
            try { PlayerProfileCodec.Decode(invalid, out id, out account); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "malformed Steam profile rejected");
        }
        var port = SessionLink.FreePort();
        using (var host = new NetworkService())
        using (var guest = new NetworkService())
        {
            host.LobbyName = "TERMINAL TEST";
            host.LobbyMapName = "0-1 INTO THE FIRE";
            host.StartHost(port, 4, "Host", bindAddress: "127.0.0.1");
            var kicked = false;
            var receivedProfile = false;
            var receivedSpeed = false;
            var receivedRules = false;
            var receivedBlood = false;
            var arrived = false;
            host.MessageReceived += (sender, type, payload) =>
            {
                if (type == MessageType.ChessArrival)
                    host.SendToPlayer(sender, MessageType.ChessArrival,
                        ChessArrivalCodec.Grant(ChessArrivalCodec.ReadRequest(payload), new Vector3(10f, 3f, 20f)));
            };
            guest.MessageReceived += (sender, type, payload) =>
            {
                if (type == MessageType.PlayerBlood)
                {
                    PlayerBloodCodec.Decode(payload, out var scene, out var victim, out var point, out var direction);
                    receivedBlood = sender == 1 && scene == "Level 0-1" && victim == guest.LocalPlayerId && point == new Vector3(2f, 3f, 4f);
                }
                if (type == MessageType.Kicked) kicked = true;
                if (type == MessageType.ChessArrival)
                {
                    var token = ChessArrivalCodec.ReadGrant(payload, out var position);
                    arrived = sender == 1 && token == 7 && position == new Vector3(10f, 3f, 20f);
                }
                if (type == MessageType.PlayerMovementRule) receivedSpeed = PlayerMovementRuleCodec.Decode(payload) == 1.25f;
                if (type == MessageType.SessionRules)
                {
                    var rules = SessionRulesCodec.Decode(payload);
                    receivedRules = rules.PlayerLimit == 3 && rules.RoomName == "HOST RULES" && rules.CooperativeMode == 2 && rules.GameMode == 1;
                }
                if (type == MessageType.PlayerProfile)
                {
                    PlayerProfileCodec.Decode(payload, out var owner, out var steam);
                    receivedProfile = owner == 1 && steam == steamId;
                }
            };
            guest.StartClient("127.0.0.1", port, "Guest");
            for (var step = 0; step < 300 && !guest.IsConnected; step++)
            {
                host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                guest.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                Thread.Sleep(5);
            }
            Assert(guest.IsConnected, "guest connects using terminal join flow");
            host.SendToPlayer(guest.LocalPlayerId, MessageType.PlayerProfile, PlayerProfileCodec.Encode(1, steamId));
            host.SendToPlayer(guest.LocalPlayerId, MessageType.PlayerMovementRule, PlayerMovementRuleCodec.Encode(1.25f));
            host.SendToPlayer(guest.LocalPlayerId, MessageType.SessionRules, SessionRulesCodec.Encode(true, 3, 2, 3, true, 1, "HOST RULES", 1));
            for (var step = 0; step < 100 && (!receivedProfile || !receivedSpeed || !receivedRules); step++)
            {
                host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                guest.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                Thread.Sleep(5);
            }
            Assert(receivedProfile, "Steam profile crosses real local transport");
            Assert(receivedSpeed, "host player-speed rule crosses real local transport");
            Assert(receivedRules, "host settings cross real local transport for client UI display");
            host.BroadcastReliable(MessageType.PlayerBlood,
                PlayerBloodCodec.Encode("Level 0-1", guest.LocalPlayerId, new Vector3(2f, 3f, 4f), Vector3.forward));
            for (var step = 0; step < 100 && !receivedBlood; step++)
            {
                host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                guest.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                Thread.Sleep(5);
            }
            Assert(receivedBlood, "host-confirmed blood reaches the client over reliable real UDP");
            guest.SendToHost(MessageType.ChessArrival, ChessArrivalCodec.Request(7));
            for (var step = 0; step < 100 && !arrived; step++)
            {
                host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                guest.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                Thread.Sleep(5);
            }
            Assert(arrived, "chess request and host-assigned arrival cross real local UDP");
            Assert(!guest.KickPlayer(1), "client cannot kick the host");
            Assert(!host.KickPlayer(host.LocalPlayerId), "host cannot kick itself");
            Assert(host.KickPlayer(guest.LocalPlayerId), "host accepts kick for the remote player");
            for (var step = 0; step < 200 && !kicked; step++)
            {
                host.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                guest.Update(0.01f, Vector3.zero, Quaternion.identity, Vector3.zero);
                Thread.Sleep(5);
            }
            Assert(kicked, "kick notice arrives before delayed peer disconnect");
        }
    }
}
