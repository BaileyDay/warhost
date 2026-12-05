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
        /// <summary>Ranged attack reach in world units, raw Fix. 0 means melee (contact range only).</summary>
        public int Range;
        /// <summary>How much food one of these eats: its share of the army a side can feed. A rider eats for two.</summary>
        public int Food;

        /// <summary>The faction's name as shown to the player, such as "Elves".</summary>
        public string Faction;
        /// <summary>What soldiers of this kind are called, in the plural, such as "Peasants". For the view only.</summary>
        public string Title;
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

    public enum FormationStyle : byte
    {
        /// <summary>Every soldier has an exact place in a grid. Drilled, rigid.</summary>
        Slots = 0,
        /// <summary>
        /// The formation is only an outline. Soldiers stay inside it, keep a comfortable
        /// distance from each other and move with the regiment, but have no place of
        /// their own.
        /// </summary>
        Fluid = 1,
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
        /// <summary>How soldiers hold a formation: each in an exact slot, or flowing inside an outline.</summary>
        public FormationStyle FormationStyle;
        /// <summary>Fluid only: friends closer than this ease apart, which is what spreads a regiment through its outline.</summary>
        public int FluidComfort;
        /// <summary>Fluid only: how strongly they ease apart.</summary>
        public int FluidSpread;
        public int SlotSpacing;
        public int WideRanks;
        public int DeepFiles;
        public int MarchSpeedFactor;
        public int AnchorLeadLimit;
        public int RegimentTurnPerTick;

        // Engagement
        public int EngageRange;
        public int HoldEngageRange;
        /// <summary>An attack-moving regiment goes after an enemy regiment it can see within this distance.</summary>
        public int PursueRange;
        public int HoldLeash;

        // Facing
        public int AwarenessRange;
        public int SoldierTurnPerTick;
        public int AttackArcCos;
        public int FlankArcCos;
        public int FlankDamagePercent;

        // Marching and reinforcements
        public int MarchBoost;
        public int MarchSafeRange;
        public int JoinRadius;
        public int MusterRegimentSize;
        public int MaxRegimentSize;

        // Buildings and economy
        public int HqHealth;
        public int BarracksHealth;
        public int BuildingDefense;
        public int BuildingReach;
        public int HqIncome;
        public int MineIncome;
        public int SoldierCost;
        public int BarracksCost;
        public int BarracksBuildTicks;
        public int BarracksSpawnTicks;
        public int BarracksTier2Cost;
        public int BarracksTier2BuildTicks;
        public int GuardCost;
        public int GuardSpawnTicks;
        public int ArcheryRangeHealth;
        public int ArcheryRangeCost;
        public int ArcheryRangeBuildTicks;
        public int StablesHealth;
        public int StablesCost;
        public int StablesBuildTicks;
        public int StablesSpawnTicks;
        public int RiderCost;
        public int CaptureRadius;
        public int CaptureThreshold;
        public int CaptureRateCap;

        // Food: how big an army a side can keep
        /// <summary>Food a standing headquarters supplies.</summary>
        public int HqFood;
        /// <summary>Food each finished farm in a side's town supplies.</summary>
        public int FarmFood;
        public int FarmCost;
        public int FarmBuildTicks;
        public int FarmHealth;
        /// <summary>How many extra-field upgrades a single farm can stack (each adds FarmUpgradeFood).</summary>
        public int FarmMaxUpgrades;
        public int FarmUpgradeCost;
        public int FarmUpgradeBuildTicks;
        public int FarmUpgradeFood;

        // Center jungle creep goblin encampment
        public int GoblinCampIncome;
        public int GoblinInitialCount;
        public int GoblinWaveStep;
        public int GoblinSpawnTicks;
        public int GoblinMaxAlive;
        /// <summary>How far from their camp, in whole metres, goblins wander.</summary>
        public int GoblinWanderRadius;

        public UnitStats[] Units = System.Array.Empty<UnitStats>();

        public int FindUnit(string name)
        {
            for (int i = 0; i < Units.Length; i++)
            {
                if (Units[i].Name == name) return i;
            }
            return -1;
        }

        /// <summary>Returns the ranged archer unit index for a faction's base unit type, or falls back to baseUnitType.</summary>
        public int FindArcherFor(int baseUnitType)
        {
            if (baseUnitType < 0 || baseUnitType >= Units.Length) return baseUnitType;
            int idx = FindUnit(Units[baseUnitType].Name + "_archer");
            return idx >= 0 ? idx : baseUnitType;
        }

        /// <summary>Returns the mounted rider unit index for a faction's base unit type, or falls back to baseUnitType.</summary>
        public int FindRiderFor(int baseUnitType)
        {
            if (baseUnitType < 0 || baseUnitType >= Units.Length) return baseUnitType;
            int idx = FindUnit(Units[baseUnitType].Name + "_rider");
            return idx >= 0 ? idx : baseUnitType;
        }

        /// <summary>Returns the Tier 2 barracks guard unit index (e.g. human_guard) for a faction's base unit type, or -1 if none exists.</summary>
        public int FindGuardFor(int baseUnitType)
        {
            if (baseUnitType < 0 || baseUnitType >= Units.Length) return -1;
            return FindUnit(Units[baseUnitType].Name + "_guard");
        }
    }
}
