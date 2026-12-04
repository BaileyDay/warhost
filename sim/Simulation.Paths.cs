namespace Warhost.Sim
{
    // How a regiment gets from where it is to where it was told to go.
    //
    //  - A route is a short list of waypoints. It is worked out from the flow field for
    //    the destination (which already knows the cheapest way round the terrain and
    //    prefers to keep off walls), then straightened: any stretch that can be walked
    //    as one straight line is. So a regiment moves at any angle, not in 45 degree steps.
    //  - On the way, the formation measures the open ground to its left and right and
    //    fits itself to it: it narrows into a column for a gap, shifts sideways off a
    //    rock, and spreads out again when there is room.
    //  - If the body of the regiment falls behind, the anchor waits for it, but not
    //    for ever: after a few seconds it moves on slowly so nothing can deadlock.
    public sealed partial class Simulation
    {
        private const int MaxWaypoints = 32;
        private const int WaitLimit = 60;                   // ticks the anchor will stand and wait for stragglers
        private const int StreamWaitLimit = 600;            // ticks a streaming crowd's anchor will wait at the end of its route for the crowd
        private const int MinColumns = 3;

        private int[] _wayX = System.Array.Empty<int>(), _wayY = System.Array.Empty<int>();
        private int[] _routeCells = new int[2048];          // scratch for walking a flow field

        private void InitPaths()
        {
            InitCrowdHomes();
            _wayX = new int[_regs.Length * MaxWaypoints];
            _wayY = new int[_regs.Length * MaxWaypoints];
            _queueX = new int[_regs.Length * MaxQueued];
            _queueY = new int[_regs.Length * MaxQueued];
            _queueAttack = new bool[_regs.Length * MaxQueued];
        }

        // ---- orders given with "do this next" ---------------------------------------------------

        /// <summary>How many orders a group can have waiting. One more than this is dropped.</summary>
        public const int MaxQueued = 8;

        private int[] _queueX = System.Array.Empty<int>(), _queueY = System.Array.Empty<int>();
        private bool[] _queueAttack = System.Array.Empty<bool>();

        /// <summary>The orders a regiment has waiting, for drawing. Raw Fix.</summary>
        public int QueuedCount(int regiment)
        {
            return _regs[regiment].QueueCount;
        }

        public void GetQueued(int regiment, int index, out int x, out int y, out bool attack)
        {
            int k = regiment * MaxQueued + index;
            x = _queueX[k];
            y = _queueY[k];
            attack = _queueAttack[k];
        }

        private void QueueOrder(int r, int x, int y, bool attack)
        {
            ref Regiment reg = ref _regs[r];
            if (reg.QueueCount >= MaxQueued) return;
            int k = r * MaxQueued + reg.QueueCount++;
            _queueX[k] = x;
            _queueY[k] = y;
            _queueAttack[k] = attack;
        }

        /// <summary>
        /// A regiment that has finished what it was doing takes up the next order it has
        /// waiting. An attack-moving one finishes its fighting and its chasing first.
        /// </summary>
        private void TakeNextOrder(int r)
        {
            ref Regiment reg = ref _regs[r];
            if (reg.QueueCount == 0 || !reg.Arrived || reg.Pursuing) return;
            if (reg.Mode == RegimentMode.AttackMove && reg.EngagedCount > 0) return;

            int first = r * MaxQueued;
            int x = _queueX[first], y = _queueY[first];
            bool attack = _queueAttack[first];
            reg.QueueCount--;
            for (int q = 0; q < reg.QueueCount; q++)
            {
                _queueX[first + q] = _queueX[first + q + 1];
                _queueY[first + q] = _queueY[first + q + 1];
                _queueAttack[first + q] = _queueAttack[first + q + 1];
            }
            SendTo(ref reg, x, y, attack);
        }

        /// <summary>Points a regiment at a place: the one thing a Move or AttackMove order does.</summary>
        private void SendTo(ref Regiment reg, int orderX, int orderY, bool attack)
        {
            int radius = Config.SoldierRadius;
            int x = Clamp(orderX, radius, Map.WidthRaw - radius);
            int y = Clamp(orderY, radius, Map.HeightRaw - radius);
            int cx = x >> Map.CellShift, cy = y >> Map.CellShift;
            int cell = cy * Map.Width + cx;
            if (Map.IsBlockedIndex(cell))
            {
                // Ordered onto a wall: go to the nearest open cell instead.
                cell = Map.NearestOpenCell(cx, cy);
                if (cell < 0) return;
                x = Map.CellCenter(cell % Map.Width);
                y = Map.CellCenter(cell / Map.Width);
            }
            reg.TargetX = x;
            reg.TargetY = y;
            reg.TargetCell = cell;
            reg.GoalX = x;
            reg.GoalY = y;
            reg.Pursuing = false;
            reg.Arrived = false;
            reg.WayCount = 0;           // a new route is worked out when it next moves
            reg.WayIndex = 0;
            reg.WaitTicks = 0;
            reg.Mode = attack ? RegimentMode.AttackMove : RegimentMode.Move;
        }

        /// <summary>The waypoints a regiment still has to visit, for debug drawing. Raw Fix.</summary>
        public int WaypointCount(int regiment)
        {
            int left = _regs[regiment].WayCount - _regs[regiment].WayIndex;
            return left < 0 ? 0 : left;
        }

        public void GetWaypoint(int regiment, int index, out int x, out int y)
        {
            int k = regiment * MaxWaypoints + _regs[regiment].WayIndex + index;
            x = _wayX[k];
            y = _wayY[k];
        }

        /// <summary>
        /// Works out the waypoints from a regiment's anchor to its target. False if there
        /// is no way there at all.
        /// </summary>
        private bool PlanRoute(int r)
        {
            ref Regiment reg = ref _regs[r];
            reg.WayIndex = 0;
            reg.WayCount = 0;
            int baseIndex = r * MaxWaypoints;
            int ax = reg.AnchorX, ay = reg.AnchorY;

            // "Comfortable" is two cells from any wall. A straight line that keeps that
            // (or as much as the two ends themselves have) needs no route at all.
            int comfortable = 2 * MapGrid.ClearancePerCell;
            int need = Lowest(comfortable, Map.ClearanceAt(ax, ay), Map.ClearanceAt(reg.TargetX, reg.TargetY));
            if (Map.CorridorClear(ax, ay, reg.TargetX, reg.TargetY, need))
            {
                _wayX[baseIndex] = reg.TargetX;
                _wayY[baseIndex] = reg.TargetY;
                reg.WayCount = 1;
                return true;
            }

            // Walk the flow field from here to the destination, noting each cell.
            FlowField field = _flow.Get(reg.TargetCell);
            int width = Map.Width;
            int cell = Map.CellIndexOf(ax, ay);
            int count = 0;
            while (cell != reg.TargetCell)
            {
                byte d = field.Direction[cell];
                if (d == FlowField.NoDirection) return false;
                if (count == _routeCells.Length) System.Array.Resize(ref _routeCells, count * 2);
                _routeCells[count++] = cell;
                cell += FlowField.StepY[d] * width + FlowField.StepX[d];
            }

            // Straighten it. From the current point, look along the route for the furthest
            // cell that can be reached in one straight walk without coming closer to a
            // wall than the route itself does, and make that the next waypoint.
            int fromX = ax, fromY = ay;
            int at = 0;
            while (reg.WayCount < MaxWaypoints)
            {
                int best = -1, bestX = 0, bestY = 0;
                int lowest = Map.ClearanceAt(fromX, fromY);
                int misses = 0;
                for (int j = at + 1; j <= count; j++)
                {
                    int px, py;
                    if (j == count)
                    {
                        px = reg.TargetX;
                        py = reg.TargetY;
                    }
                    else
                    {
                        px = Map.CellCenter(_routeCells[j] % width);
                        py = Map.CellCenter(_routeCells[j] / width);
                    }
                    int here = Map.ClearanceAt(px, py);
                    if (here < lowest) lowest = here;

                    if (Map.CorridorClear(fromX, fromY, px, py, lowest < comfortable ? lowest : comfortable))
                    {
                        best = j;
                        bestX = px;
                        bestY = py;
                        misses = 0;
                    }
                    else if (best >= 0 && ++misses > 24)
                    {
                        break;      // well past the last point that could be seen: stop looking
                    }
                }
                if (best < 0)
                {
                    // Cannot even see the next cell in a straight line (a tight corner): step to it anyway.
                    best = at + 1 > count ? count : at + 1;
                    bestX = best == count ? reg.TargetX : Map.CellCenter(_routeCells[best] % width);
                    bestY = best == count ? reg.TargetY : Map.CellCenter(_routeCells[best] / width);
                }

                _wayX[baseIndex + reg.WayCount] = bestX;
                _wayY[baseIndex + reg.WayCount] = bestY;
                reg.WayCount++;
                if (best >= count) break;
                at = best;
                fromX = bestX;
                fromY = bestY;
            }
            // If the list filled up before the target, the rest is planned on reaching its end.
            return true;
        }

        private static int Lowest(int a, int b, int c)
        {
            int m = a < b ? a : b;
            return m < c ? m : c;
        }

        /// <summary>How far an enemy being pursued may move before the pursuer turns to follow.</summary>
        private const int PursueRetarget = 6 << Fix.FractionalBits;

        /// <summary>
        /// An attack-moving regiment with nobody to fight goes after the nearest enemy
        /// regiment it can see within <c>pursueRange</c>, whether it is still on its way
        /// or has arrived. When there is none left it carries on to where it was sent.
        /// Without this, the survivors of a fight walk past each other and stand apart.
        /// </summary>
        private void Pursue(int r)
        {
            ref Regiment reg = ref _regs[r];
            if (reg.Mode != RegimentMode.AttackMove)
            {
                reg.Pursuing = false;
                return;
            }
            if (reg.Count == 0 || reg.EngagedCount > 0) return;

            long range = Config.PursueRange;
            // While marching to a goal (not yet arrived and not already pursuing), only pursue
            // enemies ahead of the march direction so attack-moving units never turn around
            // backward for a stray enemy behind them. Once arrived (guard stance) or already
            // pursuing, pursue in all directions.
            bool marchingToGoal = !reg.Arrived && !reg.Pursuing;
            long marchX = marchingToGoal ? (long)reg.GoalX - reg.CentroidX : 0;
            long marchY = marchingToGoal ? (long)reg.GoalY - reg.CentroidY : 0;
            bool forwardOnly = marchX != 0 || marchY != 0;
            int best = -1;
            long best2 = long.MaxValue;
            for (int b = 0; b < _regCount; b++)
            {
                ref Regiment other = ref _regs[b];
                if (!other.Alive || other.Team == reg.Team || other.Count == 0) continue;
                // In reach is measured between the two bodies of men, not their middles:
                // a wide line is a long way across.
                if (Math2.Gap(reg.MinX, reg.MaxX, other.MinX, other.MaxX) > range) continue;
                if (Math2.Gap(reg.MinY, reg.MaxY, other.MinY, other.MaxY) > range) continue;
                long dx = (long)other.CentroidX - reg.CentroidX, dy = (long)other.CentroidY - reg.CentroidY;
                if (forwardOnly && dx * marchX + dy * marchY <= 0) continue;
                long d2 = dx * dx + dy * dy;
                if (d2 >= best2) continue;
                // Only what it can see: nothing on the far side of rock or woods.
                if (!Map.SegmentClear(reg.CentroidX, reg.CentroidY, other.CentroidX, other.CentroidY)) continue;
                best = b;
                best2 = d2;
            }

            if (best >= 0)
            {
                int ex = _regs[best].CentroidX, ey = _regs[best].CentroidY;
                long mx = (long)ex - reg.TargetX, my = (long)ey - reg.TargetY;
                bool moved = mx * mx + my * my > (long)PursueRetarget * PursueRetarget;
                if (!reg.Pursuing || reg.Arrived || moved)
                {
                    // Straight at it: the line is clear, so no route is needed.
                    reg.TargetX = ex;
                    reg.TargetY = ey;
                    reg.TargetCell = Map.CellIndexOf(ex, ey);
                    reg.Arrived = false;
                    reg.WayIndex = 0;
                    reg.WayCount = 1;
                    _wayX[r * MaxWaypoints] = ex;
                    _wayY[r * MaxWaypoints] = ey;
                    reg.WaitTicks = 0;
                    reg.Pursuing = true;
                }
            }
            else if (reg.Pursuing)
            {
                // Nobody left in sight: back to what it was ordered to do.
                reg.Pursuing = false;
                reg.TargetX = reg.GoalX;
                reg.TargetY = reg.GoalY;
                reg.TargetCell = Map.CellIndexOf(reg.GoalX, reg.GoalY);
                reg.Arrived = reg.AnchorX == reg.GoalX && reg.AnchorY == reg.GoalY;
                reg.WayIndex = 0;
                reg.WayCount = 0;
                reg.WaitTicks = 0;
            }
        }

        private void MoveAnchor(int r)
        {
            ref Regiment reg = ref _regs[r];
            reg.VelX = 0;
            reg.VelY = 0;
            reg.MoveDirX = 0;
            reg.MoveDirY = 0;
            if (reg.Arrived) return;

            if (reg.WayIndex >= reg.WayCount && !PlanRoute(r))
            {
                // No way there. Stop here rather than walk into a wall for ever.
                reg.TargetX = reg.AnchorX;
                reg.TargetY = reg.AnchorY;
                reg.TargetCell = Map.CellIndexOf(reg.AnchorX, reg.AnchorY);
                reg.GoalX = reg.AnchorX;
                reg.GoalY = reg.AnchorY;
                reg.Arrived = true;
                reg.WayCount = 0;
                reg.WayIndex = 0;
                if (reg.Mode == RegimentMode.Move) reg.Mode = RegimentMode.Hold;
                return;
            }

            // An attack-moving regiment stops to fight.
            if (reg.Mode == RegimentMode.AttackMove && reg.EngagedCount > 0) return;

            int k = r * MaxWaypoints + reg.WayIndex;
            long toX = (long)_wayX[k] - reg.AnchorX, toY = (long)_wayY[k] - reg.AnchorY;
            long toWaypoint2 = toX * toX + toY * toY;
            // The anchor of a streaming crowd leads nobody: it walks the route at a soldier's
            // own pace, so that it gets there when they do, and it is how the group knows
            // it has arrived.
            int step = reg.Streams ? _unitSpeed[reg.UnitType] : _unitMarchSpeed[reg.UnitType];
            if (reg.Marching) step = (int)((long)step * Config.MarchBoost / Fix.OneRaw);
            // A goblin band wandering about its camp strolls. Gone after somebody, it runs.
            if (reg.Team == CreepTeam && !reg.Pursuing) step = step * 2 / 5;

            // Do not run away from the soldiers. If the body of the regiment is well
            // behind, stand and wait; if it still has not caught up after a few seconds,
            // go on at a crawl, so a few stuck soldiers can never hold everyone for ever.
            // Measured from where the middle of the formation should be, which trails the
            // anchor when the regiment is squeezed into a column.
            long midX = reg.AnchorX + (-(long)reg.FaceX * reg.Trail - (long)reg.FaceY * reg.Side) / Fix.OneRaw;
            long midY = reg.AnchorY + (-(long)reg.FaceY * reg.Trail + (long)reg.FaceX * reg.Side) / Fix.OneRaw;
            long lagX = reg.CentroidX - midX, lagY = reg.CentroidY - midY;
            long lead = Config.AnchorLeadLimit;
            long cx = (long)_wayX[k] - reg.CentroidX, cy = (long)_wayY[k] - reg.CentroidY;
            long mx = _wayX[k] - midX, my = _wayY[k] - midY;
            bool behind = lagX * lagX + lagY * lagY > lead * lead && cx * cx + cy * cy > mx * mx + my * my;
            // Marching loose, nobody is waited for: they are faster than the anchor and catch up.
            if (reg.Loose)
            {
                reg.WaitTicks = 0;
            }
            else if (reg.Streams)
            {
                // Nobody is waited for on the way: the crowd may be going round both
                // sides of a town, with its middle nowhere near the route. The anchor
                // waits at the end instead (below), and WaitTicks counts that.
            }
            else if (behind)
            {
                if (reg.WaitTicks < WaitLimit)
                {
                    reg.WaitTicks++;
                    return;
                }
                step /= 3;
            }
            else
            {
                reg.WaitTicks = 0;
            }

            int dist = Isqrt(toWaypoint2);
            if (dist <= step && reg.Streams && reg.WayIndex + 1 >= reg.WayCount
                && _wayX[k] == reg.TargetX && _wayY[k] == reg.TargetY && reg.WaitTicks < StreamWaitLimit)
            {
                // At the end of the route, but a streaming crowd has only arrived when
                // the crowd has: wait here until its middle is close, though not for
                // ever, or a few soldiers stuck somewhere would hold up the next order.
                // Beside a building or wall the crowd cannot sit symmetrically around
                // Target, so widen the arrival radius there instead of stalling 30 seconds.
                int targetClear = Map.ClearanceAt(reg.TargetX, reg.TargetY);
                int wantClear = (reg.CrowdRadius >> Map.CellShift) * MapGrid.ClearancePerCell;
                long near = targetClear < wantClear
                    ? reg.CrowdRadius * 3 / 4 + (2 << Fix.FractionalBits)
                    : reg.CrowdRadius / 4 + (2 << Fix.FractionalBits);
                long gx = (long)reg.CentroidX - reg.TargetX, gy = (long)reg.CentroidY - reg.TargetY;
                if (gx * gx + gy * gy > near * near)
                {
                    reg.VelX = (int)toX;
                    reg.VelY = (int)toY;
                    reg.AnchorX = _wayX[k];
                    reg.AnchorY = _wayY[k];
                    reg.WaitTicks++;
                    return;
                }
            }
            if (dist <= step)
            {
                reg.VelX = (int)toX;
                reg.VelY = (int)toY;
                reg.AnchorX = _wayX[k];
                reg.AnchorY = _wayY[k];
                reg.WayIndex++;
                if (reg.WayIndex >= reg.WayCount && reg.AnchorX == reg.TargetX && reg.AnchorY == reg.TargetY)
                {
                    reg.Arrived = true;
                    reg.WayCount = 0;
                    reg.WayIndex = 0;
                    reg.WaitTicks = 0;
                    if (reg.Mode == RegimentMode.Move) reg.Mode = RegimentMode.Hold;
                }
                return;
            }

            int dirX = (int)(toX * Fix.OneRaw / dist), dirY = (int)(toY * Fix.OneRaw / dist);
            reg.VelX = (int)((long)dirX * step / Fix.OneRaw);
            reg.VelY = (int)((long)dirY * step / Fix.OneRaw);
            reg.MoveDirX = dirX;
            reg.MoveDirY = dirY;
            reg.AnchorX += reg.VelX;
            reg.AnchorY += reg.VelY;
            if (dist > (2 << Fix.FractionalBits))       // ignore the last wobble before a waypoint
            {
                reg.WantFaceX = dirX;
                reg.WantFaceY = dirY;
            }
        }

        /// <summary>
        /// Fits a regiment's formation to the ground it is standing on and about to
        /// cross. Looks left and right of the formation's line at a few points along its
        /// length, takes the tightest, and from that sets how many files wide it can be
        /// and how far to one side it should sit.
        /// </summary>
        private void FitToGround(ref Regiment reg)
        {
            reg.FullColumns = reg.Columns;
            if (reg.Loose)
            {
                // Marching loose: the outline keeps its full width even where it lies
                // across rock or woods. Nobody is held to it; it only says roughly where
                // each soldier belongs, and they go round what is in the way themselves.
                reg.WidthColumns = reg.Columns;
                reg.Side = 0;
                reg.Trail = 0;
                return;
            }
            if (reg.Formation == Formation.Wedge || reg.Formation == Formation.Mob || reg.Count == 0)
            {
                reg.WidthColumns = reg.Columns;
                reg.Side = 0;
                reg.Trail = 0;
                return;
            }

            int spacing = Config.SlotSpacing;
            int halfWanted = reg.Columns * spacing / 2 + spacing;
            long rightX = -reg.FaceY, rightY = reg.FaceX;

            // Sample across the formation's depth and a little ahead of it.
            int left = halfWanted, right = halfWanted;
            int depth = reg.Rows * spacing;
            int reachAhead = reg.Arrived ? depth / 2 : depth / 2 + (8 << Fix.FractionalBits);
            int reachBehind = depth / 2 + reg.Trail;
            const int Samples = 5;
            for (int s = 0; s < Samples; s++)
            {
                long along = -reachBehind + (long)(reachAhead + reachBehind) * s / (Samples - 1);
                int px = reg.AnchorX + (int)(reg.FaceX * along / Fix.OneRaw);
                int py = reg.AnchorY + (int)(reg.FaceY * along / Fix.OneRaw);
                int l = OpenGround(px, py, (int)-rightX, (int)-rightY, halfWanted);
                int rr = OpenGround(px, py, (int)rightX, (int)rightY, halfWanted);
                if (l < left) left = l;
                if (rr < right) right = rr;
            }

            int margin = spacing / 2;
            int room = left + right - 2 * margin;
            int fits = room / spacing;
            if (fits < MinColumns) fits = MinColumns;
            int target = reg.Columns < fits ? reg.Columns : fits;

            // Close up at once, spread out again gradually.
            if (reg.WidthColumns <= 0 || reg.WidthColumns > reg.Columns) reg.WidthColumns = target;
            else if (target < reg.WidthColumns) reg.WidthColumns = reg.WidthColumns - target > 4 ? reg.WidthColumns - 4 : target;
            else if (target > reg.WidthColumns) reg.WidthColumns++;

            // Sit toward the roomier side.
            int wantSide = (right - left) / 2;
            int maxShift = spacing / 2;
            if (wantSide > reg.Side + maxShift) reg.Side += maxShift;
            else if (wantSide < reg.Side - maxShift) reg.Side -= maxShift;
            else reg.Side = wantSide;

            reg.Columns = reg.WidthColumns;
            reg.Rows = (reg.Count + reg.Columns - 1) / reg.Columns;

            // A regiment squeezed into a column follows its anchor rather than straddling
            // it: otherwise half the column would be out in front, walking blind.
            int halfDepth = reg.Rows * spacing / 2;
            int trail = 0;
            if (!reg.Arrived && reg.FullColumns > reg.Columns)
            {
                trail = (int)((long)(halfDepth - 2 * spacing) * (reg.FullColumns - reg.Columns) / reg.FullColumns);
                if (trail < 0) trail = 0;
            }
            reg.Trail = trail;
        }

        /// <summary>How far ahead a soldier marching loose looks for terrain in its way.</summary>
        private const int LooseLookAhead = 10 << Fix.FractionalBits;

        /// <summary>
        /// For a soldier marching loose and keeping step with its regiment: is there
        /// terrain in the way ahead, and if so, which way should it go instead? It heads
        /// for the regiment's own line of march if it can see a way onto it, and
        /// otherwise follows the route to the destination by itself.
        /// </summary>
        private bool LooseDetour(ref Regiment reg, int px, int py, out int dirX, out int dirY)
        {
            dirX = 0;
            dirY = 0;
            int legX = reg.MoveDirX, legY = reg.MoveDirY;
            if (legX == 0 && legY == 0) return false;

            // Nothing within reach of the look-ahead in any direction: the common case, and one lookup.
            int need = (LooseLookAhead >> Map.CellShift) * MapGrid.ClearancePerCell + 2 * MapGrid.ClearancePerCell;
            if (Map.ClearanceAt(px, py) >= need) return false;

            int aheadX = px + (int)((long)legX * LooseLookAhead / Fix.OneRaw);
            int aheadY = py + (int)((long)legY * LooseLookAhead / Fix.OneRaw);
            if (Map.SegmentClear(px, py, aheadX, aheadY)) return false;

            // Blocked ahead. Aim for a point on the regiment's line of march, level with
            // this soldier and a little further on.
            long along = ((long)(px - reg.AnchorX) * legX + (long)(py - reg.AnchorY) * legY) / Fix.OneRaw;
            if (along < 0) along = 0;
            along += LooseLookAhead;
            int lineX = reg.AnchorX + (int)(legX * along / Fix.OneRaw);
            int lineY = reg.AnchorY + (int)(legY * along / Fix.OneRaw);
            if (Map.SegmentClear(px, py, lineX, lineY))
            {
                long gx = (long)lineX - px, gy = (long)lineY - py;
                int dist = Isqrt(gx * gx + gy * gy);
                if (dist > 0)
                {
                    dirX = (int)(gx * Fix.OneRaw / dist);
                    dirY = (int)(gy * Fix.OneRaw / dist);
                    return true;
                }
            }
            return _flow.Sample(_flow.Get(reg.TargetCell), px, py, out dirX, out dirY);
        }

        /// <summary>How far open ground runs from a point in a direction (a unit vector), up to a limit. Raw Fix.</summary>
        private int OpenGround(int x, int y, int dirX, int dirY, int limit)
        {
            int stride = 1 << (Map.CellShift - 1);                  // half a cell at a time
            for (int d = stride; d <= limit; d += stride)
            {
                int px = x + (int)((long)dirX * d / Fix.OneRaw);
                int py = y + (int)((long)dirY * d / Fix.OneRaw);
                if (px < 0 || py < 0 || px >= Map.WidthRaw || py >= Map.HeightRaw) return d - stride;
                if (Map.IsBlockedCell(px >> Map.CellShift, py >> Map.CellShift)) return d - stride;
            }
            return limit;
        }
    }
}
