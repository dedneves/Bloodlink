using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ULTRAKILL.Bloodlink.Replays
{
    // Owns file boundaries and indexing. No scene, network or Unity operations.
    internal sealed class ReplayFileReader : IDisposable
    {
        internal const int MaxFrameBytes = 64 * 1024 * 1024;
        private readonly BinaryReader reader;
        private readonly List<long> offsets = new List<long>();
        internal List<float> Times { get; } = new List<float>();
        internal List<bool> Keyframes { get; } = new List<bool>();

        internal ReplayFileReader(string path, int format)
        {
            reader = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
            try
            {
                while (reader.BaseStream.Position < reader.BaseStream.Length)
                {
                    long offset = reader.BaseStream.Position;
                    float time = reader.ReadSingle();
                    bool full = format < 6 || reader.ReadBoolean();
                    int size = reader.ReadInt32();
                    if (float.IsNaN(time) || float.IsInfinity(time) || time < 0 ||
                        (Times.Count > 0 && time <= Times[Times.Count - 1]))
                        throw new InvalidDataException("Replay timestamps must be finite and strictly increasing.");
                    if (size < 1 || size > MaxFrameBytes || size > reader.BaseStream.Length - reader.BaseStream.Position)
                        throw new InvalidDataException("Replay frame is truncated or exceeds its size limit.");
                    if (offsets.Count >= 2000000) throw new InvalidDataException("Replay has too many samples.");
                    offsets.Add(offset); Times.Add(time); Keyframes.Add(full);
                    reader.BaseStream.Seek(size, SeekOrigin.Current);
                }
                if (Times.Count < 2) throw new InvalidDataException("Replay needs at least two complete samples.");
                if (!Keyframes[0]) throw new InvalidDataException("Replay starts without a complete keyframe.");
            }
            catch (EndOfStreamException error)
            { reader.Dispose(); throw new InvalidDataException("Replay frame header is truncated.", error); }
            catch { reader.Dispose(); throw; }
        }

        internal int FindInterval(float time)
        {
            if (float.IsNaN(time) || float.IsInfinity(time)) throw new ArgumentOutOfRangeException(nameof(time));
            int index = Times.BinarySearch(time);
            if (index < 0) index = ~index - 1;
            return Math.Max(0, Math.Min(index, Times.Count - 2));
        }

        internal string ReadJson(int index, int format) { var payload = ReadPayloadSegment(index, format); return Encoding.UTF8.GetString(payload.Array, payload.Offset, payload.Count); }

        // Decompressed payload of one sample: UTF-8 JSON (formats 2-9) or the
        // binary layout of format 10+.
        internal byte[] ReadPayload(int index, int format) => ReadPayloadSegment(index, format).ToArray();

        // Valid only until the next read from this reader (reused buffer).
        internal ArraySegment<byte> ReadPayloadSegment(int index, int format)
        {
            if (index < 0 || index >= offsets.Count) throw new ArgumentOutOfRangeException(nameof(index));
            reader.BaseStream.Position = offsets[index];
            reader.ReadSingle(); if (format >= 6) reader.ReadBoolean();
            int size = reader.ReadInt32();
            if (compressedBuffer.Length < size) compressedBuffer = new byte[Math.Max(size, compressedBuffer.Length * 2)];
            int read = 0;
            while (read < size) { int count = reader.Read(compressedBuffer, read, size - read); if (count <= 0) break; read += count; }
            if (read != size) throw new InvalidDataException("Replay changed while reading a sample.");
            using (var input = new MemoryStream(compressedBuffer, 0, size, false))
            using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            {
                output.SetLength(0);
                int count;
                while ((count = gzip.Read(inflateBuffer, 0, inflateBuffer.Length)) > 0)
                {
                    if (output.Length + count > MaxFrameBytes) throw new InvalidDataException("Decompressed replay sample is too large.");
                    output.Write(inflateBuffer, 0, count);
                }
                return new ArraySegment<byte>(output.GetBuffer(), 0, (int)output.Length);
            }
        }
        private byte[] compressedBuffer = new byte[64 * 1024];
        private readonly byte[] inflateBuffer = new byte[64 * 1024];
        private readonly MemoryStream output = new MemoryStream();
        public void Dispose() => reader.Dispose();
    }
}
