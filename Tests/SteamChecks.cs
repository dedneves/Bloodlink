using System;
using System.Linq;
using ULTRAKILL.Bloodlink.Networking;
internal static partial class Program
{
    private static int checks;
    private static void Assert(bool condition, string description)
    { if (!condition) throw new Exception(description); checks++; }
    private static int Main()
    {
        try {
            SteamPacketChecks();
            SecretMissionChecks();
            VoiceChecks();
            VoicePcmBufferChecks();
            NextDestinationChecks();
            NextLevelPredictionChecks();
            ArenaGatePolicyChecks();
            NativeHudGeometryChecks();
            SceneChangeCodecChecks();
            ReplayTimingChecks();
            CoopDeathChecks();
            foreach (var type in new[] { MessageType.EnemySnapshot, MessageType.EnemyDamageState, MessageType.DamageRequest, MessageType.PlayerSnapshot, MessageType.PlayerLifecycle, MessageType.CheckpointEvent, MessageType.RoomStreamState })
            {
                var packet = NetworkMessage.Decode(new NetworkMessage(type, 9, new byte[] { 1, 2 }, 42).Encode());
                Assert(packet.WorldEpoch == 42, "world generation survives framing");
                Assert(WorldEpochPolicy.Accept(type, packet.WorldEpoch, 42), "current-attempt gameplay is accepted");
                Assert(!WorldEpochPolicy.Accept(type, packet.WorldEpoch, 43), "old-attempt gameplay cannot contaminate rebuilt checkpoint");
            }
            Assert(WorldEpochPolicy.Accept(MessageType.PartyRestart, 43, 42), "restart prepare can advance a peer's generation");
            Assert(WorldEpochPolicy.Accept(MessageType.Welcome, 43, 0), "late join adopts current world generation from welcome");
            Assert(SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Chaos", 2)).GameMode == 2, "Chaos mode is shared in session rules");
            Assert(SessionRulesCodec.Decode(SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "Normal", 0)).GameMode == 0, "Normal mode remains distinct from Chaos");
            bool invalidMode = false; try { SessionRulesCodec.Encode(false, 2, 0, 4, true, 1, "bad", 3); } catch { invalidMode = true; }
            Assert(invalidMode, "unknown death modes cannot bypass rules");
            var payload = Enumerable.Range(0, 8192).Select(i => (byte)i).ToArray();
            var message = new NetworkMessage(MessageType.EnemySnapshot, 42, payload);
            var decoded = NetworkMessage.Decode(message.Encode());
            Assert(decoded.Sequence == 42 && decoded.Type == MessageType.EnemySnapshot && decoded.Payload.SequenceEqual(payload), "Steam transport preserves Bloodlink protocol frames");
            var invalid = message.Encode(); invalid[0] ^= 255;
            bool rejected = false; try { NetworkMessage.Decode(invalid); } catch { rejected = true; }
            Assert(rejected, "Invalid protocol header is rejected");
            var source = new byte[SteamPacketAssembler.MaximumFrame];
            var fragments = SteamPacketAssembler.Split(91, source).ToArray();
            var assembler = new SteamPacketAssembler();
            assembler.Accept(2, fragments[0], 0); assembler.RemovePeer(2);
            Assert(assembler.BufferedBytes == 0, "Disconnected player leaves no incomplete state buffered");
            Console.WriteLine("PASS: " + checks + " Steam framing/protocol checks. Steam services and gameplay not launched.");
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
