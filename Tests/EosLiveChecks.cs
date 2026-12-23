using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ULTRAKILL.Bloodlink.Networking;

internal static partial class Program
{
    private static void EosLiveChecks()
    {
        var sdk = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../Dependencies/EOS"));
        using (var runtime = new EosRuntime(EosConfiguration.Load(EosConfiguration.DefaultPath), sdk))
        {
            var signIn = runtime.SignInAsync("Bloodlink EOS Check");
            var clock = Stopwatch.StartNew();
            while (!signIn.IsCompleted && clock.Elapsed.TotalSeconds < 45) { runtime.Tick(); Thread.Sleep(10); }
            if (!signIn.IsCompleted) throw new TimeoutException("EOS live Connect login did not finish within 45 seconds.");
            signIn.GetAwaiter().GetResult();
            Assert(runtime.IsReady, "real EOS SDK Connect device login succeeds");
            Console.WriteLine("PASS: real EOS Connect login (game not launched; credentials not printed)");
            using (var lobbies = new EosLobbyService(runtime))
            {
                NetworkService activeNetwork = null;
                Action<System.Threading.Tasks.Task> pump = task =>
                {
                    var timeout = Stopwatch.StartNew();
                    while (!task.IsCompleted && timeout.Elapsed.TotalSeconds < 40)
                    {
                        // Match the actual plugin tick handoff during lobby creation.
                        if (activeNetwork == null || !activeNetwork.IsEosTransportReady) runtime.Tick();
                        activeNetwork?.Update(0.01f, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity, UnityEngine.Vector3.zero);
                        Thread.Sleep(10);
                    }
                    if (!task.IsCompleted) throw new TimeoutException("EOS live lobby operation timed out.");
                    task.GetAwaiter().GetResult();
                };
                using (var network = new NetworkService())
                {
                activeNetwork = network;
                network.LobbyName = "Bloodlink validation";
                network.LobbyMapName = "Main Menu";
                var startup = network.StartEosHostAsync(runtime, lobbies, 2, "SDK test", "", true);
                // Settings can change while the create-lobby callback is pending.
                // Network sends must remain harmless before P2P exists.
                network.BroadcastReliable(MessageType.PlayerMovementRule, PlayerMovementRuleCodec.Encode(1f));
                network.BroadcastUnreliable(MessageType.Ping, new byte[8]);
                pump(startup);
                Assert(network.IsEosSession && network.IsConnected && network.IsHost, "real EOS P2P host transport initializes");
                Assert(lobbies.IsOwner && !string.IsNullOrEmpty(lobbies.CurrentLobbyId), "real EOS lobby created");
                Console.WriteLine("PASS: real EOS lobby metadata and P2P host setup");
                var indexed = false;
                for (var attempt = 0; attempt < 6 && !indexed; attempt++)
                {
                    var wait = Stopwatch.StartNew();
                    while (wait.Elapsed.TotalSeconds < 3) { network.Update(0.01f, UnityEngine.Vector3.zero, UnityEngine.Quaternion.identity, UnityEngine.Vector3.zero); Thread.Sleep(10); }
                    var search = lobbies.SearchAsync(); pump(search);
                    indexed = System.Linq.Enumerable.Any(search.Result, room => room.Id == lobbies.CurrentLobbyId);
                }
                Assert(indexed, "new EOS room appears in actual public search after indexing");
                Console.WriteLine("PASS: own EOS room discovered through real public search");
                activeNetwork = null;
                }
            }
            var cleanup = Stopwatch.StartNew();
            while (cleanup.Elapsed.TotalSeconds < 2) { runtime.Tick(); Thread.Sleep(10); }
        }
    }
}
