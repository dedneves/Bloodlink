using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Steamworks;

namespace ULTRAKILL.Bloodlink.Networking
{
    public sealed class SteamRuntime : IDisposable
    {
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private bool relayAccessStarted;
        public bool IsReady => SteamClient.IsValid;
        internal double Seconds => clock.Elapsed.TotalSeconds;
        public Task SignInAsync(string ignored)
        {
            if (!SteamClient.IsValid) throw new InvalidOperationException("Steam is unavailable. Launch ULTRAKILL through Steam while signed in.");
            if (!relayAccessStarted)
            {
                SteamNetworkingUtils.InitRelayNetworkAccess(); relayAccessStarted = true;
                // Steam's defaults (512 KB buffer, 256 KB/s) stall a level baseline,
                // and 10 s is short for a first relay connection.
                SteamNetworkingUtils.SendBufferSize = 4 * 1024 * 1024;
                SteamNetworkingUtils.SendRateMax = 1024 * 1024;
                SteamNetworkingUtils.ConnectionTimeout = 20000;
            }
            return Task.CompletedTask;
        }
        // ULTRAKILL owns Steam initialization, callbacks and shutdown.
        public void Tick() { }
        public async Task Await(Task task, string action)
        {
            if (await Task.WhenAny(task, Task.Delay(35000)) != task) throw new TimeoutException("Steam " + action + " timed out.");
            await task;
        }
        public async Task<T> Await<T>(Task<T> task, string action)
        {
            await Await((Task)task, action);
            return await task;
        }
        public void Dispose() { }
    }
}
