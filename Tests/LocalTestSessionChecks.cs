using System.Linq;
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Threading;

// Drives two NetworkService instances from the LocalTest build through the
// real 127.0.0.1 transport: host start, client join, Hello/Welcome, roster.
internal sealed class ChatSink
{
    public uint Sender; public string Type; public byte[] Payload;
    public void On<T>(uint sender, T type, byte[] payload) { if (type.ToString() == "ChatMessage") { Sender = sender; Type = type.ToString(); Payload = payload; } }
}

internal static class LocalTestSessionChecks
{
    private static readonly string Game = Environment.GetEnvironmentVariable("BLOODLINK_GAME_DIR") ?? @"C:\Program Files (x86)\Steam\steamapps\common\ULTRAKILL";
    private static int checks;
    private static void Check(bool value, string why) { checks++; if (!value) throw new Exception(why); }
    private static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (var folder in new[] { Path.Combine(Game, "ULTRAKILL_Data", "Managed"), Path.Combine(Game, "BepInEx", "core") })
            { var path = Path.Combine(folder, file); if (File.Exists(path)) return Assembly.LoadFrom(path); }
            return null;
        };
        var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var type = assembly.GetType("ULTRAKILL.Bloodlink.Networking.NetworkService", true);
        var start = type.GetMethod("StartLocalTest");
        Check(start != null && assembly.GetType("ULTRAKILL.Bloodlink.Networking.LoopbackTransport") != null, "LocalTest build contains the local entry point");
        var update = type.GetMethod("Update", new[] { typeof(float), assembly.GetType("ULTRAKILL.Bloodlink.Networking.NetworkService").Assembly.GetType("UnityEngine.Vector3") ?? Type.GetType("UnityEngine.Vector3, UnityEngine.CoreModule"), Type.GetType("UnityEngine.Quaternion, UnityEngine.CoreModule"), Type.GetType("UnityEngine.Vector3, UnityEngine.CoreModule") });
        var vector = Type.GetType("UnityEngine.Vector3, UnityEngine.CoreModule"); var quaternion = Type.GetType("UnityEngine.Quaternion, UnityEngine.CoreModule");
        object zero = Activator.CreateInstance(vector), identity = Activator.CreateInstance(quaternion, 0f, 0f, 0f, 1f);
        object host = Activator.CreateInstance(type), client = Activator.CreateInstance(type);
        try
        {
            start.Invoke(host, new object[] { true, "Host", null });
            start.Invoke(client, new object[] { false, "Client", null });
            var connected = type.GetProperty("IsConnected"); var players = type.GetProperty("Players");
            var until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until)
            {
                update.Invoke(host, new[] { (object).016f, zero, identity, zero });
                update.Invoke(client, new[] { (object).016f, zero, identity, zero });
                if ((bool)connected.GetValue(client) && ((ICollection)players.GetValue(host)).Count == 2) break;
                Thread.Sleep(5);
            }
            Check((bool)connected.GetValue(host), "host is connected");
            Check((bool)connected.GetValue(client), "client completed the handshake over 127.0.0.1");
            Check(((ICollection)players.GetValue(host)).Count == 2, "host roster contains the local client");
            Check(((ICollection)players.GetValue(client)).Count >= 1, "client roster contains its assigned player");

            // A client that joined from the menu reported weapon mask 0 first. The host
            // must still accept the real loadout reported once the level loads.
            var fullUpdate = type.GetMethods().First(m => m.Name == "Update" && m.GetParameters().Length == 15);
            var revolverMask = 1UL; // slot 1, variation 0
            until = DateTime.UtcNow.AddSeconds(3);
            ulong accepted = 0; byte acceptedSlot = 0;
            while (DateTime.UtcNow < until)
            {
                update.Invoke(host, new[] { (object).016f, zero, identity, zero });
                fullUpdate.Invoke(client, new object[] { .016f, zero, identity, zero, (byte)8, (byte)1, (byte)0, 100, identity, "Revolver", revolverMask, true, 0, 0f, false });
                var hostPlayers = (IDictionary)players.GetValue(host);
                if (hostPlayers.Contains(2u))
                {
                    var snapshot = hostPlayers[2u];
                    accepted = (ulong)snapshot.GetType().GetField("WeaponInventoryMask").GetValue(snapshot);
                    acceptedSlot = (byte)snapshot.GetType().GetField("WeaponSlot").GetValue(snapshot);
                    if (accepted == revolverMask && acceptedSlot == 1) break;
                }
                Thread.Sleep(5);
            }
            Check(accepted == revolverMask, "host adopts the client's weapon loadout after an initial empty (menu) report");
            Check(acceptedSlot == 1, "host shows the client's equipped weapon instead of forcing it unarmed");

            // Room chat over the local connection (sessions without a Steam lobby).
            var codec = assembly.GetType("ULTRAKILL.Bloodlink.Networking.ChatMessageCodec", true);
            var messageType = assembly.GetType("ULTRAKILL.Bloodlink.Networking.MessageType", true);
            var chatType = Enum.Parse(messageType, "ChatMessage");
            var encode = codec.GetMethod("Encode"); var decode = codec.GetMethod("Decode");
            var payload = (byte[])encode.Invoke(null, new object[] { 0u, "olá  host\n" });
            var roundTrip = new object[] { payload, null, null }; decode.Invoke(null, roundTrip);
            Check((uint)roundTrip[1] == 0u && (string)roundTrip[2] == "olá  host", "chat codec round-trips UTF-8 and strips control characters");
            bool rejected = false;
            try { decode.Invoke(null, new object[] { new byte[] { 0, 0, 0, 0, 2, 0, 0x41 }, null, null }); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { rejected = true; }
            Check(rejected, "chat codec rejects a truncated payload");
            rejected = false;
            try { encode.Invoke(null, new object[] { 0u, "   " }); }
            catch (TargetInvocationException e) when (e.InnerException is ArgumentException) { rejected = true; }
            Check(rejected, "chat codec rejects empty text");

            string received = null; uint receivedSender = 0;
            var evt = type.GetEvent("MessageReceived");
            var handlerType = evt.EventHandlerType;
            var target = new ChatSink();
            var handler = Delegate.CreateDelegate(handlerType, target, typeof(ChatSink).GetMethod(nameof(ChatSink.On)).MakeGenericMethod(messageType));
            evt.AddEventHandler(host, handler);
            Check((bool)type.GetMethod("SendToHost").Invoke(client, new[] { chatType, (object)payload }), "client queues a chat message to the host");
            until = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < until && target.Payload == null)
            {
                update.Invoke(host, new[] { (object).016f, zero, identity, zero });
                update.Invoke(client, new[] { (object).016f, zero, identity, zero });
                Thread.Sleep(5);
            }
            if (target.Payload != null && target.Type == chatType.ToString())
            {
                var back = new object[] { target.Payload, null, null }; decode.Invoke(null, back);
                received = (string)back[2]; receivedSender = target.Sender;
            }
            Check(received == "olá  host", "host receives the client's chat text over 127.0.0.1");
            Check(receivedSender == 2u, "host attributes the chat message to the client's player id");

            // A real broken socket: the client learns it lost the line and comes back
            // to the same player id, with the loadout the host had for it.
            var line = type.GetField("steamTransport", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(host);
            line.GetType().GetMethod("Disconnect").Invoke(line, new object[] { 2, false });
            var take = type.GetMethod("TakeLostSession"); string token = null;
            until = DateTime.UtcNow.AddSeconds(3);
            while (DateTime.UtcNow < until && token == null)
            {
                update.Invoke(host, new[] { (object).016f, zero, identity, zero });
                update.Invoke(client, new[] { (object).016f, zero, identity, zero });
                var lost = new object[] { null }; if ((bool)take.Invoke(client, lost)) token = (string)lost[0];
                Thread.Sleep(5);
            }
            Check(token != null && !(bool)connected.GetValue(client), "a broken line ends the client session and hands out its seat");
            start.Invoke(client, new object[] { false, "Client", token });
            until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until && !((bool)connected.GetValue(client) && ((ICollection)players.GetValue(host)).Count == 2))
            {
                update.Invoke(host, new[] { (object).016f, zero, identity, zero });
                update.Invoke(client, new[] { (object).016f, zero, identity, zero });
                Thread.Sleep(5);
            }
            Check((bool)connected.GetValue(client) && (uint)type.GetProperty("LocalPlayerId").GetValue(client) == 2u, "the client returns to its original player id");
            var returned = ((IDictionary)players.GetValue(host))[2u];
            Check((ulong)returned.GetType().GetField("WeaponInventoryMask").GetValue(returned) == revolverMask, "the host keeps the returning player's loadout");
        }
        finally { type.GetMethod("Stop").Invoke(client, null); type.GetMethod("Stop").Invoke(host, null); }
        Console.WriteLine($"PASS: {checks} local test session checks (host + client NetworkService over 127.0.0.1). Unity and Steam not started.");
    }
}
