using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum MinigameEventKind : byte
    {
        Challenge = 1, FishFound = 2, CutsceneSkip = 3, Crushers = 4,
        SurfaceClean = 5, LitterClean = 6, CorkPulled = 7, GhostKilled = 8, Tool = 9
    }
    internal enum MinigameTool : byte { None = 0, Washer = 1, Vacuum = 2, Blower = 3, FishingRod = 4 }

    internal struct MinigameEvent
    {
        internal const ushort NoFish = ushort.MaxValue;
        internal MinigameEventKind Kind;
        // Challenge: 1 done, 2 failed, 4 failed for good. Tool: nozzle.
        internal byte Flags;
        internal MinigameTool Tool;
        // Fish, surface or room number, in the order the level authors them.
        internal ushort Index;
        internal uint Player;
        internal Vector3 Point;
        internal string Scene, Path;
        internal byte Component;
    }

    // Everything the secret levels and the challenges keep to themselves: 5-S
    // fishing, 7-S cleaning, the shared challenge, a skipped cutscene.
    internal static class MinigameCodec
    {
        private static bool IsObject(MinigameEventKind kind) => kind == MinigameEventKind.CutsceneSkip || kind == MinigameEventKind.Crushers ||
            kind == MinigameEventKind.CorkPulled || kind == MinigameEventKind.GhostKilled;

        internal static byte[] Encode(MinigameEvent value)
        {
            Validate(value);
            using (var stream = new MemoryStream(32)) using (var writer = new BinaryWriter(stream, new UTF8Encoding(false, true)))
            {
                writer.Write((byte)value.Kind); writer.Write(value.Player);
                if (value.Kind == MinigameEventKind.Challenge) writer.Write(value.Flags);
                else if (IsObject(value.Kind)) { writer.Write(value.Scene); writer.Write(value.Path); writer.Write(value.Component); }
                else
                {
                    writer.Write(value.Index);
                    if (value.Kind == MinigameEventKind.Tool)
                    { writer.Write((byte)value.Tool); writer.Write(value.Flags); writer.Write(value.Point.x); writer.Write(value.Point.y); writer.Write(value.Point.z); }
                }
                if (stream.Length > 4096) throw new InvalidDataException("Minigame identity too long.");
                return stream.ToArray();
            }
        }

        internal static MinigameEvent Decode(byte[] payload)
        {
            try { return Read(payload); }
            catch (Exception error) when (error is EndOfStreamException || error is ArgumentException) { throw new InvalidDataException("Truncated minigame event.", error); }
        }
        private static MinigameEvent Read(byte[] payload)
        {
            if (payload == null || payload.Length < 6 || payload.Length > 4096) throw new InvalidDataException("Minigame event size.");
            using (var stream = new MemoryStream(payload, false)) using (var reader = new BinaryReader(stream, new UTF8Encoding(false, true)))
            {
                var value = new MinigameEvent { Kind = (MinigameEventKind)reader.ReadByte(), Player = reader.ReadUInt32() };
                if (value.Kind == MinigameEventKind.Challenge) value.Flags = reader.ReadByte();
                else if (IsObject(value.Kind)) { value.Scene = reader.ReadString(); value.Path = reader.ReadString(); value.Component = reader.ReadByte(); }
                else
                {
                    value.Index = reader.ReadUInt16();
                    if (value.Kind == MinigameEventKind.Tool)
                    {
                        value.Tool = (MinigameTool)reader.ReadByte(); value.Flags = reader.ReadByte();
                        value.Point = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    }
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing minigame data.");
                Validate(value); return value;
            }
        }

        private static void Validate(MinigameEvent value)
        {
            bool valid = Enum.IsDefined(typeof(MinigameEventKind), value.Kind);
            if (IsObject(value.Kind)) valid &= !string.IsNullOrWhiteSpace(value.Scene) && value.Scene.Length <= 128 && !string.IsNullOrWhiteSpace(value.Path) && value.Path.Length <= 3072;
            else if (value.Kind == MinigameEventKind.Challenge) valid &= value.Flags <= 7;
            else if (value.Kind == MinigameEventKind.Tool)
                valid &= Enum.IsDefined(typeof(MinigameTool), value.Tool) && value.Flags <= 2 && IsFinite(value.Point.x) && IsFinite(value.Point.y) && IsFinite(value.Point.z);
            if (!valid) throw new InvalidDataException("Invalid minigame event.");
        }
        private static bool IsFinite(float value) => !float.IsNaN(value) && Math.Abs(value) <= 100000f;
    }
}
