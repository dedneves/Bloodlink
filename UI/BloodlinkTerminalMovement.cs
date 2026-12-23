using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private BepInEx.Configuration.ConfigEntry<float> terminalMovementSpeedConfig;
        private float terminalRemoteSpeed = 1f;
        private NewMovement terminalMovementTarget;
        private float terminalBaseWalkSpeed;
        private float TerminalPlayerSpeed => network.IsConnected && !network.IsHost ? terminalRemoteSpeed :
            PlayerMovementRuleCodec.IsValid(terminalMovementSpeedConfig.Value) ? terminalMovementSpeedConfig.Value : 1f;

        private void UpdateTerminalMovementRule()
        {
            if (!network.IsConnected || localPlayer == null) { RestoreTerminalMovementRule(); return; }
            if (terminalMovementTarget != localPlayer)
            {
                RestoreTerminalMovementRule();
                terminalMovementTarget = localPlayer;
                terminalBaseWalkSpeed = localPlayer.walkSpeed;
            }
            terminalMovementTarget.walkSpeed = terminalBaseWalkSpeed * TerminalPlayerSpeed;
        }
        private void RestoreTerminalMovementRule()
        {
            if (terminalMovementTarget != null) terminalMovementTarget.walkSpeed = terminalBaseWalkSpeed;
            terminalMovementTarget = null;
        }
        private void SetTerminalPlayerSpeed(float multiplier)
        {
            if (!PlayerMovementRuleCodec.IsValid(multiplier) || network.IsConnected && !network.IsHost) return;
            terminalMovementSpeedConfig.Value = multiplier;
            if (network.IsHost) network.BroadcastReliable(MessageType.PlayerMovementRule, PlayerMovementRuleCodec.Encode(multiplier));
            UpdateTerminalMovementRule();
        }
    }
}
