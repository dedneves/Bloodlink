namespace ULTRAKILL.Bloodlink.UI
{
    // CreditsMuseum2: 176x128 monitor, with a 168x94 content window.
    // Bounds are normalized against this content area at runtime.
    internal static class MuseumChessLayout
    {
        internal const float Width = 168, Height = 94;
        internal static readonly TerminalBounds Player = new TerminalBounds(6, 4, 156, 20);
        internal static readonly TerminalBounds Bot = new TerminalBounds(6, 28, 118, 20);
        internal static readonly TerminalBounds Settings = new TerminalBounds(128, 28, 34, 20);
        internal static readonly TerminalBounds Promotion = new TerminalBounds(6, 52, 156, 18);
        internal static readonly TerminalBounds Status = new TerminalBounds(6, 74, 156, 16);
    }
}
