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
                if (_points[p].Owner == team) income += Config.MineIncome;
            }
            return income;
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
        private const int MusterLocalU = 22, MusterSpacingCells = 5;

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
                    // Each plot forms its regiments up in its own row out in front of the town.
                    LocalToCell(cx, cy, fx, fy, MusterLocalU + MusterSpacingCells * p, 0, out int mx, out int my);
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
                    RaiseBarracks(p, 0);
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
            b.Rally = -1;
            b.MusterRegiment = -1;
            b.MusterArcherRegiment = -1;
            b.CellX = rect.X; b.CellY = rect.Y; b.CellW = rect.W; b.CellH = rect.H;
            return id;
        }

        private int RaiseBarracks(int plot, int buildTicks)
        {
            ref Plot p = ref _plots[plot];
            int id = AddBuilding(p.Team, BuildingKind.Barracks, plot,
                new CellRect(p.CellX, p.CellY, p.CellW, p.CellH), Config.BarracksHealth, buildTicks);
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

            if (c.Type == CommandType.Build)
            {
                if ((BuildingKind)c.X != BuildingKind.Barracks) return;        // the only thing that can be built so far
                if (team.Gold < Config.BarracksCost) return;
                for (int p = 0; p < _plots.Length; p++)
                {
                    if (_plots[p].Team != c.Player || !PlotIsFree(p)) continue;
                    if (RaiseBarracks(p, Config.BarracksBuildTicks) >= 0) team.Gold -= Config.BarracksCost;
                    return;
                }
                return;
            }

            // The rest are orders to one of the player's own working barracks.
            int id = c.Regiment;
            if (id < 0 || id >= _buildingCount) return;
            ref Building b = ref _buildings[id];
            if (b.Team != c.Player || b.Kind != BuildingKind.Barracks || !b.Alive) return;

            switch (c.Type)
            {
                case CommandType.Train:
                case CommandType.TrainArchers:
                {
                    int count = c.X;
                    if (count <= 0) return;
                    if (count > 1000) count = 1000;
                    int affordable = Config.SoldierCost > 0 ? team.Gold / Config.SoldierCost : count;
                    if (count > affordable) count = affordable;
                    team.Gold -= count * Config.SoldierCost;
                    if (c.Type == CommandType.TrainArchers) b.QueuedArchers += count;
                    else b.Queued += count;
                    break;
                }
                case CommandType.AutoTrain:
                    b.AutoTrain = c.X != 0;
                    break;
                case CommandType.Rally:
                    if (c.X < 0)
                    {
                        b.Rally = -1;
                    }
                    else if (c.X < _regCount && _regs[c.X].Alive && _regs[c.X].Team == c.Player)
                    {
                        b.Rally = c.X;
                    }
                    break;
            }
        }

        // ---- the economy step -------------------------------------------------------------------

        private void Economy()
        {
            JoinReinforcements();
            // Once one side has won, the fighting may go on but nobody is paid or trained.
            if (_winner >= 0) return;
            UpdateCapturePoints();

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
                if (b.Kind == BuildingKind.Barracks) Train(id);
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
                point.Contested = sides > 1;
                if (sides != 1) continue;               // empty, or disputed: nothing moves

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

        /// <summary>Sends one soldier out of a barracks if it is time and one is paid for.</summary>
        private void Train(int id)
        {
            ref Building b = ref _buildings[id];
            if (b.SpawnCooldown > 0)
            {
                b.SpawnCooldown--;
                if (b.SpawnCooldown > 0) return;
            }

            ref TeamState team = ref _teams[b.Team];
            bool archer = b.QueuedArchers > 0;
            if (!archer && b.Queued == 0)
            {
                if (!b.AutoTrain || team.Gold < Config.SoldierCost) return;
                if (_freeCount == 0 && _highWater >= _capacity) return;     // no room for another soldier: do not take the gold
                team.Gold -= Config.SoldierCost;
                b.Queued = 1;
            }

            if (_freeCount == 0 && _highWater >= _capacity) return;
            int regiment = RallyTarget(ref b, archer);
            if (regiment < 0) return;

            int unitType = archer ? Config.FindArcherFor(team.UnitType) : team.UnitType;
            int soldier = AddSoldier(regiment, b.DoorX, b.DoorY, unitType);
            _enRoute[soldier] = true;
            _regs[regiment].EnRoute++;
            if (archer) b.QueuedArchers--;
            else b.Queued--;
            b.SpawnCooldown = Config.BarracksSpawnTicks;
        }

        /// <summary>
        /// The regiment a barracks should send its next soldier to: the one it was told to
        /// rally on, or else the regiment it is mustering at home, started fresh when the
        /// last one filled up or marched off.
        /// </summary>
        private int RallyTarget(ref Building b, bool archer)
        {
            if (b.Rally >= 0)
            {
                ref Regiment rally = ref _regs[b.Rally];
                if (!rally.Alive || rally.Team != b.Team) b.Rally = -1;                    // it is gone: muster at home again
                else if (rally.Count + rally.EnRoute < Config.MaxRegimentSize) return b.Rally;
                else return -1;                                                              // full: hold the soldier back
            }

            int musterId = archer ? b.MusterArcherRegiment : b.MusterRegiment;
            int musterAx = archer ? b.MusterArcherAnchorX : b.MusterAnchorX;
            int musterAy = archer ? b.MusterArcherAnchorY : b.MusterAnchorY;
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
            byte unitType = (byte)(archer ? Config.FindArcherFor(team.UnitType) : team.UnitType);
            long step = (long)(b.MusterSerial % 4) * (8 << Fix.FractionalBits);
            int x = b.MusterX + (int)(team.FaceX * step), y = b.MusterY + (int)(team.FaceY * step);
            int id = CreateRegiment(b.Team, unitType, x, y, team.FaceX << Fix.FractionalBits, team.FaceY << Fix.FractionalBits,
                Formation.Mob, RegimentMode.Hold);
            if (id < 0) return -1;
            if (archer)
            {
                b.MusterArcherRegiment = id;
                b.MusterArcherAnchorX = _regs[id].AnchorX;
                b.MusterArcherAnchorY = _regs[id].AnchorY;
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

        /// <summary>The nearest standing enemy building within range, or -1.</summary>
        private int FindEnemyBuilding(int px, int py, int myTeam, int range, out int nearX, out int nearY, out int distance)
        {
            int best = -1;
            nearX = 0; nearY = 0; distance = int.MaxValue;
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (!b.Alive || b.Team == myTeam) continue;
                int d = DistanceToBuilding(ref b, px, py, out int nx, out int ny);
                if (d <= range && d < distance)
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
                b.QueuedArchers = 0;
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
                h = HashInt(h, (b.Alive ? 1 : 0) | (b.AutoTrain ? 2 : 0) | (b.Team << 4) | ((int)b.Kind << 8));
                h = HashInt(h, b.Plot);
                h = HashInt(h, b.Hp);
                h = HashInt(h, b.BuildTicksLeft);
                h = HashInt(h, b.Queued);
                h = HashInt(h, b.QueuedArchers);
                h = HashInt(h, b.SpawnCooldown);
                h = HashInt(h, b.Rally);
                h = HashInt(h, b.MusterRegiment);
                h = HashInt(h, b.MusterArcherRegiment);
                h = HashInt(h, b.MusterSerial);
                h = HashInt(h, b.MusterAnchorX);
                h = HashInt(h, b.MusterAnchorY);
                h = HashInt(h, b.MusterArcherAnchorX);
                h = HashInt(h, b.MusterArcherAnchorY);
            }
            for (int p = 0; p < _plots.Length; p++) h = HashInt(h, _plots[p].Building);
            for (int p = 0; p < _points.Length; p++)
            {
                h = HashInt(h, _points[p].Owner);
                h = HashInt(h, _points[p].Taker);
                h = HashInt(h, _points[p].Progress);
            }
            return h;
        }
    }
}
