using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BepInEx.Configuration;
using ULTRAKILL.Bloodlink.Levels;
using ULTRAKILL.Bloodlink.Networking;
using ULTRAKILL.Bloodlink.UI;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        private SteamRuntime steamRuntime;
        private SteamLobbyService steamLobbies;
        private readonly List<DiscoveredLobby> steamRooms = new List<DiscoveredLobby>();
        
        private bool steamSearchPending, steamMetadataPending;
        private bool pendingHostScreenAfterJoin;
        private string steamMetadataSignature;
        private float nextSteamMetadata;
        private int steamSearchGeneration, steamOperationGeneration;
        private string CurrentOnlineRoomId => steamLobbies?.CurrentLobbyId ?? "";

        private readonly System.Collections.Concurrent.ConcurrentQueue<Steamworks.Data.Lobby> steamInvites = new System.Collections.Concurrent.ConcurrentQueue<Steamworks.Data.Lobby>();
        private void InitializeSteamPreferences() { Steamworks.SteamFriends.OnGameLobbyJoinRequested += SteamInviteRequested; }
        private void SteamInviteRequested(Steamworks.Data.Lobby lobby, Steamworks.SteamId friend) => steamInvites.Enqueue(lobby);
        private async Task EnsureSteam()
        {
            if (steamRuntime == null) { steamRuntime = new SteamRuntime(); steamLobbies = new SteamLobbyService(steamRuntime); }
            await steamRuntime.SignInAsync(playerName);
        }
        private void UpdateSteam()
        {
            UpdateReconnect();
            if (pendingHostScreenAfterJoin && !steamStartPending && !network.IsRunning && !network.IsConnected)
            {
                pendingHostScreenAfterJoin = false;
                ShowSteamConnectionFailure(string.IsNullOrEmpty(network.LastError) ? status : network.LastError);
            }
            while (steamInvites.TryDequeue(out var invite))
            {
                CancelReconnect();
                if (network.IsRunning || steamStartPending || steamSearchPending) { status = "Leave the current room before accepting another invitation."; continue; }
                var room = new DiscoveredLobby { SteamLobbyId = invite.Id.ToString(), RequiresPassword = invite.GetData("password") == "1" };
                SetPanelVisible(true);
                if (room.RequiresPassword) ShowPasswordModal(room); else { password = ""; JoinSteamRoom(room); }
            }
            if (pendingHostScreenAfterJoin && network.IsConnected && !network.IsHost)
            {
                pendingHostScreenAfterJoin = false;
                if (showPanel) ShowTerminalScreen(0);
            }
            if (steamRuntime == null) return;
            // ULTRAKILL continues to own Steam callback pumping.
            if (!network.IsSteamTransportReady || !network.IsRunning) steamRuntime.Tick();
            if (network.IsSteamSession && network.IsHost && network.IsConnected &&
                !steamMetadataPending && Time.unscaledTime >= nextSteamMetadata)
            {
                nextSteamMetadata = Time.unscaledTime + 3;
                var map = SceneHelper.CurrentScene ?? (SelectedGameMode == 1 ? "CreditsMuseum2" : SecretMissionCatalog.SceneName(startMissionNumber));
                var signature = lobbyName + "|" + map + "|" + playerName;
                if (steamMetadataSignature != signature) PublishSteamMetadata(signature, map);
            }
        }
        private async void PublishSteamMetadata(string signature, string map)
        {
            steamMetadataPending = true;
            try { await steamLobbies.UpdateMetadataAsync(lobbyName, playerName, map, !string.IsNullOrEmpty(password)); steamMetadataSignature = signature; }
            catch (Exception error) { status = "P2P room update failed: " + error.Message; }
            finally { steamMetadataPending = false; }
        }
        private void RefreshRoomBrowser()
        {
            terminalLastRoomSearch = Time.unscaledTime;
            SearchSteamRooms();
            terminalRoomSignature = "";
        }
        private async void SearchSteamRooms()
        {
            if (steamSearchPending || steamStartPending || network.IsRunning) return;
            steamSearchPending = true;
            var generation = ++steamSearchGeneration;
            try
            {
                EnableBackgroundExecution();
                status = "Searching P2P rooms...";
                await EnsureSteam();
                var rooms = await steamRuntime.Await(steamLobbies.SearchAsync(), "room search");
                if (generation != steamSearchGeneration) return;
                steamRooms.Clear();
                foreach (var room in rooms) steamRooms.Add(new DiscoveredLobby { SteamLobbyId = room.Id,
                    Name = room.Name, HostName = room.HostName, MapName = room.Map, PlayerCount = room.Players, MaxPlayers = room.Limit,
                    RequiresPassword = room.Password, PingMilliseconds = -1, Address = "STEAM", Port = 0, LastSeenUtc = DateTime.UtcNow });
                status = "P2P rooms found: " + steamRooms.Count;
            }
            catch (Exception error) { status = "P2P search failed: " + error.Message; Logger.LogWarning(status); }
            finally { steamSearchPending = false; terminalRoomSignature = ""; }
        }
        private async void StartSteamHost()
        {
            if (steamStartPending || steamSearchPending) return;
            CancelReconnect();
            steamStartPending = true;
            var operation = ++steamOperationGeneration;
            try
            {
                EnableBackgroundExecution();
                await EnsureSteam();
                if (operation != steamOperationGeneration) return;
                pendingHostScreenAfterJoin = false;
                network.LobbyName = lobbyName;
                network.LobbyMapName = SelectedGameMode == 1 ? "MUSEUM / CHESS" : SecretMissionCatalog.SceneName(startMissionNumber);
                SessionDifficulty = Mathf.Clamp(sessionDifficultyConfig.Value, 0, 4);
                CooperativeMode = Mathf.Clamp(cooperativeModeConfig.Value, 0, 2);
                SceneLoadPatch.ResetSession();
                await network.StartSteamHostAsync(steamRuntime, steamLobbies, maxPlayers, playerName, password, isPublic);
                SessionDifficultyOverride.Apply(SessionDifficulty);
                steamMetadataSignature = null;
                status = "P2P room ready. Friends can find it in JOIN.";
            }
            catch (Exception error)
            {
                if (operation != steamOperationGeneration) return;
                status = "P2P host failed: " + error.Message;
                Logger.LogWarning(status);
                if (!network.IsRunning) RestoreBackgroundExecution();
            }
            finally { steamStartPending = false; }
        }

#if BLOODLINK_LOCAL_TEST
        private void StartLocalTestSession(bool host)
        {
            if (steamStartPending || steamSearchPending) return;
            try
            {
                if (network.IsRunning) DisconnectSession();
                CancelReconnect(); sessionRoom = null;
                EnableBackgroundExecution();
                pendingHostScreenAfterJoin = !host;
                if (host)
                {
                    network.LobbyName = lobbyName;
                    network.LobbyMapName = SelectedGameMode == 1 ? "MUSEUM / CHESS" : SecretMissionCatalog.SceneName(startMissionNumber);
                    SessionDifficulty = Mathf.Clamp(sessionDifficultyConfig.Value, 0, 4);
                    CooperativeMode = Mathf.Clamp(cooperativeModeConfig.Value, 0, 2);
                }
                SceneLoadPatch.ResetSession();
                // Both processes usually share one Steam name; keep them apart in the HUD.
                network.StartLocalTest(host, host ? playerName : playerName + " (local)");
                if (host) SessionDifficultyOverride.Apply(SessionDifficulty);
                status = host ? "LOCAL TEST host ready. Open a second game and press LOCAL JOIN." : "LOCAL TEST: connecting to 127.0.0.1...";
                ShowTerminalScreen(0);
            }
            catch (Exception error)
            {
                pendingHostScreenAfterJoin = false;
                status = (host ? "LOCAL HOST failed: " : "LOCAL JOIN failed (is a LOCAL HOST running?): ") + error.Message;
                Logger.LogWarning(status);
                if (!network.IsRunning) RestoreBackgroundExecution();
            }
        }
#endif

        private async void JoinSteamRoom(DiscoveredLobby room, string resume = null)
        {
            if (steamStartPending || steamSearchPending || network.IsRunning) return;
            if (resume == null) { CancelReconnect(); sessionRoom = room; sessionRoomPassword = password; }
            steamStartPending = true;
            var operation = ++steamOperationGeneration;
            try
            {
                EnableBackgroundExecution();
                await EnsureSteam();
                if (operation != steamOperationGeneration) return;
                SceneLoadPatch.ResetSession();
                await network.StartSteamClientAsync(steamRuntime, steamLobbies, room.SteamLobbyId, playerName, password, resume);
                pendingHostScreenAfterJoin = resume == null;
                status = "Connecting through P2P...";
            }
            catch (Exception error)
            {
                if (operation != steamOperationGeneration) return;
                pendingHostScreenAfterJoin = false;
                status = "P2P join failed: " + error.Message;
                Logger.LogWarning(status);
                if (resume != null) return;
                ShowSteamConnectionFailure(status);
                if (!network.IsRunning) RestoreBackgroundExecution();
            }
            finally { steamStartPending = false; }
        }
        private void DisposeSteam()
        {
            Steamworks.SteamFriends.OnGameLobbyJoinRequested -= SteamInviteRequested;
            steamSearchGeneration++;
            steamLobbies?.Dispose();
            steamLobbies = null;
            steamRuntime?.Dispose();
            steamRuntime = null;
        }
    }
}

