using System.Collections.Generic;
using UnityEngine;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Players
{
    // Nails and gasoline: launched dozens of times a second, gone in a moment.
    internal static class SprayProjectileSync
    {
        private const float SendInterval = .04f, LaunchReach = 12f;
        private struct Pending { internal Rigidbody Body; internal SprayProjectileKind Kind; internal byte Variation; }
        private static readonly List<Pending> pending = new List<Pending>();
        private static readonly List<SprayProjectile> launches = new List<SprayProjectile>(), received = new List<SprayProjectile>();
        private static readonly WeaponFireRateLimiter receiveRate = new WeaponFireRateLimiter(200, 320);
        private static Vector3 gravity;
        private static float nextSend;

        internal static void Register(Rigidbody body, GameObject weapon, SprayProjectileKind kind)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || (plugin.IsHost && plugin.Network.Players.Count <= 1) || body == null ||
                pending.Count >= 128 || !LocalWeaponEffectCapture.IsLocalWeapon(weapon)) return;
            NativeWeapon.TryDescribe(weapon, out _, out var variation, out _);
            pending.Add(new Pending { Body = body, Kind = kind, Variation = variation });
        }

        // Only the host runs enemies, so their nails travel under its own id.
        internal static void RegisterEnemyNail(Rigidbody body, bool alternate)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected || !plugin.IsHost || plugin.Network.Players.Count <= 1 || body == null || pending.Count >= 128) return;
            pending.Add(new Pending { Body = body, Kind = SprayProjectileKind.EnemyNail, Variation = alternate ? (byte)1 : (byte)0 });
        }

        internal static void Update()
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected) { Reset(); return; }
            // A launch by AddForce shows its speed only after the next physics step.
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                var entry = pending[i];
                if (entry.Body == null) { pending.RemoveAt(i); continue; }
                var velocity = entry.Body.velocity;
                if (velocity.sqrMagnitude < 1f) continue;
                pending.RemoveAt(i);
                if (launches.Count == 0) gravity = Vector3.ClampMagnitude(entry.Body.GetGravityVector(), 190f);
                var launch = new SprayProjectile { Kind = entry.Kind, Variation = entry.Variation, Falls = entry.Body.GetGravityMode(), Position = entry.Body.position, Velocity = velocity };
                if (launches.Count < 160 && SprayProjectileCodec.IsValid(launch)) launches.Add(launch);
            }
            if (launches.Count == 0 || Time.unscaledTime < nextSend) return;
            nextSend = Time.unscaledTime + SendInterval;
            var network = plugin.Network;
            for (int first = 0; first < launches.Count; first += SprayProjectileCodec.MaximumLaunches)
            {
                var payload = SprayProjectileCodec.Encode(network.LocalPlayerId, gravity, launches, first, Mathf.Min(SprayProjectileCodec.MaximumLaunches, launches.Count - first));
                if (network.IsHost) network.BroadcastUnreliable(MessageType.SprayProjectile, payload);
                else network.SendUnreliableToHost(MessageType.SprayProjectile, payload);
            }
            launches.Clear();
        }

        internal static void Receive(uint sender, byte[] payload)
        {
            var plugin = BloodlinkPlugin.Instance; var network = plugin.Network;
            SprayProjectileCodec.Decode(payload, out var owner, out var fall, received);
            if (network.IsHost)
            {
                owner = sender;
                if (!network.Players.TryGetValue(sender, out var player) || player.Health == 0) return;
                int accepted = 0;
                for (int i = 0; i < received.Count; i++)
                    if (received[i].Kind != SprayProjectileKind.EnemyNail && (received[i].Position - player.Position).sqrMagnitude <= LaunchReach * LaunchReach &&
                        receiveRate.TryAccept(sender, Time.unscaledTime))
                        received[accepted++] = received[i];
                if (accepted == 0) return;
                received.RemoveRange(accepted, received.Count - accepted);
                if (network.Players.Count > 2) network.BroadcastUnreliable(MessageType.SprayProjectile, SprayProjectileCodec.Encode(owner, fall, received, 0, accepted));
            }
            else if (sender != 1 || owner == network.LocalPlayerId) return;
            foreach (var launch in received) plugin.PlayRemoteSpray(owner, launch, launch.Falls ? fall : Vector3.zero);
        }

        internal static void RemovePlayer(uint player) => receiveRate.Remove(player);
        internal static void Reset() { pending.Clear(); launches.Clear(); received.Clear(); }
    }
}
