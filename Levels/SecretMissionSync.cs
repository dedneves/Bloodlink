using System;
using System.Collections.Generic;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;
namespace ULTRAKILL.Bloodlink.Levels
{
    // SecretMissionPit writes only to the local save through GameProgressSaver.
    // The shared world therefore broadcasts the authored trigger, and every
    // participant invokes the exact native method against their own save. No
    // participant's save file is copied to another machine.
    internal static class SecretMissionSync
    {
        private sealed class ClientRequest
        {
            internal SecretMissionLocation Location;
            internal uint Sequence;
            internal float NextSend;
            internal float ExpiresAt;
        }
        private sealed class PendingUnlock
        {
            internal SecretMissionLocation Location;
            internal float ExpiresAt;
        }
        private static readonly Dictionary<SecretMissionPit, SecretMissionLocation> pendingHost = new Dictionary<SecretMissionPit, SecretMissionLocation>();
        private static readonly Dictionary<string, SecretMissionLocation> acknowledged = new Dictionary<string, SecretMissionLocation>(StringComparer.Ordinal);
        private static readonly Dictionary<string, PendingUnlock> pendingUnlocks = new Dictionary<string, PendingUnlock>(StringComparer.Ordinal);
        private static readonly ReliableEventSequenceTracker requestSequences = new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter requestRate = new DamageRequestRateLimiter(8f, 4f);
        private static ClientRequest clientRequest;
        private static uint nextSequence;
        private static bool applying;
        private static float nextRetryLogAt;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;
        internal static void Reset()
        {
            pendingHost.Clear(); acknowledged.Clear(); pendingUnlocks.Clear();
            requestSequences.Clear(); requestRate.Clear();
            clientRequest = null; nextSequence = 0; applying = false; nextRetryLogAt = 0f;
        }
        internal static void Forget(uint player)
        {
            requestSequences.Remove(player);
            requestRate.Remove(player);
        }
        internal static void Update(BloodlinkPlugin plugin)
        {
            if (plugin == null || !plugin.IsConnected)
            {
                if (clientRequest != null || pendingUnlocks.Count > 0) { clientRequest = null; pendingUnlocks.Clear(); }
                return;
            }
            var now = Time.unscaledTime;
            if (clientRequest != null)
            {
                if (!plugin.IsHost && now >= clientRequest.NextSend && now <= clientRequest.ExpiresAt &&
                    SceneObjectIdentity.IsCurrentScene(clientRequest.Location.SceneName) && !plugin.IsUiInputLocked)
                {
                    clientRequest.NextSend = now + 1f;
                    // A retry needs a new sequence: the host intentionally
                    // rejects repeated sequence numbers to make duplicated
                    // requests idempotent.
                    unchecked { if (++clientRequest.Sequence == 0) clientRequest.Sequence = 1; }
                    plugin.Network.SendToHost(MessageType.SecretMissionRequest,
                        SecretMissionCodec.EncodeRequest(clientRequest.Sequence, clientRequest.Location));
                }
                if (now > clientRequest.ExpiresAt) clientRequest = null;
            }
            if (pendingUnlocks.Count == 0) return;
            var keys = new List<string>(pendingUnlocks.Keys);
            foreach (var key in keys)
            {
                PendingUnlock pending;
                if (!pendingUnlocks.TryGetValue(key, out pending)) continue;
                if (now >= pending.ExpiresAt || !SceneObjectIdentity.IsCurrentScene(pending.Location.SceneName))
                { pendingUnlocks.Remove(key); continue; }
                if (TryApplyLocal(pending.Location)) pendingUnlocks.Remove(key);
            }
        }
        private static byte Flags(SecretMissionPit pit)
        {
            return (byte)((pit.halfUnlock ? SecretMissionLocation.HalfUnlock : 0) |
                (pit.primeMission ? SecretMissionLocation.PrimeMission : 0));
        }
        internal static bool Enter(SecretMissionPit pit, Collider other)
        {
            var plugin = Plugin;
            if (applying || plugin == null || !plugin.IsConnected) return true;
            var player = MonoSingleton<NewMovement>.Instance;
            if (pit == null || other == null || player == null || other.gameObject != player.gameObject) return true;
            if (pit.done) return true;
            string scene, path; byte index;
            if (!SceneObjectIdentity.TryBuild(pit, out scene, out path, out index)) return true;
            var location = new SecretMissionLocation(scene, path, index, pit.missionNumber, Flags(pit));
            if (plugin.IsHost)
            {
                pendingHost[pit] = location;
                return true;
            }
            unchecked { if (++nextSequence == 0) nextSequence = 1; }
            clientRequest = new ClientRequest
            {
                Location = location,
                Sequence = nextSequence,
                NextSend = Time.unscaledTime + 5f,
                ExpiresAt = Time.unscaledTime + 20f
            };
            // If the request cannot be queued, allow the native personal save
            // update rather than forcing the player through the pit again.
            return !plugin.Network.SendToHost(MessageType.SecretMissionRequest,
                SecretMissionCodec.EncodeRequest(nextSequence, location));
        }
        internal static void AfterEnter(SecretMissionPit pit)
        {
            SecretMissionLocation location;
            if (pit == null || !pendingHost.TryGetValue(pit, out location)) return;
            pendingHost.Remove(pit);
            var plugin = Plugin;
            if (plugin == null || !plugin.IsHost || !plugin.IsConnected || !pit.done) return;
            Record(location);
            plugin.Network.BroadcastReliable(MessageType.SecretMissionUnlock, SecretMissionCodec.EncodeUnlock(location));
        }
        internal static void ReceiveRequest(uint sender, byte[] payload, NetworkService network)
        {
            if (network == null || !network.IsHost || !network.IsConnected) return;
            var request = SecretMissionCodec.DecodeRequest(payload);
            var location = request.Location;
            if (!SceneObjectIdentity.IsCurrentScene(location.SceneName)) return;
            if (!SceneLoadPatch.CanDriveMechanisms(sender) || !network.HasFreshPlayerSnapshot(sender, 1f) ||
                !network.Players.TryGetValue(sender, out var player) || player == null ||
                player.Health == 0 || (player.MovementFlags & 4) != 0) return;
            if (!requestSequences.TryAccept(sender, request.Sequence) || !requestRate.TryAccept(sender, Time.unscaledTime)) return;
            var pit = SceneObjectIdentity.Resolve<SecretMissionPit>(location.SceneName, location.ObjectPath, location.ComponentIndex);
            if (pit == null || pit.gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene()) return;
            if (!Matches(pit, location)) return;
            if ((pit.transform.position - player.Position).sqrMagnitude > 30f * 30f) return;
            if (pit.done)
            {
                // The requesting client may have entered after the host had
                // already triggered this pit. Re-broadcasting is idempotent for
                // clients that already applied it and repairs a client that
                // missed the original reliable event.
                Record(location);
                network.BroadcastReliable(MessageType.SecretMissionUnlock, SecretMissionCodec.EncodeUnlock(location));
                return;
            }
            var collider = LocalCollider();
            if (collider == null) return;
            pendingHost.Remove(pit);
            applying = true;
            try { pit.OnTriggerEnter(collider); }
            catch (Exception error)
            {
                if (Time.unscaledTime >= nextRetryLogAt)
                { nextRetryLogAt = Time.unscaledTime + 5f; Debug.LogWarning("Bloodlink secret mission apply failed: " + error.Message); }
                return;
            }
            finally { applying = false; }
            if (!pit.done) return;
            Record(location);
            network.BroadcastReliable(MessageType.SecretMissionUnlock, SecretMissionCodec.EncodeUnlock(location));
        }
        internal static void ReceiveUnlock(uint sender, byte[] payload, NetworkService network)
        {
            var plugin = Plugin;
            if (plugin == null || network == null || network.IsHost || sender != 1) return;
            var location = SecretMissionCodec.DecodeUnlock(payload);
            if (!SceneObjectIdentity.IsCurrentScene(location.SceneName)) return;
            if (clientRequest != null && Key(clientRequest.Location) == Key(location)) clientRequest = null;
            if (TryApplyLocal(location)) { pendingUnlocks.Remove(Key(location)); return; }
            pendingUnlocks[Key(location)] = new PendingUnlock { Location = location, ExpiresAt = Time.unscaledTime + 30f };
        }
        internal static void SendCurrentToPlayer(NetworkService network, uint player)
        {
            if (network == null || !network.IsHost) return;
            foreach (var location in acknowledged.Values)
                network.SendToPlayer(player, MessageType.SecretMissionUnlock, SecretMissionCodec.EncodeUnlock(location));
        }
        private static bool TryApplyLocal(SecretMissionLocation location)
        {
            var player = MonoSingleton<NewMovement>.Instance;
            if (player == null || player.dead) return false;
            var pit = SceneObjectIdentity.Resolve<SecretMissionPit>(location.SceneName, location.ObjectPath, location.ComponentIndex);
            if (pit == null) return false;
            if (!Matches(pit, location)) return true;
            if (pit.done) return true;
            var collider = player.playerCollider != null ? player.playerCollider : player.GetComponent<Collider>();
            if (collider == null) return false;
            applying = true;
            try { pit.OnTriggerEnter(collider); }
            catch (Exception error)
            {
                if (Time.unscaledTime >= nextRetryLogAt)
                { nextRetryLogAt = Time.unscaledTime + 5f; Debug.LogWarning("Bloodlink secret mission unlock deferred: " + error.Message); }
                return false;
            }
            finally { applying = false; }
            return pit.done;
        }
        private static bool Matches(SecretMissionPit pit, SecretMissionLocation location)
        {
            return pit != null && pit.missionNumber == location.MissionNumber && Flags(pit) == location.Flags;
        }
        private static Collider LocalCollider()
        {
            var player = MonoSingleton<NewMovement>.Instance;
            if (player == null) return null;
            return player.playerCollider != null ? player.playerCollider : player.GetComponent<Collider>();
        }
        private static void Record(SecretMissionLocation location)
        {
            acknowledged[Key(location)] = location;
        }
        private static string Key(SecretMissionLocation location)
        {
            return location.SceneName + "|" + location.ObjectPath + "|" + location.ComponentIndex + "|" + location.MissionNumber + "|" + location.Flags;
        }
    }
    [HarmonyPatch(typeof(SecretMissionPit), "OnTriggerEnter")]
    internal static class SharedSecretMissionPitPatch
    {
        private static bool Prefix(SecretMissionPit __instance, Collider other) => SecretMissionSync.Enter(__instance, other);
        private static void Postfix(SecretMissionPit __instance) => SecretMissionSync.AfterEnter(__instance);
    }
}
