using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using Unity.Mathematics;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    internal static class MuseumChessSession
    {
        private static ChessManager board;
        internal static void Attach(ChessManager manager) { board = manager; }
        private static readonly List<ChessMoveCommand> history = new List<ChessMoveCommand>();
        private static readonly Dictionary<uint, float> lastRequest = new Dictionary<uint, float>();
        private static uint session, white, black, nextSession;
        private static string scene;
        private static int appliedPly;
        private static bool applying, rebuilding, active;
        private static float nextSync;
        private static ChessSessionPacket pendingState;
        internal static byte Promotion = 4; // Queen; rook/bishop/knight remain selectable.
        internal static bool Active => active;
        internal static bool Available => board != null && board.gameObject.scene.isLoaded;
        internal static bool Applying => applying;
        internal static string Status
        {
            get
            {
                var plugin = BloodlinkPlugin.Instance;
                var manager = board;
                if (!active || plugin == null || manager == null) return "VS PLAYER";
                var side = plugin.Network.LocalPlayerId == white ? "WHITE" : plugin.Network.LocalPlayerId == black ? "BLACK" : "SPECTATOR";
                return side + " / " + (manager.gameLocked ? "GAME OVER" : manager.isWhiteTurn ? "WHITE TURN" : "BLACK TURN");
            }
        }
        internal static void Reset()
        {
            active = rebuilding = false; session = white = black = 0; appliedPly = 0;
            history.Clear(); lastRequest.Clear(); pendingState = null; scene = null;
        }
        internal static void RequestStart()
        {
            var plugin = BloodlinkPlugin.Instance; var manager = board;
            if (plugin == null || !plugin.IsConnected || manager == null) return;
            var request = new ChessSessionPacket { Action = ChessAction.StartRequest, Scene = manager.gameObject.scene.name };
            if (plugin.IsHost) Start(plugin.Network.LocalPlayerId, plugin);
            else plugin.Network.SendToHost(MessageType.ChessSession, ChessSessionCodec.Encode(request));
        }
        internal static void StartBotGame()
        {
            var plugin = BloodlinkPlugin.Instance; var manager = board;
            if (manager == null || (active && (plugin == null || !plugin.IsHost))) return;
            if (active) Stop(plugin);
            manager.ToggleWhiteBot(false); manager.ToggleBlackBot(true); manager.SetupNewGame();
        }
        private static void Start(uint requester, BloodlinkPlugin plugin)
        {
            var manager = board;
            if (manager == null) return;
            if (active && (!manager.gameLocked || (requester != white && requester != black)))
            { SendCurrent(plugin, requester); return; }
            uint opponent = requester != plugin.Network.LocalPlayerId ? requester : 0;
            if (opponent == 0) foreach (var id in plugin.Network.Players.Keys)
                if (id != plugin.Network.LocalPlayerId && (opponent == 0 || id < opponent)) opponent = id;
            if (opponent == 0) return;
            white = plugin.Network.LocalPlayerId; black = opponent;
            unchecked { if (++nextSession == 0) nextSession = 1; }
            session = nextSession; scene = manager.gameObject.scene.name;
            history.Clear(); active = true; appliedPly = 0;
            Rebuild(manager);
            Broadcast(plugin);
        }
        private static ChessSessionPacket Current() => new ChessSessionPacket { Action = ChessAction.State,
            Scene = scene, Session = session, White = white, Black = black, Ply = (ushort)history.Count, Moves = history.ToArray() };
        private static void Broadcast(BloodlinkPlugin plugin) => plugin.Network.BroadcastReliable(MessageType.ChessSession, ChessSessionCodec.Encode(Current()));
        internal static void SendCurrent(BloodlinkPlugin plugin, uint player)
        { if (plugin.IsHost && active) plugin.Network.SendToPlayer(player, MessageType.ChessSession, ChessSessionCodec.Encode(Current())); }

        internal static void Receive(uint sender, byte[] bytes, BloodlinkPlugin plugin)
        {
            var packet = ChessSessionCodec.Decode(bytes); var manager = board;
            if (manager == null || packet.Scene != manager.gameObject.scene.name) return;
            if (plugin.IsHost)
            {
                if (!plugin.Network.Players.ContainsKey(sender)) return;
                if (lastRequest.TryGetValue(sender, out var at) && Time.unscaledTime - at < 0.08f) return;
                lastRequest[sender] = Time.unscaledTime;
                if (packet.Action == ChessAction.StartRequest) Start(sender, plugin);
                else if (packet.Action == ChessAction.SyncRequest) SendCurrent(plugin, sender);
                else if (packet.Action == ChessAction.MoveRequest && active && packet.Session == session)
                    Commit(sender, packet.Ply, packet.Moves[0], manager, plugin);
                return;
            }
            if (sender != 1) return;
            if (packet.Action == ChessAction.Stop)
            {
                if (packet.Session != session) return;
                Reset(); applying = true;
                try { manager.gameLocked = true; manager.ResetBoard(); } finally { applying = false; }
                return;
            }
            if (packet.Action != ChessAction.State || (active && packet.Session == session && packet.Ply < history.Count)) return;
            pendingState = packet;
        }
        internal static void Update(BloodlinkPlugin plugin)
        {
            if (!plugin.IsConnected) { if (active) Reset(); return; }
            var manager = board;
            if (manager == null) return;
            if (plugin.IsHost && active && (!plugin.Network.Players.ContainsKey(black) || !plugin.Network.Players.ContainsKey(white)))
            { Stop(plugin); return; }
            if (pendingState != null)
            {
                var packet = pendingState; pendingState = null;
                var needsReset = !active || packet.Session != session || packet.Ply < appliedPly;
                active = true; session = packet.Session; white = packet.White; black = packet.Black; scene = packet.Scene;
                history.Clear(); history.AddRange(packet.Moves);
                if (needsReset) { appliedPly = 0; Rebuild(manager); }
            }
            if (!active) return;
            if (rebuilding)
            {
                // Native ChessPiece.Start creates the data and rigidbodies on the
                // following Unity frame; never apply moves into an empty board.
                if (manager.allPieces.Count != 32) return;
                rebuilding = false;
            }
            while (appliedPly < history.Count)
            {
                if (!Apply(history[appliedPly], manager))
                {
                    if (!plugin.IsHost && Time.unscaledTime >= nextSync)
                    { nextSync = Time.unscaledTime + 2f; appliedPly = 0; Rebuild(manager); SendSync(plugin); }
                    break;
                }
                appliedPly++;
            }
        }
        private static void SendSync(BloodlinkPlugin plugin) => plugin.Network.SendToHost(MessageType.ChessSession,
            ChessSessionCodec.Encode(new ChessSessionPacket { Action = ChessAction.SyncRequest, Scene = scene, Session = session }));
        private static void Rebuild(ChessManager manager)
        {
            applying = true;
            try { manager.ToggleWhiteBot(false); manager.ToggleBlackBot(false); manager.StopEngine(); manager.SetupNewGame(); }
            finally { applying = false; }
            rebuilding = true;
        }
        internal static bool InterceptMove(ChessManager manager, ChessManager.MoveData move, bool visuals)
        {
            if (!active || applying || !visuals) return true;
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected) return true;
            var command = new ChessMoveCommand((byte)(move.StartPosition.x + move.StartPosition.y * 8),
                (byte)(move.EndPosition.x + move.EndPosition.y * 8), Promotion);
            if (plugin.IsHost) Commit(plugin.Network.LocalPlayerId, (ushort)history.Count, command, manager, plugin);
            else plugin.Network.SendToHost(MessageType.ChessSession, ChessSessionCodec.Encode(new ChessSessionPacket {
                Action = ChessAction.MoveRequest, Scene = scene, Session = session, Ply = (ushort)appliedPly, Moves = new[] { command } }));
            // Put a dragged piece back until the authoritative move arrives.
            if (manager.allPieces.TryGetValue(move.PieceToMove, out var piece)) piece.UpdatePosition(manager.GetPiecePos(move.PieceToMove));
            return false;
        }
        private static void Commit(uint sender, ushort ply, ChessMoveCommand command, ChessManager manager, BloodlinkPlugin plugin)
        {
            if (rebuilding || manager.gameLocked || history.Count >= ChessSessionCodec.MaximumMoves ||
                !ChessTurnPolicy.CanMove(sender, white, black, manager.isWhiteTurn, history.Count, ply))
            { SendCurrent(plugin, sender); return; }
            if (!Apply(command, manager)) { SendCurrent(plugin, sender); return; }
            history.Add(command); appliedPly = history.Count; Broadcast(plugin);
        }
        private static bool Apply(ChessMoveCommand command, ChessManager manager)
        {
            var from = new int2(command.From % 8, command.From / 8); var to = new int2(command.To % 8, command.To / 8);
            var data = manager.GetPieceAt(from);
            if (data == null || data.isWhite != manager.isWhiteTurn) return false;
            manager.GetLegalMoves(from);
            foreach (var candidate in manager.legalMoves)
            {
                if (!candidate.EndPosition.Equals(to)) continue;
                var move = candidate; move.PromotionType = (ChessPieceData.PieceType)command.Promotion;
                if (!manager.allPieces.TryGetValue(data, out var visual)) return false;
                var originalAuto = visual.autoControl; var originalDataAuto = data.autoControl;
                applying = true; visual.autoControl = data.autoControl = true;
                try { manager.MakeMove(move, true); }
                finally { applying = false; visual.autoControl = originalAuto; data.autoControl = originalDataAuto; }
                return true;
            }
            return false;
        }
        internal static bool CanManipulate(ChessPiece piece)
        {
            if (!active || applying) return true;
            var plugin = BloodlinkPlugin.Instance;
            return !rebuilding && plugin != null && plugin.Network.LocalPlayerId == (piece.isWhite ? white : black);
        }
        internal static void Stop(BloodlinkPlugin plugin)
        {
            if (!active) return;
            if (!plugin.IsHost) return;
            plugin.Network.BroadcastReliable(MessageType.ChessSession, ChessSessionCodec.Encode(new ChessSessionPacket {
                Action = ChessAction.Stop, Scene = scene, Session = session }));
            Reset();
        }
    }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.MakeMove))]
    internal static class CoopChessMovePatch
    {
        private static bool Prefix(ChessManager __instance, ChessManager.MoveData moveData, bool updateVisuals) =>
            MuseumChessSession.InterceptMove(__instance, moveData, updateVisuals);
    }
    [HarmonyPatch(typeof(ChessPiece), nameof(ChessPiece.PieceCanMove))]
    internal static class CoopChessPieceOwnershipPatch
    { private static void Prefix(ChessPiece __instance, ref bool canMove) { canMove &= MuseumChessSession.CanManipulate(__instance); } }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.SetupNewGame))]
    internal static class CoopChessNativeResetPatch
    {
        private static bool Prefix()
        {
            if (!MuseumChessSession.Active || MuseumChessSession.Applying) return true;
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost) return false;
            MuseumChessSession.Stop(plugin); return true;
        }
    }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.ToggleWhiteBot))]
    internal static class CoopChessToggleWhiteBotPatch
    { private static void Prefix(ref bool isBot) { if (MuseumChessSession.Active) isBot = false; } }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.ToggleBlackBot))]
    internal static class CoopChessToggleBlackBotPatch
    { private static void Prefix(ref bool isBot) { if (MuseumChessSession.Active) isBot = false; } }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.WhiteIsBot))]
    internal static class CoopChessWhiteIsBotPatch
    { private static void Prefix(ref bool isBot) { if (MuseumChessSession.Active) isBot = false; } }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.BlackIsBot))]
    internal static class CoopChessBlackIsBotPatch
    { private static void Prefix(ref bool isBot) { if (MuseumChessSession.Active) isBot = false; } }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.BotStartGame))]
    internal static class CoopChessBotStartPatch
    { private static bool Prefix() => !MuseumChessSession.Active; }
    [HarmonyPatch(typeof(ChessManager), nameof(ChessManager.ResetBoard))]
    internal static class CoopChessResetBoardPatch
    {
        private static bool Prefix()
        {
            if (!MuseumChessSession.Active || MuseumChessSession.Applying) return true;
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsHost) return false;
            MuseumChessSession.Stop(plugin); return true;
        }
    }
    [HarmonyPatch(typeof(ChessManager), "Start")]
    internal static class CoopChessPanelPatch
    {
        private static void Postfix(ChessManager __instance)
        {
            MuseumChessSession.Attach(__instance);
            if (__instance.GetComponent<UI.MuseumChessPanel>() == null) __instance.gameObject.AddComponent<UI.MuseumChessPanel>();
        }
    }
}
