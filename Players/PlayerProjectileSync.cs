using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using ULTRAKILL.Bloodlink.Combat;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;

namespace ULTRAKILL.Bloodlink.Players
{
    // Coins, saws, rockets, cores, drills, magnets and zappers live long enough
    // to bounce, freeze, be steered or stick. Their owner simulates them; every
    // other machine draws a copy that follows the owner's.
    internal static class PlayerProjectileSync
    {
        private const float SendInterval = .05f, KeepAlive = 1f, Expiry = 5f, Lead = .1f;
        private sealed class Local
        {
            // Script goes away when the projectile ends while Body may stay
            // behind (a landed coin); both gone, or hidden, is the end of it.
            internal Component Script; internal Rigidbody Body; internal PlayerProjectileState State;
            internal bool Announced; internal int Idle; internal float LastSent, Born;
        }
        private sealed class Remote
        {
            internal uint Owner; internal PlayerProjectileState State; internal GameObject Root; internal RemoteProjectileLook Look;
            internal Vector3 Error; internal Quaternion From; internal float Received, NextPrepare, Reach;
        }
        private static readonly List<Local> locals = new List<Local>();
        private static readonly Dictionary<ulong, Remote> remotes = new Dictionary<ulong, Remote>();
        private static readonly Dictionary<uint, PlayerProjectileLedger> ledgers = new Dictionary<uint, PlayerProjectileLedger>();
        private static readonly List<ulong> expired = new List<ulong>();
        private static readonly List<PlayerProjectileState> births = new List<PlayerProjectileState>(), motions = new List<PlayerProjectileState>(),
            removals = new List<PlayerProjectileState>(), received = new List<PlayerProjectileState>();
        private static readonly WeaponFireRateLimiter receiveRate = new WeaponFireRateLimiter(128, 256);
        // Never restarts: another machine may still hold the last scene's ids.
        private static uint nextId;
        private static float nextSend;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        private static ulong Key(uint owner, uint id) => ((ulong)owner << 32) | id;

        internal static void Register(Component script, Rigidbody body, GameObject weapon, PlayerProjectileKind kind)
        {
            var plugin = Plugin;
            if (plugin == null || !plugin.IsConnected || script == null || body == null || locals.Count >= PlayerProjectileLedger.MaximumLive ||
                !LocalWeaponEffectCapture.IsLocalWeapon(weapon)) return;
            foreach (var local in locals) if (local.Script == script) return;
            NativeWeapon.TryDescribe(weapon, out _, out var variation, out var alternate);
            if (++nextId == 0) nextId = 1;
            locals.Add(new Local { Script = script, Body = body, Born = Time.time,
                State = new PlayerProjectileState { Id = nextId, Kind = kind, Variation = variation, Alternate = alternate, Rotation = Quaternion.identity } });
        }

        private static bool IsLive(Local local) =>
            local.Body != null && local.Body.gameObject.activeInHierarchy && (local.Script != null || local.State.Kind == PlayerProjectileKind.Coin);

        private static PlayerProjectileLook ReadLook(Local local)
        {
            switch (local.Script)
            {
                case Coin coin when coin == null: return PlayerProjectileLook.Spent;
                case Coin coin: return coin.shot || !coin.doubled || coin.hitTimes < 2 ? PlayerProjectileLook.None :
                    Time.time - local.Born < .7f ? PlayerProjectileLook.Frozen : PlayerProjectileLook.Charged;
                case Grenade rocket when rocket.rocket:
                    return (rocket.frozen ? PlayerProjectileLook.Frozen : 0) | (rocket.levelledUp ? PlayerProjectileLook.Charged : 0);
                case Chainsaw saw: return saw.inPlayer ? PlayerProjectileLook.Hidden : PlayerProjectileLook.None;
                case Harpoon harpoon: return harpoon.drilling ? PlayerProjectileLook.Attached : PlayerProjectileLook.None;
                case Zapper zapper: return zapper.attached ? PlayerProjectileLook.Attached : PlayerProjectileLook.None;
                default: return PlayerProjectileLook.None;
            }
        }
        // Managed fields survive the native object, so the reason it ended can
        // still be read afterwards.
        private static bool Shattered(Component script) => script is Zapper zapper ? zapper.broken : script is Cannonball ball ? ball.broken : script is Harpoon harpoon && harpoon.drill;

        private static void Send(PlayerProjectilePhase phase, List<PlayerProjectileState> states)
        {
            var network = Plugin.Network;
            if (states.Count == 0 || (network.IsHost && network.Players.Count <= 1)) { states.Clear(); return; }
            for (int first = 0; first < states.Count; first += PlayerProjectileCodec.MaximumRecords)
                Send(network, phase, PlayerProjectileCodec.Encode(network.LocalPlayerId, phase, states, first, Mathf.Min(PlayerProjectileCodec.MaximumRecords, states.Count - first)));
            states.Clear();
        }
        private static void Send(NetworkService network, PlayerProjectilePhase phase, byte[] payload)
        {
            bool reliable = phase != PlayerProjectilePhase.Motion;
            if (network.IsHost)
            { if (reliable) network.BroadcastReliable(MessageType.PlayerProjectile, payload); else network.BroadcastUnreliable(MessageType.PlayerProjectile, payload); }
            else if (reliable) network.SendToHost(MessageType.PlayerProjectile, payload);
            else network.SendUnreliableToHost(MessageType.PlayerProjectile, payload);
        }

        internal static void Receive(uint sender, byte[] payload)
        {
            var plugin = Plugin; if (plugin == null || !plugin.IsConnected) return;
            var network = plugin.Network;
            if (network.IsHost && !receiveRate.TryAccept(sender, Time.unscaledTime)) return;
            PlayerProjectileCodec.Decode(payload, out var owner, out var phase, received);
            if (network.IsHost)
            {
                owner = sender; // Never trust a client-supplied owner.
                if (sender == 0 || !network.Players.TryGetValue(sender, out var player)) return;
                if (phase == PlayerProjectilePhase.Birth && player.Health == 0) return;
            }
            // The host only passes on shots of players it knows; the owner's own
            // roster entry may still be a packet behind.
            else if (sender != 1 || owner == network.LocalPlayerId) return;
            if (!ledgers.TryGetValue(owner, out var ledger)) ledgers[owner] = ledger = new PlayerProjectileLedger();
            int accepted = 0;
            for (int i = 0; i < received.Count; i++) if (ledger.Accept(phase, received[i])) received[accepted++] = received[i];
            received.RemoveRange(accepted, received.Count - accepted);
            if (accepted == 0) return;
            if (network.IsHost && network.Players.Count > 2) Send(network, phase, PlayerProjectileCodec.Encode(owner, phase, received, 0, accepted));
            foreach (var state in received) Apply(owner, phase, state);
        }

        private static void Apply(uint owner, PlayerProjectilePhase phase, PlayerProjectileState state)
        {
            var key = Key(owner, state.Id);
            remotes.TryGetValue(key, out var remote);
            if (phase == PlayerProjectilePhase.Removal)
            {
                if (remote == null) return;
                if ((state.Look & PlayerProjectileLook.Broken) != 0 && remote.Look != null) remote.Look.End(state.Position);
                Discard(remote); remotes.Remove(key); return;
            }
            if (remote == null) remotes[key] = remote = new Remote { Owner = owner };
            if (remote.Root != null)
            {
                remote.Error = remote.Root.transform.position - state.Position; remote.From = remote.Rotation();
                // Portal traversal is a discontinuity, not a line through walls.
                if (remote.Error.sqrMagnitude > 400f) { remote.Error = Vector3.zero; remote.From = state.Rotation; }
            }
            else remote.From = state.Rotation;
            // The copy runs ahead of the last report, but never into a wall.
            float speed = state.Velocity.magnitude;
            remote.Reach = speed < 1f ? 0f : Physics.Raycast(state.Position, state.Velocity / speed, out var hit, speed * Lead,
                LayerMaskDefaults.Get(LMD.Environment), QueryTriggerInteraction.Ignore) ? hit.distance : speed * Lead;
            remote.State = state; remote.Received = Time.unscaledTime;
        }
        private static Quaternion Rotation(this Remote remote) =>
            Quaternion.Slerp(remote.From, remote.State.Rotation, (Time.unscaledTime - remote.Received) / SendInterval);

        internal static void Update()
        {
            var plugin = Plugin;
            if (plugin == null || !plugin.IsConnected) { if (locals.Count != 0 || remotes.Count != 0) Reset(); return; }
            CaptureLocals();
            expired.Clear();
            foreach (var pair in remotes)
            {
                var remote = pair.Value; var state = remote.State; float age = Time.unscaledTime - remote.Received;
                if (age > Expiry) { Discard(remote); expired.Add(pair.Key); continue; }
                if (!plugin.Network.Players.ContainsKey(remote.Owner)) continue;
                if (remote.Root == null)
                {
                    if (Time.unscaledTime < remote.NextPrepare) continue;
                    remote.NextPrepare = Time.unscaledTime + .2f;
                    remote.Root = plugin.CreateRemoteProjectile(remote.Owner, state);
                    if (remote.Root == null) continue;
                    remote.Look = remote.Root.GetComponent<RemoteProjectileLook>();
                }
                var ahead = Vector3.ClampMagnitude(state.Velocity * Mathf.Min(age, Lead), remote.Reach);
                remote.Root.transform.SetPositionAndRotation(state.Position + ahead + remote.Error * (1f - Mathf.Clamp01(age / Lead)), remote.Rotation());
                if (remote.Look == null) continue;
                var muzzle = Vector3.zero;
                remote.Look.Show(state.Look, remote.Look.line != null && plugin.TryGetRemoteMuzzle(remote.Owner, out muzzle), muzzle);
            }
            foreach (var key in expired) remotes.Remove(key);
        }

        private static void CaptureLocals()
        {
            if (locals.Count == 0) return;
            float now = Time.unscaledTime; bool tick = now >= nextSend;
            if (tick) nextSend = now + SendInterval;
            for (int i = locals.Count - 1; i >= 0; i--)
            {
                var local = locals[i]; var state = local.State;
                bool live = IsLive(local);
                if (live && local.Announced && !tick) continue;
                if (live)
                {
                    var transform = local.Body.transform; var look = ReadLook(local);
                    var position = transform.position; var rotation = transform.rotation;
                    var velocity = local.Body.isKinematic ? Vector3.zero : local.Body.velocity;
                    // A drill spins forty times a second; the copy does that by itself.
                    if (state.Kind == PlayerProjectileKind.Drill && (look & state.Look & PlayerProjectileLook.Attached) != 0) rotation = state.Rotation;
                    bool same = look == state.Look && (position - state.Position).sqrMagnitude < .0001f && Quaternion.Angle(rotation, state.Rotation) < 1f;
                    local.Idle = same ? local.Idle + 1 : 0;
                    // Resting: repeated once in case the last packet was lost.
                    if (local.Announced && local.Idle > 2 && now - local.LastSent < KeepAlive) continue;
                    // A rocket gets its speed from the next physics step.
                    if (!local.Announced && velocity.sqrMagnitude < 1f && local.Script is Grenade rocket && rocket.rocket && !rocket.frozen) velocity = transform.forward * rocket.rocketSpeed;
                    state.Position = position; state.Rotation = rotation; state.Velocity = Vector3.ClampMagnitude(velocity, 1900f); state.Look = look;
                }
                else state.Look = Shattered(local.Script) ? state.Look | PlayerProjectileLook.Broken : state.Look;
                if (++state.Sequence == 0) state.Sequence = 1;
                local.State = state; local.LastSent = now;
                bool valid = PlayerProjectileCodec.IsValid(state);
                if (live && !valid) continue;
                if (live) (local.Announced ? motions : births).Add(state);
                else { if (valid && local.Announced) removals.Add(state); locals.RemoveAt(i); }
                local.Announced = true;
            }
            Send(PlayerProjectilePhase.Birth, births); Send(PlayerProjectilePhase.Motion, motions); Send(PlayerProjectilePhase.Removal, removals);
        }

        private static void Discard(Remote remote) { if (remote.Root != null) Object.Destroy(remote.Root); }

        internal static void SendCurrent(uint player)
        {
            var plugin = Plugin;
            if (plugin == null || !plugin.IsHost) return;
            foreach (var local in locals) if (local.Announced) SendBirth(player, plugin.Network.LocalPlayerId, local.State);
            foreach (var remote in remotes.Values) if (remote.Owner != player) SendBirth(player, remote.Owner, remote.State);
        }
        private static void SendBirth(uint player, uint owner, PlayerProjectileState state)
        {
            births.Clear(); births.Add(state);
            Plugin.Network.SendToPlayer(player, MessageType.PlayerProjectile, PlayerProjectileCodec.Encode(owner, PlayerProjectilePhase.Birth, births, 0, 1));
            births.Clear();
        }
        internal static void RemovePlayer(uint player)
        {
            ledgers.Remove(player); receiveRate.Remove(player); expired.Clear();
            foreach (var pair in remotes) if (pair.Value.Owner == player) { Discard(pair.Value); expired.Add(pair.Key); }
            foreach (var key in expired) remotes.Remove(key);
        }
        internal static void Reset()
        {
            foreach (var remote in remotes.Values) Discard(remote);
            remotes.Clear(); locals.Clear(); ledgers.Clear(); expired.Clear(); receiveRate.Clear();
            births.Clear(); motions.Clear(); removals.Clear(); received.Clear();
        }
    }

    [HarmonyPatch(typeof(Coin), "Start")]
    internal static class PlayerCoinPatch
    { private static void Postfix(Coin __instance) => PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, PlayerProjectileKind.Coin); }

    [HarmonyPatch(typeof(Nail), "Start")]
    internal static class PlayerNailPatch
    {
        private static void Postfix(Nail __instance)
        {
            if (__instance.sawblade || __instance.chainsaw)
                PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, __instance.heated ? PlayerProjectileKind.HeatedSaw : PlayerProjectileKind.Saw);
            else SprayProjectileSync.Register(__instance.rb, __instance.sourceWeapon, __instance.heated ? SprayProjectileKind.HeatedNail : SprayProjectileKind.Nail);
        }
    }

    [HarmonyPatch(typeof(Chainsaw), "Start")]
    internal static class PlayerChainsawPatch
    { private static void Postfix(Chainsaw __instance) => PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, PlayerProjectileKind.Chainsaw); }

    [HarmonyPatch(typeof(Grenade), "Start")]
    internal static class PlayerRocketPatch
    {
        // Shotgun and hammer cores keep the Grenade on a child of the body.
        private static void Postfix(Grenade __instance)
        {
            if (__instance.enemy) return;
            var body = __instance.rb != null ? __instance.rb : __instance.GetComponentInParent<Rigidbody>();
            PlayerProjectileSync.Register(__instance, body, __instance.sourceWeapon, __instance.rocket ? PlayerProjectileKind.Rocket : PlayerProjectileKind.Core);
        }
    }

    [HarmonyPatch(typeof(Cannonball), "Start")]
    internal static class PlayerCannonballPatch
    { private static void Postfix(Cannonball __instance) => PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, PlayerProjectileKind.Cannonball); }

    // The railcannon drill and the nailgun magnet share the Harpoon script.
    [HarmonyPatch(typeof(Harpoon), "Start")]
    internal static class PlayerHarpoonPatch
    {
        private static void Postfix(Harpoon __instance)
        {
            if (__instance.magnet == null) { PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, PlayerProjectileKind.Drill); return; }
            // ShootMagnet leaves sourceWeapon unset: only the local nailgun
            // spawns one at the local camera.
            if (!MonoSingleton<GunControl>.TryGetInstance(out var gun) || gun == null || gun.currentSlotIndex != 3 ||
                !MonoSingleton<CameraController>.TryGetInstance(out var camera) || camera == null ||
                (__instance.transform.position - camera.transform.position).sqrMagnitude > 9f) return;
            PlayerProjectileSync.Register(__instance, __instance.rb, gun.currentWeapon, PlayerProjectileKind.Magnet);
        }
    }

    [HarmonyPatch(typeof(Zapper), "Start")]
    internal static class PlayerZapperPatch
    { private static void Postfix(Zapper __instance) => PlayerProjectileSync.Register(__instance, __instance.rb, __instance.sourceWeapon, PlayerProjectileKind.Zapper); }

    [HarmonyPatch(typeof(GasolineProjectile), "Start")]
    internal static class PlayerGasolinePatch
    {
        private static void Postfix(GasolineProjectile __instance)
        {
            // Carries no source weapon; only the held launcher sprays it.
            if (MonoSingleton<GunControl>.TryGetInstance(out var gun) && gun != null && gun.currentWeapon != null && gun.currentWeapon.TryGetComponent<RocketLauncher>(out _))
                SprayProjectileSync.Register(__instance.rb, gun.currentWeapon, SprayProjectileKind.Gasoline);
        }
    }
}
