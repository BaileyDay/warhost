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
                MoveAnchor(ref reg);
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
                reg.SumX = 0;
                reg.SumY = 0;
                reg.MinX = int.MaxValue;
                reg.MinY = int.MaxValue;
                reg.MaxX = int.MinValue;
                reg.MaxY = int.MinValue;
                reg.MayEngage = false;
            }

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;
                ref Regiment reg = ref _regs[_regiment[i]];
                _ordinal[i] = reg.Count++;
                int x = _posX[i], y = _posY[i];
                reg.SumX += x;
                reg.SumY += y;
                if (x < reg.MinX) reg.MinX = x;
                if (x > reg.MaxX) reg.MaxX = x;
                if (y < reg.MinY) reg.MinY = y;
                if (y > reg.MaxY) reg.MaxY = y;
            }

            for (int r = 0; r < _regCount; r++)
            {
                ref Regiment reg = ref _regs[r];
                if (!reg.Alive) continue;
                if (reg.Count == 0)
                {
                    reg.Alive = false;          // wiped out
                    reg.EngagedCount = 0;
                    continue;
                }
                reg.CentroidX = (int)(reg.SumX / reg.Count);
                reg.CentroidY = (int)(reg.SumY / reg.Count);
                FormationLayout.Dimensions(reg.Formation, reg.Count, Config.WideRanks, Config.DeepFiles,
                    out reg.Columns, out reg.Rows);
            }

            // Which regiments have an enemy regiment near enough to bother searching?
            // Bounding boxes only: cheap, and it lets a marching army skip target search.
            int margin = 2 << Fix.FractionalBits;
            for (int a = 0; a < _regCount; a++)
            {
                ref Regiment ra = ref _regs[a];
                if (!ra.Alive) continue;
                int range = ChaseRange(ra.Mode);
                if (range <= 0) continue;
                range += margin;
                for (int b = 0; b < _regCount; b++)
                {
                    ref Regiment rb = ref _regs[b];
                    if (!rb.Alive || rb.Team == ra.Team) continue;
                    long gapX = Math2.Gap(ra.MinX, ra.MaxX, rb.MinX, rb.MaxX);
                    long gapY = Math2.Gap(ra.MinY, ra.MaxY, rb.MinY, rb.MaxY);
                    if (gapX <= range && gapY <= range)
                    {
                        ra.MayEngage = true;
                        break;
                    }
                }
            }
        }

        private int ChaseRange(RegimentMode mode)
        {
            if (mode == RegimentMode.AttackMove) return Config.EngageRange;
            if (mode == RegimentMode.Hold) return Config.HoldEngageRange;
            return 0;
        }

        private void MoveAnchor(ref Regiment reg)
        {
            reg.Routing = false;
            if (reg.Arrived) return;

            long toTargetX = (long)reg.TargetX - reg.AnchorX;
            long toTargetY = (long)reg.TargetY - reg.AnchorY;
            long anchorDist2 = toTargetX * toTargetX + toTargetY * toTargetY;
            int step = _unitMarchSpeed[reg.UnitType];
            int dist = Isqrt(anchorDist2);

            int dirX, dirY;
            bool wait;
            if (Map.SegmentClear(reg.AnchorX, reg.AnchorY, reg.TargetX, reg.TargetY))
            {
                dirX = dist > 0 ? (int)(toTargetX * Fix.OneRaw / dist) : 0;
                dirY = dist > 0 ? (int)(toTargetY * Fix.OneRaw / dist) : 0;

                // Do not run away from the soldiers: wait while the body of the regiment
                // is well behind the anchor.
                long lagX = (long)reg.CentroidX - reg.AnchorX;
                long lagY = (long)reg.CentroidY - reg.AnchorY;
                long lead = Config.AnchorLeadLimit;
                long cx = (long)reg.TargetX - reg.CentroidX;
                long cy = (long)reg.TargetY - reg.CentroidY;
                wait = lagX * lagX + lagY * lagY > lead * lead && cx * cx + cy * cy > anchorDist2;
            }
            else
            {
                FlowField field = _flow.Get(reg.TargetCell);
                int anchorCell = Map.CellIndexOf(reg.AnchorX, reg.AnchorY);
                byte d = field.Direction[anchorCell];
                if (d == FlowField.NoDirection)
                {
                    // No route. Stop here rather than walk into a wall forever.
                    reg.TargetX = reg.AnchorX;
                    reg.TargetY = reg.AnchorY;
                    reg.TargetCell = anchorCell;
                    reg.Arrived = true;
                    if (reg.Mode == RegimentMode.Move) reg.Mode = RegimentMode.Hold;
                    return;
                }
                dirX = FlowField.DirX[d];
                dirY = FlowField.DirY[d];
                reg.Routing = true;
                reg.AnchorRouteCost = field.Cost[anchorCell];

                // Same idea as above, measured along the route instead of in a straight
                // line: wait while the body of the regiment has further still to walk.
                int centroidCost = field.Cost[Map.CellIndexOf(reg.CentroidX, reg.CentroidY)];
                wait = centroidCost != FlowField.Unreached
                    && centroidCost - reg.AnchorRouteCost > RouteCost(Config.AnchorLeadLimit);
            }

            // An attack-moving regiment stops to fight.
            if (reg.Mode == RegimentMode.AttackMove && reg.EngagedCount > 0) return;
            if (wait) return;

            if (dist <= step)
            {
                reg.AnchorX = reg.TargetX;
                reg.AnchorY = reg.TargetY;
                reg.Arrived = true;
                reg.Routing = false;
                if (reg.Mode == RegimentMode.Move) reg.Mode = RegimentMode.Hold;
                return;
            }

            bool faceIt = dist > (2 << Fix.FractionalBits);     // ignore the last wobble before arrival

            reg.AnchorX += (int)((long)dirX * step / Fix.OneRaw);
            reg.AnchorY += (int)((long)dirY * step / Fix.OneRaw);
            if (faceIt)
            {
                reg.WantFaceX = dirX;
                reg.WantFaceY = dirY;
            }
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

        /// <summary>A straight-line distance (raw Fix) expressed in flow-field cost.</summary>
        private int RouteCost(int distance)
        {
            return (int)((long)distance * FlowField.StraightCost >> Map.CellShift);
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
            long lateral = lateral2 * half;
            long forward = forward2 * half;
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
