namespace Warhost.Sim
{
    public enum BuildingKind : byte
    {
        /// <summary>The town's heart. A side whose headquarters falls is out of the game.</summary>
        Headquarters = 0,
        /// <summary>Trains soldiers for gold and sends them walking to a regiment.</summary>
        Barracks = 1,
    }

    /// <summary>
    /// A building. It stands on a plot, which blocks movement whether the plot is empty,
    /// built on, or in ruins, so the map soldiers path around never changes.
    /// Positions are raw Fix, footprints are in cells.
    /// </summary>
    public struct Building
    {
        // ---- state (hashed) ---------------------------------------------------------------
        /// <summary>Standing. False once destroyed.</summary>
        public bool Alive;
        public byte Team;
        public BuildingKind Kind;
        public int Plot;
        public int Hp, MaxHp;
        /// <summary>Ticks of construction still to go. The building does nothing until this is 0.</summary>
        public int BuildTicksLeft;

        // Barracks only.
        /// <summary>Soldiers paid for and waiting to be trained.</summary>
        public int Queued;
        /// <summary>Ranged archers paid for and waiting to be trained.</summary>
        public int QueuedArchers;
        /// <summary>Keep training for as long as there is gold.</summary>
        public bool AutoTrain;
        public int SpawnCooldown;
        /// <summary>Regiment the soldiers are sent to, or -1 to muster a new regiment outside the town.</summary>
        public int Rally;
        /// <summary>The regiment this barracks is currently mustering at home, or -1.</summary>
        public int MusterRegiment;
        /// <summary>Where that regiment was formed up. If it is no longer standing there, it has marched off.</summary>
        public int MusterAnchorX, MusterAnchorY;
        /// <summary>The archer regiment this barracks is currently mustering at home, or -1.</summary>
        public int MusterArcherRegiment;
        public int MusterArcherAnchorX, MusterArcherAnchorY;
        public int MusterSerial;

        // ---- fixed at construction (not hashed) --------------------------------------------
        public int CellX, CellY, CellW, CellH;
        /// <summary>Where a trained soldier steps out.</summary>
        public int DoorX, DoorY;
        /// <summary>Where this barracks forms up new regiments.</summary>
        public int MusterX, MusterY;

        public bool Working { get { return Alive && BuildTicksLeft == 0; } }
    }

    /// <summary>A place in a town where a building can stand.</summary>
    public struct Plot
    {
        public byte Team;
        public int CellX, CellY, CellW, CellH;
        /// <summary>Index into the buildings, or -1 while nothing has been built here.</summary>
        public int Building;
        public int DoorX, DoorY;
        public int MusterX, MusterY;
    }

    /// <summary>
    /// A gold mine. Whoever holds it is paid every second. It is taken by standing
    /// soldiers on it: more soldiers take it faster, and nobody makes progress while two
    /// sides are both on it.
    /// </summary>
    public struct CapturePoint
    {
        public int X, Y;
        /// <summary>Team that holds it, or -1.</summary>
        public int Owner;
        /// <summary>Team currently taking it, or -1.</summary>
        public int Taker;
        /// <summary>How far the taker has got, out of <see cref="SimConfig.CaptureThreshold"/>.</summary>
        public int Progress;
        /// <summary>More than one side is standing on it.</summary>
        public bool Contested;
    }

    /// <summary>One side's fortunes.</summary>
    public struct TeamState
    {
        public int Gold;
        /// <summary>Its headquarters has fallen.</summary>
        public bool Defeated;
        /// <summary>The unit type its barracks train.</summary>
        public byte UnitType;
        /// <summary>Has a town (a team placed by a plain scenario has none, and cannot be defeated this way).</summary>
        public bool HasTown;
        public int Headquarters;
        public int TownX, TownY;
        /// <summary>Which way the town faces: one of (1,0), (-1,0), (0,1), (0,-1).</summary>
        public int FaceX, FaceY;
        /// <summary>Open ground in front of the headquarters: where an attacker should be sent.</summary>
        public int ApproachX, ApproachY;
    }
}
