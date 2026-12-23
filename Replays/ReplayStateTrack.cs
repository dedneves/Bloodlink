using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ULTRAKILL.Bloodlink.Replays
{
    // One value that changes now and then (a boss bar, the arm in use, a screen
    // message). It travels as an event named "~key" whenever it changes, and
    // playback asks what it was at any moment, so a seek needs no history.
    internal sealed class ReplayStateTrack
    {
        internal readonly float[] Times; internal readonly string[] Values;
        internal ReplayStateTrack(float[] times, string[] values) { Times = times; Values = values; }
        // The last change at or before this moment; -1 before the first one.
        internal int IndexAt(float time)
        {
            int low = 0, high = Times.Length;
            while (low < high) { int middle = (low + high) >> 1; if (Times[middle] <= time) low = middle + 1; else high = middle; }
            return low - 1;
        }
        internal string At(float time, out float since)
        {
            int index = IndexAt(time);
            since = index < 0 ? 0f : time - Times[index];
            return index < 0 ? null : Values[index];
        }
    }

    internal sealed class ReplayStateTracks
    {
        internal const char Mark = '~';
        internal static bool IsState(string kind) => !string.IsNullOrEmpty(kind) && kind[0] == Mark;
        private readonly Dictionary<string, List<KeyValuePair<float, string>>> pending = new Dictionary<string, List<KeyValuePair<float, string>>>(StringComparer.Ordinal);
        private readonly Dictionary<string, ReplayStateTrack> tracks = new Dictionary<string, ReplayStateTrack>(StringComparer.Ordinal);
        internal void Add(string kind, float time, string value)
        {
            string key = kind.Substring(1);
            if (!pending.TryGetValue(key, out var list)) pending[key] = list = new List<KeyValuePair<float, string>>();
            list.Add(new KeyValuePair<float, string>(time, value ?? ""));
        }
        internal void Complete()
        {
            foreach (var pair in pending)
            {
                var ordered = pair.Value.OrderBy(item => item.Key).ToArray();
                tracks[pair.Key] = new ReplayStateTrack(ordered.Select(item => item.Key).ToArray(), ordered.Select(item => item.Value).ToArray());
            }
            pending.Clear();
        }
        internal ReplayStateTrack Find(string key) => key != null && tracks.TryGetValue(key, out var track) ? track : null;
        internal string At(string key, float time, out float since) { since = 0f; return Find(key)?.At(time, out since); }
        internal int Count => tracks.Count;
        internal IEnumerable<KeyValuePair<string, ReplayStateTrack>> Under(string prefix)
        { foreach (var pair in tracks) if (pair.Key.StartsWith(prefix, StringComparison.Ordinal)) yield return pair; }
    }

    // Fields of a state value. Text from the game keeps everything but the two
    // separators themselves.
    internal static class ReplayStateText
    {
        internal const char Field = '\u001f', Record = '\u001e';
        internal const int MaxText = 4096;
        internal static string Clean(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text.Length > MaxText) text = text.Substring(0, MaxText);
            return text.IndexOf(Field) < 0 && text.IndexOf(Record) < 0 ? text : text.Replace(Field, ' ').Replace(Record, ' ');
        }
        internal static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);
        internal static float Number(string text, float fallback = 0f) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && !float.IsNaN(value) && !float.IsInfinity(value) ? value : fallback;
        internal static string Color(float r, float g, float b, float a) => Byte(r) + Byte(g) + Byte(b) + Byte(a);
        private static string Byte(float value) => ((int)Math.Round(Math.Max(0f, Math.Min(1f, value)) * 255f)).ToString("x2", CultureInfo.InvariantCulture);
        internal static bool Color(string text, out float r, out float g, out float b, out float a)
        {
            r = g = b = a = 0f;
            if (text == null || text.Length != 8 || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) return false;
            r = (value >> 24) / 255f; g = ((value >> 16) & 255) / 255f; b = ((value >> 8) & 255) / 255f; a = (value & 255) / 255f;
            return true;
        }
    }

    // NewMovement.GetHurt: the screen turns red and clears again in under a second.
    internal sealed class ReplayHurtTrack
    {
        private readonly List<float> times = new List<float>(), strengths = new List<float>();
        private int health = -1;
        internal void Observe(float time, int value, bool dead)
        {
            if (health > 0 && value < health && !dead) { times.Add(time); strengths.Add(.8f); }
            health = dead ? -1 : value;
        }
        internal int Count => times.Count;
        internal float At(float time)
        {
            int low = 0, high = times.Count;
            while (low < high) { int middle = (low + high) >> 1; if (times[middle] <= time) low = middle + 1; else high = middle; }
            return low == 0 ? 0f : Math.Max(0f, strengths[low - 1] - (time - times[low - 1]));
        }
    }

    // Subtitle: a line holds 2 s and a tenth per character, and does not leave
    // before the line above it.
    // How one part of the weapon in hand is drawn at a moment: glow, heat, the
    // little screens, the player's own colours, a material that was swapped.
    // The game sets these on the renderer, never on the model.
    internal struct ReplayLook : IEquatable<ReplayLook>
    {
        internal const int Intensity = 1, Emissive = 2, Tint = 4, Heat = 8, Custom1 = 16, Custom2 = 32, Custom3 = 64;
        internal const float IntensitySteps = 32f;
        internal int Set, Slot;
        internal int IntensityValue; internal uint EmissiveValue, TintValue, HeatValue, Custom1Value, Custom2Value, Custom3Value;
        internal string Texture, EmissiveTexture, Material;
        internal static ReplayLook Empty => new ReplayLook { Slot = -1 };
        internal bool IsEmpty => Set == 0 && Texture == null && EmissiveTexture == null && Material == null;

        // Colour in full, opacity in 32 steps: only that one moves all the time.
        internal static uint Pack(float r, float g, float b, float a) =>
            (uint)Level(r) << 24 | (uint)Level(g) << 16 | (uint)Level(b) << 8 | (uint)(Math.Round(Unit(a) * 31f) * 255.0 / 31.0);
        private static byte Level(float value) => (byte)Math.Round(Unit(value) * 255f);
        private static float Unit(float value) => value > 0f ? Math.Min(1f, value) : 0f;
        internal static float Channel(uint color, int index) => ((color >> (24 - index * 8)) & 255u) / 255f;
        internal static int Step(float intensity) => float.IsNaN(intensity) ? 0 : (int)Math.Round(Math.Max(-1000f, Math.Min(1000f, intensity)) * IntensitySteps);

        public bool Equals(ReplayLook other) => Set == other.Set && Slot == other.Slot && IntensityValue == other.IntensityValue && EmissiveValue == other.EmissiveValue && TintValue == other.TintValue &&
            HeatValue == other.HeatValue && Custom1Value == other.Custom1Value && Custom2Value == other.Custom2Value && Custom3Value == other.Custom3Value &&
            string.Equals(Texture, other.Texture, StringComparison.Ordinal) && string.Equals(EmissiveTexture, other.EmissiveTexture, StringComparison.Ordinal) && string.Equals(Material, other.Material, StringComparison.Ordinal);
        public override bool Equals(object other) => other is ReplayLook look && Equals(look);
        public override int GetHashCode() => Set * 397 ^ IntensityValue ^ (int)TintValue;

        internal string Write()
        {
            if (IsEmpty) return "";
            var text = new System.Text.StringBuilder(48);
            int set = Set;
            void Add(char key, string value) { if (text.Length != 0) text.Append(ReplayStateText.Field); text.Append(key).Append(value); }
            void Color(int bit, char key, uint value) { if ((set & bit) != 0) Add(key, value.ToString("x8", System.Globalization.CultureInfo.InvariantCulture)); }
            if (Slot >= 0) Add('s', Slot.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if ((Set & Intensity) != 0) Add('i', IntensityValue.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Color(Emissive, 'e', EmissiveValue); Color(Tint, 'c', TintValue); Color(Heat, 'h', HeatValue);
            Color(Custom1, '1', Custom1Value); Color(Custom2, '2', Custom2Value); Color(Custom3, '3', Custom3Value);
            if (Texture != null) Add('t', ReplayStateText.Clean(Texture));
            if (EmissiveTexture != null) Add('x', ReplayStateText.Clean(EmissiveTexture));
            if (Material != null) Add('m', ReplayStateText.Clean(Material));
            return text.ToString();
        }
        internal static ReplayLook Read(string value)
        {
            var look = Empty;
            if (string.IsNullOrEmpty(value)) return look;
            foreach (var part in value.Split(ReplayStateText.Field))
            {
                if (part.Length < 2) continue;
                string rest = part.Substring(1); uint color; int number;
                bool colored = uint.TryParse(rest, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out color);
                bool counted = int.TryParse(rest, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out number);
                switch (part[0])
                {
                    case 's': if (counted && number >= 0 && number < 32) look.Slot = number; break;
                    case 'i': if (counted) { look.Set |= Intensity; look.IntensityValue = number; } break;
                    case 'e': if (colored) { look.Set |= Emissive; look.EmissiveValue = color; } break;
                    case 'c': if (colored) { look.Set |= Tint; look.TintValue = color; } break;
                    case 'h': if (colored) { look.Set |= Heat; look.HeatValue = color; } break;
                    case '1': if (colored) { look.Set |= Custom1; look.Custom1Value = color; } break;
                    case '2': if (colored) { look.Set |= Custom2; look.Custom2Value = color; } break;
                    case '3': if (colored) { look.Set |= Custom3; look.Custom3Value = color; } break;
                    case 't': look.Texture = rest; break;
                    case 'x': look.EmissiveTexture = rest; break;
                    case 'm': look.Material = rest; break;
                }
            }
            return look;
        }
        // "Metal (Instance)" is the same material as "Metal".
        internal static string BaseName(string name) => name != null && name.EndsWith(" (Instance)", StringComparison.Ordinal) ? name.Substring(0, name.Length - 11) : name;
    }

    internal static class ReplayRope
    {
        internal const float WarpSeconds = 1f / 6.5f;
        // How far a point of the whiplash's rope stands off the straight line.
        internal static float Offset(int point, float sinceThrown) =>
            point < 1 || !(sinceThrown >= 0f) || sinceThrown >= WarpSeconds ? 0f : (point % 2 == 0 ? -3f : 3f) / point * (1f - sinceThrown / WarpSeconds);
    }

    internal static class ReplayParryFlash
    {
        // The end is written too; the limit only covers a level that was left meanwhile.
        internal const float Longest = 1.5f;
        internal static bool Shows(string value, float since) => value == "1" && since >= 0f && since < Longest;
    }

    internal static class ReplaySubtitles
    {
        internal const float FadeSeconds = .25f;
        internal static float Hold(string caption)
        {
            int length = 0; bool tag = false;
            foreach (char letter in caption ?? "") { if (letter == '<') tag = true; else if (letter == '>' && tag) tag = false; else if (!tag) length++; }
            return 2f + length * .1f;
        }
        internal static float[] Ends(float[] times, string[] captions)
        {
            var ends = new float[times.Length];
            for (int i = 0; i < times.Length; i++)
            {
                float end = times[i] + Hold(captions[i]);
                ends[i] = i > 0 && ends[i - 1] > times[i] ? Math.Max(end, ends[i - 1]) : end;
            }
            return ends;
        }
        internal static float Alpha(float time, float start, float end) =>
            time < start ? 0f : time <= end ? Math.Min(1f, (time - start) / .1f) : Math.Max(0f, 1f - (time - end) / FadeSeconds);
    }

    // Which moments of a first-person rig are written: a part at rest costs
    // nothing, and the moment before it starts to move is written with it, so
    // playback never glides through the pause.
    internal static class ReplayRigTiming
    {
        internal const float SamplesPerSecond = 30f, HoldSeconds = .1f;
        internal static bool NeedsRest(float lastWritten, float previousTick) => previousTick - lastWritten > .001f;
        internal static bool Holds(float from, float to) => to - from > HoldSeconds;
    }
}
