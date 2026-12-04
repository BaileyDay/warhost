using Warhost.Sim;

namespace Warhost.Net
{
    /// <summary>
    /// The numbers both ends have to agree on. Change anything about what goes over the
    /// wire and <see cref="Version"/> goes up, so an old game is turned away with a
    /// message instead of misreading a new server.
    /// </summary>
    public static class Protocol
    {
        public const ushort Version = 1;
        public const int DefaultPort = 7420;

        public const int MaxPlayers = 8;
        public const int MaxNameBytes = 48;
        public const int MaxRoomBytes = 32;
        public const int MaxRecipeBytes = 512;
        public const int MaxReasonBytes = 512;

        /// <summary>The longest message a game may send the server. An order for every soldier on the map fits.</summary>
        public const int MaxClientFrame = 128 * 1024;
        /// <summary>The longest message the server sends. Single turns are tiny; this is a ceiling, not a size.</summary>
        public const int MaxServerFrame = 4 * 1024 * 1024;
        public const int MaxSoldiersPerOrder = 40000;
        /// <summary>Orders one player may give in one turn (a twentieth of a second). More than that are dropped.</summary>
        public const int MaxOrdersPerTurn = 64;
    }

    /// <summary>What a message is. Below 32 the game sends; from 32 up the server does.</summary>
    public enum Msg : byte
    {
        /// <summary>First thing a game says: protocol version, which build and data it runs, the player's name.</summary>
        Hello = 1,
        /// <summary>Enter a room by its code, making it if nobody has. In a match already going: come back to your own seat.</summary>
        Join = 2,
        /// <summary>The host's choices for the match: sides, land, how well the computer plays.</summary>
        Options = 3,
        /// <summary>Which people this player will lead.</summary>
        People = 4,
        /// <summary>The host starts the match, with the recipe for the map.</summary>
        Start = 5,
        /// <summary>One order from this player. The server decides the tick it runs on.</summary>
        Order = 6,
        /// <summary>This game's state hash at a tick, for the server to compare with the others'.</summary>
        Hash = 7,
        Ping = 8,
        /// <summary>Leave the room (and give the match up, if one is going) without hanging up.</summary>
        Leave = 9,

        Welcome = 32,
        /// <summary>The server will not have this game, and says why. It hangs up after.</summary>
        Refused = 33,
        /// <summary>Who is in the room and what the host has chosen. Sent whenever any of it changes.</summary>
        Room = 34,
        MatchStart = 35,
        /// <summary>
        /// Every order that runs on one tick, and the news that all ticks up to and
        /// including it are settled: nothing more will ever be added to them.
        /// </summary>
        Turn = 36,
        /// <summary>Two games reported different hashes for this tick.</summary>
        Desync = 37,
        Pong = 38,
        /// <summary>A player lost their connection, came back, or left for good.</summary>
        Player = 39,
    }

    public enum PlayerStatus : byte
    {
        /// <summary>Connection lost. The match waits for them a while.</summary>
        Away = 0,
        Back = 1,
        /// <summary>Gone for good: their side has resigned.</summary>
        Left = 2,
    }

    /// <summary>How an order goes over the wire.</summary>
    public static class CommandCodec
    {
        private const byte FlagQueued = 1, FlagSoldiers = 2;

        /// <summary>
        /// Writes an order. <paramref name="stamped"/> adds who gave it and its sequence
        /// number, which only the server decides: a game sending an order leaves them out.
        /// The tick is never written here; a turn carries one tick for all its orders.
        /// </summary>
        public static void Write(ByteWriter w, in Command c, bool stamped)
        {
            if (stamped)
            {
                w.Byte(c.Player);
                w.VarUInt((uint)c.Sequence);
            }
            w.Byte((byte)c.Type);
            w.U16((ushort)c.Regiment);
            w.I32(c.X);
            w.I32(c.Y);
            w.Byte((byte)c.Formation);
            byte flags = 0;
            if (c.Queued) flags |= FlagQueued;
            if (c.Soldiers != null) flags |= FlagSoldiers;
            w.Byte(flags);
            if (c.Soldiers != null)
            {
                w.VarUInt((uint)c.Soldiers.Length);
                for (int i = 0; i < c.Soldiers.Length; i++) w.VarUInt((uint)c.Soldiers[i]);
            }
        }

        /// <summary>Reads an order. Check <see cref="ByteReader.Failed"/> afterwards.</summary>
        public static Command Read(ref ByteReader r, bool stamped)
        {
            Command c = default;
            if (stamped)
            {
                c.Player = r.Byte();
                c.Sequence = (int)r.VarUInt();
            }
            c.Type = (CommandType)r.Byte();
            c.Regiment = (short)r.U16();
            c.X = r.I32();
            c.Y = r.I32();
            c.Formation = (Formation)r.Byte();
            byte flags = r.Byte();
            c.Queued = (flags & FlagQueued) != 0;
            if ((flags & FlagSoldiers) != 0)
            {
                uint count = r.VarUInt();
                // Every soldier takes at least a byte, so a count beyond what is left is a lie.
                if (r.Failed || count > Protocol.MaxSoldiersPerOrder || count > (uint)r.Remaining)
                {
                    r.Fail();
                    return default;
                }
                int[] soldiers = new int[count];
                for (int i = 0; i < soldiers.Length; i++) soldiers[i] = (int)r.VarUInt();
                c.Soldiers = soldiers;
            }
            return c;
        }
    }
}
