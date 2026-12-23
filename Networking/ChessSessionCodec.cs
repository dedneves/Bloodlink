using System;
using System.IO;
using System.Text;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal enum ChessAction : byte { StartRequest = 1, MoveRequest = 2, SyncRequest = 3, State = 4, Stop = 5 }
    internal struct ChessMoveCommand
    {
        internal byte From, To, Promotion;
        internal ChessMoveCommand(byte from, byte to, byte promotion) { From = from; To = to; Promotion = promotion; }
    }
    internal sealed class ChessSessionPacket
    {
        internal ChessAction Action;
        internal string Scene;
        internal uint Session, White, Black;
        internal ushort Ply;
        internal ChessMoveCommand[] Moves = Array.Empty<ChessMoveCommand>();
    }
    internal static class ChessSessionCodec
    {
        internal const int MaximumMoves = 1024;
        internal static byte[] Encode(ChessSessionPacket packet)
        {
            Validate(packet);
            using (var stream = new MemoryStream()) using (var writer = new BinaryWriter(stream))
            {
                writer.Write((byte)packet.Action);
                var scene = Encoding.UTF8.GetBytes(packet.Scene); writer.Write((byte)scene.Length); writer.Write(scene);
                writer.Write(packet.Session); writer.Write(packet.White); writer.Write(packet.Black); writer.Write(packet.Ply);
                writer.Write((ushort)packet.Moves.Length);
                foreach (var move in packet.Moves) { writer.Write(move.From); writer.Write(move.To); writer.Write(move.Promotion); }
                return stream.ToArray();
            }
        }
        internal static ChessSessionPacket Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 18 || bytes.Length > 3300) throw new InvalidDataException("Invalid chess packet length.");
            using (var stream = new MemoryStream(bytes, false)) using (var reader = new BinaryReader(stream))
            {
                var packet = new ChessSessionPacket { Action = (ChessAction)reader.ReadByte() };
                var length = reader.ReadByte();
                packet.Scene = new UTF8Encoding(false, true).GetString(reader.ReadBytes(length));
                packet.Session = reader.ReadUInt32(); packet.White = reader.ReadUInt32(); packet.Black = reader.ReadUInt32(); packet.Ply = reader.ReadUInt16();
                var count = reader.ReadUInt16();
                if (count > MaximumMoves || stream.Length - stream.Position != count * 3) throw new InvalidDataException("Invalid chess moves.");
                packet.Moves = new ChessMoveCommand[count];
                for (var i = 0; i < count; i++) packet.Moves[i] = new ChessMoveCommand(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                Validate(packet); return packet;
            }
        }
        private static void Validate(ChessSessionPacket packet)
        {
            if (packet == null || !Enum.IsDefined(typeof(ChessAction), packet.Action) || string.IsNullOrWhiteSpace(packet.Scene) ||
                Encoding.UTF8.GetByteCount(packet.Scene) > 128 || packet.Moves == null || packet.Moves.Length > MaximumMoves || packet.Ply > MaximumMoves)
                throw new InvalidDataException("Invalid chess state.");
            if (packet.Action == ChessAction.State && (packet.Session == 0 || packet.White == 0 || packet.Black == 0 || packet.White == packet.Black || packet.Ply != packet.Moves.Length))
                throw new InvalidDataException("Invalid chess seats/history.");
            if (packet.Action == ChessAction.MoveRequest && (packet.Session == 0 || packet.Moves.Length != 1)) throw new InvalidDataException("Invalid chess move request.");
            foreach (var move in packet.Moves)
                if (move.From > 63 || move.To > 63 || move.From == move.To || move.Promotion < 1 || move.Promotion > 4)
                    throw new InvalidDataException("Invalid chess square/promotion.");
        }
    }
    internal static class ChessTurnPolicy
    {
        internal static bool CanMove(uint sender, uint white, uint black, bool whiteTurn, int expectedPly, int requestedPly) =>
            sender != 0 && sender == (whiteTurn ? white : black) && expectedPly == requestedPly;
    }
}
