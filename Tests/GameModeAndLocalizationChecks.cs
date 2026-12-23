using System;
using System.IO;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;

internal static partial class Program
{
    private static void GameModeAndLocalizationChecks()
    {
        BloodlinkLocalization.Portuguese = false;
        foreach (var pair in new[] {
            ("FECHAR", "CLOSE"), ("SEU NOME", "YOUR NAME"), ("FOGO AMIGO", "FRIENDLY FIRE"),
            ("CANCELAR SINCRONIZAÇÃO", "CANCEL SYNCHRONIZATION"), ("SAIR DA SESSÃO", "LEAVE SESSION"),
            ("NOME DA SALA", "ROOM NAME"), ("OPACIDADE", "OPACITY"), ("TAMANHO TEXTO", "TEXT SIZE") })
            Assert(BloodlinkLocalization.Text(pair.Item1) == pair.Item2, "English default translates " + pair.Item1);
        Assert(BloodlinkLocalization.Text("ABC123") == "ABC123", "opaque codes remain unchanged");
        Assert(BloodlinkLocalization.Text("MYHOSTNAME") == "MYHOSTNAME", "translation respects word boundaries");
        BloodlinkLocalization.Portuguese = true;
        Assert(BloodlinkLocalization.Text("GAME MODE") == "MODO DE JOGO", "Portuguese game mode label");
        Assert(BloodlinkLocalization.Text("LANGUAGE") == "IDIOMA", "Portuguese language label");
        Assert(BloodlinkLocalization.Text("HOST") == "HOSPEDAR", "Portuguese home button");
        Assert(BloodlinkLocalization.Text("PLAYERS READY  2 / 4") == "JOGADORES PRONTOS  2 / 4", "readiness counts survive translation");
        Assert(BloodlinkLocalization.Text("BLOODLINK  //  LEVEL SYNC").Contains("SINCRONIZAÇÃO"), "readiness header translates");
        BloodlinkLocalization.Portuguese = false;
        Assert(SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Normal")).GameMode == 0,
            "normal co-op is default session mode");
        Assert(SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Chess", 1)).GameMode == 1,
            "chess mode survives session settings transport");
        Assert(SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Chaos", 2)).GameMode == 2,
            "chaos mode survives session settings transport");
        var badMode = false;
        try { SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Invalid", 3); }
        catch (InvalidDataException) { badMode = true; }
        Assert(badMode, "unsupported game modes rejected before sending");
        Assert(ChessArrivalCodec.ReadRequest(ChessArrivalCodec.Request(15)) == 15, "arrival request retains its token");
        var token = ChessArrivalCodec.ReadGrant(ChessArrivalCodec.Grant(15, new Vector3(2f, 4f, 8f)), out var position);
        Assert(token == 15 && position == new Vector3(2f, 4f, 8f), "grant retains host destination and arrival token");
        foreach (var payload in new[] { new byte[0], new byte[4], new byte[15], new byte[17] })
        {
            var rejected = false;
            try { ChessArrivalCodec.ReadGrant(payload, out _); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "malformed arrival grants cannot teleport players");
        }
        foreach (var invalid in new[] { float.NaN, float.NegativeInfinity, 100001f })
        {
            var rejected = false;
            try { ChessArrivalCodec.Grant(15, new Vector3(invalid, 0f, 0f)); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid arrival coordinates cannot enter the wire");
        }
    }
}
