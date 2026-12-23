using System.Collections.Generic;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Combat
{
    internal sealed partial class WeaponPickupSync
    {
        private const uint WeaponSource = 1, AlternateSource = 2;
        private readonly Dictionary<uint, SceneObjectState> pendingAvailability = new Dictionary<uint, SceneObjectState>();
        private readonly List<uint> appliedAvailability = new List<uint>();
        private readonly HashSet<uint> locallyConsumed = new HashSet<uint>();
        private readonly HashSet<uint> appliedOffers = new HashSet<uint>();
        private float nextAvailabilityUpdate;
        private bool discoverPickups;

        internal void InvalidateDiscovery() => discoverPickups = true;

        private void ResetAvailability()
        {
            pendingAvailability.Clear();
            appliedAvailability.Clear();
            locallyConsumed.Clear();
            appliedOffers.Clear();
            foreach (var descriptor in descriptors.Values) descriptor.Announced = false;
            nextAvailabilityUpdate = 0f;
            discoverPickups = false;
        }

        private static bool Authored(Component source) => source != null &&
            SceneObjectIdentity.IsCurrentScene(source.gameObject.scene.name) &&
            SceneObjectIdentity.HasPrimedIdentity(source.transform) &&
            !SceneObjectIdentity.IsCheckpointBackup(source.transform);

        private void DiscoverAuthoredPickups()
        {
            foreach (var pickup in SceneQuery.FindInActiveScene<WeaponPickUp>(true))
                if (Authored(pickup)) Remember(pickup);
            foreach (var pickup in SceneQuery.FindInActiveScene<AltPickUp>(true))
                if (Authored(pickup)) Remember(pickup);
        }

        private void Remember(uint key, Component source, WeaponPickupKind kind, byte slot)
        {
            if (!descriptors.TryGetValue(key, out var descriptor))
                descriptors[key] = descriptor = new Descriptor { Kind = kind, Slot = slot, Source = source };
            else if (descriptor.Source != source)
                descriptors[key] = descriptor = new Descriptor { Kind = kind, Slot = slot, Source = source };
            CaptureOffer(descriptor);
        }

        private static void CaptureOffer(Descriptor descriptor)
        {
            var source = descriptor.Source;
            if (descriptor.Offered || source == null || !source.gameObject.activeInHierarchy ||
                !SceneObjectIdentity.IsCurrentScene(source.gameObject.scene.name)) return;
            descriptor.Offered = true;
            descriptor.Position = source.transform.position;
            if (!Authored(source) || !SceneObjectIdentity.TryBuild(source, out string scene, out string path, out byte index)) return;
            // Native rewards can be activated and consumed between polls. Keep
            // the offered pose even when the host hides or destroys their copy.
            var state = new SceneObjectState {
                Sequence = source is AltPickUp ? AlternateSource : WeaponSource, OwnerId = 1,
                Scene = scene, Path = path, ComponentIndex = index, Operation = SceneObjectOperation.SetActive,
                Active = true, Position = descriptor.Position, Rotation = source.transform.rotation
            };
            if (SceneObjectStateCodec.TryEncode(state, out var message)) descriptor.Availability = message;
        }

        private void UpdateAvailability(NetworkService network)
        {
            if (!network.SceneSnapshotSyncReady || Time.unscaledTime < nextAvailabilityUpdate || SceneLoadPatch.BlocksSharedWorldSimulation) return;
            nextAvailabilityUpdate = Time.unscaledTime + .15f;
            if (network.IsHost)
            {
                if (discoverPickups) { DiscoverAuthoredPickups(); discoverPickups = false; }
                foreach (var descriptor in descriptors.Values)
                {
                    CaptureOffer(descriptor);
                    if (descriptor.Availability == null || descriptor.Announced || network.Players.Count <= 1) continue;
                    network.BroadcastReliable(MessageType.WeaponPickupAvailability, descriptor.Availability);
                    descriptor.Announced = true;
                }
                return;
            }
            appliedAvailability.Clear();
            foreach (var pair in pendingAvailability)
                if (ApplyOffer(pair.Key, pair.Value)) appliedAvailability.Add(pair.Key);
            foreach (uint key in appliedAvailability) pendingAvailability.Remove(key);
        }

        internal void SendAvailable(NetworkService network, uint player)
        {
            if (!network.IsHost) return;
            if (discoverPickups) { DiscoverAuthoredPickups(); discoverPickups = false; }
            foreach (var descriptor in descriptors.Values)
            {
                CaptureOffer(descriptor);
                if (descriptor.Availability != null)
                    network.SendToPlayer(player, MessageType.WeaponPickupAvailability, descriptor.Availability);
            }
        }

        internal void ReceiveAvailable(byte[] payload, NetworkService network)
        {
            var state = SceneObjectStateCodec.Decode(payload);
            if (state.OwnerId != 1 || state.Operation != SceneObjectOperation.SetActive || !state.Active ||
                (state.Sequence != WeaponSource && state.Sequence != AlternateSource) ||
                !SceneObjectIdentity.IsCurrentScene(state.Scene)) return;
            string type = state.Sequence == AlternateSource ? typeof(AltPickUp).FullName : typeof(WeaponPickUp).FullName;
            uint key = SceneObjectIdentity.HashStableIdentity(state.Scene, state.Path + "@" + type, state.ComponentIndex);
            bool ready = network.SceneSnapshotSyncReady && !SceneLoadPatch.BlocksSharedWorldSimulation;
            if ((!ready || !ApplyOffer(key, state)) && (pendingAvailability.Count < 128 || pendingAvailability.ContainsKey(key)))
                pendingAvailability[key] = state;
        }

        private bool ApplyOffer(uint key, SceneObjectState state)
        {
            if (!SceneObjectIdentity.IsCurrentScene(state.Scene) || locallyConsumed.Contains(key) || appliedOffers.Contains(key)) return true;
            Component source = state.Sequence == AlternateSource
                ? (Component)SceneObjectIdentity.Resolve<AltPickUp>(state.Scene, state.Path, state.ComponentIndex)
                : SceneObjectIdentity.Resolve<WeaponPickUp>(state.Scene, state.Path, state.ComponentIndex);
            if (source == null) return false;
            if (!Authored(source) || GetStableKey(source) != key || source is WeaponPickUp weapon && weapon.activated) return true;
            source.transform.SetPositionAndRotation(state.Position, state.Rotation);
            source.gameObject.SetActive(true);
            appliedOffers.Add(key);
            return true;
        }
    }
}
