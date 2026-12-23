using System;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.UI;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static int checks;
    private static void Assert(bool condition, string label) { if (!condition) throw new Exception("Assertion failed: " + label); checks++; }
    private static int Main()
    {
        try
        {
            MenuContractChecks();
            MenuTranslationChecks();
            TerminalLabelChecks();
            GameModeAndLocalizationChecks();
            MainMenuLayoutChecks();
            PlayerBloodChecks();
            FriendlyFireGeometryChecks();
            MuseumChessRuleChecks();
            NativePauseRoutingChecks.Run();
            Console.WriteLine("PASS: " + checks + " menu layout, navigation, translation, input and session rule checks (game not launched)");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine("FAIL: " + error); return 1; }
    }
    private static void MenuTranslationChecks()
    {
        BloodlinkLocalization.Portuguese = true;
        Assert(BloodlinkLocalization.Text("ONLINE  //  2/4  //  ROOM HOST").EndsWith("//  HOST"), "the role HOST is not the verb HOSPEDAR");
        BloodlinkLocalization.Portuguese = false;
        foreach (var label in new[] { "HOST", "JOIN", "REPLAYS", "INTERFACE", "SANDBOX", "CYBER GRIND" }) Assert(BloodlinkLocalization.Text(label) == label, "English labels stay as written: " + label);
    }
    private static void MenuContractChecks()
    {
        float homeLeft = (1280 - TerminalLayout.Home.Width) * .5f;
        Assert(homeLeft + TerminalLayout.LocalTest.X + TerminalLayout.LocalTest.Width <= 1280 - 8 && TerminalLayout.LocalTest.X >= 440, "the LOCAL HOST / LOCAL JOIN card is whole on the screen, beside the home card");
        var flow = new TerminalFlow();
        Assert(!flow.Navigate(0), "a closed terminal cannot navigate");
        flow.Open();
        Assert(flow.IsOpen && flow.Page == TerminalPage.Home, "opening BLOODLINK shows the vertical home menu");
        Assert(!flow.OpenModal(), "home page cannot strand focus in an internal modal");
        foreach (var page in new[] { 0, 1, 2, 3 })
        {
            Assert(flow.Navigate(page), "HOST / JOIN / OPTIONS / REPLAYS navigation is accepted");
            Assert(flow.OpenModal() && flow.HasModal, "an internal page can open a modal");
            Assert(!flow.Navigate(-1) && (int)flow.Page == page, "modal blocks background navigation");
            flow.CloseModal();
            Assert(!flow.HasModal && flow.Navigate(-1), "closing modal releases background navigation");
        }
        Assert(!flow.Navigate(5) && flow.Page == TerminalPage.Home, "unknown pages do not corrupt navigation");
        flow.Navigate(1); flow.OpenModal(); flow.Close();
        Assert(!flow.IsOpen && !flow.HasModal && flow.Page == TerminalPage.Home, "FECHAR clears page and modal state");
        flow.Open();
        Assert(flow.IsOpen && !flow.HasModal && flow.Page == TerminalPage.Home, "reopening cannot restore a stale password modal");

        var homePage = new TerminalBounds(0, 0, TerminalLayout.Home.Width, TerminalLayout.Home.Height - 110);
        Assert(homePage.Contains(new TerminalBounds(20, 0, 420, 450)), "vertical home card remains between header and footer");
        var fullPage = new TerminalBounds(0, 0, TerminalLayout.Full.Width, TerminalLayout.Full.Height - 110);
        foreach (var column in new[] { TerminalLayout.Map, TerminalLayout.Settings, TerminalLayout.Players })
            Assert(fullPage.Contains(column), "Host column fits within the shared page layout");
        Assert(!TerminalLayout.Map.Overlaps(TerminalLayout.Settings) && !TerminalLayout.Settings.Overlaps(TerminalLayout.Players), "Host columns do not overlap");
        var map = new TerminalBounds(0, 0, TerminalLayout.Map.Width, TerminalLayout.Map.Height);
        foreach (var item in new[] { TerminalLayout.MapImage, TerminalLayout.MapArrows, TerminalLayout.MapName })
            Assert(map.Contains(item), "map controls fit in the map column");
        Assert(TerminalLayout.MapArrows.Y >= TerminalLayout.MapImage.Y + TerminalLayout.MapImage.Height, "map arrows appear below its thumbnail");
        Assert(TerminalLayout.MapName.Y >= TerminalLayout.MapArrows.Y + TerminalLayout.MapArrows.Height, "map name appears below the arrows");
        Assert(TerminalLayout.MapName.Y + TerminalLayout.MapName.Height <= 334, "HOST/START remains below map information");
        Assert(TerminalLayout.Readiness.Contains(TerminalLayout.ReadyButton) && TerminalLayout.Readiness.Contains(TerminalLayout.ReadyMenuButton), "native READY and MENU buttons fit the synchronization card");
        Assert(!TerminalLayout.ReadyButton.Overlaps(TerminalLayout.ReadyMenuButton), "synchronization button hit areas do not overlap");
        Assert(TerminalLayout.ReadyMenuButton.X > TerminalLayout.ReadyButton.X && TerminalLayout.ReadyMenuButton.Y == TerminalLayout.ReadyButton.Y,
            "MENU is on the right side of READY in the same row");
        var resolutions = new[] { (1024, 768), (1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160), (2560, 1080), (1280, 1024) };
        foreach (var resolution in resolutions)
        {
            var scale = Math.Min(resolution.Item1 / 1280d, resolution.Item2 / 720d);
            var width = resolution.Item1 / scale;
            var height = resolution.Item2 / scale;
            Assert(width >= TerminalLayout.Full.Width && height >= TerminalLayout.Full.Height, "expanded Canvas fits Host/Join/Options at " + resolution);
            Assert(width >= TerminalLayout.Home.Width && height >= TerminalLayout.Home.Height, "expanded Canvas fits vertical home at " + resolution);
        }
        foreach (var value in new[] { "#CC2F3D", "#00abcd", "#FFFFFF", "#000000" }) Assert(TerminalInputRules.IsRgb(value), "full RGB color is accepted");
        foreach (var value in new[] { null, "", "#ABC", "CC2F3D", "#ZZ0000", "#CC2F3D00", " #CC2F3D" }) Assert(!TerminalInputRules.IsRgb(value), "malformed RGB edit cannot overwrite saved color");
        Assert(TerminalInputRules.IsRelayCode("ABC123"), "Relay code is accepted");
        Assert(TerminalInputRules.TryRoomCode("  aBc123  ", out var relayRoom, out var normalizedRoom) && relayRoom && normalizedRoom == "ABC123",
            "shared room-code entry detects and normalizes Relay independently of Host selection");
        const string eosRoom = "aB123456-7890-1234-5678-abcdef123456";
        Assert(TerminalInputRules.TryRoomCode(" " + eosRoom + " ", out relayRoom, out normalizedRoom) && !relayRoom && normalizedRoom == eosRoom,
            "shared room-code entry detects EOS and preserves lobby ID case");
        foreach (var invalidRoom in new[] { "", "abc", "ABC 123", "https://example.com/room", "abcdefghijklmno\n1234", new string('A', 129) })
            Assert(!TerminalInputRules.TryRoomCode(invalidRoom, out _, out _), "shared room-code entry rejects invalid pasted data");
        foreach (var value in new[] { "", "abc", "ABC 123", "ABC-123", "1234567890123" }) Assert(!TerminalInputRules.IsRelayCode(value), "bad Relay input is rejected before connection");
        Assert(TerminalInputRules.IsEndpoint("127.0.0.1", "27015") && TerminalInputRules.IsEndpoint("localhost", "1"), "direct IP / host-name input is accepted");
        foreach (var pair in new[] { ("", "27015"), ("invalid host", "27015"), ("127.0.0.1", "0"), ("127.0.0.1", "65536"), ("127.0.0.1", "abc") })
            Assert(!TerminalInputRules.IsEndpoint(pair.Item1, pair.Item2), "invalid direct connection input is rejected");
        foreach (var speed in new[] { 0.5f, 0.75f, 1f, 1.25f, 1.5f }) Assert(PlayerMovementRuleCodec.Decode(PlayerMovementRuleCodec.Encode(speed)) == speed, "movement factor is preserved");
        foreach (var speed in new[] { float.NaN, float.PositiveInfinity, -1f, 0f, 2f })
        {
            var rejected = false;
            try { PlayerMovementRuleCodec.Decode(BitConverter.GetBytes(speed)); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid host movement factor cannot enter the simulation");
        }
        var shortRuleRejected = false;
        try { PlayerMovementRuleCodec.Decode(new byte[3]); } catch (InvalidDataException) { shortRuleRejected = true; }
        Assert(shortRuleRejected, "truncated movement rule is rejected");
        var rules = SessionRulesCodec.Decode(SessionRulesCodec.Encode(true, 4, 2, 3, false, 33, "SALA TESTE"));
        Assert(rules.FriendlyFire && rules.Difficulty == 4 && rules.CooperativeMode == 2 && rules.PlayerLimit == 3 &&
            !rules.IsPublic && rules.Mission == 33 && rules.RoomName == "SALA TESTE", "client receives actual host settings for all UI fields");
        var validRules = SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "HOST");
        foreach (var index in new[] { 0, 1, 2, 3, 4, 9, 10 })
        {
            var malformed = (byte[])validRules.Clone(); malformed[index] = 255;
            var rejected = false;
            try { SessionRulesCodec.Decode(malformed); } catch (InvalidDataException) { rejected = true; }
            Assert(rejected, "invalid flags, range or length in host UI settings are rejected");
        }
        var wrongScene = (byte[])validRules.Clone(); Array.Copy(BitConverter.GetBytes(-1), 0, wrongScene, 5, 4);
        var wrongSceneRejected = false;
        try { SessionRulesCodec.Decode(wrongScene); } catch (InvalidDataException) { wrongSceneRejected = true; }
        Assert(wrongSceneRejected, "host UI metadata cannot select an invalid mission index");
    }
}
