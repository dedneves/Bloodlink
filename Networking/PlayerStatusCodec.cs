using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum PlayerStatusKind : byte
    {
        // Black hole: NewMovement.ForceAntiHP(99).
        HardDamage = 1,
        // Hideous Mass spear in the player's body: NewMovement.slowMode.
        SpearLatched = 2,
        SpearReleased = 3,
        // Rewards that native code gives to "the player" on the host's machine.
        Parry = 4,
        FullHeal = 5,
        WaveRefresh = 6,
        // An attack reached the 4-S body, which has no health to lose.
        PlatformerHit = 7,
        PlatformerBurned = 8
    }

    internal sealed class PlayerStatusEvent
    {
        internal uint PlayerId;
        internal PlayerStatusKind Kind;
        // The parried enemy was blessed: native code gives no style for it.
        internal bool Blessed;
        // Answered through the arm (Punch.Parry) instead of a weapon.
        internal bool WithFist;
        internal string Text = "";
    }

    // Side effects of the host's combat for one guest. Health itself always
    // travels through the authoritative vitals and is never repeated here.
    internal static class PlayerStatusCodec
    {
        internal const int MaximumTextBytes = 48;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal static byte[] Encode(PlayerStatusEvent value)
        {
            if (value == null || value.PlayerId == 0 || !Enum.IsDefined(typeof(PlayerStatusKind), value.Kind)) throw new ArgumentOutOfRangeException(nameof(value));
            var text = Utf8.GetBytes(value.Text ?? "");
            if (text.Length > MaximumTextBytes) text = Array.Empty<byte>();
            var payload = new byte[7 + text.Length];
            for (int i = 0; i < 4; i++) payload[i] = (byte)(value.PlayerId >> i * 8);
            payload[4] = (byte)value.Kind;
            payload[5] = (byte)((value.Blessed ? 1 : 0) | (value.WithFist ? 2 : 0));
            payload[6] = (byte)text.Length;
            Buffer.BlockCopy(text, 0, payload, 7, text.Length);
            return payload;
        }

        internal static PlayerStatusEvent Decode(byte[] payload)
        {
            if (payload == null || payload.Length < 7 || payload[6] > MaximumTextBytes || payload.Length != 7 + payload[6] || payload[5] > 3 ||
                !Enum.IsDefined(typeof(PlayerStatusKind), (PlayerStatusKind)payload[4])) throw new InvalidDataException("Invalid player status event.");
            uint player = (uint)(payload[0] | payload[1] << 8 | payload[2] << 16 | payload[3] << 24);
            if (player == 0) throw new InvalidDataException("Invalid player status recipient.");
            string text;
            try { text = Utf8.GetString(payload, 7, payload[6]); }
            catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid player status text.", error); }
            return new PlayerStatusEvent { PlayerId = player, Kind = (PlayerStatusKind)payload[4],
                Blessed = (payload[5] & 1) != 0, WithFist = (payload[5] & 2) != 0, Text = text };
        }
    }
}
