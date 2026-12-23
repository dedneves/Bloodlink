using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using ULTRAKILL.Bloodlink.UI;

internal static partial class Program
{
    private static readonly string[] TerminalSources = { "BloodlinkNativeTerminal.cs", "BloodlinkTerminalProfiles.cs", "BloodlinkVoiceOptions.cs", "BloodlinkReplayLibrary.cs", "BloodlinkNativeReadiness.cs" };
    private static readonly Regex LabelCall = new Regex(@"Terminal(Label|Button|Card|Setting|Choice|FieldRow|ColorRow|Input|ModalError)\(|SetTerminalButtonText\(|SetCaption\(|OpenTerminalModal\(|status = |new\[\] \{ """);
    private static readonly Regex Literal = new Regex("\"((?:[^\"\\\\]|\\\\.)*)\"");
    // Names, weapons and words both languages write the same way.
    private static readonly HashSet<string> SameInBoth = new HashSet<string> { "BLOODLINK  //  SMILEOS 2.0", "REPLAYS", "SANDBOX", "CYBER GRIND", "NORMAL",
        "REVOLVER", "SHOTGUN", "NAILGUN", "RAILCANNON", "ROCKET", "PING: ", "PORTUGUÊS", "PLAYER ", "MENU" };
    // HOST is the button HOSPEDAR and the role HOST. These are handed over once, untranslated.
    private static readonly HashSet<string> ShownOnce = new HashSet<string> { "HOST LOCAL", "ESPERANDO O HOST" };

    // The texts the terminal hands to its labels, buttons and rows.
    private static string[] TerminalLabels()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "UI", TerminalSources[0]))) root = Path.GetDirectoryName(root);
        return TerminalSources.SelectMany(name => File.ReadAllLines(Path.Combine(root, "UI", name)))
            .Where(line => LabelCall.IsMatch(line) && !line.Contains("Logger."))
            .SelectMany(line => Literal.Matches(line).Select(match => match.Groups[1].Value.Replace("\\n", "\n")))
            .Where(text => !text.StartsWith("#") && Regex.IsMatch(text, @"\p{Lu}{3}|\p{L}{3} \p{L}+ \p{L}")).Distinct().ToArray();
    }

    // The terminal mixes English and Portuguese sources: each has to come out right
    // in both languages, and a text already on screen never changes again.
    private static void TerminalLabelChecks()
    {
        var labels = TerminalLabels();
        Assert(labels.Length > 80, "the labels of the terminal are read from its source");
        BloodlinkLocalization.Portuguese = true;
        var brazilian = labels.Select(BloodlinkLocalization.Text).ToArray();
        BloodlinkLocalization.Portuguese = false;
        var english = labels.Select(BloodlinkLocalization.Text).ToArray();
        var wrong = new List<string>();
        for (var i = 0; i < labels.Length; i++)
        {
            if (english[i] != "PORTUGUÊS" && english[i].Any(letter => letter > 127)) wrong.Add("left in Portuguese: " + english[i]);
            if (BloodlinkLocalization.Text(english[i]) != english[i]) wrong.Add("changes when read again: " + english[i]);
            if (brazilian[i] == english[i] && !SameInBoth.Contains(english[i])) wrong.Add("not translated: " + english[i]);
        }
        BloodlinkLocalization.Portuguese = true;
        foreach (var text in brazilian) if (BloodlinkLocalization.Text(text) != text && !ShownOnce.Contains(text)) wrong.Add("changes when read again: " + text + " -> " + BloodlinkLocalization.Text(text));
        BloodlinkLocalization.Portuguese = false;
        if (Environment.GetEnvironmentVariable("SHOW_LABELS") == "1") for (var i = 0; i < labels.Length; i++) Console.WriteLine(english[i].Replace("\n", " ") + "  =>  " + brazilian[i].Replace("\n", " "));
        BloodlinkLocalization.Portuguese = true;
        foreach (var pair in new[] { ("BLOODLINK // CONNECTING", "BLOODLINK // CONECTANDO"), ("BLOODLINK // OFFLINE", "BLOODLINK // DESCONECTADO"),
            ("  //  2 PLAYERS  //  40 MS", "  //  2 JOGADORES  //  40 MS"), ("LOADING RECORDING", "CARREGANDO GRAVAÇÃO"), ("ROOM ", "SALA ") })
            if (BloodlinkLocalization.Text(pair.Item1) != pair.Item2) wrong.Add("status strip: " + pair.Item1 + " -> " + BloodlinkLocalization.Text(pair.Item1));
        BloodlinkLocalization.Portuguese = false;
        Assert(wrong.Count == 0, "terminal labels:\n  " + string.Join("\n  ", wrong));
    }
}
