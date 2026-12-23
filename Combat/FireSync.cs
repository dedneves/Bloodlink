using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    // Every machine holds the same puddles and runs the same native fire on
    // them. Two rules keep the damage single: a burning puddle hurts enemies on
    // the host only (and each player on their own machine), and an enemy that
    // is on fire is hurt by the machine that lit it.
    internal static class FireSync
    {
        private const float SendInterval = .05f, RestartGap = .8f, Reach = 200f;
        private struct Doused { internal EnemyIdentifier Enemy; internal float Amount; }
        private static readonly List<GasolineSpot> landed = new List<GasolineSpot>(), received = new List<GasolineSpot>();
        private static readonly List<Doused> doused = new List<Doused>();
        private static readonly Dictionary<EnemyIdentifier, float> burning = new Dictionary<EnemyIdentifier, float>();
        // Enemies another machine set on fire, and the player it answers for.
        private static readonly Dictionary<EnemyIdentifier, uint> litElsewhere = new Dictionary<EnemyIdentifier, uint>();
        private static readonly List<EnemyIdentifier> cooled = new List<EnemyIdentifier>();
        private static readonly WeaponFireRateLimiter receiveRate = new WeaponFireRateLimiter(80, 160);
        private static bool applying;
        private static uint applyingFrom;
        private static float nextSend, nextSweep;

        private static bool Shared => BloodlinkPlugin.Instance != null && BloodlinkPlugin.Instance.IsConnected;
        private static bool Reports => !applying && Shared && (!BloodlinkPlugin.Instance.IsHost || BloodlinkPlugin.Instance.Network.Players.Count > 1);
        internal static bool IsGuest => Shared && !BloodlinkPlugin.Instance.IsHost;
        // The enemy whose half-second burn is running right now, when another
        // machine lit it: the flames are drawn here, the hurt comes from there.
        internal static EnemyIdentifier DrawnBurn { get; private set; }
        internal static void EndBurn() => DrawnBurn = null;

        internal static void NoteStain(GasolineStain stain)
        {
            if (!Reports || landed.Count >= 512) return;
            landed.Add(new GasolineSpot { Position = stain.transform.position, Normal = -stain.transform.forward });
        }
        internal static void NoteIgnition(Vector3Int voxel, int size)
        {
            if (!Reports) return;
            // The puddle first, or the others look for gasoline they do not have yet.
            FlushStains();
            Send(FireCodec.EncodeIgnite(voxel, Mathf.Clamp(size, 1, 15)), 0);
        }
        private static void FlushStains()
        { if (landed.Count == 0) return; SendStains(landed, id => Send(id, 0)); landed.Clear(); }
        internal static void NoteDouse(EnemyIdentifier enemy, float amount)
        {
            if (!Reports || amount <= 0f) return;
            for (int i = 0; i < doused.Count; i++) if (doused[i].Enemy == enemy) { doused[i] = new Doused { Enemy = enemy, Amount = doused[i].Amount + amount }; return; }
            if (doused.Count < 64) doused.Add(new Doused { Enemy = enemy, Amount = amount });
        }
        // EnemyIdentifier.Burn runs when the first limb catches fire and then
        // every half second for as long as it lasts.
        internal static void NoteBurn(EnemyIdentifier enemy)
        {
            if (!Shared) return;
            if (enemy.burners.Count == 0) { burning.Remove(enemy); litElsewhere.Remove(enemy); return; }
            bool started = !burning.TryGetValue(enemy, out var last) || Time.time - last > RestartGap;
            burning[enemy] = Time.time;
            if (started) { if (applying) litElsewhere[enemy] = applyingFrom; else litElsewhere.Remove(enemy); }
            if (litElsewhere.TryGetValue(enemy, out var by) && Hurts(by)) DrawnBurn = enemy;
            if (!started || applying) return;
            float heat = 0f; foreach (var limb in enemy.burners) if (limb != null) heat = Mathf.Max(heat, limb.heat);
            if (heat > 0f && Reports) SendEnemy(FireEventKind.Burn, enemy, Mathf.Min(heat, 100f), 0);
        }

        // A guest who falls or leaves can no longer report the pulses of the fire
        // they lit; the host's own copy goes on burning and takes over.
        private static bool Hurts(uint player)
        {
            var network = BloodlinkPlugin.Instance.Network;
            return !network.IsHost || (network.Players.TryGetValue(player, out var lighter) && lighter.Health != 0 &&
                (lighter.MovementFlags & PlayerMovementFlags.Dead) == 0);
        }

        private static void SendEnemy(FireEventKind kind, EnemyIdentifier enemy, float amount, uint except)
        {
            if (enemy == null) return;
            uint id = BloodlinkPlugin.Instance.FindEnemyNetworkId(enemy);
            if (id != 0) Send(FireCodec.EncodeEnemy(kind, id, amount), except);
        }
        private static void Send(byte[] payload, uint except)
        {
            var network = BloodlinkPlugin.Instance.Network;
            if (!network.IsHost) { network.SendToHost(MessageType.Fire, payload); return; }
            foreach (var id in network.Players.Keys) if (id != network.LocalPlayerId && id != except) network.SendToPlayer(id, MessageType.Fire, payload);
        }

        internal static void Update()
        {
            if (!Shared) { if (burning.Count != 0 || landed.Count != 0) Reset(); return; }
            if (Time.unscaledTime < nextSend) return;
            nextSend = Time.unscaledTime + SendInterval;
            FlushStains();
            foreach (var entry in doused) SendEnemy(FireEventKind.Douse, entry.Enemy, Mathf.Min(entry.Amount, 100f), 0);
            doused.Clear();
            if (burning.Count == 0 || Time.unscaledTime < nextSweep) return;
            nextSweep = Time.unscaledTime + 5f; cooled.Clear();
            foreach (var pair in burning) if (pair.Key == null || Time.time - pair.Value > 5f) cooled.Add(pair.Key);
            foreach (var enemy in cooled) { burning.Remove(enemy); litElsewhere.Remove(enemy); }
        }
        private static void SendStains(List<GasolineSpot> spots, Action<byte[]> send)
        {
            for (int first = 0; first < spots.Count; first += FireCodec.MaximumStains)
                try { send(FireCodec.EncodeStains(spots, first, Mathf.Min(FireCodec.MaximumStains, spots.Count - first))); }
                catch (ArgumentException) { } // a puddle outside the world
        }

        internal static void Receive(uint sender, byte[] payload)
        {
            var plugin = BloodlinkPlugin.Instance; var network = plugin.Network;
            if (network.IsHost)
            { if (!network.Players.ContainsKey(sender) || !receiveRate.TryAccept(sender, Time.unscaledTime)) return; }
            else if (sender != 1) return;
            applying = true; applyingFrom = sender;
            try
            {
                switch (FireCodec.Kind(payload))
                {
                    case FireEventKind.Stains:
                        FireCodec.DecodeStains(payload, received);
                        foreach (var spot in received) Spill(spot);
                        break;
                    case FireEventKind.Ignite:
                        var voxel = FireCodec.DecodeIgnite(payload, out var size);
                        var stains = MonoSingleton<StainVoxelManager>.Instance;
                        if (stains != null) stains.TryIgniteAt(voxel, size);
                        break;
                    case FireEventKind.Douse:
                    {
                        var enemy = plugin.FindNetworkEnemy(FireCodec.DecodeEnemy(payload, out var amount));
                        if (enemy != null && !enemy.dead) enemy.AddFlammable(amount);
                        break;
                    }
                    case FireEventKind.Burn:
                    {
                        var enemy = plugin.FindNetworkEnemy(FireCodec.DecodeEnemy(payload, out var heat));
                        // Already burning here: whoever lit it first keeps hurting it.
                        if (enemy != null && !enemy.dead && enemy.burners.Count == 0) enemy.StartBurning(heat);
                        break;
                    }
                    default: throw new System.IO.InvalidDataException("Unknown fire event.");
                }
            }
            finally { applying = false; }
            if (network.IsHost && network.Players.Count > 2) Send(payload, sender);
        }

        private static void Spill(GasolineSpot spot)
        {
            var launcher = PlayerWeaponResources.Find<RocketLauncher>(2);
            var projectile = launcher != null && launcher.napalmProjectile != null ? launcher.napalmProjectile.GetComponent<GasolineProjectile>() : null;
            if (projectile == null || projectile.stain == null) return;
            if (IsGuest && IsSpilled(spot)) return;
            // The puddle belongs to the surface under it (it moves with a lift).
            if (!Physics.Raycast(spot.Position + spot.Normal, -spot.Normal, out var hit, 2f, LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore)) return;
            // GasolineProjectile.OnTriggerEnter, from the point where it lands.
            var stain = UnityEngine.Object.Instantiate(projectile.stain, spot.Position, Quaternion.identity);
            stain.transform.forward = -spot.Normal;
            stain.transform.Rotate(Vector3.forward * UnityEngine.Random.Range(0f, 360f));
            bool clip = MonoSingleton<PostProcessV2_Handler>.Instance.usedComputeShadersAtStart;
            if (clip && hit.collider.TryGetComponent<MeshRenderer>(out var surface) && surface.sharedMaterial != null &&
                surface.sharedMaterial.IsKeywordEnabled("VERTEX_DISPLACEMENT")) clip = false;
            stain.AttachTo(hit.collider, clip);
        }

        // The host repeats the whole floor to a player who resynchronises.
        private static bool IsSpilled(GasolineSpot spot)
        {
            if (!MonoSingleton<StainVoxelManager>.TryGetInstance(out var stains) || stains == null) return false;
            var voxel = stains.CreateOrGetVoxel(spot.Position + spot.Normal * .5f, dontCreate: true);
            if (voxel == null) return false;
            foreach (var proxy in voxel.GetProxies(ProxySearchMode.Any))
                foreach (var stain in proxy.stains)
                    if (stain != null && (stain.transform.position - spot.Position).sqrMagnitude < .0001f) return true;
            return false;
        }

        internal static void SendCurrent(uint player)
        {
            if (!MonoSingleton<StainVoxelManager>.TryGetInstance(out var stains) || stains == null) return;
            var spots = new List<GasolineSpot>(); var alight = new List<Vector3Int>();
            foreach (var voxel in stains.stainVoxels.Values)
            {
                if (spots.Count >= 1200) break;
                if (voxel.isBurning) alight.Add(voxel.VoxelPosition);
                foreach (var proxy in voxel.GetProxies(ProxySearchMode.Any))
                    foreach (var stain in proxy.stains)
                        if (stain != null && spots.Count < 1200) spots.Add(new GasolineSpot { Position = stain.transform.position, Normal = -stain.transform.forward });
            }
            void SendTo(byte[] payload) => BloodlinkPlugin.Instance.Network.SendToPlayer(player, MessageType.Fire, payload);
            SendStains(spots, SendTo);
            foreach (var voxel in alight) SendTo(FireCodec.EncodeIgnite(voxel, 1));
        }
        internal static void RemovePlayer(uint player) => receiveRate.Remove(player);
        internal static void Reset()
        { landed.Clear(); received.Clear(); doused.Clear(); burning.Clear(); litElsewhere.Clear(); cooled.Clear(); applying = false; }
    }

    [HarmonyPatch(typeof(GasolineStain), nameof(GasolineStain.AttachTo))]
    internal static class GasolineStainPatch
    {
        // Before the native body: it reparents the stain and may already light it.
        private static void Prefix(GasolineStain __instance) => FireSync.NoteStain(__instance);
    }

    [HarmonyPatch(typeof(StainVoxelManager), nameof(StainVoxelManager.TryIgniteAt), typeof(Vector3Int), typeof(int))]
    internal static class GasolineIgnitionPatch
    { private static void Postfix(Vector3Int voxelPosition, int checkSize, bool __result) { if (__result) FireSync.NoteIgnition(voxelPosition, checkSize); } }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.AddFlammable))]
    internal static class EnemyDousePatch
    { private static void Postfix(EnemyIdentifier __instance, float amount) => FireSync.NoteDouse(__instance, amount); }

    [HarmonyPatch(typeof(EnemyIdentifier), nameof(EnemyIdentifier.Burn))]
    internal static class EnemyBurnPatch
    {
        private static void Prefix(EnemyIdentifier __instance) => FireSync.NoteBurn(__instance);
        private static Exception Finalizer(Exception __exception) { FireSync.EndBurn(); return __exception; }
    }

    [HarmonyPatch(typeof(FireZone), "OnTriggerStay")]
    internal static class GuestGasolineFirePatch
    {
        private static bool Prefix(FireZone __instance, Collider other) =>
            __instance.source != FlameSource.Napalm || !FireSync.IsGuest || other.gameObject.CompareTag("Player");
    }

    // Gasoline lit under water bursts instead of burning.
    [HarmonyPatch(typeof(Explosion), "Start")]
    internal static class GuestGasolineBurstPatch
    {
        private static void Prefix(Explosion __instance)
        {
            if (__instance.HurtCooldownCollection == null || !FireSync.IsGuest) return;
            if (MonoSingleton<StainVoxelManager>.TryGetInstance(out var stains) && stains != null &&
                __instance.HurtCooldownCollection == stains.SharedHurtCooldownCollection) __instance.canHit = AffectedSubjects.PlayerOnly;
        }
    }
}
