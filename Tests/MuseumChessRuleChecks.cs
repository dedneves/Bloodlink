using System;
using System.IO;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;

internal static partial class Program
{
    private static void MuseumChessRuleChecks()
    {
        var window = new TerminalBounds(0, 0, MuseumChessLayout.Width, MuseumChessLayout.Height);
        var controls = new[] { MuseumChessLayout.Player, MuseumChessLayout.Bot, MuseumChessLayout.Settings,
            MuseumChessLayout.Promotion, MuseumChessLayout.Status };
        for (var first = 0; first < controls.Length; first++)
        {
            Assert(window.Contains(controls[first]), "chess monitor control fits its native 168x94 window");
            for (var second = first + 1; second < controls.Length; second++)
                Assert(!controls[first].Overlaps(controls[second]), "chess controls and match status cannot cover one another");
        }
        Assert(MuseumChessLayout.Status.Y >= MuseumChessLayout.Promotion.Y + MuseumChessLayout.Promotion.Height,
            "match status has its own row outside the VS PLAYER button");
        Assert(ChessTurnPolicy.CanMove(1, 1, 2, true, 0, 0), "white can make the opening move");
        Assert(!ChessTurnPolicy.CanMove(2, 1, 2, true, 0, 0), "black cannot play out of turn");
        Assert(ChessTurnPolicy.CanMove(2, 1, 2, false, 1, 1), "black can answer white");
        Assert(!ChessTurnPolicy.CanMove(3, 1, 2, false, 1, 1), "spectators cannot move a seated player's pieces");
        Assert(!ChessTurnPolicy.CanMove(2, 1, 2, false, 3, 1), "duplicate/delayed moves cannot advance another ply");
        for (byte promotion = 1; promotion <= 4; promotion++)
        {
            var state = ChessSessionCodec.Decode(ChessSessionCodec.Encode(new ChessSessionPacket {
                Action = ChessAction.State, Scene = "museum", Session = 5, White = 1, Black = 2, Ply = 1,
                Moves = new[] { new ChessMoveCommand(48, 56, promotion) } }));
            Assert(state.Moves[0].Promotion == promotion && state.Moves[0].From == 48 && state.Moves[0].To == 56,
                "rook/knight/bishop/queen promotion survives the authoritative history packet");
        }
        var history = new ChessMoveCommand[ChessSessionCodec.MaximumMoves];
        for (var i = 0; i < history.Length; i++) history[i] = new ChessMoveCommand(12, 28, 4);
        var full = new ChessSessionPacket { Action = ChessAction.State, Scene = "museum", Session = 6, White = 1, Black = 2,
            Ply = (ushort)history.Length, Moves = history };
        var bytes = ChessSessionCodec.Encode(full);
        Assert(ChessSessionCodec.Decode(bytes).Moves.Length == history.Length, "a long match history remains bounded and decodable for resync");
        var truncated = new byte[bytes.Length - 1]; Array.Copy(bytes, truncated, truncated.Length);
        ExpectChessReject(truncated, "truncated histories cannot partially mutate the board");
        var trailing = new byte[bytes.Length + 1]; Array.Copy(bytes, trailing, bytes.Length);
        ExpectChessReject(trailing, "trailing chess payload bytes are rejected");
        foreach (var move in new[] { new ChessMoveCommand(64, 1, 4), new ChessMoveCommand(1, 1, 4), new ChessMoveCommand(1, 2, 0), new ChessMoveCommand(1, 2, 5) })
        {
            var rejected = false;
            try { ChessSessionCodec.Encode(new ChessSessionPacket { Action = ChessAction.MoveRequest, Scene = "museum", Session = 1, Moves = new[] { move } }); }
            catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid squares, null moves, pawn and king promotions cannot become requests");
        }
        full.Black = full.White;
        var badSeats = false; try { ChessSessionCodec.Encode(full); } catch (InvalidDataException) { badSeats = true; }
        Assert(badSeats, "the same connection cannot occupy both chess seats");
        var minimum = new Vector3(-2, -2, -0.5f); var maximum = new Vector3(2, 4, 0.5f);
        Assert(EncounterRecoveryPolicy.OutsideGate(new Vector3(8, 1, -5), new Vector3(0, 1, 5), minimum, maximum),
            "a player outside a curved arena entrance is recovered even when a straight segment misses the blocker");
        Assert(!EncounterRecoveryPolicy.OutsideGate(new Vector3(8, 1, 3), new Vector3(0, 1, 5), minimum, maximum),
            "players on the arena side of the gate are left in place");
        Assert(!EncounterRecoveryPolicy.OutsideGate(new Vector3(80, 1, -5), new Vector3(0, 1, 5), minimum, maximum),
            "an unrelated parallel corridor does not trigger a gate teleport");
        Assert(!EncounterRecoveryPolicy.OutsideGate(new Vector3(0, 200, -5), new Vector3(0, 1, 5), minimum, maximum),
            "another floor far above the arena is not treated as a gate approach");
    }
    private static void ExpectChessReject(byte[] payload, string reason)
    {
        var rejected = false;
        try { ChessSessionCodec.Decode(payload); } catch (Exception error) when (error is InvalidDataException || error is EndOfStreamException) { rejected = true; }
        Assert(rejected, reason);
    }
}
