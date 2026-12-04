namespace Warhost.Sim
{
    // Step 4 of the tick: steering. Phase one of a two-phase update: every soldier reads
    // the positions as they stood at the start of the tick and writes only its own
    // intent (new velocity, separation push, new facing, who it can hit) into scratch
    // buffers. Nothing a soldier decides here can affect another soldier's decision in
    // the same tick, so the order soldiers are visited in does not matter.
    public sealed partial class Simulation
    {
        private const int GoalSlot = 0;
        private const int GoalEnemy = 1;
        private const int GoalFocus = 2;
        private const int GoalBuilding = 3;
        private const int GoalJoin = 4;

        /// <summary>Further than this (4 m, squared) outside a fluid formation, a soldier heads for a place of its own in it.</summary>
        private const long FarOutside2 = (4L << Fix.FractionalBits) * (4L << Fix.FractionalBits);

        /// <summary>Within this clearance of a wall (two and a half cells), a moving soldier leans away from it.</summary>
        private const int WallShy = 25;

        /// <summary>A soldier this close (a metre and a quarter) to its own place in a crowd is in it.</summary>
        private const int HomeSlack = 5 << (Fix.FractionalBits - 2);

        /// <summary>Below this distance (about 0.001 units) a soldier counts as "there".</summary>
        private const int ArriveEpsilon = 64;

        private void Steer()
        {
            SimConfig cfg = Config;
            int width = Map.Width, height = Map.Height, shift = Map.CellShift;

            int separation = 2 * cfg.SoldierRadius;              // centre distance at which bodies touch
            long contact2 = (long)cfg.ContactRange * cfg.ContactRange;
            long awareness2 = (long)cfg.AwarenessRange * cfg.AwarenessRange;
            long leash2 = (long)cfg.HoldLeash * cfg.HoldLeash;
            int blockRange = separation + _boostedMaxSpeed;      // nearer than this can stop a full step
            long blockRange2 = (long)blockRange * blockRange;
            int maxPush = cfg.SoldierRadius;
            bool fluid = cfg.FormationStyle == FormationStyle.Fluid;
            int comfort = cfg.FluidComfort;
            // How far the neighbour loop needs to look: for blocking, and in a fluid formation for easing apart.
            long nearRange2 = fluid && comfort > blockRange ? (long)comfort * comfort : blockRange2;
            bool anyTerrain = Map.BlockedCount > 0;
            int focusStop = 2 << Fix.FractionalBits;
            // Within about 8 degrees of straight ahead counts as "dead ahead".
            const int DeadAhead = 9000;

            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                reg.EngagedNext = 0;
                reg.FocusSumX = 0;
                reg.FocusSumY = 0;
            }

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;

                ref Regiment reg = ref _regs[_regiment[i]];
                int px = _posX[i], py = _posY[i];
                int myTeam = _team[i];
                int speed = _unitSpeed[_unitType[i]];
                int range = cfg.Units[_unitType[i]].Range;
                int rangedTarget = -1;
                int rangedDist = 0;

                // Where this soldier belongs in the formation: its own slot, or in a fluid
                // formation the nearest point inside the outline (itself, if already inside).
                int slotX, slotY;
                bool streams = reg.Streams && !_enRoute[i];
                // A crowd: every soldier has a place of its own in the circle, about the
                // spot the crowd was sent to while it streams there and about the anchor
                // otherwise. Near enough to it is in it: standing exactly on its spot
                // would have two soldiers whose spots are close jostling for ever.
                bool crowd = fluid && reg.Formation == Formation.Mob;
                int crowdX = streams ? reg.TargetX : reg.AnchorX, crowdY = streams ? reg.TargetY : reg.AnchorY;
                if (crowd)
                {
                    CrowdHome(ref reg, i, crowdX, crowdY, out slotX, out slotY);
                    long ox = (long)px - slotX, oy = (long)py - slotY;
                    long off2 = ox * ox + oy * oy;
                    if (off2 <= (long)HomeSlack * HomeSlack)
                    {
                        slotX = px;
                        slotY = py;
                    }
                    else
                    {
                        // Further off than that, it wants the nearest point that is near
                        // enough, not the spot itself. So the pull home fades to nothing
                        // at the edge of "near enough" and a soldier a crowded neighbour
                        // has eased out of it comes to rest there. (Pulled all the way
                        // back, it was pushed out again, and a sixth of a standing crowd
                        // shuffled without end.)
                        long off = Isqrt(off2);
                        slotX += (int)(ox * HomeSlack / off);
                        slotY += (int)(oy * HomeSlack / off);
                    }
                }
                else if (fluid)
                {
                    ShapePoint(ref reg, px, py, out slotX, out slotY);
                    long ox = (long)slotX - px, oy = (long)slotY - py;
                    if (ox * ox + oy * oy > FarOutside2)
                    {
                        // A long way outside (catching up after a gap, or the regiment has
                        // just re-formed somewhere else): make for a place of its own in
                        // the formation, so arrivals fill the whole outline at once instead
                        // of piling up at its nearest edge and spreading from there.
                        SlotPosition(ref reg, _ordinal[i], out slotX, out slotY);
                    }
                }
                else SlotPosition(ref reg, _ordinal[i], out slotX, out slotY);

                // ---- 1. what is this soldier trying to reach? ---------------------------
                int goalKind = GoalSlot;
                int goalX = slotX, goalY = slotY;

                _buildingTarget[i] = -1;
                bool enRoute = _enRoute[i];
                if (enRoute)
                {
                    // A reinforcement: walk to the regiment. It fights only what touches it.
                    goalKind = GoalJoin;
                    goalX = reg.AnchorX;
                    goalY = reg.AnchorY;
                    speed = (int)((long)speed * cfg.MarchBoost / Fix.OneRaw);
                }
                else if (reg.Marching)
                {
                    speed = (int)((long)speed * cfg.MarchBoost / Fix.OneRaw);
                }

                int chase = reg.MayEngage && !enRoute ? ChaseRange(reg.Mode) : 0;
                if (chase > 0 && reg.Mode == RegimentMode.Hold)
                {
                    // Holding: never stray far from the slot, whatever is out there.
                    long sx = (long)slotX - px, sy = (long)slotY - py;
                    if (sx * sx + sy * sy > leash2) chase = 0;
                }
                int searchRange = range > 0 && reg.MayEngage && !enRoute
                    ? (range > chase ? range : chase)
                    : chase;
                if (searchRange > 0)
                {
                    int enemy = -1;
                    int last = _target[i];
                    if (last >= 0 && _alive[last] && _team[last] != myTeam)
                    {
                        long ex = (long)_posX[last] - px, ey = (long)_posY[last] - py;
                        if (ex * ex + ey * ey <= (long)searchRange * searchRange) enemy = last;
                    }
                    if (enemy < 0)
                    {
                        enemy = range > 0
                            ? FindRangedEnemy(px, py, myTeam, searchRange, i ^ (_tick * 131))
                            : FindEnemy(px, py, myTeam, searchRange);
                    }
                    if (enemy >= 0 && Map.SegmentClear(px, py, _posX[enemy], _posY[enemy]))
                    {
                        long ex = (long)_posX[enemy] - px, ey = (long)_posY[enemy] - py;
                        long ed2 = ex * ex + ey * ey;
                        if (range > 0 && ed2 <= (long)range * range)
                        {
                            rangedTarget = enemy;
                            rangedDist = Isqrt(ed2);
                        }
                        if (rangedTarget >= 0 || ed2 <= (long)chase * chase)
                        {
                            goalKind = GoalEnemy;
                            goalX = _posX[enemy];
                            goalY = _posY[enemy];
                            reg.EngagedNext++;
                            reg.FocusSumX += goalX;
                            reg.FocusSumY += goalY;
                        }
                    }
                    else if (_buildingCount > 0)
                    {
                        // No soldier to fight: is there an enemy building to pull down?
                        int building = FindEnemyBuilding(px, py, myTeam, searchRange, out int wallX, out int wallY, out int wallDist);
                        if (building >= 0)
                        {
                            int reach = range > cfg.BuildingReach ? range : cfg.BuildingReach;
                            bool canShootWall = range > 0 && wallDist <= range && BuildingLosClear(px, py, wallX, wallY);
                            if (canShootWall || wallDist <= chase)
                            {
                                goalKind = GoalBuilding;
                                goalX = wallX;
                                goalY = wallY;
                                reg.EngagedNext++;
                                reg.FocusSumX += goalX;
                                reg.FocusSumY += goalY;
                                if (wallDist <= reach && (range == 0 || canShootWall)) _buildingTarget[i] = building;
                            }
                        }
                    }
                }
                if (goalKind == GoalSlot && reg.Mode == RegimentMode.AttackMove && reg.EngagedCount > 0
                    && Map.SegmentClear(px, py, reg.FocusX, reg.FocusY))
                {
                    // Part of the regiment is fighting but nothing is near this soldier:
                    // close in on the fight. This is what makes a wide line wrap around.
                    goalKind = GoalFocus;
                    goalX = reg.FocusX;
                    goalY = reg.FocusY;
                }

                // ---- 2. desired direction and speed ---------------------------------------
                long gx = (long)goalX - px, gy = (long)goalY - py;
                int goalDist = Isqrt(gx * gx + gy * gy);
                int dirX = 0, dirY = 0;         // unit vector, raw Fix
                int want = 0;                   // distance this soldier would like to cover this tick
                // Walking straight to its own slot, a soldier may shoulder past friends.
                // Not when queueing along a route: there everyone wants the same spot, and
                // pushing would crush the front of the queue.
                bool shoulderThrough = false;
                // Walking the regiment's route on its own, out of sight of its place in the formation.
                bool onRoute = false;

                if (goalDist > ArriveEpsilon)
                {
                    dirX = (int)(gx * Fix.OneRaw / goalDist);
                    dirY = (int)(gy * Fix.OneRaw / goalDist);

                    if (goalKind == GoalJoin)
                    {
                        want = goalDist < speed ? goalDist : speed;
                        if (anyTerrain && !CapsuleClear(px, py, goalX, goalY, dirX, dirY))
                        {
                            // Follow the route to wherever the regiment is, or is going.
                            if (_flow.Sample(_flow.Get(reg.TargetCell), px, py, out int routeX, out int routeY))
                            {
                                dirX = routeX;
                                dirY = routeY;
                            }
                            want = speed;
                            onRoute = true;
                        }
                    }
                    else if (goalKind == GoalSlot && crowd)
                    {
                        // Its own way to its own place: straight when it can, and by the
                        // route round terrain when it cannot.
                        want = goalDist < speed ? goalDist : speed;
                        bool clear = !anyTerrain || (streams
                            ? StreamStraight(ref reg, px, py, slotX, slotY, dirX, dirY, goalDist)
                            : CapsuleClear(px, py, slotX, slotY, dirX, dirY));
                        if (clear)
                        {
                            shoulderThrough = true;
                        }
                        else
                        {
                            long tx = (long)px - crowdX, ty = (long)py - crowdY;
                            if (tx * tx + ty * ty <= (long)reg.CrowdRadius * reg.CrowdRadius
                                && Map.SegmentClear(px, py, crowdX, crowdY))
                            {
                                // Among the crowd on the right side of any wall, and its exact
                                // place is in a wall or behind one: where it stands will do.
                                goalDist = 0;
                                want = 0;
                            }
                            else
                            {
                                int routeCell = (streams || reg.Arrived) ? reg.TargetCell : Map.CellIndexOf(crowdX, crowdY);
                                if (_flow.Sample(_flow.Get(routeCell), px, py, out int routeX, out int routeY))
                                {
                                    dirX = routeX;
                                    dirY = routeY;
                                }
                                want = speed;
                                onRoute = true;
                            }
                        }
                    }
                    else if (goalKind == GoalSlot)
                    {
                        if (Map.SegmentClear(px, py, slotX, slotY))
                        {
                            want = goalDist < speed ? goalDist : speed;
                            shoulderThrough = true;
                        }
                        else
                        {
                            // Its place is behind terrain: follow the route the regiment is on.
                            if (_flow.Sample(_flow.Get(reg.TargetCell), px, py, out int routeX, out int routeY))
                            {
                                dirX = routeX;
                                dirY = routeY;
                            }
                            want = speed;
                            onRoute = true;
                        }
                    }
                    else
                    {
                        // Stop touching an enemy, at bow range for archers, with a shoulder against a wall, or short of the general fight.
                        int stop = goalKind == GoalEnemy
                            ? (range > 0 ? range : separation)
                            : goalKind == GoalBuilding
                                ? (range > 0 ? range : cfg.SoldierRadius)
                                : focusStop;
                        int room = goalDist - stop;
                        if (room > 0) want = room < speed ? room : speed;
                    }
                }

                // A fluid formation: no place of its own to walk to. It moves with the
                // regiment, plus a pull back toward the outline if it has strayed outside.
                // Friends do not block it (they flow round each other), enemies still do.
                bool flowing = false;
                if (fluid && (goalKind == GoalJoin || (goalKind == GoalSlot && onRoute)))
                {
                    flowing = true;         // friends do not block someone finding their own way round or reinforcing
                }
                else if (fluid && !streams && goalKind == GoalSlot && goalDist <= ArriveEpsilon && (reg.VelX != 0 || reg.VelY != 0)
                    && !Map.SegmentClear(px, py, reg.AnchorX, reg.AnchorY))
                {
                    // Inside the outline on paper, but there is terrain between this soldier
                    // and the head of the regiment (the outline has swung across a wall, or
                    // the column has turned a corner). Marching in step would walk it into
                    // the wall: follow the route instead until the regiment is in sight again.
                    if (_flow.Sample(_flow.Get(reg.TargetCell), px, py, out int routeX, out int routeY))
                    {
                        dirX = routeX;
                        dirY = routeY;
                        want = speed;
                    }
                    flowing = true;
                }
                else if (reg.Loose && !streams && anyTerrain && goalKind == GoalSlot && goalDist <= ArriveEpsilon
                    && LooseDetour(ref reg, px, py, out int roundX, out int roundY))
                {
                    // Marching loose, in its place, and about to walk into rock or woods:
                    // go round by itself instead of in step, and catch up afterwards.
                    dirX = roundX;
                    dirY = roundY;
                    want = speed;
                    flowing = true;
                }
                else if (fluid && goalKind == GoalSlot && (goalDist <= ArriveEpsilon || shoulderThrough))
                {
                    // In a formation, in step with it. A streaming soldier keeps step with nobody.
                    long wantX = streams ? 0 : reg.VelX, wantY = streams ? 0 : reg.VelY;
                    if (goalDist > ArriveEpsilon)
                    {
                        int pull = goalDist < speed ? goalDist : speed;
                        wantX += (long)dirX * pull / Fix.OneRaw;
                        wantY += (long)dirY * pull / Fix.OneRaw;
                    }
                    int length = Isqrt(wantX * wantX + wantY * wantY);
                    if (length > ArriveEpsilon)
                    {
                        dirX = (int)(wantX * Fix.OneRaw / length);
                        dirY = (int)(wantY * Fix.OneRaw / length);
                        want = length < speed ? length : speed;
                    }
                    else
                    {
                        want = 0;
                    }
                    flowing = true;
                    shoulderThrough = false;
                }
                long spreadX = 0, spreadY = 0;

                // ---- 3. neighbours: separation, what blocks the way, nearest enemy --------
                long pushX = 0, pushY = 0;
                int allowed = want;
                int enemyRoom = want;           // tightest limit set by an enemy ahead
                int blockDx = 0, blockDy = 0, blockDist = 0;
                bool blocked = false, blockerIsEnemy = false;
                int nearest = -1;
                long nearestD2 = long.MaxValue;

                int cx = px >> shift, cy = py >> shift;
                int x0 = cx > 0 ? cx - 1 : 0;
                int x1 = cx < width - 1 ? cx + 1 : width - 1;
                int y0 = cy > 0 ? cy - 1 : 0;
                int y1 = cy < height - 1 ? cy + 1 : height - 1;

                for (int row = y0; row <= y1; row++)
                {
                    // The three cells of a row sit next to each other in the sorted arrays.
                    int end = _cellStart[row * width + x1 + 1];
                    for (int k = _cellStart[row * width + x0]; k < end; k++)
                    {
                        int j = _sortedIndex[k];
                        if (j == i) continue;

                        int ndx = _sortedX[k] - px, ndy = _sortedY[k] - py;
                        long d2 = (long)ndx * ndx + (long)ndy * ndy;
                        bool isEnemy = _sortedTeam[k] != myTeam;
                        if (isEnemy && d2 < nearestD2)
                        {
                            nearestD2 = d2;
                            nearest = j;
                        }
                        if (d2 >= nearRange2) continue;

                        int dist = Isqrt(d2);
                        if (dist < separation)
                        {
                            int overlap = separation - dist;
                            if (dist == 0)
                            {
                                // Exactly on top of each other: split along x by index.
                                pushX += i < j ? -overlap : overlap;
                            }
                            else
                            {
                                pushX -= (long)ndx * overlap / dist;
                                pushY -= (long)ndy * overlap / dist;
                            }
                        }

                        if (flowing && !isEnemy)
                        {
                            // Too close for comfort: lean away. Summed over neighbours, this
                            // is what spreads a regiment evenly through its outline.
                            if (dist < comfort && dist > 0)
                            {
                                spreadX -= (long)ndx * (comfort - dist) / dist;
                                spreadY -= (long)ndy * (comfort - dist) / dist;
                            }
                            continue;       // and friends never block a flowing soldier
                        }

                        if (want > 0)
                        {
                            long dot = (long)dirX * ndx + (long)dirY * ndy;
                            if (dot > 0)
                            {
                                long along = dot >> Fix.FractionalBits;     // how far ahead the neighbour is
                                if (along * along * 2 > d2)                  // inside a 45 degree cone
                                {
                                    int room = dist - separation;
                                    if (room < 0) room = 0;
                                    if (isEnemy && room < enemyRoom) enemyRoom = room;
                                    if (room < allowed)
                                    {
                                        allowed = room;
                                        blocked = true;
                                        blockerIsEnemy = isEnemy;
                                        blockDx = ndx;
                                        blockDy = ndy;
                                        blockDist = dist;
                                    }
                                }
                            }
                        }
                    }
                }

                // ---- 4. velocity ------------------------------------------------------------
                if (shoulderThrough && blocked)
                {
                    int floor = (int)((long)want * cfg.FriendPushFactor / Fix.OneRaw);
                    if (allowed < floor) allowed = floor;
                    if (allowed > enemyRoom) allowed = enemyRoom;       // enemies still stop it dead
                }

                long vx = (long)dirX * allowed / Fix.OneRaw;
                long vy = (long)dirY * allowed / Fix.OneRaw;

                if (blocked && want > allowed && blockDist > 0)
                {
                    // Step sideways around whatever is in the way, toward the side the goal
                    // is on. A soldier directly behind a friend who is in the fight waits
                    // its turn instead, which is what keeps a column a column.
                    int nx = (int)((long)blockDx * Fix.OneRaw / blockDist);
                    int ny = (int)((long)blockDy * Fix.OneRaw / blockDist);
                    long cross = ((long)dirX * ny - (long)dirY * nx) >> Fix.FractionalBits;
                    int tx = 0, ty = 0;
                    if (cross < -DeadAhead) { tx = -ny; ty = nx; }
                    else if (cross > DeadAhead) { tx = ny; ty = -nx; }
                    else if (goalKind == GoalSlot && !blockerIsEnemy) { tx = -dirY; ty = dirX; }

                    if (tx != 0 || ty != 0)
                    {
                        long slide = (long)(want - allowed) * cfg.SlideFactor / Fix.OneRaw;
                        vx += tx * slide / Fix.OneRaw;
                        vy += ty * slide / Fix.OneRaw;
                    }
                }

                // Keep off walls. A soldier moving within a couple of cells of rock or woods
                // leans away from it, more the closer it is, so marching troops round a
                // corner rather than scraping along it. Not when it is going for an enemy
                // or a building, which may well be right against a wall.
                if (anyTerrain && goalKind != GoalEnemy && goalKind != GoalBuilding && (vx != 0 || vy != 0))
                {
                    int cellX = px >> shift, cellY = py >> shift;
                    int clearance = Map.ClearanceOfCell(cellX, cellY);
                    if (clearance < WallShy)
                    {
                        long awayX = Map.ClearanceOfCell(cellX + 1, cellY) - Map.ClearanceOfCell(cellX - 1, cellY);
                        long awayY = Map.ClearanceOfCell(cellX, cellY + 1) - Map.ClearanceOfCell(cellX, cellY - 1);
                        int slope = Isqrt(awayX * awayX + awayY * awayY);
                        if (slope > 0)
                        {
                            long lean = (long)speed * (WallShy - clearance) * 7 / (WallShy * 10);
                            vx += awayX * lean / slope;
                            vy += awayY * lean / slope;
                            long v2 = vx * vx + vy * vy;
                            if (v2 > (long)speed * speed)
                            {
                                int v = Isqrt(v2);
                                vx = vx * speed / v;
                                vy = vy * speed / v;
                            }
                        }
                    }
                }

                if (flowing)
                {
                    vx += spreadX * cfg.FluidSpread / Fix.OneRaw;
                    vy += spreadY * cfg.FluidSpread / Fix.OneRaw;
                    // Never faster than the soldier can go, whatever the crowd wants.
                    long v2 = vx * vx + vy * vy;
                    if (v2 > (long)speed * speed)
                    {
                        int v = Isqrt(v2);
                        vx = vx * speed / v;
                        vy = vy * speed / v;
                    }
                }

                _newVelX[i] = _velX[i] + (int)((vx - _velX[i]) * cfg.Acceleration / Fix.OneRaw);
                _newVelY[i] = _velY[i] + (int)((vy - _velY[i]) * cfg.Acceleration / Fix.OneRaw);

                pushX = pushX * cfg.SeparationStiffness / Fix.OneRaw;
                pushY = pushY * cfg.SeparationStiffness / Fix.OneRaw;
                if (pushX > maxPush) pushX = maxPush; else if (pushX < -maxPush) pushX = -maxPush;
                if (pushY > maxPush) pushY = maxPush; else if (pushY < -maxPush) pushY = -maxPush;
                _pushX[i] = (int)pushX;
                _pushY[i] = (int)pushY;

                // ---- 5. who can this soldier hit, and which way does it turn? ---------------
                if (rangedTarget >= 0)
                {
                    _target[i] = rangedTarget;
                    _contactTarget[i] = rangedTarget;
                    _contactDist[i] = rangedDist;
                }
                else
                {
                    _target[i] = nearest;
                    if (nearest >= 0 && nearestD2 <= contact2)
                    {
                        _contactTarget[i] = nearest;
                        _contactDist[i] = Isqrt(nearestD2);
                    }
                    else
                    {
                        _contactTarget[i] = -1;
                    }
                }

                int wantFaceX, wantFaceY;
                if (rangedTarget >= 0 && rangedDist > 0)
                {
                    wantFaceX = (int)(((long)_posX[rangedTarget] - px) * Fix.OneRaw / rangedDist);
                    wantFaceY = (int)(((long)_posY[rangedTarget] - py) * Fix.OneRaw / rangedDist);
                }
                else if (range > 0 && _buildingTarget[i] >= 0 && goalDist > 0)
                {
                    wantFaceX = dirX;
                    wantFaceY = dirY;
                }
                else if (nearest >= 0 && nearestD2 <= awareness2 && nearestD2 > 0)
                {
                    int nd = Isqrt(nearestD2);
                    wantFaceX = (int)(((long)_posX[nearest] - px) * Fix.OneRaw / nd);
                    wantFaceY = (int)(((long)_posY[nearest] - py) * Fix.OneRaw / nd);
                }
                else if (want > 0)
                {
                    wantFaceX = dirX;
                    wantFaceY = dirY;
                }
                else
                {
                    wantFaceX = reg.FaceX;
                    wantFaceY = reg.FaceY;
                }
                Math2.TurnToward(_faceX[i], _faceY[i], wantFaceX, wantFaceY, cfg.SoldierTurnPerTick,
                    out _newFaceX[i], out _newFaceY[i]);
            }

            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive) continue;
                reg.EngagedCount = reg.EngagedNext;
                if (reg.EngagedNext > 0)
                {
                    reg.FocusX = (int)(reg.FocusSumX / reg.EngagedNext);
                    reg.FocusY = (int)(reg.FocusSumY / reg.EngagedNext);
                }
            }
        }
    }
}
