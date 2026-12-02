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
            int blockRange = separation + _maxUnitSpeed;         // nearer than this can stop a full step
            long blockRange2 = (long)blockRange * blockRange;
            int maxPush = cfg.SoldierRadius;
            int focusStop = 2 << Fix.FractionalBits;
            int routeAhead = RouteCost(cfg.AnchorLeadLimit);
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

                SlotPosition(ref reg, _ordinal[i], out int slotX, out int slotY);

                // ---- 1. what is this soldier trying to reach? ---------------------------
                int goalKind = GoalSlot;
                int goalX = slotX, goalY = slotY;

                int chase = reg.MayEngage ? ChaseRange(reg.Mode) : 0;
                if (chase > 0 && reg.Mode == RegimentMode.Hold)
                {
                    // Holding: never stray far from the slot, whatever is out there.
                    long sx = (long)slotX - px, sy = (long)slotY - py;
                    if (sx * sx + sy * sy > leash2) chase = 0;
                }
                if (chase > 0)
                {
                    int enemy = -1;
                    int last = _target[i];
                    if (last >= 0 && _alive[last] && _team[last] != myTeam)
                    {
                        long ex = (long)_posX[last] - px, ey = (long)_posY[last] - py;
                        if (ex * ex + ey * ey <= (long)chase * chase) enemy = last;
                    }
                    if (enemy < 0) enemy = FindEnemy(px, py, myTeam, chase);
                    if (enemy >= 0 && Map.SegmentClear(px, py, _posX[enemy], _posY[enemy]))
                    {
                        goalKind = GoalEnemy;
                        goalX = _posX[enemy];
                        goalY = _posY[enemy];
                        reg.EngagedNext++;
                        reg.FocusSumX += goalX;
                        reg.FocusSumY += goalY;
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

                if (goalDist > ArriveEpsilon)
                {
                    dirX = (int)(gx * Fix.OneRaw / goalDist);
                    dirY = (int)(gy * Fix.OneRaw / goalDist);

                    if (goalKind == GoalSlot)
                    {
                        if (reg.Routing)
                        {
                            // The regiment is going around terrain. Forget the slot and
                            // walk the route, but do not get far ahead of the anchor.
                            FlowField field = _flow.Get(reg.TargetCell);
                            int cell = (py >> shift) * width + (px >> shift);
                            byte d = field.Direction[cell];
                            if (d != FlowField.NoDirection && field.Cost[cell] > reg.AnchorRouteCost - routeAhead)
                            {
                                dirX = FlowField.DirX[d];
                                dirY = FlowField.DirY[d];
                                want = speed;
                            }
                        }
                        else if (Map.SegmentClear(px, py, slotX, slotY))
                        {
                            want = goalDist < speed ? goalDist : speed;
                            shoulderThrough = true;
                        }
                        else
                        {
                            // The slot is behind terrain: follow the regiment's route instead.
                            FlowField field = _flow.Get(reg.TargetCell);
                            byte d = field.Direction[(py >> shift) * width + (px >> shift)];
                            if (d != FlowField.NoDirection)
                            {
                                dirX = FlowField.DirX[d];
                                dirY = FlowField.DirY[d];
                            }
                            want = speed;
                        }
                    }
                    else
                    {
                        int stop = goalKind == GoalEnemy ? separation : focusStop;
                        int room = goalDist - stop;
                        if (room > 0) want = room < speed ? room : speed;
                    }
                }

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
                        if (d2 >= blockRange2) continue;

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

                _newVelX[i] = _velX[i] + (int)((vx - _velX[i]) * cfg.Acceleration / Fix.OneRaw);
                _newVelY[i] = _velY[i] + (int)((vy - _velY[i]) * cfg.Acceleration / Fix.OneRaw);

                pushX = pushX * cfg.SeparationStiffness / Fix.OneRaw;
                pushY = pushY * cfg.SeparationStiffness / Fix.OneRaw;
                if (pushX > maxPush) pushX = maxPush; else if (pushX < -maxPush) pushX = -maxPush;
                if (pushY > maxPush) pushY = maxPush; else if (pushY < -maxPush) pushY = -maxPush;
                _pushX[i] = (int)pushX;
                _pushY[i] = (int)pushY;

                // ---- 5. who can this soldier hit, and which way does it turn? ---------------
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

                int wantFaceX, wantFaceY;
                if (nearest >= 0 && nearestD2 <= awareness2 && nearestD2 > 0)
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
