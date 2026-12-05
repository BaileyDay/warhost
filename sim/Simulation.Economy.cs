using System;
using System.Collections.Generic;

namespace Warhost.Sim
{
    // Towns, buildings, gold and reinforcements. The economy step runs once a tick, after
    // movement and before the state hash.
    public sealed partial class Simulation
    {
        private const int MaxBuildings = 128;

        private readonly Building[] _buildings = new Building[MaxBuildings];
        private int _buildingCount;
        private readonly int[] _buildingDamage = new int[MaxBuildings];
        private Plot[] _plots = Array.Empty<Plot>();
        private CapturePoint[] _points = Array.Empty<CapturePoint>();
        private readonly TeamState[] _teams = new TeamState[MaxTeams];
        private int _townCount;
        private int _winner = -1;

        // ---- read-only views --------------------------------------------------------------------

        public ReadOnlySpan<Building> Buildings { get { return new ReadOnlySpan<Building>(_buildings, 0, _buildingCount); } }
        public ReadOnlySpan<Plot> Plots { get { return _plots; } }
        public ReadOnlySpan<CapturePoint> CapturePoints { get { return _points; } }

        public TeamState TeamInfo(int team) { return _teams[team]; }
        public int Gold(int team) { return _teams[team].Gold; }
        public bool IsDefeated(int team) { return _teams[team].Defeated; }

        /// <summary>The last side with its headquarters standing, once only one is left. -1 until then.</summary>
        public int Winner { get { return _winner; } }

        /// <summary>Gold a side is paid each second right now.</summary>
        public int IncomePerSecond(int team)
        {
            if (_teams[team].Defeated) return 0;
            int income = _teams[team].HasTown ? Config.HqIncome : 0;
            for (int p = 0; p < _points.Length; p++)
            {
                if (_points[p].Owner == team)
                    income += _points[p].Kind == CapturePointKind.GoblinCamp ? Config.GoblinCampIncome : Config.MineIncome;
            }
            return income;
        }

        // ---- food ---------------------------------------------------------------------------------
        //
        // Food is how big an army a side can keep. A standing headquarters feeds so many
        // and each finished farm in the town feeds so many more; every living soldier
        // eats (a rider for two). Nobody starves: a side whose farm is pulled down keeps
        // the soldiers it has, and simply cannot train another until it is back under
        // what it can feed.
        // None of this is stored. What a side can feed follows from its buildings, and
        // what it eats from its soldiers, all of which are hashed.

        /// <summary>How much food a side has: the size of army it can keep.</summary>
        public int FoodCap(int team)
        {
            if (team < 0 || team >= TeamCount || !_teams[team].HasTown || _teams[team].Defeated) return 0;
            int food = Config.HqFood;
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (b.Team == team && b.Kind == BuildingKind.Farm && b.Working)
                {
                    int upgrades = b.Tier > 1 ? b.Tier - 1 : 0;
                    food += Config.FarmFood + upgrades * Config.FarmUpgradeFood;
                }
            }
            return food;
        }

        /// <summary>Food a side's living soldiers eat.</summary>
        public int FoodUsed(int team)
        {
            return team >= 0 && team < MaxTeams ? _teamFood[team] : 0;
        }

        /// <summary>
        /// Food a side has to spare for new soldiers: what it can feed, less what its army
        /// eats and what the soldiers it has paid for and not yet trained will eat. Never
        /// below zero.
        /// </summary>
        public int FoodFree(int team)
        {
            int free = FoodCap(team) - FoodUsed(team) - FoodPromised(team);
            return free > 0 ? free : 0;
        }

        /// <summary>Food the soldiers waiting in a side's training queues will eat.</summary>
        private int FoodPromised(int team)
        {
            int promised = 0;
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (b.Team != team || !b.Alive || !b.Trains) continue;
                if (b.Kind == BuildingKind.Barracks)
                {
                    promised += b.Queued * FoodOf(BuildingKind.Barracks, team);
                    if (b.QueuedGuards > 0)
                    {
                        int guardUnit = Config.FindGuardFor(_teams[team].UnitType);
                        promised += b.QueuedGuards * (guardUnit >= 0 ? Config.Units[guardUnit].Food : 1);
                    }
                }
                else
                {
                    promised += b.Waiting * FoodOf(b.Kind, team);
                }
            }
            return promised;
        }

        /// <summary>The unit a kind of training building turns out for a side.</summary>
        private int UnitTrainedBy(BuildingKind kind, int team)
        {
            byte own = _teams[team].UnitType;
            return kind == BuildingKind.ArcheryRange ? Config.FindArcherFor(own)
                : kind == BuildingKind.Stables ? Config.FindRiderFor(own)
                : own;
        }

        /// <summary>Food one soldier out of a kind of training building eats.</summary>
        public int FoodOf(BuildingKind kind, int team)
        {
            return Config.Units[UnitTrainedBy(kind, team)].Food;
        }

        /// <summary>How many building plots a side still has free.</summary>
        public int FreePlots(int team)
        {
            int free = 0;
            for (int p = 0; p < _plots.Length; p++)
            {
                if (_plots[p].Team == team && PlotIsFree(p)) free++;
            }
            return free;
        }

        private bool PlotIsFree(int plot)
        {
            int b = _plots[plot].Building;
            return b < 0 || !_buildings[b].Alive;      // never built on, or in ruins
        }

        /// <summary>
        /// True if every town can be walked to from every other town, and every mine from
        /// a town. Used to reject a generated map that has walled something off.
        /// </summary>
        public bool EverythingIsReachable()
        {
            int from = -1;
            for (int t = 0; t < TeamCount && from < 0; t++)
            {
                if (_teams[t].HasTown) from = t;
            }
            if (from < 0) return true;

            FlowField field = _flow.Get(Map.CellIndexOf(_teams[from].ApproachX, _teams[from].ApproachY));
            for (int t = 0; t < TeamCount; t++)
            {
                if (!_teams[t].HasTown || t == from) continue;
                if (field.Cost[Map.CellIndexOf(_teams[t].ApproachX, _teams[t].ApproachY)] == FlowField.Unreached) return false;
            }
            for (int p = 0; p < _points.Length; p++)
            {
                if (field.Cost[Map.CellIndexOf(_points[p].X, _points[p].Y)] == FlowField.Unreached) return false;
            }
            // And nobody starts inside something solid or cut off from their own town.
            for (int i = 0; i < _highWater; i++)
            {
                if (_alive[i] && field.Cost[Map.CellIndexOf(_posX[i], _posY[i])] == FlowField.Unreached) return false;
            }
            return true;
        }

        // ---- town layout ------------------------------------------------------------------------
        //
        // A town is laid out in its own frame: u runs the way the town faces, v to its
        // right, both in cells from the town centre. The headquarters sits in the middle
        // and the six plots stand round it in a rough ring, each town's a little different
        // (asked for by the owner: the old two straight rows looked like a car park).
        // The widest gap in the ring is at the front, where regiments form up.

        private static readonly int[] HqLocal = { -4, 3, -4, 3 };            // u0, u1, v0, v1
        private const int PlotsPerTown = 6, PlotCells = 6;
        // Where the plots sit round the ring, as steps of AngleTable's 840 to the circle,
        // measured from straight ahead: 40, 95, 150, 210, 265 and 320 degrees.
        private static readonly int[] PlotAngle = { 93, 222, 350, 490, 618, 747 };
        private const int PlotAngleJitter = 12;             // about 5 degrees either way
        private const int PlotRingNear = 12, PlotRingFar = 15;      // cells from the town centre
        private const int PlotGap = 2;                      // cells kept clear between any two footprints

        /// <summary>
        /// Picks where one town's six plots go: {u0, u1, v0, v1} for each, in the town's
        /// own frame. Each is nudged round the ring and in or out by the generator given,
        /// and the whole set is thrown again if any two would stand too close to walk
        /// between. If no throw works the plots go on the ring exactly, which always does.
        /// </summary>
        private static void PlacePlots(ref SimRng rng, int[][] plots)
        {
            for (int attempt = 0; attempt <= 16; attempt++)
            {
                bool exact = attempt == 16;
                for (int p = 0; p < PlotsPerTown; p++)
                {
                    int angle = PlotAngle[p] + (exact ? 0 : rng.NextInt(2 * PlotAngleJitter + 1) - PlotAngleJitter);
                    int radius = exact ? PlotRingFar - 1 : PlotRingNear + rng.NextInt(PlotRingFar - PlotRingNear + 1);
                    // To the nearest cell, the same whichever side of the town it is on.
                    int u = RoundCells((long)radius * AngleTable.Cos(angle));
                    int v = RoundCells((long)radius * AngleTable.Sin(angle));
                    plots[p][0] = u - PlotCells / 2;
                    plots[p][1] = u + PlotCells / 2 - 1;
                    plots[p][2] = v - PlotCells / 2;
                    plots[p][3] = v + PlotCells / 2 - 1;
                }
                if (exact) return;

                bool roomy = true;
                for (int a = 0; a < PlotsPerTown && roomy; a++)
                {
                    roomy = Apart(plots[a], HqLocal);
                    for (int b = a + 1; b < PlotsPerTown && roomy; b++) roomy = Apart(plots[a], plots[b]);
                }
                if (roomy) return;
            }
        }

        private static int RoundCells(long raw)
        {
            return (int)((raw >= 0 ? raw + Fix.OneRaw / 2 : raw - Fix.OneRaw / 2) / Fix.OneRaw);
        }

        /// <summary>True if two footprints have at least <see cref="PlotGap"/> clear cells between them.</summary>
        private static bool Apart(int[] a, int[] b)
        {
            int gapU = a[0] > b[1] ? a[0] - b[1] - 1 : b[0] > a[1] ? b[0] - a[1] - 1 : -1;
            int gapV = a[2] > b[3] ? a[2] - b[3] - 1 : b[2] > a[3] ? b[2] - a[3] - 1 : -1;
            return gapU >= PlotGap || gapV >= PlotGap;
        }
        private const int ApproachLocalU = 7;
        private const int GatherCellsFromDoor = 4;      // eight metres: room for a crowd between it and the wall

        private static void LocalToCell(int cx, int cy, int fx, int fy, int u, int v, out int x, out int y)
        {
            x = cx + u * fx - v * fy;
            y = cy + u * fy + v * fx;
        }

        private static CellRect LocalRect(int cx, int cy, int fx, int fy, int[] local, TerrainKind kind)
        {
            LocalToCell(cx, cy, fx, fy, local[0], local[2], out int ax, out int ay);
            LocalToCell(cx, cy, fx, fy, local[1], local[3], out int bx, out int by);
            int x0 = ax < bx ? ax : bx, y0 = ay < by ? ay : by;
            int x1 = ax < bx ? bx : ax, y1 = ay < by ? by : ay;
            return new CellRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1, kind);
        }

        /// <summary>
        /// Works out every town's footprints. Runs before the map is built, because the
        /// plots are part of the terrain: they block movement from the first tick.
        /// </summary>
        private CellRect[] LayOutTowns(ScenarioDef scenario, List<CellRect> hqRects)
        {
            List<CellRect> blocked = new List<CellRect>(scenario.Blocked);
            List<Plot> plots = new List<Plot>();
            int cell = Config.CellSizeUnits;
            int shift = Fix.FractionalBits;
            int[][] ring = new int[PlotsPerTown][];
            for (int p = 0; p < PlotsPerTown; p++) ring[p] = new int[4];

            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                TownDef town = scenario.Towns[t];
                int cx = town.X.FloorToInt() / cell, cy = town.Y.FloorToInt() / cell;
                int fx = town.FaceX, fy = town.FaceY;

                CellRect hq = LocalRect(cx, cy, fx, fy, HqLocal, TerrainKind.Plot);
                hqRects.Add(hq);
                blocked.Add(hq);

                // Each town throws its own layout, from the match seed and whose town it
                // is, with a generator of its own so nothing else in the match shifts.
                SimRng layout = new SimRng(scenario.Seed * 6364136223846793005UL + (ulong)(town.Team + 1) * 1442695040888963407UL);
                PlacePlots(ref layout, ring);

                for (int p = 0; p < PlotsPerTown; p++)
                {
                    int[] local = ring[p];
                    CellRect rect = LocalRect(cx, cy, fx, fy, local, TerrainKind.Plot);
                    blocked.Add(rect);

                    Plot plot = default;
                    plot.Team = town.Team;
                    plot.CellX = rect.X; plot.CellY = rect.Y; plot.CellW = rect.W; plot.CellH = rect.H;
                    plot.Building = -1;
                    // The door is the open cell just past the plot's outer edge: the side
                    // facing away from the headquarters, so recruits step out of the town.
                    int midU = (local[0] + local[1]) / 2, midV = (local[2] + local[3]) / 2;
                    int doorU = midU, doorV = midV;
                    if ((midU < 0 ? -midU : midU) >= (midV < 0 ? -midV : midV)) doorU = midU >= 0 ? local[1] + 1 : local[0] - 1;
                    else doorV = midV >= 0 ? local[3] + 1 : local[2] - 1;
                    LocalToCell(cx, cy, fx, fy, doorU, doorV, out int dx, out int dy);
                    plot.DoorX = (dx * cell << shift) + (cell << shift) / 2;
                    plot.DoorY = (dy * cell << shift) + (cell << shift) / 2;
                    // New soldiers gather just outside the door of the building that trained
                    // them, as in any strategy game, unless the player gives it a rally point
                    // (the owner's decision: they used to be marched to a row out in front of
                    // the town, and "send them here or there" buttons went with that).
                    int outU = doorU - midU, outV = doorV - midV;
                    outU = outU > 0 ? 1 : outU < 0 ? -1 : 0;
                    outV = outV > 0 ? 1 : outV < 0 ? -1 : 0;
                    LocalToCell(cx, cy, fx, fy, doorU + outU * GatherCellsFromDoor, doorV + outV * GatherCellsFromDoor, out int mx, out int my);
                    plot.MusterX = (mx * cell << shift) + (cell << shift) / 2;
                    plot.MusterY = (my * cell << shift) + (cell << shift) / 2;
                    plots.Add(plot);
                }
            }

            _plots = plots.ToArray();
            return blocked.ToArray();
        }

        /// <summary>Raises the headquarters and any starting barracks, and hands out starting gold.</summary>
        private void FoundTowns(ScenarioDef scenario, List<CellRect> hqRects)
        {
            int cell = Config.CellSizeUnits;
            // Now there is a map to ask: a gathering place that fell on rock or on another
            // plot moves to the nearest open ground.
            for (int p = 0; p < _plots.Length; p++)
            {
                int open = Map.NearestOpenCell(_plots[p].MusterX >> Map.CellShift, _plots[p].MusterY >> Map.CellShift);
                if (open < 0) continue;
                _plots[p].MusterX = Map.CellCenter(open % Map.Width);
                _plots[p].MusterY = Map.CellCenter(open / Map.Width);
            }
            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                TownDef town = scenario.Towns[t];
                if (town.Team >= TeamCount) throw new ArgumentException("town team " + town.Team + " out of range");
                int unit = Config.FindUnit(town.Unit);
                if (unit < 0) throw new ArgumentException("unknown unit type '" + town.Unit + "'");

                ref TeamState team = ref _teams[town.Team];
                if (team.HasTown) throw new ArgumentException("team " + town.Team + " has two towns");
                team.HasTown = true;
                team.UnitType = (byte)unit;
                team.Gold = town.Gold;
                team.FaceX = town.FaceX;
                team.FaceY = town.FaceY;
                int cx = town.X.FloorToInt() / cell, cy = town.Y.FloorToInt() / cell;
                team.TownX = Map.CellCenter(cx);
                team.TownY = Map.CellCenter(cy);

                LocalToCell(cx, cy, town.FaceX, town.FaceY, ApproachLocalU, 0, out int ax, out int ay);
                int approach = Map.NearestOpenCell(ax, ay);
                team.ApproachX = Map.CellCenter(approach % Map.Width);
                team.ApproachY = Map.CellCenter(approach / Map.Width);

                CellRect hq = hqRects[t];
                team.Headquarters = AddBuilding(town.Team, BuildingKind.Headquarters, -1, hq, Config.HqHealth, 0);
                _townCount++;

                int built = 0;
                for (int p = 0; p < _plots.Length && built < town.Barracks; p++)
                {
                    if (_plots[p].Team != town.Team) continue;
                    RaiseBuilding(p, BuildingKind.Barracks, 0);
                    built++;
                }
            }
        }

        private int AddBuilding(byte team, BuildingKind kind, int plot, CellRect rect, int health, int buildTicks)
        {
            if (_buildingCount >= MaxBuildings) return -1;
            int id = _buildingCount++;
            ref Building b = ref _buildings[id];
            b = default;
            b.Alive = true;
            b.Team = team;
            b.Kind = kind;
            b.Plot = plot;
            b.Hp = health;
            b.MaxHp = health;
            b.BuildTicksLeft = buildTicks;
            b.Tier = 1;
            b.UpgradeTicksLeft = 0;
            b.Rally = -1;
            b.MusterRegiment = -1;
            b.MusterArcherRegiment = -1;
            b.MusterRiderRegiment = -1;
            b.MusterGuardRegiment = -1;
            b.CellX = rect.X; b.CellY = rect.Y; b.CellW = rect.W; b.CellH = rect.H;
            return id;
        }

        /// <summary>Puts a barracks, archery range, stables or farm on a plot.</summary>
        private int RaiseBuilding(int plot, BuildingKind kind, int buildTicks)
        {
            ref Plot p = ref _plots[plot];
            int health = kind == BuildingKind.ArcheryRange ? Config.ArcheryRangeHealth
                : kind == BuildingKind.Stables ? Config.StablesHealth
                : kind == BuildingKind.Farm ? Config.FarmHealth
                : Config.BarracksHealth;
            int id = AddBuilding(p.Team, kind, plot,
                new CellRect(p.CellX, p.CellY, p.CellW, p.CellH), health, buildTicks);
            if (id < 0) return -1;
            ref Building b = ref _buildings[id];
            b.DoorX = p.DoorX; b.DoorY = p.DoorY;
            b.MusterX = p.MusterX; b.MusterY = p.MusterY;
            p.Building = id;
            return id;
        }

        // ---- commands ---------------------------------------------------------------------------

        private void ApplyEconomyCommand(ref Command c)
        {
            if (c.Player >= TeamCount) return;
            ref TeamState team = ref _teams[c.Player];
            if (!team.HasTown || team.Defeated) return;

            if (c.Type == CommandType.Resign)
            {
                Defeat(c.Player);
                return;
            }

            if (c.Type == CommandType.Build)
            {
                BuildingKind kind = (BuildingKind)c.X;
                int cost, ticks;
                if (kind == BuildingKind.Barracks) { cost = Config.BarracksCost; ticks = Config.BarracksBuildTicks; }
                else if (kind == BuildingKind.ArcheryRange) { cost = Config.ArcheryRangeCost; ticks = Config.ArcheryRangeBuildTicks; }
                else if (kind == BuildingKind.Stables) { cost = Config.StablesCost; ticks = Config.StablesBuildTicks; }
                else if (kind == BuildingKind.Farm) { cost = Config.FarmCost; ticks = Config.FarmBuildTicks; }
                else return;                                                    // nothing else can be built
                if (team.Gold < cost) return;
                for (int p = 0; p < _plots.Length; p++)
                {
                    if (_plots[p].Team != c.Player || !PlotIsFree(p)) continue;
                    if (RaiseBuilding(p, kind, ticks) >= 0) team.Gold -= cost;
                    return;
                }
                return;
            }

            if (c.Type == CommandType.Demolish)
            {
                int bid = c.Regiment;
                if (bid < 0 || bid >= _buildingCount) return;
                ref Building target = ref _buildings[bid];
                if (!target.Alive || target.Team != c.Player || target.Kind == BuildingKind.Headquarters) return;
                int farmUpgrades = target.Kind == BuildingKind.Farm
                    ? (target.Tier > 1 ? target.Tier - 1 : 0) + (target.UpgradeTicksLeft > 0 ? 1 : 0)
                    : 0;
                int buildCost = target.Kind == BuildingKind.Barracks ? Config.BarracksCost + (target.Tier >= 2 || target.UpgradeTicksLeft > 0 ? Config.BarracksTier2Cost : 0)
                    : target.Kind == BuildingKind.ArcheryRange ? Config.ArcheryRangeCost
                    : target.Kind == BuildingKind.Stables ? Config.StablesCost
                    : target.Kind == BuildingKind.Farm ? Config.FarmCost + farmUpgrades * Config.FarmUpgradeCost
                    : 0;
                int queueRefund = target.Queued * Config.SoldierCost
                    + target.QueuedGuards * Config.GuardCost
                    + target.QueuedArchers * Config.SoldierCost
                    + target.QueuedRiders * Config.RiderCost;
                team.Gold += buildCost / 2 + queueRefund;
                target.Alive = false;
                target.Hp = 0;
                target.BuildTicksLeft = 0;
                target.UpgradeTicksLeft = 0;
                target.Queued = 0;
                target.QueuedGuards = 0;
                target.QueuedArchers = 0;
                target.QueuedRiders = 0;
                target.AutoTrain = false;
                target.Rally = -1;
                target.Waypoint = false;
                ForgetMusters(ref target);
                return;
            }

            if (c.Type == CommandType.UpgradeBarracks)
            {
                int uid = c.Regiment;
                if (uid < 0 || uid >= _buildingCount) return;
                ref Building target = ref _buildings[uid];
                if (!target.Alive || target.Team != c.Player || !target.Working || target.UpgradeTicksLeft > 0) return;
                if (target.Kind == BuildingKind.Barracks)
                {
                    if (target.Tier >= 2 || Config.FindGuardFor(team.UnitType) < 0) return;
                    if (team.Gold < Config.BarracksTier2Cost) return;
                    team.Gold -= Config.BarracksTier2Cost;
                    target.UpgradeTicksLeft = Config.BarracksTier2BuildTicks;
                }
                else if (target.Kind == BuildingKind.Farm)
                {
                    if (target.Tier >= 1 + Config.FarmMaxUpgrades) return;
                    if (team.Gold < Config.FarmUpgradeCost) return;
                    team.Gold -= Config.FarmUpgradeCost;
                    target.UpgradeTicksLeft = Config.FarmUpgradeBuildTicks;
                }
                return;
            }

            // The rest are orders to one of the player's own barracks or archery ranges.
            int id = c.Regiment;
            if (id < 0 || id >= _buildingCount) return;
            ref Building b = ref _buildings[id];
            if (b.Team != c.Player || !b.Trains || !b.Alive) return;

            switch (c.Type)
            {
                case CommandType.Train:
                case CommandType.TrainArchers:
                case CommandType.TrainRiders:
                case CommandType.TrainGuards:
                {
                    // Soldiers & T2 guards train at a barracks, archers at an archery range, riders at a stables.
                    // An order at the wrong door is dropped, and no gold is taken.
                    bool isGuard = c.Type == CommandType.TrainGuards;
                    BuildingKind need = c.Type == CommandType.TrainArchers ? BuildingKind.ArcheryRange
                        : c.Type == CommandType.TrainRiders ? BuildingKind.Stables
                        : BuildingKind.Barracks;
                    if (b.Kind != need) return;
                    int guardUnit = isGuard ? Config.FindGuardFor(team.UnitType) : -1;
                    if (isGuard && (b.Tier < 2 || guardUnit < 0)) return;
                    int count = c.X;
                    if (count <= 0) return;
                    if (count > 1000) count = 1000;
                    int unitCost = isGuard ? Config.GuardCost
                        : c.Type == CommandType.TrainRiders ? Config.RiderCost
                        : Config.SoldierCost;
                    int affordable = unitCost > 0 ? team.Gold / unitCost : count;
                    if (count > affordable) count = affordable;
                    // And no more than there is food for: nobody pays for a soldier who cannot be fed.
                    int eats = isGuard ? Config.Units[guardUnit].Food : FoodOf(need, c.Player);
                    int fed = eats > 0 ? FoodFree(c.Player) / eats : count;
                    if (count > fed) count = fed;
                    team.Gold -= count * unitCost;
                    if (c.Type == CommandType.TrainArchers) b.QueuedArchers += count;
                    else if (c.Type == CommandType.TrainRiders) b.QueuedRiders += count;
                    else if (isGuard) b.QueuedGuards += count;
                    else b.Queued += count;
                    break;
                }
                case CommandType.AutoTrain:
                    b.AutoTrain = c.X != 0;
                    break;
                case CommandType.RallyPoint:
                {
                    // A place on the map. New soldiers form up there as they would in front
                    // of the town, walking from the door to get to it; a spot inside rock
                    // or woods becomes the nearest open ground. Whoever is forming up at
                    // the old place is left where they stand.
                    int radius = Config.SoldierRadius;
                    int x = Clamp(c.X, radius, Map.WidthRaw - radius), y = Clamp(c.Y, radius, Map.HeightRaw - radius);
                    int cell = Map.NearestOpenCell(x >> Map.CellShift, y >> Map.CellShift);
                    if (cell < 0) return;
                    b.MusterX = Map.CellCenter(cell % Map.Width);
                    b.MusterY = Map.CellCenter(cell / Map.Width);
                    b.Waypoint = true;
                    b.Rally = -1;
                    ForgetMusters(ref b);
                    break;
                }
                case CommandType.Rally:
                    if (c.X < 0)
                    {
                        b.Rally = -1;
                        if (b.Waypoint && b.Plot >= 0)
                        {
                            // Home again: back to the spot its plot came with.
                            b.MusterX = _plots[b.Plot].MusterX;
                            b.MusterY = _plots[b.Plot].MusterY;
                            b.Waypoint = false;
                            ForgetMusters(ref b);
                        }
                    }
                    else if (c.X < _regCount && _regs[c.X].Alive && _regs[c.X].Team == c.Player)
                    {
                        b.Rally = c.X;
                    }
                    break;
            }
        }

        /// <summary>The place a building forms soldiers up has moved: its next recruit starts a new regiment there.</summary>
        private static void ForgetMusters(ref Building b)
        {
            b.MusterRegiment = -1;
            b.MusterArcherRegiment = -1;
            b.MusterRiderRegiment = -1;
            b.MusterGuardRegiment = -1;
            b.MusterSerial = 0;
        }

        // ---- the economy step -------------------------------------------------------------------

        private void Economy()
        {
            JoinReinforcements();
            // Once one side has won, the fighting may go on but nobody is paid or trained.
            if (_winner >= 0) return;
            UpdateCapturePoints();
            UpdateGoblinCamps();

            if (_tick % Config.TickRate == 0)
            {
                for (int t = 0; t < TeamCount; t++) _teams[t].Gold += IncomePerSecond(t);
            }

            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (!b.Alive || _teams[b.Team].Defeated) continue;
                if (b.BuildTicksLeft > 0)
                {
                    b.BuildTicksLeft--;
                    continue;
                }
                if (b.UpgradeTicksLeft > 0)
                {
                    b.UpgradeTicksLeft--;
                    if (b.UpgradeTicksLeft == 0)
                    {
                        b.Tier++;
                        int hpBonus = b.Kind == BuildingKind.Farm ? 5000 : 10000;
                        b.MaxHp += hpBonus;
                        b.Hp += hpBonus;
                    }
                }
                if (b.Trains) Train(id);
            }
        }

        /// <summary>A reinforcement that has reached its regiment takes its place in the formation.</summary>
        private void JoinReinforcements()
        {
            long join2 = (long)Config.JoinRadius * Config.JoinRadius;
            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i] || !_enRoute[i]) continue;
                ref Regiment reg = ref _regs[_regiment[i]];
                // A regiment with nobody left in formation re-forms out of whoever is on the way.
                bool arrived = reg.Count == 0;
                if (!arrived)
                {
                    long dx = (long)reg.AnchorX - _posX[i], dy = (long)reg.AnchorY - _posY[i];
                    arrived = dx * dx + dy * dy <= join2;
                }
                if (arrived) _enRoute[i] = false;
            }
        }

        private void UpdateCapturePoints()
        {
            int radius = Config.CaptureRadius;
            long radius2 = (long)radius * radius;
            int shift = Map.CellShift, width = Map.Width;
            Span<int> present = stackalloc int[MaxTeams];

            for (int p = 0; p < _points.Length; p++)
            {
                ref CapturePoint point = ref _points[p];
                present.Clear();

                int x0 = Clamp((point.X - radius) >> shift, 0, Map.Width - 1), x1 = Clamp((point.X + radius) >> shift, 0, Map.Width - 1);
                int y0 = Clamp((point.Y - radius) >> shift, 0, Map.Height - 1), y1 = Clamp((point.Y + radius) >> shift, 0, Map.Height - 1);
                for (int row = y0; row <= y1; row++)
                {
                    int end = _cellStart[row * width + x1 + 1];
                    for (int k = _cellStart[row * width + x0]; k < end; k++)
                    {
                        long dx = _sortedX[k] - point.X, dy = _sortedY[k] - point.Y;
                        if (dx * dx + dy * dy <= radius2) present[_sortedTeam[k]]++;
                    }
                }

                int sides = 0, who = -1;
                for (int t = 0; t < TeamCount; t++)
                {
                    if (present[t] == 0) continue;
                    sides++;
                    who = t;
                }
                int creeps = present[CreepTeam];
                point.Contested = sides > 1 || (sides >= 1 && creeps > 0);
                if (sides == 0 && creeps > 0 && point.Owner >= 0)
                {
                    // Uncontested goblins slowly reclaim an abandoned camp back to neutral.
                    int creepRate = creeps < Config.CaptureRateCap ? creeps : Config.CaptureRateCap;
                    if (point.Taker != CreepTeam)
                    {
                        point.Taker = CreepTeam;
                        point.Progress = 0;
                    }
                    point.Progress += creepRate;
                    if (point.Progress >= Config.CaptureThreshold / 2)
                    {
                        point.Owner = -1;
                        point.Taker = -1;
                        point.Progress = 0;
                    }
                    continue;
                }
                if (sides != 1 || creeps > 0) continue;               // empty, or disputed: nothing moves

                int rate = present[who] < Config.CaptureRateCap ? present[who] : Config.CaptureRateCap;
                if (point.Owner == who)
                {
                    // The holder is here: any attempt on it is undone.
                    point.Taker = -1;
                    point.Progress = 0;
                }
                else if (point.Taker == who)
                {
                    point.Progress += rate;
                    if (point.Progress >= Config.CaptureThreshold)
                    {
                        point.Owner = who;
                        point.Taker = -1;
                        point.Progress = 0;
                    }
                }
                else if (point.Taker < 0)
                {
                    point.Taker = who;
                    point.Progress = rate;
                }
                else
                {
                    // Someone else was part-way through: wear that down first.
                    point.Progress -= rate;
                    if (point.Progress <= 0)
                    {
                        point.Taker = who;
                        point.Progress = 0;
                    }
                }
            }
        }

        // ---- goblin jungle creep encampments ----------------------------------------------------

        // A camp's goblins go about in bands. Band 0 stays on the camp (while it lives the
        // camp cannot be taken); the others wander: each ambles to a spot somewhere near,
        // stands about for a while that is different every time, and ambles on. They go
        // for anyone who comes in sight and come back afterwards, because each is on an
        // attack-move to its spot. (The owner asked for goblins that wander about their
        // area "naturally"; they used to stand in one block on the camp.)
        private const int CampBands = 6;
        private const int CampBandSize = 12;            // a band is about this many before another is started
        private const int WanderNearest = 8;            // metres: no nearer the camp than this, or they would all stand on it
        private const int WanderPause = 140, WanderPauseSpread = 420;      // ticks stood about: 7 to 28 seconds

        /// <summary>The regiment of each band of each camp, or -1. Indexed camp * CampBands + band.</summary>
        private int[] _campBand = Array.Empty<int>();
        /// <summary>The tick at which each band next sets off somewhere.</summary>
        private int[] _campWanderAt = Array.Empty<int>();

        /// <summary>Spawns the initial goblin garrison at every GoblinCamp capture point.</summary>
        private void InitGoblinCamps()
        {
            _campBand = new int[_points.Length * CampBands];
            _campWanderAt = new int[_points.Length * CampBands];
            for (int k = 0; k < _campBand.Length; k++) _campBand[k] = -1;
            for (int p = 0; p < _points.Length; p++)
            {
                if (_points[p].Kind != CapturePointKind.GoblinCamp) continue;
                SpawnGoblinWave(p);
                _points[p].SpawnCooldown = Config.GoblinSpawnTicks;
            }
        }

        /// <summary>Periodically spawns escalating waves of Goblins and Goblin Shamans at each encampment, and has the bands wander.</summary>
        private void UpdateGoblinCamps()
        {
            for (int p = 0; p < _points.Length; p++)
            {
                ref CapturePoint point = ref _points[p];
                if (point.Kind != CapturePointKind.GoblinCamp) continue;
                CheckCampBands(p);
                WanderCampBands(p);
                if (point.SpawnCooldown > 0)
                {
                    point.SpawnCooldown--;
                    if (point.SpawnCooldown > 0) continue;
                }
                SpawnGoblinWave(p);
                point.SpawnCooldown = Config.GoblinSpawnTicks;
            }
        }

        /// <summary>Forgets bands that have been wiped out. A dead regiment's number is reused, so each is checked every tick.</summary>
        private void CheckCampBands(int pointIndex)
        {
            int first = pointIndex * CampBands;
            for (int b = 0; b < CampBands; b++)
            {
                int id = _campBand[first + b];
                if (id < 0) continue;
                if (id >= _regCount || !_regs[id].Alive || _regs[id].Team != CreepTeam) _campBand[first + b] = -1;
            }
            _points[pointIndex].CampRegiment = _campBand[first];
        }

        /// <summary>Sends each wandering band that has stood about long enough to a new spot near the camp.</summary>
        private void WanderCampBands(int pointIndex)
        {
            ref CapturePoint point = ref _points[pointIndex];
            int first = pointIndex * CampBands;
            int nearest = WanderNearest << Fix.FractionalBits;
            int spread = (Config.GoblinWanderRadius - WanderNearest) << Fix.FractionalBits;
            for (int b = 1; b < CampBands; b++)
            {
                int id = _campBand[first + b];
                if (id < 0 || _tick < _campWanderAt[first + b]) continue;
                ref Regiment band = ref _regs[id];
                if (band.Count == 0) continue;
                if (band.EngagedCount > 0 || band.Pursuing)
                {
                    // Busy with somebody. Look again in a few seconds.
                    _campWanderAt[first + b] = _tick + 100;
                    continue;
                }
                int angle = _rng.NextInt(AngleTable.Steps);
                int distance = nearest + _rng.NextInt(spread > 0 ? spread : 1);
                int x = point.X + (int)(((long)distance * AngleTable.Cos(angle)) >> Fix.FractionalBits);
                int y = point.Y + (int)(((long)distance * AngleTable.Sin(angle)) >> Fix.FractionalBits);
                band.QueueCount = 0;
                SendTo(ref band, x, y, attack: true);
                _campWanderAt[first + b] = _tick + WanderPause + _rng.NextInt(WanderPauseSpread);
            }
        }

        private void SpawnGoblinWave(int pointIndex)
        {
            int goblinUnit = Config.FindUnit("goblin");
            if (goblinUnit < 0) return;
            int shamanUnit = Config.FindUnit("goblin_shaman");
            if (shamanUnit < 0) shamanUnit = goblinUnit;

            ref CapturePoint point = ref _points[pointIndex];
            int first = pointIndex * CampBands;
            CheckCampBands(pointIndex);

            // Count how many goblins from this camp are still alive so an ignored camp stays capped.
            Span<int> inBand = stackalloc int[CampBands];
            int existing = 0;
            for (int b = 0; b < CampBands; b++)
            {
                int id = _campBand[first + b];
                if (id < 0) continue;
                inBand[b] = _regs[id].Count + _regs[id].EnRoute;
                existing += inBand[b];
            }

            int want = Config.GoblinInitialCount + point.Wave * Config.GoblinWaveStep;
            int room = Config.GoblinMaxAlive - existing;
            if (room <= 0)
            {
                point.Wave++;
                return;
            }
            if (want > room) want = room;

            // The guards and as many wandering bands as there are goblins for.
            int bands = 1 + (existing + want) / CampBandSize;
            if (bands > CampBands) bands = CampBands;

            int ringRadius = 7 << Fix.FractionalBits;
            int shift = Map.CellShift;
            for (int i = 0; i < want; i++)
            {
                if (_freeCount == 0 && _highWater >= _capacity) break;

                // Into whichever band is smallest, the guards first when it is a tie.
                int band = 0;
                for (int b = 1; b < bands; b++) if (inBand[b] < inBand[band]) band = b;
                int regId = _campBand[first + band];
                if (regId < 0)
                {
                    regId = CreateRegiment(CreepTeam, (byte)goblinUnit, point.X, point.Y, Fix.OneRaw, 0,
                        Formation.Mob, RegimentMode.Hold);
                    if (regId < 0) break;
                    _campBand[first + band] = regId;
                    // The first few seconds on the camp, and not all setting off together.
                    _campWanderAt[first + band] = _tick + 40 * band + _rng.NextInt(WanderPause);
                    if (band == 0) point.CampRegiment = regId;
                }

                int angle = ((i * AngleTable.Steps) / (want > 0 ? want : 1) + point.Wave * 97) % AngleTable.Steps;
                int rx = point.X + (int)(((long)ringRadius * AngleTable.Cos(angle)) >> Fix.FractionalBits);
                int ry = point.Y + (int)(((long)ringRadius * AngleTable.Sin(angle)) >> Fix.FractionalBits);
                int cell = Map.NearestOpenCell(rx >> shift, ry >> shift);
                int sx = Map.CellCenter(cell % Map.Width);
                int sy = Map.CellCenter(cell / Map.Width);
                // Roughly 1 in 5 goblins is a ranged Goblin Shaman (more shamans as waves escalate!).
                int unit = (i % 5 == 4) ? shamanUnit : goblinUnit;
                AddSoldier(regId, sx, sy, unit);
                inBand[band]++;
            }
            point.Wave++;
        }

        /// <summary>Sends one soldier out of a barracks, or one archer out of an archery range, if it is time and one is paid for.</summary>
        private void Train(int id)
        {
            ref Building b = ref _buildings[id];
            if (b.SpawnCooldown > 0)
            {
                b.SpawnCooldown--;
                if (b.SpawnCooldown > 0) return;
            }

            ref TeamState team = ref _teams[b.Team];
            bool archer = b.Kind == BuildingKind.ArcheryRange;
            bool rider = b.Kind == BuildingKind.Stables;
            int guardUnit = b.Kind == BuildingKind.Barracks && b.Tier >= 2 ? Config.FindGuardFor(team.UnitType) : -1;
            // A T2 barracks with guards queued (or auto-training with nothing queued) trains guards.
            bool guard = guardUnit >= 0 && (b.QueuedGuards > 0 || (b.Queued == 0 && b.AutoTrain));
            int unitCost = guard ? Config.GuardCost : rider ? Config.RiderCost : Config.SoldierCost;
            // Fed first. A side already eating all it has (it lost a farm, perhaps) trains
            // nobody until it is back under: what is paid for waits, and no more gold is taken.
            int eats = guard ? Config.Units[guardUnit].Food : FoodOf(b.Kind, b.Team);
            if (_teamFood[b.Team] + eats > FoodCap(b.Team)) return;
            if (b.Waiting == 0)
            {
                if (!b.AutoTrain || team.Gold < unitCost) return;
                if (_freeCount == 0 && _highWater >= _capacity) return;     // no room for another soldier: do not take the gold
                // Soldiers paid for at another door have first call on the food that is left.
                if (FoodFree(b.Team) < eats) return;
                team.Gold -= unitCost;
                if (archer) b.QueuedArchers = 1;
                else if (rider) b.QueuedRiders = 1;
                else if (guard) b.QueuedGuards = 1;
                else b.Queued = 1;
            }

            if (_freeCount == 0 && _highWater >= _capacity) return;
            int regiment = RallyTarget(ref b, b.Kind, guard);
            if (regiment < 0) return;

            int unitType = guard ? guardUnit : UnitTrainedBy(b.Kind, b.Team);
            int soldier = AddSoldier(regiment, b.DoorX, b.DoorY, unitType);
            _enRoute[soldier] = true;
            _regs[regiment].EnRoute++;
            if (archer) b.QueuedArchers--;
            else if (rider) b.QueuedRiders--;
            else if (guard) b.QueuedGuards--;
            else b.Queued--;
            b.SpawnCooldown = guard ? Config.GuardSpawnTicks : rider ? Config.StablesSpawnTicks : Config.BarracksSpawnTicks;
        }

        /// <summary>
        /// The regiment a training building should send its next recruit to: the one it was told to
        /// rally on, or else the regiment it is mustering at home, started fresh when the
        /// last one filled up or marched off.
        /// </summary>
        private int RallyTarget(ref Building b, BuildingKind kind, bool guard = false)
        {
            if (b.Rally >= 0)
            {
                ref Regiment rally = ref _regs[b.Rally];
                if (!rally.Alive || rally.Team != b.Team) b.Rally = -1;                    // it is gone: muster at home again
                else if (rally.Count + rally.EnRoute < Config.MaxRegimentSize) return b.Rally;
                else return -1;                                                              // full: hold the soldier back
            }

            bool archer = kind == BuildingKind.ArcheryRange;
            bool rider = kind == BuildingKind.Stables;
            int musterId = archer ? b.MusterArcherRegiment : rider ? b.MusterRiderRegiment : guard ? b.MusterGuardRegiment : b.MusterRegiment;
            int musterAx = archer ? b.MusterArcherAnchorX : rider ? b.MusterRiderAnchorX : guard ? b.MusterGuardAnchorX : b.MusterAnchorX;
            int musterAy = archer ? b.MusterArcherAnchorY : rider ? b.MusterRiderAnchorY : guard ? b.MusterGuardAnchorY : b.MusterAnchorY;
            if (musterId >= 0)
            {
                ref Regiment muster = ref _regs[musterId];
                bool atHome = muster.Alive && muster.Team == b.Team && muster.Arrived
                    && muster.AnchorX == musterAx && muster.AnchorY == musterAy;
                if (atHome && muster.Count + muster.EnRoute < Config.MusterRegimentSize) return musterId;
            }

            // Start a new one. Successive regiments form a little further out each time, so
            // one that has not been moved yet is not stood on.
            ref TeamState team = ref _teams[b.Team];
            byte unitType = (byte)(archer ? Config.FindArcherFor(team.UnitType)
                : rider ? Config.FindRiderFor(team.UnitType)
                : guard ? Config.FindGuardFor(team.UnitType)
                : team.UnitType);
            long step = (long)(b.MusterSerial % 4) * (8 << Fix.FractionalBits);
            int x = b.MusterX + (int)(team.FaceX * step), y = b.MusterY + (int)(team.FaceY * step);
            {
                // The step along may land in a wall, rock or woods: keep to open ground.
                int open = Map.NearestOpenCell(x >> Map.CellShift, y >> Map.CellShift);
                if (open >= 0)
                {
                    x = Map.CellCenter(open % Map.Width);
                    y = Map.CellCenter(open / Map.Width);
                }
            }
            int id = CreateRegiment(b.Team, unitType, x, y, team.FaceX << Fix.FractionalBits, team.FaceY << Fix.FractionalBits,
                Formation.Mob, RegimentMode.Hold);
            if (id < 0) return -1;
            if (archer)
            {
                b.MusterArcherRegiment = id;
                b.MusterArcherAnchorX = _regs[id].AnchorX;
                b.MusterArcherAnchorY = _regs[id].AnchorY;
            }
            else if (rider)
            {
                b.MusterRiderRegiment = id;
                b.MusterRiderAnchorX = _regs[id].AnchorX;
                b.MusterRiderAnchorY = _regs[id].AnchorY;
            }
            else if (guard)
            {
                b.MusterGuardRegiment = id;
                b.MusterGuardAnchorX = _regs[id].AnchorX;
                b.MusterGuardAnchorY = _regs[id].AnchorY;
            }
            else
            {
                b.MusterRegiment = id;
                b.MusterAnchorX = _regs[id].AnchorX;
                b.MusterAnchorY = _regs[id].AnchorY;
            }
            b.MusterSerial++;
            return id;
        }

        // ---- buildings under attack -------------------------------------------------------------

        /// <summary>Distance from a point to a building's wall (0 if inside), and the nearest point on it. Raw Fix.</summary>
        private int DistanceToBuilding(ref Building b, int px, int py, out int nearX, out int nearY)
        {
            int shift = Map.CellShift;
            int left = b.CellX << shift, top = b.CellY << shift;
            int right = (b.CellX + b.CellW) << shift, bottom = (b.CellY + b.CellH) << shift;
            nearX = Clamp(px, left, right);
            nearY = Clamp(py, top, bottom);
            long dx = (long)px - nearX, dy = (long)py - nearY;
            return Isqrt(dx * dx + dy * dy);
        }

        /// <summary>
        /// True if the straight line from (px, py) to a point (wallX, wallY) on a building's
        /// wall crosses no other blocked cell. Steps the endpoint 1 Fix unit back toward the
        /// soldier when on a left/top edge so the building's own cell does not block LOS.
        /// </summary>
        private bool BuildingLosClear(int px, int py, int wallX, int wallY)
        {
            int losX = px < wallX ? wallX - 1 : wallX;
            int losY = py < wallY ? wallY - 1 : wallY;
            return Map.SegmentClear(px, py, losX, losY);
        }

        /// <summary>The nearest standing enemy building within range with a clear approach, or -1.</summary>
        private int FindEnemyBuilding(int px, int py, int myTeam, int range, out int nearX, out int nearY, out int distance)
        {
            int best = -1;
            nearX = 0; nearY = 0; distance = int.MaxValue;
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (!b.Alive || b.Team == myTeam) continue;
                int d = DistanceToBuilding(ref b, px, py, out int nx, out int ny);
                if (d <= range && d < distance && BuildingLosClear(px, py, nx, ny))
                {
                    best = id;
                    distance = d;
                    nearX = nx;
                    nearY = ny;
                }
            }
            return best;
        }

        private void ApplyBuildingDamage()
        {
            for (int id = 0; id < _buildingCount; id++)
            {
                int damage = _buildingDamage[id];
                if (damage == 0) continue;
                _buildingDamage[id] = 0;
                ref Building b = ref _buildings[id];
                if (!b.Alive) continue;
                b.Hp -= damage;
                if (b.Hp > 0) continue;

                b.Hp = 0;
                b.Alive = false;
                b.Queued = 0;
                b.QueuedGuards = 0;
                b.QueuedArchers = 0;
                b.QueuedRiders = 0;
                b.UpgradeTicksLeft = 0;
                if (b.Kind == BuildingKind.Headquarters) Defeat(b.Team);
            }
        }

        private void Defeat(int team)
        {
            _teams[team].Defeated = true;
            int standing = 0, last = -1;
            for (int t = 0; t < TeamCount; t++)
            {
                if (!_teams[t].HasTown || _teams[t].Defeated) continue;
                standing++;
                last = t;
            }
            if (_townCount > 1 && standing == 1) _winner = last;
        }

        // ---- hashing ----------------------------------------------------------------------------

        private ulong HashEconomy(ulong h)
        {
            h = HashInt(h, _winner);
            for (int t = 0; t < TeamCount; t++)
            {
                h = HashInt(h, _teams[t].Gold);
                h = HashInt(h, _teams[t].Defeated ? 1 : 0);
            }
            h = HashInt(h, _buildingCount);
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                h = HashInt(h, (b.Alive ? 1 : 0) | (b.AutoTrain ? 2 : 0) | (b.Waypoint ? 4 : 0) | (b.Team << 4) | ((int)b.Kind << 8) | (b.Tier << 16));
                h = HashInt(h, b.MusterX);
                h = HashInt(h, b.MusterY);
                h = HashInt(h, b.Plot);
                h = HashInt(h, b.Hp);
                h = HashInt(h, b.BuildTicksLeft);
                h = HashInt(h, b.UpgradeTicksLeft);
                h = HashInt(h, b.Queued);
                h = HashInt(h, b.QueuedGuards);
                h = HashInt(h, b.QueuedArchers);
                h = HashInt(h, b.QueuedRiders);
                h = HashInt(h, b.SpawnCooldown);
                h = HashInt(h, b.Rally);
                h = HashInt(h, b.MusterRegiment);
                h = HashInt(h, b.MusterGuardRegiment);
                h = HashInt(h, b.MusterArcherRegiment);
                h = HashInt(h, b.MusterRiderRegiment);
                h = HashInt(h, b.MusterSerial);
                h = HashInt(h, b.MusterAnchorX);
                h = HashInt(h, b.MusterAnchorY);
                h = HashInt(h, b.MusterGuardAnchorX);
                h = HashInt(h, b.MusterGuardAnchorY);
                h = HashInt(h, b.MusterArcherAnchorX);
                h = HashInt(h, b.MusterArcherAnchorY);
                h = HashInt(h, b.MusterRiderAnchorX);
                h = HashInt(h, b.MusterRiderAnchorY);
            }
            for (int p = 0; p < _plots.Length; p++) h = HashInt(h, _plots[p].Building);
            for (int p = 0; p < _points.Length; p++)
            {
                h = HashInt(h, (int)_points[p].Kind);
                h = HashInt(h, _points[p].Owner);
                h = HashInt(h, _points[p].Taker);
                h = HashInt(h, _points[p].Progress);
                h = HashInt(h, _points[p].SpawnCooldown);
                h = HashInt(h, _points[p].Wave);
                h = HashInt(h, _points[p].CampRegiment);
            }
            for (int k = 0; k < _campBand.Length; k++)
            {
                h = HashInt(h, _campBand[k]);
                h = HashInt(h, _campWanderAt[k]);
            }
            return h;
        }
    }
}
