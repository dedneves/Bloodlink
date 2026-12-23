using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Replays;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        // Binary frame payload of replay format 10. The layout mirrors the
        // ReplayFrame DTO graph field by field; strings use the per-keyframe
        // interned table of ReplayStringWriter/Reader.
        private static class ReplayFrameCodec
        {
            // 10: format 10 layout. 11: adds the extended HUD block after each
            // view's base HUD values. Both decode; new samples are written as 11.
            // 12: poses may carry their recorded parent; sprite/trail visuals
            // carry a colour.
            internal const byte Tag = 12;
            internal const byte ExtendedHudTag = 11;
            internal const byte LegacyTag = 10;

            internal static void Write(BinaryWriter w, ReplayStringWriter s, ReplayFrame f) => Write(w, s, f, Tag);
            internal static void Write(BinaryWriter w, ReplayStringWriter s, ReplayFrame f, byte tag)
            {
                if (tag != Tag && tag != ExtendedHudTag && tag != LegacyTag) throw new ArgumentOutOfRangeException(nameof(tag));
                w.Write(tag); w.Write(f.timescale); w.Write(f.clock);
                var players = f.players ?? Array.Empty<PlayerSnapshot>(); Count(w, players.Length);
                foreach (var p in players) WritePlayer(w, s, p);
                var poses = f.poses ?? Array.Empty<ReplayPose>(); Count(w, poses.Length);
                foreach (var p in poses)
                {
                    bool parented = tag >= Tag && !string.IsNullOrEmpty(p.parent);
                    s.Write(w, p.path); s.Write(w, p.name); V3(w, p.p); Q(w, p.r); V3(w, p.s); w.Write((byte)((p.active ? 1 : 0) | (p.visible ? 2 : 0) | (parented ? 4 : 0)));
                    if (parented) s.Write(w, p.parent);
                }
                var enemies = f.enemies ?? Array.Empty<ReplayEnemy>(); Count(w, enemies.Length);
                foreach (var e in enemies) { s.Write(w, e.path); s.Write(w, e.name); ReplayBinary.WriteVarInt(w, e.type); V3(w, e.p); Q(w, e.r); }
                var events = f.events ?? Array.Empty<ReplayEvent>(); Count(w, events.Length);
                foreach (var e in events)
                {
                    w.Write(e.t); s.Write(w, e.kind); s.Write(w, e.clip); s.Write(w, e.payload); V3(w, e.position);
                    w.Write(e.volume); w.Write(e.pitch); w.Write(e.spatial); w.Write(e.trace); V3(w, e.end);
                }
                var views = f.views ?? Array.Empty<ReplayView>(); Count(w, views.Length);
                foreach (var v in views)
                {
                    w.Write(v.player); V3(w, v.position); Q(w, v.rotation); w.Write(v.fov); w.Write(v.received);
                    w.Write(v.hud != null);
                    if (v.hud != null)
                    {
                        w.Write(v.hud.hardDamage); w.Write(v.hud.stamina); w.Write(v.hud.rail); w.Write(v.hud.styleMeter); ReplayBinary.WriteVarInt(w, v.hud.styleRank); s.Write(w, v.hud.weaponIcon); s.Write(w, v.hud.weaponGlow);
                        if (tag >= ExtendedHudTag)
                        {
                            w.Write(v.hud.extended);
                            if (v.hud.extended)
                            {
                                w.Write(v.hud.punchStamina); s.Write(w, v.hud.fistIcon); w.Write(v.hud.fistR); w.Write(v.hud.fistG); w.Write(v.hud.fistB); w.Write(v.hud.fistA);
                                w.Write(v.hud.comboActive); s.Write(w, ReplayHudRules.ClampStyleInfo(v.hud.styleInfo)); w.Write(v.hud.freshness); s.Write(w, v.hud.freshnessText);
                            }
                        }
                    }
                    w.Write(v.hasNativeHudPose);
                    if (v.hasNativeHudPose) { V3(w, v.nativeHudPosition); Q(w, v.nativeHudRotation); w.Write(v.nativeHudFov); }
                }
                var visuals = f.visuals ?? Array.Empty<ReplayVisual>(); Count(w, visuals.Length);
                foreach (var v in visuals)
                {
                    s.Write(w, v.path); s.Write(w, v.meshName); s.Write(w, v.meshFile); s.Write(w, v.root);
                    ReplayBinary.WriteVarInt(w, v.kind); ReplayBinary.WriteVarInt(w, v.meshVertices); ReplayBinary.WriteVarInt(w, v.meshSubmeshes);
                    Strings(w, s, v.materials); Strings(w, s, v.bones);
                    if (tag >= Tag && v.kind >= 4) C(w, v.color);
                }
                var particles = f.particles ?? Array.Empty<ReplayParticles>(); Count(w, particles.Length);
                foreach (var p in particles)
                {
                    s.Write(w, p.path); V3(w, p.position); V3(w, p.scale); Q(w, p.rotation); ReplayBinary.WriteVarInt(w, p.space); ReplayBinary.WriteVarInt(w, p.mode);
                    s.Write(w, p.material); s.Write(w, p.mesh);
                    var values = p.particles ?? Array.Empty<ReplayParticle>(); int used = p.used > 0 ? p.used : values.Length; Count(w, used);
                    // Velocity is not used by playback (particles are posed, not simulated).
                    for (int n = 0; n < used; n++) { ref var v = ref values[n]; V3(w, v.p); V3(w, v.size); C(w, v.color); w.Write(v.rotation); w.Write(v.life); w.Write(v.start); w.Write(v.seed); }
                }
                var lines = f.lines ?? Array.Empty<ReplayLine>(); Count(w, lines.Length);
                foreach (var l in lines)
                {
                    s.Write(w, l.path); var points = l.points ?? Array.Empty<Vector3>(); Count(w, points.Length);
                    foreach (var point in points) V3(w, point);
                    w.Write(l.world); w.Write(l.start); w.Write(l.end); C(w, l.a); C(w, l.b);
                }
                var loops = f.loops ?? Array.Empty<ReplayLoop>(); Count(w, loops.Length);
                foreach (var l in loops) { s.Write(w, l.path); s.Write(w, l.clip); V3(w, l.position); w.Write(l.time); w.Write(l.volume); w.Write(l.pitch); w.Write(l.spatial); }
                var lights = f.lights ?? Array.Empty<ReplayLight>(); Count(w, lights.Length);
                foreach (var l in lights) { s.Write(w, l.path); w.Write(l.enabled); C(w, l.color); w.Write(l.intensity); w.Write(l.range); w.Write(l.spot); ReplayBinary.WriteVarInt(w, l.type); }
                w.Write(f.environment != null);
                if (f.environment != null) { w.Write(f.environment.fog); C(w, f.environment.fogColor); C(w, f.environment.ambient); w.Write(f.environment.fogDensity); }
                var objects = f.objects ?? Array.Empty<ReplayObjectState>(); Count(w, objects.Length);
                foreach (var o in objects)
                {
                    s.Write(w, o.path); w.Write((byte)((o.active ? 1 : 0) | (o.pose ? 2 : 0)));
                    if (o.pose) { V3(w, o.p); Q(w, o.r); V3(w, o.s); }
                    ReplayBinary.WriteBools(w, o.renderers);
                }
                var motion = f.motion ?? Array.Empty<ReplayMotion>(); Count(w, motion.Length);
                foreach (var m in motion) { s.Write(w, m.path); w.Write(m.t); w.Write(m.fov); V3(w, m.p); Q(w, m.r); V3(w, m.s); }
            }

            [ThreadStatic] private static ReplayParticle[] particleScratch;
            // pack: playback keeps every sample, so particles are stored packed.
            internal static ReplayFrame Read(BinaryReader r, ReplayStringReader s, bool pack = false)
            {
                byte tag = r.ReadByte();
                if (tag != Tag && tag != ExtendedHudTag && tag != LegacyTag) throw new InvalidDataException("Replay sample has an unknown binary layout.");
                var f = new ReplayFrame { timescale = r.ReadSingle(), clock = r.ReadSingle() };
                f.players = new PlayerSnapshot[Count(r)];
                for (int i = 0; i < f.players.Length; i++) f.players[i] = ReadPlayer(r, s);
                f.poses = new ReplayPose[Count(r)];
                for (int i = 0; i < f.poses.Length; i++)
                {
                    var p = new ReplayPose { path = Path(r, s), name = s.Read(r), p = V3(r), r = Q(r), s = V3(r) };
                    int flags = r.ReadByte(); p.active = (flags & 1) != 0; p.visible = (flags & 2) != 0;
                    if ((flags & 4) != 0) { if (tag < Tag) throw new InvalidDataException("Replay pose flags are invalid for this layout."); p.parent = Path(r, s); }
                    f.poses[i] = p;
                }
                f.enemies = new ReplayEnemy[Count(r)];
                for (int i = 0; i < f.enemies.Length; i++) f.enemies[i] = new ReplayEnemy { path = Path(r, s), name = s.Read(r), type = ReplayBinary.ReadVarInt(r), p = V3(r), r = Q(r) };
                f.events = new ReplayEvent[Count(r)];
                for (int i = 0; i < f.events.Length; i++)
                    f.events[i] = new ReplayEvent { t = r.ReadSingle(), kind = s.Read(r), clip = s.Read(r), payload = s.Read(r), position = V3(r),
                        volume = r.ReadSingle(), pitch = r.ReadSingle(), spatial = r.ReadSingle(), trace = r.ReadBoolean(), end = V3(r) };
                f.views = new ReplayView[Count(r)];
                for (int i = 0; i < f.views.Length; i++)
                {
                    var v = new ReplayView { player = r.ReadUInt32(), position = V3(r), rotation = Q(r), fov = r.ReadSingle(), received = r.ReadSingle() };
                    if (r.ReadBoolean())
                        v.hud = new ReplayHudStats { hardDamage = r.ReadSingle(), stamina = r.ReadSingle(), rail = r.ReadSingle(), styleMeter = r.ReadSingle(),
                            styleRank = ReplayBinary.ReadVarInt(r), weaponIcon = s.Read(r), weaponGlow = s.Read(r) };
                    if (v.hud != null && tag >= ExtendedHudTag && r.ReadBoolean())
                    {
                        var hud = v.hud; hud.extended = true;
                        hud.punchStamina = Finite(r.ReadSingle(), 0f, 10f); hud.fistIcon = s.Read(r);
                        hud.fistR = Finite(r.ReadSingle(), 0f, 4f); hud.fistG = Finite(r.ReadSingle(), 0f, 4f); hud.fistB = Finite(r.ReadSingle(), 0f, 4f); hud.fistA = Finite(r.ReadSingle(), 0f, 1f);
                        hud.comboActive = r.ReadBoolean(); hud.styleInfo = ReplayHudRules.ClampStyleInfo(s.Read(r)); hud.freshness = Finite(r.ReadSingle(), 0f, 100f); hud.freshnessText = s.Read(r);
                    }
                    v.hasNativeHudPose = r.ReadBoolean();
                    if (v.hasNativeHudPose) { v.nativeHudPosition = V3(r); v.nativeHudRotation = Q(r); v.nativeHudFov = r.ReadSingle(); }
                    f.views[i] = v;
                }
                f.visuals = new ReplayVisual[Count(r)];
                for (int i = 0; i < f.visuals.Length; i++)
                {
                    var v = new ReplayVisual { path = Path(r, s), meshName = s.Read(r), meshFile = s.Read(r), root = s.Read(r),
                        kind = ReplayBinary.ReadVarInt(r), meshVertices = ReplayBinary.ReadVarInt(r), meshSubmeshes = ReplayBinary.ReadVarInt(r),
                        materials = Strings(r, s), bones = Strings(r, s), color = Color.white };
                    if (tag >= Tag && v.kind >= 4) v.color = C(r);
                    f.visuals[i] = v;
                }
                f.particles = new ReplayParticles[Count(r)];
                for (int i = 0; i < f.particles.Length; i++)
                {
                    var p = new ReplayParticles { path = Path(r, s), position = V3(r), scale = V3(r), rotation = Q(r), space = ReplayBinary.ReadVarInt(r), mode = ReplayBinary.ReadVarInt(r),
                        material = s.Read(r), mesh = s.Read(r) };
                    int amount = Count(r, 65536);
                    var values = pack ? particleScratch != null && particleScratch.Length >= amount ? particleScratch : particleScratch = new ReplayParticle[Math.Max(amount, 1024)] : new ReplayParticle[amount];
                    for (int n = 0; n < amount; n++)
                        values[n] = new ReplayParticle { p = V3(r), size = V3(r), color = C(r), rotation = r.ReadSingle(), life = r.ReadSingle(), start = r.ReadSingle(), seed = r.ReadUInt32() };
                    if (pack) p.packed = PackReplayParticles(values, amount); else p.particles = values;
                    f.particles[i] = p;
                }
                f.lines = new ReplayLine[Count(r)];
                for (int i = 0; i < f.lines.Length; i++)
                {
                    var l = new ReplayLine { path = Path(r, s), points = new Vector3[Count(r, 65536)] };
                    for (int n = 0; n < l.points.Length; n++) l.points[n] = V3(r);
                    l.world = r.ReadBoolean(); l.start = r.ReadSingle(); l.end = r.ReadSingle(); l.a = C(r); l.b = C(r); f.lines[i] = l;
                }
                f.loops = new ReplayLoop[Count(r)];
                for (int i = 0; i < f.loops.Length; i++)
                    f.loops[i] = new ReplayLoop { path = Path(r, s), clip = s.Read(r), position = V3(r), time = r.ReadSingle(), volume = r.ReadSingle(), pitch = r.ReadSingle(), spatial = r.ReadSingle() };
                f.lights = new ReplayLight[Count(r)];
                for (int i = 0; i < f.lights.Length; i++)
                    f.lights[i] = new ReplayLight { path = Path(r, s), enabled = r.ReadBoolean(), color = C(r), intensity = r.ReadSingle(), range = r.ReadSingle(), spot = r.ReadSingle(), type = ReplayBinary.ReadVarInt(r) };
                if (r.ReadBoolean()) f.environment = new ReplayEnvironment { fog = r.ReadBoolean(), fogColor = C(r), ambient = C(r), fogDensity = r.ReadSingle() };
                f.objects = new ReplayObjectState[Count(r)];
                for (int i = 0; i < f.objects.Length; i++)
                {
                    var o = new ReplayObjectState { path = Path(r, s) };
                    int flags = r.ReadByte(); o.active = (flags & 1) != 0; o.pose = (flags & 2) != 0;
                    if (o.pose) { o.p = V3(r); o.r = Q(r); o.s = V3(r); } else { o.r = Quaternion.identity; o.s = Vector3.one; }
                    o.renderers = ReplayBinary.ReadBools(r) ?? Array.Empty<bool>(); f.objects[i] = o;
                }
                f.motion = new ReplayMotion[Count(r)];
                for (int i = 0; i < f.motion.Length; i++)
                    f.motion[i] = new ReplayMotion { path = Path(r, s), t = r.ReadSingle(), fov = r.ReadSingle(), p = V3(r), r = Q(r), s = V3(r) };
                if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Replay sample has trailing data.");
                return f;
            }

            private static void WritePlayer(BinaryWriter w, ReplayStringWriter s, PlayerSnapshot p)
            {
                w.Write(p.PlayerId); s.Write(w, p.PlayerName); V3(w, p.Position); Q(w, p.Rotation); Q(w, p.ViewRotation); V3(w, p.Velocity);
                w.Write(p.MovementFlags); w.Write(p.WeaponSlot); w.Write(p.WeaponVariation); w.Write(p.WeaponAlternate); s.Write(w, p.WeaponName);
                w.Write(p.WeaponInventoryMask); w.Write(p.Health); w.Write(p.Tick); w.Write(p.PrimaryColor); w.Write(p.SecondaryColor); w.Write(p.LightColor);
                w.Write(p.GlowIntensity); w.Write(p.AnimatorStateHash); w.Write(p.AnimatorNormalizedTime);
            }

            private static PlayerSnapshot ReadPlayer(BinaryReader r, ReplayStringReader s) => new PlayerSnapshot
            {
                PlayerId = r.ReadUInt32(), PlayerName = s.Read(r), Position = V3(r), Rotation = Q(r), ViewRotation = Q(r), Velocity = V3(r),
                MovementFlags = r.ReadByte(), WeaponSlot = r.ReadByte(), WeaponVariation = r.ReadByte(), WeaponAlternate = r.ReadBoolean(), WeaponName = s.Read(r),
                WeaponInventoryMask = r.ReadUInt64(), Health = r.ReadUInt16(), Tick = r.ReadUInt32(), PrimaryColor = r.ReadUInt32(), SecondaryColor = r.ReadUInt32(), LightColor = r.ReadUInt32(),
                GlowIntensity = r.ReadByte(), AnimatorStateHash = r.ReadInt32(), AnimatorNormalizedTime = r.ReadSingle()
            };

            private static float Finite(float value, float min, float max)
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max) throw new InvalidDataException("Invalid extended HUD state.");
                return value;
            }
            private static void Count(BinaryWriter w, int count) => ReplayBinary.WriteVarUInt(w, (uint)count);
            private static int Count(BinaryReader r, int maximum = ReplayBinary.MaxCount) => ReplayBinary.ReadCount(r, maximum);
            private static string Path(BinaryReader r, ReplayStringReader s)
            {
                var value = s.Read(r);
                if (string.IsNullOrEmpty(value)) throw new InvalidDataException("Replay object identity is missing.");
                return value;
            }
            private static void Strings(BinaryWriter w, ReplayStringWriter s, string[] values)
            {
                if (values == null) { ReplayBinary.WriteVarUInt(w, 0); return; }
                ReplayBinary.WriteVarUInt(w, (uint)values.Length + 1);
                foreach (var value in values) s.Write(w, value);
            }
            private static string[] Strings(BinaryReader r, ReplayStringReader s)
            {
                uint encoded = ReplayBinary.ReadVarUInt(r);
                if (encoded == 0) return null;
                if (encoded - 1 > 65536) throw new InvalidDataException("Replay name list exceeds its size limit.");
                var values = new string[encoded - 1];
                for (int i = 0; i < values.Length; i++) values[i] = s.Read(r);
                return values;
            }
            private static void V3(BinaryWriter w, Vector3 v) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
            private static void Q(BinaryWriter w, Quaternion q) { w.Write(q.x); w.Write(q.y); w.Write(q.z); w.Write(q.w); }
            private static void C(BinaryWriter w, Color c) { w.Write(c.r); w.Write(c.g); w.Write(c.b); w.Write(c.a); }
            private static Vector3 V3(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            private static Quaternion Q(BinaryReader r) => new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            private static Color C(BinaryReader r) => new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        }

        // Owned by the disk worker of one recording. The Unity thread queues only
        // what changed; this mirror reconstructs the complete world for each
        // keyframe so the main thread never builds or copies full-scene arrays.
        private sealed class ReplayCapturePools
        {
            internal readonly ReplayPool<ReplayPose> Poses = new ReplayPool<ReplayPose>(16384);
            internal readonly ReplayPool<ReplayMotion> Motions = new ReplayPool<ReplayMotion>(4096);
            internal readonly ReplayPool<ReplayParticles> Particles = new ReplayPool<ReplayParticles>(512);
        }

        private sealed class ReplayRecordingEncoder
        {
            private readonly Dictionary<string, ReplayPose> poses = new Dictionary<string, ReplayPose>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayObjectState> objects = new Dictionary<string, ReplayObjectState>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayVisual> visuals = new Dictionary<string, ReplayVisual>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayLight> lights = new Dictionary<string, ReplayLight>(StringComparer.Ordinal);
            private readonly Dictionary<string, ReplayEnemy> enemies = new Dictionary<string, ReplayEnemy>(StringComparer.Ordinal);
            private readonly ReplayStringWriter strings = new ReplayStringWriter();
            private readonly float keyframeSeconds;
            private float lastKeyframe;
            private bool started;
            internal int Keyframes { get; private set; }
            // Set by the live recorder only: written records go back to the capture.
            internal ReplayCapturePools Pools;
            private readonly List<ReplayPose> replacedPoses = new List<ReplayPose>();
            internal ReplayRecordingEncoder(float keyframeSeconds) { this.keyframeSeconds = Math.Max(.5f, keyframeSeconds); }

            internal bool Encode(object snapshot, BinaryWriter output)
            {
                var delta = (ReplayFrame)snapshot;
                foreach (var value in delta.poses ?? Array.Empty<ReplayPose>())
                {
                    if (Pools != null && poses.TryGetValue(value.path, out var replaced) && !ReferenceEquals(replaced, value)) replacedPoses.Add(replaced);
                    poses[value.path] = value;
                }
                foreach (var value in delta.objects ?? Array.Empty<ReplayObjectState>()) objects[value.path] = value;
                foreach (var value in delta.visuals ?? Array.Empty<ReplayVisual>()) visuals[value.path] = value;
                foreach (var value in delta.lights ?? Array.Empty<ReplayLight>()) lights[value.path] = value;
                foreach (var value in delta.enemies ?? Array.Empty<ReplayEnemy>()) enemies[value.path] = value;
                bool full = !started || delta.t - lastKeyframe >= keyframeSeconds;
                var frame = delta;
                if (full)
                {
                    started = true; lastKeyframe = delta.t; Keyframes++;
                    strings.Reset();
                    frame = new ReplayFrame { t = delta.t, clock = delta.clock, timescale = delta.timescale, players = delta.players, events = delta.events,
                        views = delta.views, particles = delta.particles, lines = delta.lines, loops = delta.loops, environment = delta.environment, motion = delta.motion,
                        poses = Values(poses), objects = Values(objects), visuals = Values(visuals), lights = Values(lights), enemies = Values(enemies) };
                }
                ReplayFrameCodec.Write(output, strings, frame);
                if (Pools != null)
                {
                    // The mirror above keeps the newest pose of each object; the one
                    // it replaced, the motion samples and the particles are done.
                    Pools.Poses.Give(replacedPoses); replacedPoses.Clear();
                    Pools.Motions.Give(delta.motion); Pools.Particles.Give(delta.particles);
                }
                return full;
            }

            private static T[] Values<T>(Dictionary<string, T> source)
            {
                if (source.Count == 0) return Array.Empty<T>();
                var values = new T[source.Count]; source.Values.CopyTo(values, 0); return values;
            }
        }

        private static ReplayFrame DecodeReplayFrame(ArraySegment<byte> payload, ReplayStringReader strings, bool keyframe) => DecodeReplayFrame(payload, strings, keyframe, false);
        private static ReplayFrame DecodeReplayFrame(ArraySegment<byte> payload, ReplayStringReader strings, bool keyframe, bool pack)
        {
            if (keyframe) strings.Reset();
            using (var memory = new MemoryStream(payload.Array, payload.Offset, payload.Count, false))
            using (var reader = new BinaryReader(memory))
                return ReplayFrameCodec.Read(reader, strings, pack);
        }
    }
}
