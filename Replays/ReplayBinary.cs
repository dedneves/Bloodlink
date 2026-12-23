using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Engine-free primitives of the binary replay format (10+). Strings are
    // interned per keyframe interval: the first use writes the UTF-8 bytes,
    // later uses write a small index. A keyframe resets both tables, so every
    // keyframe can be decoded without the frames before it.
    internal static class ReplayBinary
    {
        internal const int MaxCount = 1 << 20;
        internal const int MaxStringBytes = 64 * 1024;
        internal const int MaxStrings = 1 << 20;

        internal static void WriteVarUInt(BinaryWriter writer, uint value)
        {
            while (value >= 0x80) { writer.Write((byte)(value | 0x80)); value >>= 7; }
            writer.Write((byte)value);
        }

        internal static uint ReadVarUInt(BinaryReader reader)
        {
            uint value = 0;
            for (int shift = 0; shift < 35; shift += 7)
            {
                byte part = reader.ReadByte();
                if (shift == 28 && (part & 0xF0) != 0) throw new InvalidDataException("Replay integer overflows 32 bits.");
                value |= (uint)(part & 0x7F) << shift;
                if ((part & 0x80) == 0) return value;
            }
            throw new InvalidDataException("Replay integer is too long.");
        }

        internal static void WriteVarInt(BinaryWriter writer, int value) => WriteVarUInt(writer, (uint)((value << 1) ^ (value >> 31)));
        internal static int ReadVarInt(BinaryReader reader) { uint raw = ReadVarUInt(reader); return (int)(raw >> 1) ^ -(int)(raw & 1); }

        internal static int ReadCount(BinaryReader reader, int maximum = MaxCount)
        {
            uint count = ReadVarUInt(reader);
            if (count > (uint)maximum) throw new InvalidDataException("Replay collection exceeds its size limit.");
            return (int)count;
        }

        // Bit-packed flags; replay objects normally have zero or one renderer.
        internal static void WriteBools(BinaryWriter writer, bool[] values)
        {
            if (values == null) { WriteVarUInt(writer, 0); return; }
            WriteVarUInt(writer, (uint)values.Length + 1);
            for (int start = 0; start < values.Length; start += 8)
            {
                int bits = 0;
                for (int i = 0; i < 8 && start + i < values.Length; i++) if (values[start + i]) bits |= 1 << i;
                writer.Write((byte)bits);
            }
        }

        internal static bool[] ReadBools(BinaryReader reader)
        {
            uint encoded = ReadVarUInt(reader);
            if (encoded == 0) return null;
            if (encoded - 1 > MaxCount) throw new InvalidDataException("Replay flag array exceeds its size limit.");
            var values = encoded == 1 ? Array.Empty<bool>() : new bool[encoded - 1];
            for (int start = 0; start < values.Length; start += 8)
            {
                int bits = reader.ReadByte();
                for (int i = 0; i < 8 && start + i < values.Length; i++) values[start + i] = (bits & (1 << i)) != 0;
            }
            return values;
        }
    }

    internal sealed class ReplayStringWriter
    {
        private readonly Dictionary<string, int> ids = new Dictionary<string, int>(StringComparer.Ordinal);
        private byte[] buffer = new byte[256];
        internal int Count => ids.Count;
        internal void Reset() => ids.Clear();

        internal void Write(BinaryWriter writer, string value)
        {
            if (value == null) { ReplayBinary.WriteVarUInt(writer, 0); return; }
            if (ids.TryGetValue(value, out var id)) { ReplayBinary.WriteVarUInt(writer, (uint)id + 2); return; }
            int size = Encoding.UTF8.GetMaxByteCount(value.Length);
            if (size > buffer.Length) buffer = new byte[Math.Max(size, buffer.Length * 2)];
            int bytes = Encoding.UTF8.GetBytes(value, 0, value.Length, buffer, 0);
            if (bytes > ReplayBinary.MaxStringBytes) throw new InvalidDataException("Replay string exceeds its size limit.");
            if (ids.Count >= ReplayBinary.MaxStrings) throw new InvalidDataException("Replay string table exceeds its size limit.");
            ReplayBinary.WriteVarUInt(writer, 1);
            ReplayBinary.WriteVarUInt(writer, (uint)bytes);
            writer.Write(buffer, 0, bytes);
            ids.Add(value, ids.Count);
        }
    }

    internal sealed class ReplayStringReader
    {
        private static readonly UTF8Encoding Strict = new UTF8Encoding(false, true);
        private readonly List<string> table = new List<string>();
        private byte[] buffer = new byte[256];
        internal int Count => table.Count;
        internal void Reset() => table.Clear();

        internal string Read(BinaryReader reader)
        {
            uint code = ReplayBinary.ReadVarUInt(reader);
            if (code == 0) return null;
            if (code >= 2)
            {
                long index = (long)code - 2;
                if (index >= table.Count) throw new InvalidDataException("Replay string reference is outside the current table.");
                return table[(int)index];
            }
            int size = ReplayBinary.ReadCount(reader, ReplayBinary.MaxStringBytes);
            if (table.Count >= ReplayBinary.MaxStrings) throw new InvalidDataException("Replay string table exceeds its size limit.");
            if (size > buffer.Length) buffer = new byte[Math.Max(size, buffer.Length * 2)];
            if (reader.Read(buffer, 0, size) != size) throw new EndOfStreamException();
            var value = Strict.GetString(buffer, 0, size);
            table.Add(value);
            return value;
        }
    }
}
