using Steamworks;
using UnityEngine;
using UnityEngine.UI;
namespace ULTRAKILL.Bloodlink.Core
{
    public sealed partial class BloodlinkPlugin
    {
        // Offline replays know their players only from the recorded identities.
        private bool TryGetAvatarSteamId(uint player, out ulong id) =>
            replayActive ? TryGetReplaySteamId(player, out id) : terminalSteamIds.TryGetValue(player, out id) && id != 0;
        internal async void LoadWorldAvatar(uint player, RawImage target)
        {
            if (!SteamClient.IsValid || target == null || !TryGetAvatarSteamId(player, out var id)) return;
            try
            {
                if (terminalAvatars.TryGetValue(id,out var cached)) { target.texture = cached; target.color = Color.white; return; }
                var generation = terminalProfileGeneration;
                var picture = await SteamFriends.GetMediumAvatarAsync(id);
                if (!picture.HasValue || target == null || generation != terminalProfileGeneration || !(network.IsConnected || replayActive)) return;
                if (!terminalAvatars.TryGetValue(id,out cached))
                {
                    cached = new Texture2D((int)picture.Value.Width,(int)picture.Value.Height,TextureFormat.RGBA32,false);
                    cached.LoadRawTextureData(picture.Value.Data); cached.Apply(); terminalAvatars[id] = cached;
                }
                target.texture = cached; target.color = Color.white;
            }
            catch (System.Exception error) { Logger.LogWarning("World avatar: " + error.Message); }
        }
    }
}
