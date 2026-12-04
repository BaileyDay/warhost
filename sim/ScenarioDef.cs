using System;

namespace Warhost.Sim
{
    /// <summary>One regiment to place at the start of a scenario. Positions in world units.</summary>
    public struct RegimentSpawn
    {
        public byte Team;
        public string Unit;
        public Fix X, Y;
        /// <summary>Direction the regiment faces. Need not be unit length.</summary>
        public Fix FaceX, FaceY;
        public int Count;
        public Formation Formation;
        public RegimentMode Mode;
    }

    /// <summary>A command the scenario issues by itself, for hands-off test setups.</summary>
    public struct ScenarioOrder
    {
        public int Tick;
        public int Regiment;
        public CommandType Type;
        public Fix X, Y;
        public Formation Formation;
    }

    /// <summary>A side's starting town. Position in world units.</summary>
    public struct TownDef
    {
        public byte Team;
        /// <summary>The unit type this side's barracks train.</summary>
        public string Unit;
        public Fix X, Y;
        /// <summary>Which way the town faces: (1,0), (-1,0), (0,1) or (0,-1).</summary>
        public int FaceX, FaceY;
        public int Gold;
        /// <summary>Barracks already standing at the start.</summary>
        public int Barracks;
        /// <summary>A hint to whoever runs the match that this side is meant to be played by the computer.</summary>
        public bool Ai;
    }

    /// <summary>A map plus starting forces plus optional scripted orders.</summary>
    public sealed class ScenarioDef
    {
        public string Name = "";
        public string Description = "";
        public ulong Seed = 1;
        public int TeamCount = 2;
        /// <summary>Map size in world units. 0 means the default from sim.json.</summary>
        public int MapWidth, MapHeight;
        public TownDef[] Towns = Array.Empty<TownDef>();
        /// <summary>Gold mines, as (x, y) pairs in world units.</summary>
        public Fix[] MineX = Array.Empty<Fix>(), MineY = Array.Empty<Fix>();
        /// <summary>Optional parallel flag marking a capture point as a hostile Goblin Encampment.</summary>
        public bool[] MineIsGoblinCamp = Array.Empty<bool>();
        public CellRect[] Blocked = Array.Empty<CellRect>();
        public RegimentSpawn[] Regiments = Array.Empty<RegimentSpawn>();
        public ScenarioOrder[] Orders = Array.Empty<ScenarioOrder>();
    }
}
