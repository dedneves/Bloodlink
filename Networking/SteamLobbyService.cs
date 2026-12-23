using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Steamworks;
using Steamworks.Data;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class SteamRoom
    {
        public string Id, Name, HostName, Map;
        public int Players, Limit;
        public bool Password;
    }

    public sealed class SteamLobbyService : IDisposable
    {
        private Lobby? current;
        private int generation;
        private readonly HashSet<ulong> banned = new HashSet<ulong>();
        internal const string Product = "BLOODLINK-STEAM";
        internal static string Build => Core.BloodlinkPlugin.PluginVersion;
        internal static bool Compatible(Lobby lobby) => lobby.GetData("mod") == Product &&
            lobby.GetData("protocol") == NetworkMessage.CurrentProtocolVersion.ToString(CultureInfo.InvariantCulture) && lobby.GetData("build") == Build;
        public string CurrentLobbyId => current?.Id.ToString();
        internal SteamId Owner
        {
            get
            {
                if (!current.HasValue) return default;
                try { return current.Value.Owner.Id; } catch { return default; }
            }
        }
        public bool IsOwner => current.HasValue && Owner == SteamClient.SteamId;
        public event Action<ulong, string, string> ChatReceived;
        public bool HasRoom => current.HasValue;
        public SteamLobbyService(SteamRuntime runtime) { SteamMatchmaking.OnChatMessage += ReceiveChat; }
        private void ReceiveChat(Lobby lobby, Friend sender, string text)
        {
            if (!current.HasValue || lobby.Id != current.Value.Id || !Contains(sender.Id) || string.IsNullOrWhiteSpace(text) || text.Length > 240) return;
            ChatReceived?.Invoke(sender.Id.Value, sender.Name, text);
        }
        public bool SendChat(string text) => current.HasValue && !string.IsNullOrWhiteSpace(text) && text.Length <= 240 && current.Value.SendChatString(text);
        public async Task CreateAsync(string name, string host, string map, int limit, bool visible, bool password)
        {
            Close(); var epoch = generation;
            var created = await SteamMatchmaking.CreateLobbyAsync(Math.Max(2, Math.Min(4, limit)));
            if (!created.HasValue) throw new InvalidOperationException("Steam could not create a lobby.");
            if (epoch != generation) { created.Value.Leave(); throw new OperationCanceledException(); }
            current = created;
            var lobby = current.Value;
            if (!lobby.SetData("mod", Product) || !lobby.SetData("protocol", NetworkMessage.CurrentProtocolVersion.ToString(CultureInfo.InvariantCulture)) || !lobby.SetData("build", Build))
            { Close(); throw new InvalidOperationException("Steam could not publish room compatibility data."); }
            await UpdateMetadataAsync(name, host, map, password);
            if (!(visible ? lobby.SetPublic() : lobby.SetInvisible()) || !lobby.SetJoinable(true))
            { Close(); throw new InvalidOperationException("Steam could not publish the room."); }
        }
        public Task UpdateMetadataAsync(string name, string host, string map, bool password)
        {
            if (!IsOwner) return Task.CompletedTask;
            var lobby = current.Value;
            foreach (var pair in new[] { ("name", name), ("host", host), ("map", map), ("password", password ? "1" : "0") })
                if (!lobby.SetData(pair.Item1, (pair.Item2 ?? "").Substring(0, Math.Min(128, (pair.Item2 ?? "").Length))))
                    throw new InvalidOperationException("Steam could not update room metadata.");
            return Task.CompletedTask;
        }
        public async Task<IReadOnlyList<SteamRoom>> SearchAsync()
        {
            var rooms = await SteamMatchmaking.LobbyList.FilterDistanceWorldwide().WithKeyValue("mod", Product)
                .WithKeyValue("build", Build).WithMaxResults(50).RequestAsync();
            return (rooms ?? Array.Empty<Lobby>()).Where(Compatible).Select(lobby => new SteamRoom {
                Id = lobby.Id.ToString(), Name = lobby.GetData("name"), HostName = lobby.GetData("host"), Map = lobby.GetData("map"),
                Players = lobby.MemberCount, Limit = lobby.MaxMembers, Password = lobby.GetData("password") == "1" }).ToArray();
        }
        public async Task JoinAsync(string id)
        {
            if (!ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value == 0)
                throw new InvalidOperationException("Enter a numeric Steam room code.");
            Close(); var epoch = generation;
            var joined = await SteamMatchmaking.JoinLobbyAsync((SteamId)value);
            if (!joined.HasValue) throw new InvalidOperationException("Steam room is unavailable, private, or full.");
            var lobby = joined.Value;
            if (epoch != generation) { lobby.Leave(); throw new OperationCanceledException(); }
            if (!Compatible(lobby) || lobby.Owner.Id == SteamClient.SteamId)
            { lobby.Leave(); throw new InvalidOperationException("Room uses a different Bloodlink build or belongs to this Steam account."); }
            current = lobby;
        }
        internal bool Contains(SteamId user) => current.HasValue && !banned.Contains(user.Value) && current.Value.Members.Any(m => m.Id == user);
        internal HashSet<SteamId> Members() => current.HasValue ? new HashSet<SteamId>(current.Value.Members.Select(m => m.Id)) : new HashSet<SteamId>();
        internal bool IsBanned(SteamId user) => banned.Contains(user.Value);
        internal void Ban(SteamId user) { if (IsOwner) banned.Add(user.Value); }
        public void Close()
        {
            generation++;
            if (current.HasValue)
            {
                var lobby = current.Value;
                try { if (IsOwner) lobby.SetJoinable(false); } catch { }
                try { lobby.Leave(); } catch { }
            }
            current = null; banned.Clear();
        }
        public void Dispose() { SteamMatchmaking.OnChatMessage -= ReceiveChat; Close(); }
    }
}
