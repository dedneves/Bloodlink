using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum PropForceAction : byte { Add = 1, AtPoint = 2, Velocity = 3 }
    internal sealed class PropForceRequest
    {
        internal uint Sequence;
        internal string Scene, Path;
        internal byte Index;
        internal PropForceAction Action;
        internal ForceMode Mode;
        internal Vector3 Value, Point;
    }
    internal static class PropForceCodec
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static bool ValidVector(Vector3 v, float limit) =>
            !float.IsNaN(v.sqrMagnitude) && !float.IsInfinity(v.sqrMagnitude) && v.sqrMagnitude <= limit * limit;
        private static void Validate(PropForceRequest q)
        {
            if (q == null || q.Sequence == 0 || string.IsNullOrWhiteSpace(q.Scene) || string.IsNullOrEmpty(q.Path) ||
                q.Action < PropForceAction.Add || q.Action > PropForceAction.Velocity ||
                !Enum.IsDefined(typeof(ForceMode), q.Mode) || !ValidVector(q.Value, 100000f) || !ValidVector(q.Point, 100000f) ||
                q.Action == PropForceAction.Velocity && q.Mode != ForceMode.VelocityChange)
                throw new InvalidDataException("Invalid prop force request.");
            foreach (char c in q.Scene) if (char.IsControl(c)) throw new InvalidDataException("Invalid prop scene.");
            foreach (char c in q.Path) if (char.IsControl(c)) throw new InvalidDataException("Invalid prop path.");
        }
        internal static byte[] Encode(PropForceRequest q)
        {
            Validate(q);
            using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
            {
                w.Write(q.Sequence); String(w, q.Scene, 96); String(w, q.Path, 3072);
                w.Write(q.Index); w.Write((byte)q.Action); w.Write((int)q.Mode);
                Vector(w, q.Value); Vector(w, q.Point);
                return stream.ToArray();
            }
        }
        internal static PropForceRequest Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 40 || bytes.Length > 4096) throw new InvalidDataException("Invalid prop force size.");
            using (var stream = new MemoryStream(bytes, false)) using (var r = new BinaryReader(stream))
            {
                var q = new PropForceRequest
                {
                    Sequence = r.ReadUInt32(),
                    Scene = String(r, 96),
                    Path = String(r, 3072),
                    Index = r.ReadByte(),
                    Action = (PropForceAction)r.ReadByte(),
                    Mode = (ForceMode)r.ReadInt32(),
                    Value = Vector(r),
                    Point = Vector(r)
                };
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing prop force data.");
                Validate(q); return q;
            }
        }
        private static void String(BinaryWriter w, string value, int max)
        { var bytes = Utf8.GetBytes(value); if (bytes.Length < 1 || bytes.Length > max) throw new InvalidDataException("Prop identity limit."); w.Write((ushort)bytes.Length); w.Write(bytes); }
        private static string String(BinaryReader r, int max)
        { int size = r.ReadUInt16(); if (size < 1 || size > max || size > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException("Prop identity size."); return Utf8.GetString(r.ReadBytes(size)); }
        private static void Vector(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static Vector3 Vector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }
}
