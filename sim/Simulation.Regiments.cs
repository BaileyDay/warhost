using System;

namespace Warhost.Sim
{
    // Step 3 of the tick: regiment logic. Counts soldiers, moves each regiment's anchor
    // toward its target, turns the formation, and decides which regiments are close
    // enough to an enemy that their soldiers should look for targets.
    public sealed partial class Simulation
    {
        private void UpdateRegiments()
        {
            UpdateRegimentStats();

            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive) continue;
                TakeNextOrder(r);
                Pursue(r);
                MoveAnchor(r);
                TurnFormation(ref reg);
            }
        }

        /// <summary>
        /// One pass over the soldiers: hands out formation ordinals in index order and
        /// gathers each regiment's count, centroid and bounding box.
        /// </summary>
        private void UpdateRegimentStats()
        {
            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                reg.Count = 0;
                reg.EnRoute = 0;
                reg.Marching = reg.Team != CreepTeam;       // goblins about their camp amble: no marching pace for them
                reg.SumX = 0;
                reg.SumY = 0;
                reg.MinX = int.MaxValue;
                reg.MinY = int.MaxValue;
                reg.MaxX = int.MinValue;
                reg.MaxY = int.MinValue;
                reg.MayEngage = false;
                reg.MaxRange = 0;
            }

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;
                ref Regiment reg = ref _regs[_regiment[i]];
                if (_enRoute[i])
                {
                    // Not in the formation yet: no slot, and not part of where the regiment "is".
                    reg.EnRoute++;
                    continue;
                }
                _ordinal[i] = reg.Count++;
                int x = _posX[i], y = _posY[i];
                reg.SumX += x;
                reg.SumY += y;
                if (x < reg.MinX) reg.MinX = x;
                if (x > reg.MaxX) reg.MaxX = x;
                if (y < reg.MinY) reg.MinY = y;
                if (y > reg.MaxY) reg.MaxY = y;
                int ur = Config.Units[_unitType[i]].Range;
                if (ur > reg.MaxRange) reg.MaxRange = ur;
            }

            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive) continue;
                if (reg.Count == 0)
                {
                    if (reg.EnRoute == 0 && !IsBeingMustered(r))
                    {
                        reg.Alive = false;      // wiped out
                        reg.EngagedCount = 0;
                        continue;
                    }
                    // Nobody in formation, but soldiers are on their way: it stands where its anchor is.
                    reg.CentroidX = reg.AnchorX;
                    reg.CentroidY = reg.AnchorY;
                    reg.MinX = reg.MaxX = reg.AnchorX;
                    reg.MinY = reg.MaxY = reg.AnchorY;
                    reg.Columns = 1;
                    reg.Rows = 0;
                    continue;
                }
                reg.CentroidX = (int)(reg.SumX / reg.Count);
                reg.CentroidY = (int)(reg.SumY / reg.Count);
                FormationLayout.Dimensions(reg.Formation, reg.Count, Config.WideRanks, Config.DeepFiles,
                    out reg.Columns, out reg.Rows);
            }

            // Which regiments have an enemy near enough to bother searching for targets, and
            // which have none anywhere near and can march at the faster pace? Bounding
            // boxes only: cheap, and it lets a marching army skip target search entirely.
            int margin = 2 << Fix.FractionalBits;
            int safe = Config.MarchSafeRange;
            int shift = Map.CellShift;
            for (int a = 0; a < _regCount; a++)
            {
                ref Regiment ra = ref _regs[a];
                if (!ra.Alive) continue;
                int range = ChaseRange(ra.Mode);
                if (range > 0)
                {
                    if (ra.MaxRange > range) range = ra.MaxRange;
                    range += margin;
                }

                for (int b = 0; b < _regCount; b++)
                {
                    ref Regiment rb = ref _regs[b];
                    if (!rb.Alive || rb.Team == ra.Team || rb.Count == 0) continue;
                    long gapX = Math2.Gap(ra.MinX, ra.MaxX, rb.MinX, rb.MaxX);
                    long gapY = Math2.Gap(ra.MinY, ra.MaxY, rb.MinY, rb.MaxY);
                    if (gapX <= safe && gapY <= safe) ra.Marching = false;
                    if (range > 0 && gapX <= range && gapY <= range) ra.MayEngage = true;
                }

                // Enemy buildings count as something to fight too.
                for (int id = 0; id < _buildingCount; id++)
                {
                    ref Building building = ref _buildings[id];
                    if (!building.Alive || building.Team == ra.Team) continue;
                    long gapX = Math2.Gap(ra.MinX, ra.MaxX, building.CellX << shift, (building.CellX + building.CellW) << shift);
                    long gapY = Math2.Gap(ra.MinY, ra.MaxY, building.CellY << shift, (building.CellY + building.CellH) << shift);
                    if (gapX <= safe && gapY <= safe) ra.Marching = false;
                    if (range > 0 && gapX <= range && gapY <= range) ra.MayEngage = true;
                }
            }

            ShapeFormations();
        }

        /// <summary>
        /// Decides which regiments are marching loose this tick and fits every formation
        /// to its ground. Runs after the enemy scan, because "no enemy near" is half of
        /// what makes a march loose.
        /// </summary>
        private void ShapeFormations()
        {
            bool fluid = Config.FormationStyle == FormationStyle.Fluid;
            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive || reg.Count == 0)
                {
                    reg.Loose = false;
                    reg.Streams = false;
                    continue;
                }
                // A crowd on its way somewhere streams: each soldier goes there by itself.
                // On an attack-move, engaged soldiers fight and those who can see the fight
                // wrap around into it (GoalFocus), while unengaged soldiers behind buildings
                // keep streaming forward rather than snapping back to a frozen anchor.
                // Goblins are excluded because they amble as a band.
                reg.CrowdRadius = reg.Formation == Formation.Mob ? MobRadius(reg.Count) : 0;
                reg.Streams = fluid && reg.Formation == Formation.Mob && reg.Team != CreepTeam
                    && !reg.Arrived && reg.Mode != RegimentMode.Hold;
                reg.Loose = !reg.Streams && fluid && !reg.Arrived && reg.Marching && reg.Mode != RegimentMode.Hold;
                FitToGround(ref reg);
            }
        }

        /// <summary>True if a barracks or archery range is forming this regiment up, so it should not be struck off while empty.</summary>
        private bool IsBeingMustered(int regiment)
        {
            for (int id = 0; id < _buildingCount; id++)
            {
                ref Building b = ref _buildings[id];
                if (!b.Working || !b.Trains || _teams[b.Team].Defeated) continue;
                int mustering = b.Kind == BuildingKind.ArcheryRange ? b.MusterArcherRegiment
                    : b.Kind == BuildingKind.Stables ? b.MusterRiderRegiment
                    : b.MusterRegiment;
                if ((mustering == regiment || b.MusterGuardRegiment == regiment) && (b.Waiting > 0 || b.AutoTrain)) return true;
            }
            return false;
        }

        private int ChaseRange(RegimentMode mode)
        {
            if (mode == RegimentMode.AttackMove) return Config.EngageRange;
            if (mode == RegimentMode.Hold) return Config.HoldEngageRange;
            return 0;
        }

        private void TurnFormation(ref Regiment reg)
        {
            if (reg.FaceX == reg.WantFaceX && reg.FaceY == reg.WantFaceY) return;

            long dot = (long)reg.FaceX * reg.WantFaceX + (long)reg.FaceY * reg.WantFaceY;
            if (dot < 0)
            {
                if (reg.Formation == Formation.Wedge)
                {
                    // A wedge has a point, so it cannot simply about-face. Re-form.
                    reg.FaceX = reg.WantFaceX;
                    reg.FaceY = reg.WantFaceY;
                    reg.Reversed = false;
                    return;
                }
                // About-face on the spot: flip the facing and mirror the slot layout, which
                // leaves every slot exactly where it was.
                reg.FaceX = -reg.FaceX;
                reg.FaceY = -reg.FaceY;
                reg.Reversed = !reg.Reversed;
            }

            Math2.TurnToward(reg.FaceX, reg.FaceY, reg.WantFaceX, reg.WantFaceY, Config.RegimentTurnPerTick,
                out reg.FaceX, out reg.FaceY);
        }

        /// <summary>
        /// Fluid formations: the point inside the regiment's outline nearest to a
        /// position. A position already inside comes back unchanged.
        ///
        /// The outline is a rectangle as wide and deep as the slot grid would be, or for
        /// a wedge a triangle with its point at the front.
        /// </summary>
        private void ShapePoint(ref Regiment reg, int px, int py, out int x, out int y)
        {
            long dx = (long)px - reg.AnchorX, dy = (long)py - reg.AnchorY;
            if (reg.Formation == Formation.Mob)
            {
                // A crowd: a circle about the anchor with room for everyone, whichever way it faces.
                long radius = MobRadius(reg.Count);
                long d2 = dx * dx + dy * dy;
                if (d2 <= radius * radius)
                {
                    x = px;
                    y = py;
                    return;
                }
                long d = Isqrt(d2);
                x = reg.AnchorX + (int)(dx * radius / d);
                y = reg.AnchorY + (int)(dy * radius / d);
                return;
            }
            long rightX = -reg.FaceY, rightY = reg.FaceX;
            // Measured from the outline's own centre, which may sit behind and beside the anchor.
            long ahead = (dx * reg.FaceX + dy * reg.FaceY) / Fix.OneRaw + reg.Trail;
            long across = (dx * rightX + dy * rightY) / Fix.OneRaw - reg.Side;

            long halfDepth = (long)reg.Rows * Config.SlotSpacing / 2;
            long halfWidth = (long)reg.Columns * Config.SlotSpacing / 2;

            long u = ahead > halfDepth ? halfDepth : ahead < -halfDepth ? -halfDepth : ahead;
            long limit = halfWidth;
            if (reg.Formation == Formation.Wedge && halfDepth > 0)
            {
                // Narrow at the front, full width at the back.
                limit = halfWidth * (halfDepth - u) / (2 * halfDepth);
                if (limit < Config.SlotSpacing / 2) limit = Config.SlotSpacing / 2;
            }
            long v = across > limit ? limit : across < -limit ? -limit : across;

            if (u == ahead && v == across)
            {
                x = px;
                y = py;
                return;
            }
            u -= reg.Trail;
            v += reg.Side;
            x = reg.AnchorX + (int)((reg.FaceX * u + rightX * v) / Fix.OneRaw);
            y = reg.AnchorY + (int)((reg.FaceY * u + rightY * v) / Fix.OneRaw);
        }

        /// <summary>
        /// A soldier's own place in a crowd whose middle is at (cx, cy): the same spot in
        /// the circle for as long as it lives, whoever else is in the crowd (see
        /// <see cref="InitCrowdHomes"/>).
        ///
        /// A crowd on the move streams: every soldier walks to its own place round the
        /// spot the crowd was sent to. One that is already together therefore walks as it
        /// stands, each in a straight line at its own pace; one picked from all over the
        /// map closes up as it goes; and soldiers squeezed into a file by a gap fan out
        /// again on the far side. Nobody forms up round a leader before setting off.
        /// </summary>
        private void CrowdHome(ref Regiment reg, int soldier, int cx, int cy, out int x, out int y)
        {
            int radius = Config.SoldierRadius;
            x = Clamp(cx + (int)((long)_homeX[soldier] * reg.CrowdRadius / Fix.OneRaw), radius, Map.WidthRaw - radius);
            y = Clamp(cy + (int)((long)_homeY[soldier] * reg.CrowdRadius / Fix.OneRaw), radius, Map.HeightRaw - radius);
        }

        /// <summary>
        /// Gives every soldier row a point in the unit circle, spread evenly: row n gets
        /// the n-th point of a Halton sequence (base 2 for how far out, base 3 for the
        /// angle), so any run of rows fills the circle without clumps or gaps. It depends
        /// on the row number alone: nothing here is state, and a death moves nobody else.
        /// </summary>
        private void InitCrowdHomes()
        {
            _homeX = new int[_capacity];
            _homeY = new int[_capacity];
            for (int i = 0; i < _capacity; i++)
            {
                // Radical inverse of i + 1 in base 2 and in base 3, as a fraction num / den.
                long num2 = 0, den2 = 1, num3 = 0, den3 = 1;
                for (int n = i + 1; n > 0; n /= 2) { num2 = num2 * 2 + n % 2; den2 *= 2; }
                for (int n = i + 1; n > 0; n /= 3) { num3 = num3 * 3 + n % 3; den3 *= 3; }
                // Evenly over the area, not over the radius: the root of a uniform number.
                long radius = Isqrt(num2 * Fix.OneRaw / den2 * Fix.OneRaw);
                int step = (int)(num3 * AngleTable.Steps / den3);
                _homeX[i] = (int)(radius * AngleTable.Cos(step) / Fix.OneRaw);
                _homeY[i] = (int)(radius * AngleTable.Sin(step) / Fix.OneRaw);
            }
        }

        /// <summary>How far ahead a streaming soldier looks along its own straight line. Raw Fix.</summary>
        private const int StreamLook = 16 << Fix.FractionalBits;

        /// <summary>
        /// May a streaming soldier walk straight at its place, or must it follow the route
        /// round terrain? Straight if nothing is in the way for the next
        /// <see cref="StreamLook"/> and going that way gets it nearer by the route's own
        /// reckoning. The second half is what keeps it out of dead ends: a bay in the
        /// woods can be clear for sixteen metres toward a place that lies behind its back
        /// wall, and without the check a soldier walks in, is turned round by the route,
        /// sees the bay clear again and walks back in, for ever.
        /// </summary>
        /// <summary>
        /// True if a soldier moving from (ax, ay) to (bx, by) along unit vector (dirX, dirY)
        /// has room for its body on both sides of the line, so it will not clip a building corner.
        /// </summary>
        private bool CapsuleClear(int ax, int ay, int bx, int by, int dirX, int dirY)
        {
            if (!Map.SegmentClear(ax, ay, bx, by)) return false;
            int pad = Config.SoldierRadius * 3 / 4;
            int offX = (int)((long)-dirY * pad / Fix.OneRaw);
            int offY = (int)((long)dirX * pad / Fix.OneRaw);
            return Map.SegmentClear(ax + offX, ay + offY, bx + offX, by + offY)
                && Map.SegmentClear(ax - offX, ay - offY, bx - offX, by - offY);
        }

        private bool StreamStraight(ref Regiment reg, int px, int py, int placeX, int placeY, int dirX, int dirY, int dist)
        {
            int shift = Map.CellShift;
            int ax = px >> shift, ay = py >> shift, bx = placeX >> shift, by = placeY >> shift;
            int minX = (ax < bx ? ax : bx) - 1, maxX = (ax < bx ? bx : ax) + 1;
            int minY = (ay < by ? ay : by) - 1, maxY = (ay < by ? by : ay) + 1;
            // Nothing at all near the straight line between here and there: fast path.
            if (Map.CountBlocked(minX, minY, maxX, maxY) == 0) return true;

            if (dist <= StreamLook) return CapsuleClear(px, py, placeX, placeY, dirX, dirY);

            int aimX = px + (int)((long)dirX * StreamLook / Fix.OneRaw);
            int aimY = py + (int)((long)dirY * StreamLook / Fix.OneRaw);
            if (!CapsuleClear(px, py, aimX, aimY, dirX, dirY)) return false;
            // Chasing somebody it can see: the place moves every few ticks, and a route to
            // each new one would cost more than the dead ends it saved.
            if (reg.Pursuing) return true;

            FlowField field = _flow.Get(reg.TargetCell);
            int here = field.Cost[Map.CellIndexOf(px, py)];
            if (here == FlowField.Unreached) return true;       // no route from here anyway
            int there = field.Cost[Map.CellIndexOf(aimX, aimY)];
            // Sixteen metres straight is eight cells, 80 or more by the route's count. Ask for most of it.
            int gain = (StreamLook >> shift) * FlowField.StraightCost * 6 / 10;
            return there != FlowField.Unreached && there + gain <= here;
        }

        /// <summary>
        /// Radius of the circle a mob of this many stands in, raw Fix: the circle whose
        /// area gives each soldier one slot spacing squared (pi taken as 355 / 113).
        /// </summary>
        private int MobRadius(int count)
        {
            long spacing = Config.SlotSpacing;
            long area = (long)(count < 1 ? 1 : count) * spacing * spacing;     // raw Fix squared
            int radius = Isqrt(area * 113 / 355);
            return radius < spacing ? (int)spacing : radius;
        }

        /// <summary>World position of a formation slot, raw Fix.</summary>
        private void SlotPosition(ref Regiment reg, int ordinal, out int x, out int y)
        {
            FormationLayout.Slot(reg.Formation, ordinal, reg.Count, reg.Columns, reg.Rows,
                out int lateral2, out int forward2);
            if (reg.Reversed)
            {
                lateral2 = -lateral2;
                forward2 = -forward2;
            }

            long half = Config.SlotSpacing / 2;
            long lateral = lateral2 * half + reg.Side;
            long forward = forward2 * half - reg.Trail;
            // Right of the facing direction, with y pointing down the screen.
            long rightX = -reg.FaceY, rightY = reg.FaceX;
            x = reg.AnchorX + (int)((rightX * lateral + reg.FaceX * forward) / Fix.OneRaw);
            y = reg.AnchorY + (int)((rightY * lateral + reg.FaceY * forward) / Fix.OneRaw);
        }
    }

    /// <summary>Integer vector helpers shared by the tick steps. All values raw Fix.</summary>
    internal static class Math2
    {
        /// <summary>Distance between two intervals, 0 if they overlap.</summary>
        public static long Gap(int minA, int maxA, int minB, int maxB)
        {
            if (maxA < minB) return (long)minB - maxA;
            if (maxB < minA) return (long)minA - maxB;
            return 0;
        }

        /// <summary>
        /// Rotates the unit vector (fx, fy) toward the unit vector (wx, wy), moving its tip
        /// by at most maxChord. More than a quarter turn away, it heads for the
        /// perpendicular on the nearer side first, so it never stalls pointing backwards.
        /// </summary>
        public static void TurnToward(int fx, int fy, int wx, int wy, int maxChord, out int outX, out int outY)
        {
            if (fx == wx && fy == wy)
            {
                outX = fx;
                outY = fy;
                return;
            }

            long dot = (long)fx * wx + (long)fy * wy;
            if (dot < 0)
            {
                long cross = (long)fx * wy - (long)fy * wx;
                if (cross >= 0) { wx = -fy; wy = fx; }
                else { wx = fy; wy = -fx; }
            }

            long dx = (long)wx - fx, dy = (long)wy - fy;
            long chord2 = dx * dx + dy * dy;
            if (chord2 <= (long)maxChord * maxChord)
            {
                outX = wx;
                outY = wy;
                return;
            }

            int chord = (int)Fix.SqrtFloor((ulong)chord2);
            Fix nx = Fix.FromRaw(fx + (int)(dx * maxChord / chord));
            Fix ny = Fix.FromRaw(fy + (int)(dy * maxChord / chord));
            Fix.Normalize(nx, ny, out Fix ux, out Fix uy);
            outX = ux.Raw;
            outY = uy.Raw;
        }
    }
}
