namespace Warhost.Sim
{
    public enum Formation : byte
    {
        Wide = 0,
        Deep = 1,
        Wedge = 2,
        /// <summary>
        /// No ranks or files at all: a loose crowd filling a rough circle. What a group
        /// the player has gathered by selecting soldiers stands in.
        /// </summary>
        Mob = 3,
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
        /// <summary>Tell a barracks or archery range to keep training while there is gold. Regiment is the building, X is 1 or 0.</summary>
        AutoTrain = 7,
        /// <summary>Tell a barracks or archery range where to send soldiers. Regiment is the building, X a regiment or -1 for home.</summary>
        Rally = 8,
        /// <summary>Pay for ranged archers at an archery range. Regiment is the building, X how many.</summary>
        TrainArchers = 9,
        /// <summary>Pay for mounted riders at a stables. Regiment is the building, X how many.</summary>
        TrainRiders = 10,
        /// <summary>
        /// Tell a barracks, archery range or stables to form its new soldiers up at a place
        /// on the map. Regiment is the building, X and Y the place. Rally with -1 sends them
        /// home again.
        /// </summary>
        RallyPoint = 11,
        /// <summary>
        /// Give the match up: the side counts as defeated from this tick, as if its
        /// headquarters had fallen. What a player who surrenders or leaves an online match
        /// sends (the server sends it for one whose connection is lost for good). Its
        /// soldiers and buildings stay where they are.
        /// </summary>
        Resign = 12,
        /// <summary>Tear down one of the player's own non-HQ buildings, freeing its plot and refunding 50% of its cost plus queued training gold. Regiment is the building id.</summary>
        Demolish = 13,
        /// <summary>Stand guard in place (aggressive stance): sets AttackMove at the current anchor so soldiers engage and pursue nearby enemies and return to their post.</summary>
        Guard = 14,
        /// <summary>Upgrade one of the player's own working Tier 1 barracks to Tier 2. Regiment is the building id.</summary>
        UpgradeBarracks = 15,
        /// <summary>Pay for Tier 2 heavy footsoldiers at a Tier 2 barracks. Regiment is the building, X how many.</summary>
        TrainGuards = 16,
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
        /// <summary>
        /// For Move, AttackMove and Hold given to soldiers picked by hand, not to a
        /// regiment: the soldiers (rows in the soldier arrays). The sim gathers them into
        /// one group and gives that group the order. Null for an order to a regiment.
        /// Treat as read-only once the command is queued.
        /// </summary>
        public int[]? Soldiers;
        /// <summary>
        /// For Move and AttackMove: do this after whatever the group is already doing and
        /// has already been told to do next, instead of dropping those for it.
        /// </summary>
        public bool Queued;

        /// <summary>
        /// An order to a hand-picked set of soldiers. They become one group: see
        /// <c>Simulation.Regroup</c>.
        /// </summary>
        public static Command ToSoldiers(int tick, byte player, int sequence, CommandType type, int[] soldiers, Fix x, Fix y)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = type;
            c.Regiment = -1;
            c.X = x.Raw;
            c.Y = y.Raw;
            c.Soldiers = soldiers;
            return c;
        }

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

        public static Command Guard(int tick, byte player, int sequence, int regiment)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.Guard;
            c.Regiment = (short)regiment;
            return c;
        }

        public static Command Demolish(int tick, byte player, int sequence, int building)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.Demolish;
            c.Regiment = (short)building;
            return c;
        }

        public static Command UpgradeBarracks(int tick, byte player, int sequence, int building)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.UpgradeBarracks;
            c.Regiment = (short)building;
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

        /// <summary>For Train, TrainArchers, AutoTrain and Rally: an order to one barracks or archery range with one number.</summary>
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

        /// <summary>A rally waypoint: one training building's new soldiers are to form up at this place.</summary>
        public static Command RallyPoint(int tick, byte player, int sequence, int building, Fix x, Fix y)
        {
            Command c = default;
            c.Tick = tick;
            c.Player = player;
            c.Sequence = sequence;
            c.Type = CommandType.RallyPoint;
            c.Regiment = (short)building;
            c.X = x.Raw;
            c.Y = y.Raw;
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
