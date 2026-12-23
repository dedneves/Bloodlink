using System;
using System.IO;
using System.Text;
using HarmonyLib;
using ULTRAKILL.Bloodlink.Core;
using ULTRAKILL.Bloodlink.Networking;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Levels
{
    // AbruptLevelChanger and OptionsManager level changes are authored scene
    // triggers (Fraud flight sequence, intermissions, secrets). Any participant
    // may reach one: clients request the host, the host validates the requester
    // and performs the load through SceneHelper.LoadSceneAsync so the multiplayer
    // transition coordinator moves everyone together. A client never loads a
    // scene on its own, and the host never uses the direct SceneManager.LoadScene
    // path that would strand every client.
    internal static class SceneChangeAuthority
    {
        internal const byte KindAbrupt = 0, KindNormal = 1, KindPosition = 2, KindMission = 3, KindSaved = 4;
        private static readonly ReliableEventSequenceTracker sequences = new ReliableEventSequenceTracker();
        private static readonly DamageRequestRateLimiter rate = new DamageRequestRateLimiter(1, 0.34f);
        private static uint sequence;
        private static BloodlinkPlugin Plugin => BloodlinkPlugin.Instance;

        internal static void Reset() { sequences.Clear(); rate.Clear(); sequence = 0; }
        internal static void Forget(uint id) { sequences.Remove(id); rate.Remove(id); }

        // Called from the trigger patches. Returns true when the original native
        // call must be suppressed (a client forwarded the request to the host).
        internal static bool SuppressForClient(byte kind, string scene, int mission)
        {
            var plugin = Plugin;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) return false;
            Request(kind, scene, mission);
            return true;
        }

        private static void Request(byte kind, string scene, int mission)
        {
            var plugin = Plugin;
            if (plugin == null || !plugin.IsConnected || plugin.IsHost) return;
            unchecked { if (++sequence == 0) sequence = 1; }
            try
            {
                plugin.Network.SendToHost(MessageType.SceneChangeRequest, SceneChangeCodec.Encode(plugin.Network.LocalPlayerId, sequence, kind, scene, mission));
            }
            catch (Exception error) { Debug.LogWarning("Bloodlink scene change request failed: " + error.Message); }
        }

        internal static void ReceiveRequest(uint sender, byte[] payload, NetworkService network)
        {
            if (network == null || !network.IsHost || !network.IsConnected) return;
            uint player; uint seq; byte kind; string scene; int mission;
            if (!SceneChangeCodec.Decode(payload, out player, out seq, out kind, out scene, out mission)) return;
            if (sender != player || !network.Players.ContainsKey(sender) ||
                !network.HasFreshPlayerSnapshot(sender, .75f) || !SceneLoadPatch.CanDriveMechanisms(sender)) return;
            if (!rate.TryAccept(sender, Time.unscaledTime) || !sequences.TryAccept(sender, seq)) return;
            if (!string.IsNullOrEmpty(SceneHelper.PendingScene) || SceneLoadPatch.IsTransitionInProgress) return;
            PlayerSnapshot snapshot;
            if (!network.Players.TryGetValue(sender, out snapshot) || snapshot == null || snapshot.Health == 0 || (snapshot.MovementFlags & 4) != 0) return;
            if (!AuthoredSceneChange.Allows(kind, scene, mission, snapshot.Position))
            {
                Plugin?.LogLevelTransition("Scene change request without a matching button near player " + sender + " (kind " + kind + ", target " + scene + ").");
                return;
            }
            var plugin = Plugin;
            if (plugin == null) return;
            try
            {
                switch (kind)
                {
                    case KindAbrupt:
                    case KindNormal:
                    case KindPosition:
                        if (!plugin.AuthorizesSceneDestination(scene)) return;
                        SceneHelper.LoadSceneAsync(SceneHelper.SanitizeLevelPath(scene));
                        break;
                    case KindMission:
                        if (!SecretMissionCatalog.IsValid(mission)) return;
                        SceneHelper.LoadSceneAsync(SecretMissionCatalog.SceneName(mission));
                        break;
                    case KindSaved:
                        var saved = MonoSingleton<PreviousMissionSaver>.Instance;
                        int target;
                        if (saved != null) { target = saved.previousMission; UnityEngine.Object.Destroy(saved.gameObject); }
                        else target = GameProgressSaver.GetProgress(MonoSingleton<PrefsManager>.Instance.GetInt("difficulty"));
                        if (!SecretMissionCatalog.IsValid(target)) return;
                        SceneHelper.LoadSceneAsync(SecretMissionCatalog.SceneName(target));
                        break;
                    default:
                        return;
                }
                plugin.LogLevelTransition("Host scene change authorized for player " + sender + " (kind " + kind + ", target " +
                    (kind == KindMission ? SecretMissionCatalog.SceneName(mission) : scene ?? "(saved)") + ").");
            }
            catch (Exception error)
            {
                plugin.LogLevelTransition("Scene change request rejected: " + error.Message);
            }
        }

    }

    [HarmonyPatch(typeof(AbruptLevelChanger), nameof(AbruptLevelChanger.AbruptChangeLevel))]
    internal static class AbruptLevelChangePatch
    { private static bool Prefix(string levelname) => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindAbrupt, levelname, 0); }
    [HarmonyPatch(typeof(AbruptLevelChanger), nameof(AbruptLevelChanger.NormalChangeLevel))]
    internal static class NormalLevelChangePatch
    { private static bool Prefix(string levelname) => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindNormal, levelname, 0); }
    [HarmonyPatch(typeof(AbruptLevelChanger), nameof(AbruptLevelChanger.PositionChangeLevel))]
    internal static class PositionLevelChangePatch
    { private static bool Prefix(string levelname) => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindPosition, levelname, 0); }
    [HarmonyPatch(typeof(AbruptLevelChanger), nameof(AbruptLevelChanger.GoToLevel))]
    internal static class GoToLevelPatch
    { private static bool Prefix(int missionNumber) => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindMission, null, missionNumber); }
    [HarmonyPatch(typeof(AbruptLevelChanger), nameof(AbruptLevelChanger.GoToSavedLevel))]
    internal static class GoToSavedLevelPatch
    { private static bool Prefix() => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindSaved, null, 0); }
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.ChangeLevel))]
    internal static class OptionsChangeLevelPatch
    { private static bool Prefix(string levelname) => !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindNormal, levelname, 0); }
    [HarmonyPatch(typeof(OptionsManager), nameof(OptionsManager.ChangeLevelWithPosition))]
    internal static class OptionsChangeLevelWithPositionPatch
    {
        // The native implementation calls SceneManager.LoadScene directly, which
        // would bypass the multiplayer transition entirely even for the host.
        private static bool Prefix(string levelname)
        {
            var plugin = BloodlinkPlugin.Instance;
            if (plugin == null || !plugin.IsConnected) return true;
            if (!plugin.IsHost) return !SceneChangeAuthority.SuppressForClient(SceneChangeAuthority.KindPosition, levelname, 0);
            try
            {
                if (Application.CanStreamedLevelBeLoaded(levelname)) SceneHelper.LoadSceneAsync(levelname);
                else SceneHelper.LoadSceneAsync("Main Menu");
            }
            catch (Exception error) { plugin.LogLevelTransition("Host positioned scene change failed: " + error.Message); }
            return false;
        }
    }
}
