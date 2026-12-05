namespace Warhost.Sim
{
    public enum BuildingKind : byte
    {
        /// <summary>The town's heart. A side whose headquarters falls is out of the game.</summary>
        Headquarters = 0,
        /// <summary>Trains soldiers for gold and sends them walking to a regiment.</summary>
        Barracks = 1,
        /// <summary>Trains archers, as a barracks trains soldiers. A side with none has no archers.</summary>
        ArcheryRange = 2,
        /// <summary>Trains mounted cavalry riders (horses, wargs, griffins). A side with none has no riders.</summary>
        Stables = 3,
        /// <summary>
        /// Fields and a barn. It trains nobody: it feeds soldiers, so each one standing
        /// raises the size of army its side can keep (<see cref="SimConfig.FarmFood"/>).
        /// </summary>
        Farm = 4,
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
        /// <summary>Building tier (1 at construction, 2 once upgraded).</summary>
        public byte Tier;
        /// <summary>Ticks left to finish upgrading to Tier 2 (0 when not upgrading).</summary>
        public int UpgradeTicksLeft;

        // Barracks and archery ranges only.
        /// <summary>Soldiers paid for and waiting to be trained. A barracks's queue.</summary>
        public int Queued;
        /// <summary>Tier 2 heavy footsoldiers paid for and waiting to be trained at a T2 barracks.</summary>
        public int QueuedGuards;
        /// <summary>Ranged archers paid for and waiting to be trained. An archery range's queue.</summary>
        public int QueuedArchers;
        /// <summary>Mounted riders paid for and waiting to be trained. A stables' queue.</summary>
        public int QueuedRiders;
        /// <summary>Keep training for as long as there is gold.</summary>
        public bool AutoTrain;
        public int SpawnCooldown;
        /// <summary>Regiment the soldiers are sent to, or -1 to muster a new regiment outside the town.</summary>
        public int Rally;
        /// <summary>
        /// It has been given a rally waypoint: <see cref="MusterX"/> and <see cref="MusterY"/> are a
        /// place the player chose on the map, not the spot in front of the town its plot came with.
        /// </summary>
        public bool Waypoint;
        /// <summary>The regiment this barracks is currently mustering at home, or -1.</summary>
        public int MusterRegiment;
        /// <summary>Where that regiment was formed up. If it is no longer standing there, it has marched off.</summary>
        public int MusterAnchorX, MusterAnchorY;
        /// <summary>The archer regiment this archery range is currently mustering at home, or -1.</summary>
        public int MusterArcherRegiment;
        public int MusterArcherAnchorX, MusterArcherAnchorY;
        /// <summary>The cavalry regiment this stables is currently mustering at home, or -1.</summary>
        public int MusterRiderRegiment;
        public int MusterRiderAnchorX, MusterRiderAnchorY;
        /// <summary>The Tier 2 guard regiment this barracks is currently mustering at home, or -1.</summary>
        public int MusterGuardRegiment;
        public int MusterGuardAnchorX, MusterGuardAnchorY;
        public int MusterSerial;

        // ---- fixed at construction (not hashed) --------------------------------------------
        public int CellX, CellY, CellW, CellH;
        /// <summary>Where a trained soldier steps out.</summary>
        public int DoorX, DoorY;
        /// <summary>Where this barracks forms up new regiments.</summary>
        public int MusterX, MusterY;

        public bool Working { get { return Alive && BuildTicksLeft == 0; } }

        /// <summary>A barracks, archery range, or stables: a building that takes training orders.</summary>
        public bool Trains { get { return Kind == BuildingKind.Barracks || Kind == BuildingKind.ArcheryRange || Kind == BuildingKind.Stables; } }

        /// <summary>What it has been paid for and not yet trained.</summary>
        public int Waiting { get { return Kind == BuildingKind.ArcheryRange ? QueuedArchers : Kind == BuildingKind.Stables ? QueuedRiders : Queued + QueuedGuards; } }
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

    public enum CapturePointKind : byte
    {
        /// <summary>A standard gold mine (+5/s).</summary>
        Mine = 0,
        /// <summary>A hostile jungle Goblin Encampment (+10/s) that periodically spawns escalating goblin waves.</summary>
        GoblinCamp = 1,
    }

    /// <summary>
    /// A gold mine or goblin encampment. Whoever holds it is paid every second. It is taken by standing
    /// soldiers on it: more soldiers take it faster, and nobody makes progress while two
    /// sides are both on it.
    /// </summary>
    public struct CapturePoint
    {
        public int X, Y;
        public CapturePointKind Kind;
        /// <summary>Team that holds it, or -1.</summary>
        public int Owner;
        /// <summary>Team currently taking it, or -1.</summary>
        public int Taker;
        /// <summary>How far the taker has got, out of <see cref="SimConfig.CaptureThreshold"/>.</summary>
        public int Progress;
        /// <summary>More than one side is standing on it.</summary>
        public bool Contested;
        /// <summary>GoblinCamp only: ticks until the next escalating goblin wave spawns.</summary>
        public int SpawnCooldown;
        /// <summary>GoblinCamp only: number of goblin waves spawned so far (each wave is larger).</summary>
        public int Wave;
        /// <summary>GoblinCamp only: the creep regiment defending this camp, or -1.</summary>
        public int CampRegiment;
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
