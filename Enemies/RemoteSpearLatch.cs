using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // MassSpear.DelayedPlayerCheck for a guest: the spear stays in the body and
    // slows it until its strength runs out, the player punches it or dies. The
    // native fields that point at the host's own player are never touched.
    internal sealed class RemoteSpearLatch : MonoBehaviour
    {
        // Punch.TryParryProjectile: component6.GetHurt(5f).
        private const float PunchDamage = 5f;
        private MassSpear spear;
        private uint playerId;
        private bool released;

        internal static void Attach(MassSpear spear, uint playerId)
        {
            var latch = spear.gameObject.AddComponent<RemoteSpearLatch>();
            latch.spear = spear; latch.playerId = playerId;
            spear.CancelInvoke("CheckForDistance");
            spear.beenStopped = true;
            spear.rb.isKinematic = true;
            spear.rb.SetGravityMode(false);
            spear.aud.SetPitch(1f);
            spear.aud.clip = spear.hit;
            spear.aud.Play(tracked: true);
            latch.Follow();
            Send(playerId, PlayerStatusKind.SpearLatched);
        }

        internal static void NotePunch(uint playerId)
        {
            foreach (var latch in FindObjectsOfType<RemoteSpearLatch>())
                if (latch.playerId == playerId && !latch.released) latch.spear.GetHurt(PunchDamage);
        }

        private static void Send(uint player, PlayerStatusKind kind) =>
            BloodlinkPlugin.Instance?.SendPlayerStatus(new PlayerStatusEvent { PlayerId = player, Kind = kind });

        private bool Follow()
        {
            var network = BloodlinkPlugin.Instance?.Network;
            if (network == null || !network.IsHost || !network.Players.TryGetValue(playerId, out var player) || player == null ||
                player.Health == 0 || !network.HasFreshPlayerSnapshot(playerId, 1f)) return false;
            transform.position = player.Position;
            return true;
        }

        private void LateUpdate()
        {
            if (released) return;
            if (spear == null || spear.deflected || spear.returning) { Release(); return; }
            spear.spearHealth = Mathf.MoveTowards(spear.spearHealth, 0f, Time.deltaTime);
            if (Follow() && spear.spearHealth > 0f) return;
            Release();
            spear.rb.isKinematic = false;
            spear.Return();
        }

        private void Release()
        {
            if (released) return;
            released = true;
            Send(playerId, PlayerStatusKind.SpearReleased);
        }

        private void OnDestroy() => Release();
    }
}
