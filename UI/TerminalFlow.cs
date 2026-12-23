namespace ULTRAKILL.Bloodlink.UI
{
    internal enum TerminalPage { Home = -1, Host = 0, Join = 1, Options = 2, Replays = 3 }

    internal sealed class TerminalFlow
    {
        internal bool IsOpen { get; private set; }
        internal bool HasModal { get; private set; }
        internal TerminalPage Page { get; private set; } = TerminalPage.Home;
        internal void Open() { IsOpen = true; HasModal = false; Page = TerminalPage.Home; }
        internal void Close() { IsOpen = false; HasModal = false; Page = TerminalPage.Home; }
        internal bool Navigate(int page)
        {
            if (!IsOpen || HasModal || page < -1 || page > 3) return false;
            Page = (TerminalPage)page; return true;
        }
        internal bool OpenModal()
        {
            if (!IsOpen || Page == TerminalPage.Home) return false;
            HasModal = true; return true;
        }
        internal void CloseModal() { HasModal = false; }
    }

    internal readonly struct TerminalBounds
    {
        internal readonly float X, Y, Width, Height;
        internal TerminalBounds(float x, float y, float width, float height) { X = x; Y = y; Width = width; Height = height; }
        internal bool Contains(TerminalBounds other) => other.X >= X && other.Y >= Y &&
            other.X + other.Width <= X + Width && other.Y + other.Height <= Y + Height;
        internal bool Overlaps(TerminalBounds other) => X < other.X + other.Width && X + Width > other.X &&
            Y < other.Y + other.Height && Y + Height > other.Y;
    }

    internal static class TerminalLayout
    {
        internal static readonly TerminalBounds Home = new TerminalBounds(0, 0, 460, 570);
        // LocalTest builds only: beside the home card, which is centred on a 1280 wide canvas.
        internal static readonly TerminalBounds LocalTest = new TerminalBounds(456, 0, 400, 260);
        internal static readonly TerminalBounds Full = new TerminalBounds(0, 0, 1180, 650);
        internal static readonly TerminalBounds Map = new TerminalBounds(20, 58, 280, 470);
        internal static readonly TerminalBounds Settings = new TerminalBounds(316, 58, 520, 470);
        internal static readonly TerminalBounds Players = new TerminalBounds(852, 58, 308, 470);
        internal static readonly TerminalBounds MapImage = new TerminalBounds(18, 58, 244, 138);
        internal static readonly TerminalBounds MapArrows = new TerminalBounds(18, 210, 244, 40);
        internal static readonly TerminalBounds MapName = new TerminalBounds(18, 260, 244, 70);
        internal static readonly TerminalBounds Readiness = new TerminalBounds(0, 0, 740, 420);
        internal static readonly TerminalBounds ReadyButton = new TerminalBounds(24, 312, 336, 48);
        internal static readonly TerminalBounds ReadyMenuButton = new TerminalBounds(380, 312, 336, 48);
    }

    internal static class TerminalInputRules
    {
        internal static bool TryRoomCode(string value, out bool relay, out string code)
        {
            code = value?.Trim() ?? "";
            relay = IsRelayCode(code);
            if (relay) { code = code.ToUpperInvariant(); return true; }
            // Automatically assigned EOS lobby IDs are longer than Relay codes.
            // Preserve their case and reject pasted whitespace/URLs/control data.
            if (code.Length < 16 || code.Length > 128) return false;
            foreach (var character in code)
                if (!(character >= '0' && character <= '9') && !(character >= 'A' && character <= 'Z') &&
                    !(character >= 'a' && character <= 'z') && character != '-' && character != '_') return false;
            return true;
        }
        internal static bool IsRgb(string value)
        {
            if (value == null || value.Length != 7 || value[0] != '#') return false;
            for (var index = 1; index < value.Length; index++)
            {
                var character = value[index];
                if (!(character >= '0' && character <= '9') && !(character >= 'a' && character <= 'f') &&
                    !(character >= 'A' && character <= 'F')) return false;
            }
            return true;
        }
        internal static bool IsRelayCode(string value)
        {
            if (value == null || value.Length < 6 || value.Length > 12) return false;
            foreach (var character in value)
                if (!(character >= '0' && character <= '9') && !(character >= 'A' && character <= 'Z') &&
                    !(character >= 'a' && character <= 'z')) return false;
            return true;
        }
        internal static bool IsEndpoint(string address, string port) =>
            !string.IsNullOrWhiteSpace(address) && System.Uri.CheckHostName(address.Trim()) != System.UriHostNameType.Unknown &&
            int.TryParse(port, out var number) && number >= 1 && number <= 65535;
    }
}
