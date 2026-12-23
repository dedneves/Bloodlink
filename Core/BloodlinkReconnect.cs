using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        // A dropped line sends the guest back to the same room and seat by itself.
        // The host keeps that seat (id, health, weapons) for a little longer than this.
        private const float ReconnectWindow = NetworkService.ReconnectReservationSeconds - 5f;
        private DiscoveredLobby sessionRoom;
        private string sessionRoomPassword = "", resumeToken;
        private int reconnectAttempts;
        private float reconnectAt, reconnectUntil;
        private bool Reconnecting => resumeToken != null;

        private void UpdateReconnect()
        {
            if (network.TakeLostSession(out var token))
            {
                if (resumeToken == null)
                {
                    reconnectAttempts = 0; reconnectUntil = Time.unscaledTime + ReconnectWindow;
                    AddSystemChat("reconnect", "Connection lost. Reconnecting...", "Conexão perdida. Reconectando...");
                }
                resumeToken = token; reconnectAt = Time.unscaledTime + 1f;
            }
            if (resumeToken == null) return;
            if (network.IsConnected)
            {
                CancelReconnect();
                AddSystemChat("reconnected", "Reconnected.", "Reconectado.");
                return;
            }
            // The attempt under way reports its own end by stopping the session.
            if (network.IsRunning || steamStartPending) return;
            if (network.RoomClosed || Time.unscaledTime >= reconnectUntil)
            {
                CancelReconnect(); RestoreBackgroundExecution();
                status = network.RoomClosed ? network.LastError : "Could not reconnect to the room.";
                AddSystemChat("reconnect-failed", "Could not reconnect to the room.", "Não foi possível voltar para a sala.");
                return;
            }
            if (Time.unscaledTime < reconnectAt) return;
            reconnectAt = Time.unscaledTime + ReconnectBackoff.DelaySeconds(reconnectAttempts++);
            Logger.LogInfo("Reconnect attempt " + reconnectAttempts + ".");
#if BLOODLINK_LOCAL_TEST
            if (sessionRoom == null) { ResumeLocalTestSession(); return; }
#endif
            if (sessionRoom != null) { password = sessionRoomPassword; JoinSteamRoom(sessionRoom, resumeToken); }
            else CancelReconnect();
        }

        private void CancelReconnect() { resumeToken = null; reconnectAttempts = 0; }

#if BLOODLINK_LOCAL_TEST
        private void ResumeLocalTestSession()
        {
            try { Levels.SceneLoadPatch.ResetSession(); network.StartLocalTest(false, playerName + " (local)", resumeToken); }
            catch (System.Exception error) { status = "LOCAL JOIN failed (is a LOCAL HOST running?): " + error.Message; }
        }
#endif
    }
}
