namespace Warhost.Sim
{
    /// <summary>
    /// The five stats of a unit type, already converted to per-tick integers.
    ///
    /// A blow does Attack minus the victim's Defense, and never less than
    /// <see cref="MinimumDamage"/>. Because Defense comes off every blow, it blunts
    /// many light hits far more than a few heavy ones: that is what makes Attack and
    /// attack speed two different stats rather than one damage-per-second number.
    /// </summary>
    public struct UnitStats
    {
        /// <summary>No blow does less than this, however thick the armour.</summary>
        public const int MinimumDamage = 1;

        public string Name;
        /// <summary>Health: damage a soldier can take.</summary>
        public int MaxHp;
        /// <summary>Damage of one blow, before the victim's defense.</summary>
        public int Attack;
        /// <summary>Taken off every blow this soldier receives.</summary>
        public int Defense;
        /// <summary>Attack speed, as ticks between swings. Lower is faster.</summary>
        public int CooldownTicks;
        /// <summary>Movement speed: distance per tick, raw Fix.</summary>
        public int SpeedPerTick;

        /// <summary>The faction's name as shown to the player, such as "Elves".</summary>
        public string Faction;
        /// <summary>
        /// How large the soldier is drawn relative to the standard figure, raw Fix
        /// (65536 = normal). For the view only: the sim gives every soldier the same body.
        /// </summary>
        public int DrawWidth, DrawHeight;

        /// <summary>Damage one blow from this unit does to a unit with the given defense.</summary>
        public int DamageAgainst(int defense)
        {
            int damage = Attack - defense;
            return damage < MinimumDamage ? MinimumDamage : damage;
        }
    }

    /// <summary>
    /// Every tunable the sim uses, as integers or raw Fix values. Built once by
    /// <see cref="JsonLoader"/> from /data and never changed during a match.
    /// Distances are raw Fix world units. Speeds are raw Fix per tick. Factors are raw
    /// Fix where 65536 means 1.0.
    /// </summary>
    public sealed class SimConfig
    {
        public int TickRate;
        public int HashInterval;

        public int MapWidthUnits;
        public int MapHeightUnits;
        public int CellSizeUnits;

        public int SoldierCapacity;
        public int RegimentCapacity;
        public int FlowFieldCacheSize;

        // Bodies
        public int SoldierRadius;
        public int ContactRange;
        public int SeparationStiffness;
        public int Acceleration;
        public int SlideFactor;
        public int FriendPushFactor;

        // Formations
        public int SlotSpacing;
        public int WideRanks;
        public int DeepFiles;
        public int MarchSpeedFactor;
        public int AnchorLeadLimit;
        public int RegimentTurnPerTick;

        // Engagement
        public int EngageRange;
        public int HoldEngageRange;
        public int HoldLeash;

        // Facing
        public int AwarenessRange;
        public int SoldierTurnPerTick;
        public int AttackArcCos;
        public int FlankArcCos;
        public int FlankDamagePercent;

        public UnitStats[] Units = System.Array.Empty<UnitStats>();

        public int FindUnit(string name)
        {
            for (int i = 0; i < Units.Length; i++)
            {
                if (Units[i].Name == name) return i;
            }
            return -1;
        }
    }
}
