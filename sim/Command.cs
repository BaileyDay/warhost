namespace Warhost.Sim
{
    public enum Formation : byte
    {
        Wide = 0,
        Deep = 1,
        Wedge = 2,
    }

    public enum RegimentMode : byte
    {
        /// <summary>Go to the target and do not chase. Becomes Hold on arrival.</summary>
        Move = 0,
        /// <summary>Go to the target, but stop and fight anything met on the way.</summary>
        AttackMove = 1,
        /// <summary>Stay put. Fight only what comes close.</summary>
        Hold = 2,
    }

    public enum CommandType : byte
    {
        None = 0,
        Move = 1,
        AttackMove = 2,
        Hold = 3,
        SetFormation = 4,
        /// <summary>Build on the next free plot. X is the <see cref="BuildingKind"/>.</summary>
        Build = 5,
        /// <summary>Pay for soldiers at a barracks. Regiment is the building, X how many.</summary>
        Train = 6,
        /// <summary>Tell a barracks to keep training while there is gold. Regiment is the building, X is 1 or 0.</summary>
        AutoTrain = 7,
        /// <summary>Tell a barracks where to send soldiers. Regiment is the building, X a regiment or -1 for home.</summary>
        Rally = 8,
    }

    /// <summary>
    /// The only way anything outside the sim changes sim state. Commands are applied at
    /// the start of their tick, sorted by (Tick, Player, Sequence).
    /// </summary>
    public struct Command
    {
        public int Tick;
        public byte Player;
        public int Sequence;
        public CommandType Type;
        public short Regiment;
        /// <summary>Target position, raw Fix. Used by Move and AttackMove.</summary>
        public int X;
        public int Y;
        public Formation Formation;

        public static Command Move(int tick, byte player, int sequence, int regiment, Fix x, Fix y, bool attack)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = attack ? CommandType.AttackMove : CommandType.Move;
            c.Regiment = (short)regiment;
            c.X = x.Raw;
            c.Y = y.Raw;
            return c;
        }

        public static Command Hold(int tick, byte player, int sequence, int regiment)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.Hold;
            c.Regiment = (short)regiment;
            return c;
        }

        public static Command Build(int tick, byte player, int sequence, BuildingKind kind)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.Build;
            c.X = (int)kind;
            return c;
        }

        /// <summary>For Train, AutoTrain and Rally: an order to one barracks with one number.</summary>
        public static Command ToBarracks(int tick, byte player, int sequence, CommandType type, int building, int value)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = type;
            c.Regiment = (short)building;
            c.X = value;
            return c;
        }

        public static Command SetFormation(int tick, byte player, int sequence, int regiment, Formation formation)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.SetFormation;
            c.Regiment = (short)regiment;
            c.Formation = formation;
            return c;
        }
    }
}
