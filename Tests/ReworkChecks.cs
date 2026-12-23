using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

internal static class ReworkChecks
{
    private static int checks;
    private static void Check(bool value, string why) { checks++; if (!value) throw new Exception(why); }
    private static void Reject(Action action)
    { try { action(); } catch (InvalidDataException) { checks++; return; } throw new Exception("Invalid packet accepted"); }
    private sealed class Node { internal bool Valid = true; internal readonly List<Node> Children = new List<Node>(); }
    private static void Tree()
    {
        var root = new Node(); for (int i = 0; i < 10000; i++) root.Children.Add(new Node());
        var seen = new HashSet<Node>();
        var walk = new IncrementalTreeWalk<Node>(n => n != null && n.Valid, n => n.Children.Count, (n, i) => n.Children[i], n => Check(seen.Add(n), "no repeated node visit"));
        walk.Begin(new[] { root });
        Check(!walk.Advance(32, new FrameWorkBudget(0, long.MaxValue, 1)) && seen.Count < 32, "wide tree is split by edges as well as nodes");
        root.Children[9000].Valid = false;
        int frames = 1;
        while (!walk.Advance(32, new FrameWorkBudget(0, long.MaxValue, 1))) { frames++; Check(frames < 2000, "scan makes bounded progress"); }
        Check(seen.Count == 10000, "all surviving nodes discovered without a total object cap");
        seen.Clear(); walk.Begin(new[] { root }); walk.Advance(1, new FrameWorkBudget(0, long.MaxValue, 1)); walk.Clear();
        Check(!walk.Active && walk.Advance(1, new FrameWorkBudget(0, 0, 1)), "scene reset drops the pending hierarchy");
        var fresh = new Node(); seen.Clear(); walk.Begin(new[] { fresh });
        Check(walk.Advance(32, new FrameWorkBudget(0, 0, 32)) && seen.SetEquals(new[] { fresh }), "new scene cannot resume nodes from the old scene");
    }
    private static void Snapshots()
    {
        var packet = new FraudAttackState { Kind = 9, Id = 4, Owner = 1, Revision = 7, Nodes = new[] { new FraudAttackNode {
            VisualKind = 2, LightRange = 37, Flags = 127, BeamDamage = 30, Segments = new[] { 1f, 2f, 3f, 4f, 5f, 6f } } } };
        var a = FraudAttackSnapshot.Copy(packet, null); var b = FraudAttackSnapshot.Copy(packet, null);
        a.Nodes[0].Segments[0] = 99; a.Nodes[0].LightRange = 2;
        Check(packet.Nodes[0].Segments[0] == 1 && b.Nodes[0].Segments[0] == 1 && packet.Nodes[0].LightRange == 37, "display interpolation never mutates received packet or the other buffer");
        var nodes = a.Nodes; var segments = a.Nodes[0].Segments;
        for (int i = 0; i < 30; i++) FraudAttackSnapshot.Copy(packet, a);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++) FraudAttackSnapshot.Copy(packet, a);
        Check(GC.GetAllocatedBytesForCurrentThread() == before && ReferenceEquals(nodes, a.Nodes) && ReferenceEquals(segments, a.Nodes[0].Segments), "steady beam display copies allocate zero bytes after warmup");
        Check(a.Nodes[0].LightRange == 37 && a.Nodes[0].BeamDamage == 30 && a.Nodes[0].Segments[0] == 1, "all authored light and damage fields preserved");
        packet.Nodes[0].Segments = Array.Empty<float>(); FraudAttackSnapshot.Copy(packet, a);
        Check(a.Nodes[0].Segments.Length == 0, "portal topology shrink cannot retain a stale beam segment");
    }
    private static PlayerProjectileState Shot(uint id, uint sequence = 1, PlayerProjectileKind kind = PlayerProjectileKind.Rocket) => new PlayerProjectileState { Id = id, Sequence = sequence,
        Kind = kind, Variation = 2, Alternate = true, Look = PlayerProjectileLook.Frozen, Position = new Vector3(1, -4, 10), Velocity = new Vector3(100, 0, 5), Rotation = new Quaternion(0, .6f, 0, .8f) };
    private static byte[] Pack(PlayerProjectilePhase phase, params PlayerProjectileState[] states) =>
        PlayerProjectileCodec.Encode(2, phase, new List<PlayerProjectileState>(states), 0, states.Length);
    private static void Projectiles()
    {
        var read = new List<PlayerProjectileState>();
        var bytes = Pack(PlayerProjectilePhase.Motion, Shot(1), Shot(7, 9, PlayerProjectileKind.Coin));
        Check(bytes.Length == PlayerProjectileCodec.HeaderLength + 2 * PlayerProjectileCodec.RecordLength, "fixed projectile wire length");
        PlayerProjectileCodec.Decode(bytes, out var owner, out var phase, read);
        Check(owner == 2 && phase == PlayerProjectilePhase.Motion && read.Count == 2 && read[1].Id == 7 && read[1].Sequence == 9 && read[1].Kind == PlayerProjectileKind.Coin, "batch keeps every projectile's identity");
        Check(read[0].Position.z == 10 && read[0].Velocity.x == 100 && Math.Abs(read[0].Rotation.y - .6f) < .0001f && read[0].Variation == 2 && read[0].Alternate && read[0].Look == PlayerProjectileLook.Frozen, "projectile pose, weapon and look roundtrip");
        for (int i = 0; i < bytes.Length; i++) { int n = i; Reject(() => PlayerProjectileCodec.Decode(bytes.Take(n).ToArray(), out _, out _, read)); }
        Reject(() => PlayerProjectileCodec.Decode(bytes.Concat(new byte[] { 0 }).ToArray(), out _, out _, read));
        foreach (var (offset, value) in new[] { (4, (byte)3), (5, (byte)3), (14, (byte)0), (14, (byte)11), (15, (byte)16), (16, (byte)64) })
        { var broken = (byte[])bytes.Clone(); broken[offset] = value; Reject(() => PlayerProjectileCodec.Decode(broken, out _, out _, read)); }
        var bad = Shot(1); bad.Position.x = float.NaN; Check(!PlayerProjectileCodec.IsValid(bad), "non-finite position refused");
        bad = Shot(1); bad.Rotation = default; Check(!PlayerProjectileCodec.IsValid(bad), "empty rotation refused");
        bad = Shot(1); bad.Velocity = new Vector3(3000, 0, 0); Check(!PlayerProjectileCodec.IsValid(bad), "impossible speed refused");
        var full = Enumerable.Range(1, PlayerProjectileCodec.MaximumRecords).Select(i => Shot((uint)i)).ToArray();
        Check(Pack(PlayerProjectilePhase.Motion, full).Length <= 1100, "a full batch fits one datagram");
        bool refused = false; try { Pack(PlayerProjectilePhase.Motion, full.Append(Shot(99)).ToArray()); } catch (ArgumentOutOfRangeException) { refused = true; }
        Check(refused, "an oversized batch is split by the sender");

        const PlayerProjectilePhase Birth = PlayerProjectilePhase.Birth, Motion = PlayerProjectilePhase.Motion, Removal = PlayerProjectilePhase.Removal;
        var ledger = new PlayerProjectileLedger();
        Check(!ledger.Accept(Motion, Shot(1, 2)), "UDP arriving before reliable birth cannot create an arbitrary distant projectile");
        Check(ledger.Accept(Birth, Shot(1)), "reliable birth is not consumed by the earlier UDP");
        Check(ledger.Accept(Motion, Shot(1, 3)) && !ledger.Accept(Motion, Shot(1, 2)), "out-of-order movement cannot move it backwards");
        Check(!ledger.Accept(Motion, Shot(1, 4, PlayerProjectileKind.Core)), "motion cannot switch prefab type");
        Check(ledger.Accept(Removal, Shot(1, 4)) && !ledger.Accept(Motion, Shot(1, 3)) && !ledger.Accept(Birth, Shot(1)), "removal tombstone rejects late motion and duplicate birth");
        Check(ledger.Accept(Removal, Shot(2, 8)) && !ledger.Accept(Birth, Shot(2)), "removal before birth never resurrects a projectile");
        ledger = new PlayerProjectileLedger();
        for (uint id = 1; id <= 10000; id++)
        {
            Check(ledger.Accept(Birth, Shot(id)), "scene supports more than a fixed lifetime count of projectiles");
            Check(ledger.Accept(Motion, Shot(id, 2)) && ledger.Accept(Removal, Shot(id, 3)), "motion and retire remain functional during a long session");
        }
        ledger = new PlayerProjectileLedger(); for (uint id = 1; id <= PlayerProjectileLedger.MaximumLive; id++) Check(ledger.Accept(Birth, Shot(id)), "bounded live projectile capacity available");
        Check(!ledger.Accept(Birth, Shot(200)), "live projectile count bounded per owner");
        Check(ledger.Accept(Removal, Shot(1, 2)) && ledger.Accept(Birth, Shot(200)), "capacity frees without consuming a rejected identity");
        var packet = new NetworkMessage(MessageType.PlayerProjectile, 10, bytes, 25);
        Check(NetworkMessage.Decode(packet.Encode()).Type == MessageType.PlayerProjectile, "projectile message accepted by the actual transport envelope");
    }
    private static void Sprays()
    {
        var shots = new List<SprayProjectile> {
            new SprayProjectile { Kind = SprayProjectileKind.HeatedNail, Variation = 1, Position = new Vector3(1, 2, 3), Velocity = new Vector3(0, 0, 200) },
            new SprayProjectile { Kind = SprayProjectileKind.Gasoline, Variation = 2, Falls = true, Position = new Vector3(4, 5, 6), Velocity = new Vector3(0, 30, 40) } };
        var gravity = new Vector3(0, -40, 0); var read = new List<SprayProjectile>();
        var bytes = SprayProjectileCodec.Encode(3, gravity, shots, 0, 2);
        Check(bytes.Length == SprayProjectileCodec.HeaderLength + 2 * SprayProjectileCodec.RecordLength, "fixed spray wire length");
        SprayProjectileCodec.Decode(bytes, out var owner, out var fall, read);
        Check(owner == 3 && fall.y == -40 && read.Count == 2 && read[0].Kind == SprayProjectileKind.HeatedNail && read[0].Variation == 1 && !read[0].Falls &&
            read[1].Kind == SprayProjectileKind.Gasoline && read[1].Variation == 2 && read[1].Falls && read[1].Velocity.z == 40, "spray roundtrip");
        for (int i = 0; i < bytes.Length; i++) { int n = i; Reject(() => SprayProjectileCodec.Decode(bytes.Take(n).ToArray(), out _, out _, read)); }
        // Kind 3 is an enemy's nail (V2): two looks, no player weapon variation.
        var broken = (byte[])bytes.Clone(); broken[SprayProjectileCodec.HeaderLength + SprayProjectileCodec.RecordLength] |= 3; Reject(() => SprayProjectileCodec.Decode(broken, out _, out _, read));
        var enemy = new List<SprayProjectile> { new SprayProjectile { Kind = SprayProjectileKind.EnemyNail, Variation = 1, Position = new Vector3(7, 8, 9), Velocity = new Vector3(0, 0, 200) } };
        SprayProjectileCodec.Decode(SprayProjectileCodec.Encode(1, gravity, enemy, 0, 1), out owner, out _, read);
        Check(owner == 1 && read.Count == 1 && read[0].Kind == SprayProjectileKind.EnemyNail && read[0].Variation == 1 && read[0].Position.y == 8, "an enemy nail travels as a launch");
        Check(!SprayProjectileCodec.IsValid(new SprayProjectile { Kind = SprayProjectileKind.EnemyNail, Variation = 2, Velocity = new Vector3(0, 0, 200) }), "an enemy nail has two looks");
        broken = (byte[])bytes.Clone(); broken[SprayProjectileCodec.HeaderLength] |= 64; Reject(() => SprayProjectileCodec.Decode(broken, out _, out _, read));
        Check(!SprayProjectileCodec.IsValid(new SprayProjectile()) && !SprayProjectileCodec.IsValid(new SprayProjectile { Velocity = new Vector3(700, 0, 0) }), "a spray needs a believable speed");
        Check(SprayProjectileCodec.HeaderLength + SprayProjectileCodec.MaximumLaunches * SprayProjectileCodec.RecordLength <= 1100, "a full spray fits one datagram");
    }
    private static void Minigames()
    {
        var events = new[]
        {
            new MinigameEvent { Kind = MinigameEventKind.Challenge, Flags = 5, Player = 2 },
            new MinigameEvent { Kind = MinigameEventKind.FishFound, Index = 11, Player = 3 },
            new MinigameEvent { Kind = MinigameEventKind.CutsceneSkip, Scene = "Level 3-2", Path = "4 - Heart Chamber/GabrielOutro", Component = 1 },
            new MinigameEvent { Kind = MinigameEventKind.Crushers, Scene = "Level 0-2", Path = "5 - Crusher Tutorial/Cube (1)" },
            new MinigameEvent { Kind = MinigameEventKind.CorkPulled, Scene = "Level 7-S", Path = "Pond/Cork" },
            new MinigameEvent { Kind = MinigameEventKind.GhostKilled, Scene = "Level 7-S", Path = "Ghosts/GhostDroneEnemy (3)" },
            new MinigameEvent { Kind = MinigameEventKind.SurfaceClean, Index = 27 }, new MinigameEvent { Kind = MinigameEventKind.LitterClean, Index = 4 },
            new MinigameEvent { Kind = MinigameEventKind.Tool, Tool = MinigameTool.FishingRod, Flags = 2, Index = MinigameEvent.NoFish, Player = 4, Point = new Vector3(1.5f, -20f, 300f) }
        };
        foreach (var sent in events)
        {
            var bytes = MinigameCodec.Encode(sent); var read = MinigameCodec.Decode(bytes);
            Check(read.Kind == sent.Kind && read.Player == sent.Player && read.Flags == sent.Flags && read.Tool == sent.Tool && read.Index == sent.Index &&
                read.Scene == sent.Scene && read.Path == sent.Path && read.Component == sent.Component && read.Point.x == sent.Point.x && read.Point.z == sent.Point.z, "minigame roundtrip " + sent.Kind);
            for (int i = 0; i < bytes.Length; i++) { int n = i; Reject(() => MinigameCodec.Decode(bytes.Take(n).ToArray())); }
            Reject(() => MinigameCodec.Decode(bytes.Concat(new byte[] { 0 }).ToArray()));
        }
        Reject(() => MinigameCodec.Encode(new MinigameEvent { Kind = MinigameEventKind.Challenge, Flags = 8 }));
        Reject(() => MinigameCodec.Encode(new MinigameEvent { Kind = MinigameEventKind.Crushers, Scene = "Level 0-2" }));
        Reject(() => MinigameCodec.Encode(new MinigameEvent { Kind = MinigameEventKind.Tool, Tool = (MinigameTool)9 }));
        Reject(() => MinigameCodec.Encode(new MinigameEvent { Kind = MinigameEventKind.Tool, Tool = MinigameTool.Washer, Point = new Vector3(float.NaN, 0, 0) }));
        Reject(() => MinigameCodec.Encode(new MinigameEvent { Kind = (MinigameEventKind)77 }));
    }

    private static void Fire()
    {
        var spots = new List<GasolineSpot> { new GasolineSpot { Position = new Vector3(1, 2, 3), Normal = new Vector3(0, 1, 0) }, new GasolineSpot { Position = new Vector3(-5, 0, 9), Normal = new Vector3(.6f, 0, -.8f) } };
        var bytes = FireCodec.EncodeStains(spots, 0, 2); var read = new List<GasolineSpot>();
        Check(FireCodec.Kind(bytes) == FireEventKind.Stains, "gasoline is tagged"); FireCodec.DecodeStains(bytes, read);
        Check(read.Count == 2 && read[1].Position.x == -5 && Math.Abs(read[1].Normal.z + .8f) < .0001f, "gasoline spots roundtrip");
        for (int i = 2; i < bytes.Length; i++) { int n = i; Reject(() => FireCodec.DecodeStains(bytes.Take(n).ToArray(), read)); }
        Reject(() => FireCodec.Kind(new byte[1]));
        var ignite = FireCodec.EncodeIgnite(new Vector3Int(-3, 70, 12), 7); var voxel = FireCodec.DecodeIgnite(ignite, out var size);
        Check(FireCodec.Kind(ignite) == FireEventKind.Ignite && voxel.x == -3 && voxel.y == 70 && voxel.z == 12 && size == 7, "ignition roundtrip");
        ignite[13] = 0; Reject(() => FireCodec.DecodeIgnite(ignite, out _));
        var burn = FireCodec.EncodeEnemy(FireEventKind.Burn, 41, 3.5f);
        Check(FireCodec.Kind(burn) == FireEventKind.Burn && FireCodec.DecodeEnemy(burn, out var heat) == 41 && heat == 3.5f, "burning enemy roundtrip");
        Reject(() => FireCodec.DecodeEnemy(FireCodec.EncodeEnemy(FireEventKind.Douse, 41, 1f).Take(8).ToArray(), out _));
        bool refused = false; try { FireCodec.EncodeEnemy(FireEventKind.Burn, 0, 1f); } catch (ArgumentOutOfRangeException) { refused = true; }
        Check(refused, "fire needs a known enemy");
    }
    private static void Main() { Tree(); Snapshots(); Projectiles(); Sprays(); Fire(); Minigames(); Console.WriteLine("PASS: " + checks + " budgeted discovery, Fraud buffer, player projectile, fire and minigame checks. No Unity or Steam started."); }
}
