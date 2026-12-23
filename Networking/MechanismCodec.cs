using System;
using System.IO;
using System.Text;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum MechanismKind : byte { Activator = 1, Platform = 2, SecretCode = 3, Bookshelf = 4, Elevator = 5, CampaignSwitch = 6, CampaignGate = 7 }
    internal enum MechanismAction : byte { Snapshot = 0, Activate = 1, Deactivate = 2, Input = 3, Reset = 4, Spin = 5, PlatformStart = 6, PlatformStop = 7, PlatformSkip = 8, PlatformTeleport = 9, PlatformMove = 10, ElevatorMove = 11, ElevatorTeleport = 12 }
    internal sealed class MechanismState
    {
        internal MechanismKind Kind;
        internal MechanismAction Action;
        internal string Scene, Path;
        internal byte Index, Flags;
        internal uint Revision;
        internal int Point, BeforePoint, Argument;
        internal Vector3 Position, Original, From, Target;
        internal Quaternion Rotation = Quaternion.identity, TargetRotation = Quaternion.identity;
        internal float Speed, AudioPitch, Progress;
        internal bool Initial;
        // All members are values or immutable identity strings. Preserve an
        // independent published baseline when polling reuses a scratch object.
        internal MechanismState Clone() => (MechanismState)MemberwiseClone();
    }
    internal sealed class MechanismRequest
    {
        internal MechanismKind Kind;
        internal MechanismAction Action;
        internal string Scene, Path;
        internal byte Index;
        internal uint Sequence;
        internal int Argument;
    }
    internal static class MechanismCodec
    {
        internal const int MaximumBytes = 4096;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static byte[] Encode(MechanismState s)
        {
            ValidateState(s);
            using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
            {
                Identity(w, s.Kind, s.Scene, s.Path, s.Index); w.Write(s.Revision); w.Write(s.Initial); w.Write((byte)s.Action); w.Write(s.Flags);
                switch (s.Kind)
                {
                    case MechanismKind.Activator:
                    case MechanismKind.CampaignSwitch: break;
                    case MechanismKind.CampaignGate: w.Write(s.Point); break;
                    case MechanismKind.Elevator: Vector(w, s.Position); Rotation(w, s.Rotation); w.Write(s.Point); w.Write(s.Speed); w.Write(s.Progress); w.Write(s.AudioPitch); break;
                    case MechanismKind.SecretCode: w.Write(s.Point); w.Write(s.BeforePoint); w.Write(s.Argument); break;
                    case MechanismKind.Bookshelf: Vector(w, s.Position); Rotation(w, s.Rotation); Rotation(w, s.TargetRotation); break;
                    case MechanismKind.Platform:
                        Vector(w, s.Position); Rotation(w, s.Rotation); Vector(w, s.Original); Vector(w, s.From); Vector(w, s.Target); w.Write(s.Point); w.Write(s.Speed); w.Write(s.AudioPitch); break;
                }
                return stream.ToArray();
            }
        }
        internal static MechanismState DecodeState(byte[] bytes)
        {
            CheckPayload(bytes);
            using (var stream = new MemoryStream(bytes, false)) using (var r = new BinaryReader(stream))
            {
                var s = new MechanismState(); ReadIdentity(r, out s.Kind, out s.Scene, out s.Path, out s.Index);
                s.Revision = r.ReadUInt32(); s.Initial = r.ReadBoolean(); s.Action = (MechanismAction)r.ReadByte(); s.Flags = r.ReadByte();
                if (s.Revision == 0) throw new InvalidDataException("Mechanism revision is zero.");
                switch (s.Kind)
                {
                    case MechanismKind.Elevator:
                        s.Position = Vector(r); s.Rotation = Rotation(r); s.Point = r.ReadInt32(); s.Speed = r.ReadSingle(); s.Progress = r.ReadSingle(); s.AudioPitch = r.ReadSingle();
                        if (s.Flags > 15 || s.Action != MechanismAction.Snapshot || s.Point < 0 || s.Point > 65535 || !Finite(s.Speed) || Math.Abs(s.Speed) > 10000 || !Finite(s.Progress) || Math.Abs(s.Progress) > 10000 || !Finite(s.AudioPitch) || Math.Abs(s.AudioPitch) > 100) throw new InvalidDataException("Invalid elevator state."); break;
                    case MechanismKind.Activator:
                        if (s.Flags > 7 || (s.Action != MechanismAction.Snapshot && s.Action != MechanismAction.Activate && s.Action != MechanismAction.Deactivate)) throw new InvalidDataException("Invalid activator state."); break;
                    case MechanismKind.CampaignSwitch:
                        if (s.Flags > 1 || s.Action != MechanismAction.Snapshot) throw new InvalidDataException("Invalid campaign switch state."); break;
                    case MechanismKind.CampaignGate: s.Point = r.ReadInt32(); break;
                    case MechanismKind.SecretCode:
                        s.Point = r.ReadInt32(); s.BeforePoint = r.ReadInt32(); s.Argument = r.ReadInt32();
                        if (s.Flags > 1 || s.Point < 0 || s.Point > 65535 || s.BeforePoint < 0 || s.BeforePoint > 65535 || s.Argument < 0 || s.Argument > 65535 ||
                            (s.Action != MechanismAction.Snapshot && s.Action != MechanismAction.Input && s.Action != MechanismAction.Reset)) throw new InvalidDataException("Invalid code state."); break;
                    case MechanismKind.Bookshelf:
                        s.Position = Vector(r); s.Rotation = Rotation(r); s.TargetRotation = Rotation(r);
                        if (s.Flags > 31 || s.Action != MechanismAction.Snapshot) throw new InvalidDataException("Invalid bookshelf state."); break;
                    case MechanismKind.Platform:
                        s.Position = Vector(r); s.Rotation = Rotation(r); s.Original = Vector(r); s.From = Vector(r); s.Target = Vector(r); s.Point = r.ReadInt32(); s.Speed = r.ReadSingle(); s.AudioPitch = r.ReadSingle();
                        if (s.Flags > 63 || s.Action != MechanismAction.Snapshot || s.Point < -1 || s.Point > 65535 || !Finite(s.Speed) || Math.Abs(s.Speed) > 10000 || !Finite(s.AudioPitch) || Math.Abs(s.AudioPitch) > 100) throw new InvalidDataException("Invalid platform state."); break;
                }
                ValidateState(s);
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing mechanism data."); return s;
            }
        }
        internal static byte[] Encode(MechanismRequest q)
        {
            ValidateRequest(q);
            using (var stream = new MemoryStream()) using (var w = new BinaryWriter(stream))
            {
                Identity(w, q.Kind, q.Scene, q.Path, q.Index); w.Write(q.Sequence); w.Write((byte)q.Action); w.Write(q.Argument);
                return stream.ToArray();
            }
        }
        internal static MechanismRequest DecodeRequest(byte[] bytes)
        {
            CheckPayload(bytes);
            using (var stream = new MemoryStream(bytes, false)) using (var r = new BinaryReader(stream))
            {
                var q = new MechanismRequest(); ReadIdentity(r, out q.Kind, out q.Scene, out q.Path, out q.Index);
                q.Sequence = r.ReadUInt32(); q.Action = (MechanismAction)r.ReadByte(); q.Argument = r.ReadInt32();
                ValidateRequest(q);
                if (stream.Position != stream.Length) throw new InvalidDataException("Trailing mechanism command data."); return q;
            }
        }
        private static void ValidateRequest(MechanismRequest q)
        {
            if (q == null) throw new ArgumentNullException(nameof(q));
            bool valid = q.Kind == MechanismKind.Activator && (q.Action == MechanismAction.Activate || q.Action == MechanismAction.Deactivate) && q.Argument == 0 ||
                    q.Kind == MechanismKind.SecretCode && (q.Action == MechanismAction.Input && q.Argument > 0 && q.Argument <= 65535 || q.Action == MechanismAction.Reset && q.Argument == 0) ||
                    q.Kind == MechanismKind.Bookshelf && q.Action == MechanismAction.Spin && q.Argument == 0 ||
                    q.Kind == MechanismKind.Elevator && (q.Action == MechanismAction.ElevatorMove || q.Action == MechanismAction.ElevatorTeleport) && q.Argument >= 0 && q.Argument < 65536 ||
                    q.Kind == MechanismKind.Platform && ((q.Action == MechanismAction.PlatformStart || q.Action == MechanismAction.PlatformStop || q.Action == MechanismAction.PlatformSkip) && q.Argument == 0 ||
                        (q.Action == MechanismAction.PlatformTeleport || q.Action == MechanismAction.PlatformMove) && q.Argument >= 0 && q.Argument < 65536);
            if (!valid || q.Sequence == 0) throw new InvalidDataException("Invalid mechanism command.");
        }
        private static void ValidateState(MechanismState s)
        {
            if (s == null || s.Revision == 0) throw new InvalidDataException("Invalid mechanism state revision.");
            switch (s.Kind)
            {
                case MechanismKind.Activator:
                    if (s.Flags > 7 || (s.Action != MechanismAction.Snapshot && s.Action != MechanismAction.Activate && s.Action != MechanismAction.Deactivate)) throw new InvalidDataException("Invalid activator state."); break;
                case MechanismKind.CampaignSwitch:
                    if (s.Flags > 1 || s.Action != MechanismAction.Snapshot) throw new InvalidDataException("Invalid campaign switch state."); break;
                case MechanismKind.CampaignGate:
                    if (s.Flags > 1 || s.Point < 0 || s.Action != MechanismAction.Snapshot) throw new InvalidDataException("Invalid campaign gate mask."); break;
                case MechanismKind.SecretCode:
                    if (s.Flags > 1 || s.Point < 0 || s.Point > 65535 || s.BeforePoint < 0 || s.BeforePoint > 65535 || s.Argument < 0 || s.Argument > 65535 || (s.Action != MechanismAction.Snapshot && s.Action != MechanismAction.Input && s.Action != MechanismAction.Reset)) throw new InvalidDataException("Invalid code state."); break;
                case MechanismKind.Bookshelf:
                    if (s.Flags > 31 || s.Action != MechanismAction.Snapshot) throw new InvalidDataException("Invalid bookshelf state."); break;
                case MechanismKind.Platform:
                    if (s.Flags > 63 || s.Action != MechanismAction.Snapshot || s.Point < -1 || s.Point > 65535 || !Finite(s.Speed) || Math.Abs(s.Speed) > 10000 || !Finite(s.AudioPitch) || Math.Abs(s.AudioPitch) > 100) throw new InvalidDataException("Invalid platform state."); break;
                case MechanismKind.Elevator:
                    if (s.Flags > 15 || s.Action != MechanismAction.Snapshot || s.Point < 0 || s.Point > 65535 || !Finite(s.Speed) || Math.Abs(s.Speed) > 10000 || !Finite(s.Progress) || Math.Abs(s.Progress) > 10000 || !Finite(s.AudioPitch) || Math.Abs(s.AudioPitch) > 100) throw new InvalidDataException("Invalid elevator state."); break;
                default: throw new InvalidDataException("Unknown mechanism state.");
            }
        }
        private static void Identity(BinaryWriter w, MechanismKind kind, string scene, string path, byte index)
        {
            if (kind < MechanismKind.Activator || kind > MechanismKind.CampaignGate) throw new InvalidDataException("Unknown mechanism kind.");
            ValidateIdentity(scene, path); w.Write((byte)kind); String(w, scene, 128); String(w, path, 3072); w.Write(index);
        }
        private static void ReadIdentity(BinaryReader r, out MechanismKind kind, out string scene, out string path, out byte index)
        {
            kind = (MechanismKind)r.ReadByte(); scene = String(r, 128); path = String(r, 3072); index = r.ReadByte();
            if (kind < MechanismKind.Activator || kind > MechanismKind.CampaignGate) throw new InvalidDataException("Unknown mechanism kind."); ValidateIdentity(scene, path);
        }
        internal static bool CanAddress(string scene, string path)
        {
            try { ValidateIdentity(scene, path); return true; }
            catch (InvalidDataException) { return false; }
            catch (EncoderFallbackException) { return false; }
        }
        private static void ValidateIdentity(string scene, string path)
        {
            if (string.IsNullOrWhiteSpace(scene) || string.IsNullOrEmpty(path)) throw new InvalidDataException("Empty mechanism identity.");
            if (Utf8.GetByteCount(scene) > 128 || Utf8.GetByteCount(path) > 3072) throw new InvalidDataException("Mechanism identity limit.");
            foreach (char c in scene) if (char.IsControl(c)) throw new InvalidDataException("Invalid mechanism scene.");
            if (!StableHierarchyPath.IsAddressablePath(path)) throw new InvalidDataException("Invalid mechanism path.");
        }
        private static void CheckPayload(byte[] bytes) { if (bytes == null || bytes.Length < 12 || bytes.Length > MaximumBytes) throw new InvalidDataException("Invalid mechanism payload size."); }
        private static void String(BinaryWriter w, string text, int max) { var data = Utf8.GetBytes(text); if (data.Length == 0 || data.Length > max) throw new InvalidDataException("Mechanism string limit."); w.Write((ushort)data.Length); w.Write(data); }
        private static string String(BinaryReader r, int max) { int count = r.ReadUInt16(); if (count < 1 || count > max || count > r.BaseStream.Length - r.BaseStream.Position) throw new InvalidDataException("Mechanism string size."); return Utf8.GetString(r.ReadBytes(count)); }
        private static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n);
        private static void Vector(BinaryWriter w, Vector3 v) { if (!Finite(v.x) || !Finite(v.y) || !Finite(v.z) || v.sqrMagnitude > 100000f * 100000f) throw new InvalidDataException("Invalid mechanism position."); w.Write(v.x); w.Write(v.y); w.Write(v.z); }
        private static Vector3 Vector(BinaryReader r) { var v = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); if (!Finite(v.x) || !Finite(v.y) || !Finite(v.z) || v.sqrMagnitude > 100000f * 100000f) throw new InvalidDataException("Invalid mechanism position."); return v; }
        private static void Rotation(BinaryWriter w, Quaternion q) { float n = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w; if (!Finite(n) || n < .5f || n > 1.5f) throw new InvalidDataException("Invalid mechanism rotation."); w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
        private static Quaternion Rotation(BinaryReader r) { var q = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()); float n = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w; if (!Finite(n) || n < .5f || n > 1.5f) throw new InvalidDataException("Invalid mechanism rotation."); return q; }
    }
}
