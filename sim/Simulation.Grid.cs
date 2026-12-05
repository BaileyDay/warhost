using System;

namespace Warhost.Sim
{
    // Step 2 of the tick: the spatial hash grid. Soldiers are bucketed by cell with a
    // counting sort, so "who is near me" is a walk over a few contiguous array ranges.
    public sealed partial class Simulation
    {
        private int[] _cellCount = Array.Empty<int>();
        private int[] _cellStart = Array.Empty<int>();      // CellCount + 1 entries
        private int[] _cellFill = Array.Empty<int>();
        private int[][] _teamCell = Array.Empty<int[]>();   // soldiers per cell, per team
        private int[] _sortedIndex = Array.Empty<int>();    // soldier index, grouped by cell
        private int[] _sortedX = Array.Empty<int>();        // copies in the same order, so the
        private int[] _sortedY = Array.Empty<int>();        // neighbour loop reads memory in a line
        private byte[] _sortedTeam = Array.Empty<byte>();

        // Cell offsets around a soldier, nearest ring first, for finding the closest
        // enemy-occupied cell. Order within equal distance is fixed (by y, then x).
        private int[] _ringDx = Array.Empty<int>();
        private int[] _ringDy = Array.Empty<int>();
        private int[] _ringDist2 = Array.Empty<int>();

        private void InitGrid()
        {
            int cells = Map.CellCount;
            _cellCount = new int[cells];
            _cellStart = new int[cells + 1];
            _cellFill = new int[cells];
            _teamCell = new int[MaxTeams][];
            for (int t = 0; t < MaxTeams; t++) _teamCell[t] = new int[cells];
            _sortedIndex = new int[_capacity];
            _sortedX = new int[_capacity];
            _sortedY = new int[_capacity];
            _sortedTeam = new byte[_capacity];

            int cellRaw = 1 << Map.CellShift;
            int longest = Config.EngageRange > Config.HoldEngageRange ? Config.EngageRange : Config.HoldEngageRange;
            for (int u = 0; u < Config.Units.Length; u++)
            {
                if (Config.Units[u].Range > longest) longest = Config.Units[u].Range;
            }
            int reach = longest / cellRaw + 2;
            int side = 2 * reach + 1;
            int total = side * side;
            _ringDx = new int[total];
            _ringDy = new int[total];
            _ringDist2 = new int[total];
            int n = 0;
            for (int dy = -reach; dy <= reach; dy++)
            {
                for (int dx = -reach; dx <= reach; dx++)
                {
                    _ringDx[n] = dx;
                    _ringDy[n] = dy;
                    _ringDist2[n] = dx * dx + dy * dy;
                    n++;
                }
            }
            // Stable insertion sort by distance keeps the (y, x) order among equals.
            for (int i = 1; i < total; i++)
            {
                int kx = _ringDx[i], ky = _ringDy[i], kd = _ringDist2[i];
                int j = i - 1;
                while (j >= 0 && _ringDist2[j] > kd)
                {
                    _ringDx[j + 1] = _ringDx[j];
                    _ringDy[j + 1] = _ringDy[j];
                    _ringDist2[j + 1] = _ringDist2[j];
                    j--;
                }
                _ringDx[j + 1] = kx;
                _ringDy[j + 1] = ky;
                _ringDist2[j + 1] = kd;
            }
        }

        private void RebuildGrid()
        {
            int cells = Map.CellCount;
            int width = Map.Width;
            int shift = Map.CellShift;

            Array.Clear(_cellCount, 0, cells);
            for (int t = 0; t < MaxTeams; t++) Array.Clear(_teamCell[t], 0, cells);

            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;
                int cell = (_posY[i] >> shift) * width + (_posX[i] >> shift);
                _cellCount[cell]++;
                _teamCell[_team[i]][cell]++;
            }

            int running = 0;
            for (int c = 0; c < cells; c++)
            {
                _cellStart[c] = running;
                _cellFill[c] = running;
                running += _cellCount[c];
            }
            _cellStart[cells] = running;

            // Ascending soldier index within each cell: the scan order is then fixed.
            for (int i = 0; i < _highWater; i++)
            {
                if (!_alive[i]) continue;
                int cell = (_posY[i] >> shift) * width + (_posX[i] >> shift);
                int k = _cellFill[cell]++;
                _sortedIndex[k] = i;
                _sortedX[k] = _posX[i];
                _sortedY[k] = _posY[i];
                _sortedTeam[k] = _team[i];
            }
        }

        /// <summary>
        /// Looks outward, nearest cells first, for a cell holding an enemy within range,
        /// and returns the closest enemy in that cell. -1 if there is none.
        /// </summary>
        private int FindEnemy(int px, int py, int myTeam, int range)
        {
            int width = Map.Width, height = Map.Height;
            int shift = Map.CellShift;
            int cx = px >> shift, cy = py >> shift;
            int[] mine = _teamCell[myTeam];
            long range2 = (long)range * range;

            int reachCells = (range >> shift) + 1;
            int maxRing2 = reachCells * reachCells * 2;

            for (int n = 0; n < _ringDx.Length; n++)
            {
                if (_ringDist2[n] > maxRing2) break;
                int x = cx + _ringDx[n], y = cy + _ringDy[n];
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                int cell = y * width + x;
                if (_cellCount[cell] == mine[cell]) continue;       // no enemies in this cell

                int best = -1;
                long bestD2 = long.MaxValue;
                int end = _cellStart[cell + 1];
                for (int k = _cellStart[cell]; k < end; k++)
                {
                    if (_sortedTeam[k] == myTeam) continue;
                    long dx = _sortedX[k] - px, dy = _sortedY[k] - py;
                    long d2 = dx * dx + dy * dy;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = _sortedIndex[k];
                    }
                }
                if (best >= 0 && bestD2 <= range2) return best;
            }
            return -1;
        }

        /// <summary>
        /// Deterministic spread targeting for ranged units: instead of every archer
        /// overkilling the single nearest front-row enemy, gathers up to 32 enemies across
        /// the nearest enemy-occupied cells within range and picks one using <paramref name="seed"/>.
        /// Pure integer math, zero allocations, independent of soldier iteration order.
        /// </summary>
        private int FindRangedEnemy(int px, int py, int myTeam, int range, int seed)
        {
            int width = Map.Width, height = Map.Height;
            int shift = Map.CellShift;
            int cx = px >> shift, cy = py >> shift;
            int[] mine = _teamCell[myTeam];
            long range2 = (long)range * range;

            int reachCells = (range >> shift) + 1;
            int maxRing2 = reachCells * reachCells * 2;

            Span<int> candidates = stackalloc int[32];
            int count = 0;
            int cellsSampled = 0;

            for (int n = 0; n < _ringDx.Length; n++)
            {
                if (_ringDist2[n] > maxRing2) break;
                int x = cx + _ringDx[n], y = cy + _ringDy[n];
                if (x < 0 || y < 0 || x >= width || y >= height) continue;
                int cell = y * width + x;
                if (_cellCount[cell] == mine[cell]) continue;

                int end = _cellStart[cell + 1];
                int pickedInCell = 0;
                for (int k = _cellStart[cell]; k < end && count < 32 && pickedInCell < 3; k++)
                {
                    if (_sortedTeam[k] == myTeam) continue;
                    long dx = _sortedX[k] - px, dy = _sortedY[k] - py;
                    if (dx * dx + dy * dy <= range2 && Map.SegmentClear(px, py, _sortedX[k], _sortedY[k]))
                    {
                        candidates[count++] = _sortedIndex[k];
                        pickedInCell++;
                    }
                }
                if (pickedInCell > 0)
                {
                    cellsSampled++;
                    // Sample across up to 16 distinct enemy cells (or 32 enemies) so volleys blanket the ranks.
                    if (count >= 32 || cellsSampled >= 16) break;
                }
            }

            if (count == 0) return -1;
            uint h = (uint)seed;
            h ^= h >> 16;
            h *= 2246822519u;
            h ^= h >> 13;
            h *= 3266489917u;
            h ^= h >> 16;
            return candidates[(int)(h % (uint)count)];
        }
    }
}
