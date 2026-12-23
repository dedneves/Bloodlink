using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.Players;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private void PublishPlayerBlood(uint victim, Vector3 position, Vector3 direction)
        {
            if (!network.IsHost || !network.SceneSnapshotSyncReady || string.IsNullOrEmpty(SceneHelper.CurrentScene)) return;
            var payload = PlayerBloodCodec.Encode(SceneHelper.CurrentScene, victim, position, direction);
            // Send before the lifecycle update so receivers do not also emit a
            // second burst when they observe the resulting health decrease.
            network.BroadcastReliable(MessageType.PlayerBlood, payload);
            PlayPlayerBlood(victim, position, direction);
        }
        private void ReceivePlayerBlood(uint sender, byte[] payload)
        {
            if (network.IsHost || sender != 1 || !network.SceneSnapshotSyncReady) return;
            PlayerBloodCodec.Decode(payload, out var scene, out var victim, out var position, out var direction);
            if (scene != SceneHelper.CurrentScene || !network.Players.ContainsKey(victim)) return;
            PlayPlayerBlood(victim, position, direction);
        }
        private void PlayPlayerBlood(uint victim, Vector3 position, Vector3 direction)
        {
            if (remoteViews.TryGetValue(victim, out var visual) && visual != null) visual.MarkAuthoritativeBlood();
            PlayerBloodEffects.Spawn(position, -direction);
        }
    }
}
