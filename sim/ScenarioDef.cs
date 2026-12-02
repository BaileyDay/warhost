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

    /// <summary>A map plus starting forces plus optional scripted orders.</summary>
    public sealed class ScenarioDef
    {
        public string Name = "";
        public string Description = "";
        public ulong Seed = 1;
        public int TeamCount = 2;
        public CellRect[] Blocked = Array.Empty<CellRect>();
        public RegimentSpawn[] Regiments = Array.Empty<RegimentSpawn>();
        public ScenarioOrder[] Orders = Array.Empty<ScenarioOrder>();
    }
}
