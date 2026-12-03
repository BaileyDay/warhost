namespace Warhost.Sim
{
    // Steps 5 and 6 of the tick: combat, then movement. Phase two of the two-phase update:
    // the intents written during steering are applied here.
    public sealed partial class Simulation
    {
        /// <summary>
        /// Contact combat. A soldier strikes only an enemy it is touching, and only one
        /// per swing. All swings land together: damage goes into a buffer first, so two
        /// soldiers who kill each other on the same tick both die.
        /// </summary>
        private void Combat()
        {
            SimConfig cfg = Config;

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;
                // Count down, and swing on the tick the count reaches zero, so a soldier
                // with a cooldown of N swings every N ticks (not every N + 1).
                if (_attackCooldown[i] > 0)
                {
                    _attackCooldown[i]--;
                    if (_attackCooldown[i] > 0) continue;
                }

                int t = _contactTarget[i];
                if (t < 0)
                {
                    // Nobody to fight, but there may be a wall to hack at.
                    int building = _buildingTarget[i];
                    if (building >= 0)
                    {
                        UnitStats wielder = cfg.Units[_unitType[i]];
                        int blow = wielder.Attack - cfg.BuildingDefense;
                        _buildingDamage[building] += blow < UnitStats.MinimumDamage ? UnitStats.MinimumDamage : blow;
                        _attackCooldown[i] = wielder.CooldownTicks;
                    }
                    continue;
                }

                long dx = (long)_posX[t] - _posX[i];
                long dy = (long)_posY[t] - _posY[i];
                long dist = _contactDist[i];

                // Can only strike what it is facing.
                long facing = _faceX[i] * dx + _faceY[i] * dy;
                if (facing < cfg.AttackArcCos * dist) continue;

                UnitStats stats = cfg.Units[_unitType[i]];
                int defense = cfg.Units[_unitType[t]].Defense;
                int damage = stats.DamageAgainst(defense);

                // A blow that lands outside the victim's own front arc is a flank hit.
                // The bonus is on the attack, so armour still comes off afterwards.
                long victimFacing = -(_faceX[t] * dx + _faceY[t] * dy);
                if (victimFacing < cfg.FlankArcCos * dist)
                {
                    damage = stats.Attack * cfg.FlankDamagePercent / 100 - defense;
                    if (damage < UnitStats.MinimumDamage) damage = UnitStats.MinimumDamage;
                }

                _damage[t] += damage;
                _attackCooldown[i] = stats.CooldownTicks;

                _hitX[_hitCount] = _posX[t];
                _hitY[_hitCount] = _posY[t];
                _hitFromX[_hitCount] = (int)dx;
                _hitFromY[_hitCount] = (int)dy;
                _hitUnit[_hitCount] = _unitType[t];
                _hitAttacker[_hitCount] = i;
                _hitVictim[_hitCount] = t;
                _lastHitFromX[t] = (int)dx;
                _lastHitFromY[t] = (int)dy;
                _hitCount++;
            }

            for (int i = 0; i < _highWater; i++)
            {
                int damage = _damage[i];
                if (damage == 0) continue;
                _damage[i] = 0;
                if (!_alive[i]) continue;
                _hp[i] -= damage;
                if (_hp[i] <= 0) Kill(i);
            }

            ApplyBuildingDamage();
        }

        /// <summary>Applies velocity, separation and facing, then keeps everyone on the map and out of walls.</summary>
        private void Integrate()
        {
            int radius = Config.SoldierRadius;
            int maxX = Map.WidthRaw - radius;
            int maxY = Map.HeightRaw - radius;
            int shift = Map.CellShift;
            bool anyTerrain = Map.BlockedCount > 0;

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;

                int oldX = _posX[i], oldY = _posY[i];
                _prevX[i] = oldX;
                _prevY[i] = oldY;
                _velX[i] = _newVelX[i];
                _velY[i] = _newVelY[i];
                _faceX[i] = _newFaceX[i];
                _faceY[i] = _newFaceY[i];

                int x = Clamp(oldX + _newVelX[i] + _pushX[i], radius, maxX);
                int y = Clamp(oldY + _newVelY[i] + _pushY[i], radius, maxY);

                if (anyTerrain)
                {
                    int cx0 = (x - radius) >> shift, cx1 = (x + radius) >> shift;
                    int cy0 = (y - radius) >> shift, cy1 = (y + radius) >> shift;
                    if (Map.CountBlocked(cx0, cy0, cx1, cy1) > 0)
                    {
                        CollideWithTerrain(ref x, ref y, oldX, oldY, radius);
                    }
                }

                _posX[i] = x;
                _posY[i] = y;
            }
        }

        /// <summary>
        /// Pushes a soldier's circle out of any blocked cell it overlaps. Two passes, so
        /// being pushed out of one cell into its neighbour gets corrected too.
        /// </summary>
        private void CollideWithTerrain(ref int x, ref int y, int oldX, int oldY, int radius)
        {
            int shift = Map.CellShift;
            int cellRaw = 1 << shift;
            long radius2 = (long)radius * radius;

            for (int pass = 0; pass < 2; pass++)
            {
                int cx0 = (x - radius) >> shift, cx1 = (x + radius) >> shift;
                int cy0 = (y - radius) >> shift, cy1 = (y + radius) >> shift;
                for (int cy = cy0; cy <= cy1; cy++)
                {
                    for (int cx = cx0; cx <= cx1; cx++)
                    {
                        if (!Map.IsBlockedCell(cx, cy)) continue;

                        int left = cx << shift, top = cy << shift;
                        int right = left + cellRaw, bottom = top + cellRaw;

                        // Closest point of the cell to the soldier's centre.
                        int nearX = Clamp(x, left, right);
                        int nearY = Clamp(y, top, bottom);
                        long dx = (long)x - nearX, dy = (long)y - nearY;

                        if (dx == 0 && dy == 0)
                        {
                            // Centre is inside the cell. Step back to where it came from.
                            x = oldX;
                            y = oldY;
                            continue;
                        }

                        long d2 = dx * dx + dy * dy;
                        if (d2 >= radius2) continue;

                        if (dy == 0)
                        {
                            x = dx > 0 ? nearX + radius : nearX - radius;
                        }
                        else if (dx == 0)
                        {
                            y = dy > 0 ? nearY + radius : nearY - radius;
                        }
                        else
                        {
                            // Rounding a corner: push straight away from the corner point.
                            int d = Isqrt(d2);
                            if (d == 0) d = 1;
                            x = nearX + (int)(dx * radius / d);
                            y = nearY + (int)(dy * radius / d);
                        }
                    }
                }
            }
        }
    }
}
