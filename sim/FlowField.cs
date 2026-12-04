using System;

namespace Warhost.Sim
{
    /// <summary>
    /// For one destination cell: the direction every other cell should walk to get there
    /// by the shortest path around blocked terrain.
    /// </summary>
    public sealed class FlowField
    {
        public const byte NoDirection = 255;

        // Index order is also the neighbour scan order in the search. Do not reorder:
        // it decides which of two equally short paths wins.
        // Directions come in opposite pairs (index ^ 1 is the reverse step).
        internal static readonly int[] StepX = { 1, -1, 0, 0, 1, -1, 1, -1 };
        internal static readonly int[] StepY = { 0, 0, 1, -1, 1, -1, -1, 1 };

        /// <summary>Unit vector for each direction index, raw Fix. Diagonals are 0.70710.</summary>
        public static readonly int[] DirX = { 65536, -65536, 0, 0, 46340, -46340, 46340, -46340 };
        public static readonly int[] DirY = { 0, 0, 65536, -65536, 46340, -46340, -46340, 46340 };

        public int DestinationCell;
        internal int CreatedOrder;

        /// <summary>
        /// Per cell: index into DirX/DirY of the step toward the destination, or
        /// <see cref="NoDirection"/> for the destination itself, blocked cells and cells
        /// that cannot reach it.
        /// </summary>
        public readonly byte[] Direction;

        /// <summary>
        /// Per cell: path cost to the destination (10 per straight step, 14 per diagonal),
        /// or <see cref="Unreached"/>. Lets callers ask which of two points is further
        /// along the route.
        /// </summary>
        public readonly int[] Cost;

        public const int Unreached = int.MaxValue;
        /// <summary>Cost of walking one cell in a straight line.</summary>
        public const int StraightCost = 10;

        internal FlowField(int cellCount)
        {
            Direction = new byte[cellCount];
            Cost = new int[cellCount];
        }
    }

    /// <summary>
    /// Builds flow fields on demand and keeps the most recent ones. A field depends only
    /// on the map and the destination cell, so caching cannot change sim results: an
    /// evicted field is simply rebuilt identically. Eviction is oldest-created first.
    /// </summary>
    public sealed class FlowFieldCache
    {
        private const int StraightCost = FlowField.StraightCost;
        private const int DiagonalCost = 14;
        private const int BucketCount = 64;            // must exceed the largest step cost (14 + the largest wall penalty)

        // Extra cost for stepping into a cell near a wall, by how many cells away the
        // wall is. Routes therefore keep a few metres off rock and woods where there is
        // room, and still squeeze through a gap when that is the only way.
        private static readonly int[] WallPenalty = { 0, 20, 10, 5, 2 };
        private const int Unreached = FlowField.Unreached;

        private readonly MapGrid _map;
        private readonly FlowField[] _fields;
        private int _fieldCount;
        private int _createdCounter;

        // Scratch for the search, reused across builds.
        private readonly int[][] _buckets;
        private readonly int[] _bucketSizes;

        public int BuildCount { get; private set; }

        public FlowFieldCache(MapGrid map, int capacity)
        {
            _map = map;
            _fields = new FlowField[capacity < 1 ? 1 : capacity];
            _buckets = new int[BucketCount][];
            _bucketSizes = new int[BucketCount];
            for (int b = 0; b < BucketCount; b++) _buckets[b] = new int[256];
        }

        /// <summary>
        /// The direction to walk from a world position, as a unit vector (raw Fix). The
        /// field stores one of eight directions per cell; this blends the four cells
        /// around the position, so a walker's heading changes smoothly as it moves
        /// instead of snapping in 45 degree steps. False if nothing nearby has a route.
        /// </summary>
        public bool Sample(FlowField field, int x, int y, out int dirX, out int dirY)
        {
            int shift = _map.CellShift;
            int cellRaw = 1 << shift;
            int ownX = x >> shift, ownY = y >> shift;
            byte ownDir = FlowField.NoDirection;
            if (ownX >= 0 && ownY >= 0 && ownX < _map.Width && ownY < _map.Height)
            {
                ownDir = field.Direction[ownY * _map.Width + ownX];
            }

            // Work in the grid of cell centres.
            int gx = x - cellRaw / 2, gy = y - cellRaw / 2;
            int cx = gx >> shift, cy = gy >> shift;
            // How far across the square of four cell centres the position is, 0 to 256.
            // (Kept small on purpose: the sums below are squared.)
            const int Whole = 256;
            long tx = (long)(gx - (cx << shift)) * Whole >> shift;
            long ty = (long)(gy - (cy << shift)) * Whole >> shift;

            long sumX = 0, sumY = 0;
            for (int oy = 0; oy <= 1; oy++)
            {
                for (int ox = 0; ox <= 1; ox++)
                {
                    int px = cx + ox, py = cy + oy;
                    if (px < 0 || py < 0 || px >= _map.Width || py >= _map.Height) continue;
                    byte d = field.Direction[py * _map.Width + px];
                    if (d == FlowField.NoDirection) continue;
                    // Never blend across a split (e.g. left vs right around a building front face
                    // or perpendicular directions around a convex corner), which would average
                    // into a vector pointing straight into the wall.
                    if (ownDir != FlowField.NoDirection)
                    {
                        long dot = (long)FlowField.DirX[d] * FlowField.DirX[ownDir]
                                 + (long)FlowField.DirY[d] * FlowField.DirY[ownDir];
                        if (dot <= 0) continue;
                    }
                    long weight = (ox == 0 ? Whole - tx : tx) * (oy == 0 ? Whole - ty : ty) / Whole;
                    sumX += FlowField.DirX[d] * weight;
                    sumY += FlowField.DirY[d] * weight;
                }
            }

            long length = (long)Fix.SqrtFloor((ulong)(sumX * sumX + sumY * sumY));
            if (length > 0)
            {
                dirX = (int)(sumX * Fix.OneRaw / length);
                dirY = (int)(sumY * Fix.OneRaw / length);
                // If the blended direction would step into a blocked cell, fall back to the
                // walker's own cell (which Dijkstra guarantees steps into open ground).
                int probeX = x + (int)((long)dirX * (cellRaw / 2) / Fix.OneRaw);
                int probeY = y + (int)((long)dirY * (cellRaw / 2) / Fix.OneRaw);
                if (ownDir == FlowField.NoDirection || !_map.IsBlockedCell(probeX >> shift, probeY >> shift))
                {
                    return true;
                }
            }

            // The blend cancelled out, pointed into a wall, or found nothing: fall back to the walker's own cell.
            if (ownDir != FlowField.NoDirection)
            {
                dirX = FlowField.DirX[ownDir];
                dirY = FlowField.DirY[ownDir];
                return true;
            }
            dirX = 0;
            dirY = 0;
            return false;
        }

        public FlowField Get(int destinationCell)
        {
            for (int i = 0; i < _fieldCount; i++)
            {
                if (_fields[i].DestinationCell == destinationCell) return _fields[i];
            }

            FlowField field;
            if (_fieldCount < _fields.Length)
            {
                field = new FlowField(_map.CellCount);
                _fields[_fieldCount++] = field;
            }
            else
            {
                int oldest = 0;
                for (int i = 1; i < _fieldCount; i++)
                {
                    if (_fields[i].CreatedOrder < _fields[oldest].CreatedOrder) oldest = i;
                }
                field = _fields[oldest];
            }

            field.DestinationCell = destinationCell;
            field.CreatedOrder = _createdCounter++;
            Build(field);
            return field;
        }

        /// <summary>
        /// Dijkstra outward from the destination over 8 neighbours (10 straight, 14
        /// diagonal). Step costs are small integers, so a ring of buckets replaces the
        /// priority queue. A diagonal step is only allowed when both cells it squeezes
        /// between are open, so paths never cut a wall corner.
        /// </summary>
        private void Build(FlowField field)
        {
            BuildCount++;
            int width = _map.Width;
            int height = _map.Height;
            byte[] direction = field.Direction;
            int[] cost = field.Cost;

            Array.Fill(cost, Unreached);
            Array.Fill(direction, FlowField.NoDirection);
            for (int b = 0; b < BucketCount; b++) _bucketSizes[b] = 0;

            int destination = field.DestinationCell;
            if (destination < 0 || destination >= cost.Length || _map.IsBlockedIndex(destination)) return;

            cost[destination] = 0;
            Push(0, destination);
            int pending = 1;
            int current = 0;

            while (pending > 0)
            {
                int bucket = current % BucketCount;
                // Entries can be appended to this same bucket while it drains (never, with
                // positive step costs, but the loop reads the live size to stay correct).
                for (int n = 0; n < _bucketSizes[bucket]; n++)
                {
                    int cell = _buckets[bucket][n];
                    pending--;
                    if (cost[cell] != current) continue;       // stale entry

                    int cx = cell % width;
                    int cy = cell / width;
                    for (int d = 0; d < 8; d++)
                    {
                        int nx = cx + FlowField.StepX[d];
                        int ny = cy + FlowField.StepY[d];
                        if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                        int next = ny * width + nx;
                        if (_map.IsBlockedIndex(next)) continue;

                        int step = StraightCost;
                        if (d >= 4)
                        {
                            if (_map.IsBlockedIndex(cy * width + nx) || _map.IsBlockedIndex(ny * width + cx)) continue;
                            step = DiagonalCost;
                        }
                        // The walker is stepping from 'next' into 'cell': charge for how
                        // close to a wall the cell being left behind is, so hugging costs.
                        int away = _map.ClearanceOfCell(nx, ny) / MapGrid.ClearancePerCell;
                        if (away < WallPenalty.Length) step += WallPenalty[away];

                        int candidate = current + step;
                        if (candidate < cost[next])
                        {
                            cost[next] = candidate;
                            // The walker goes from 'next' back to 'cell': the opposite step.
                            direction[next] = (byte)(d ^ 1);
                            Push(candidate % BucketCount, next);
                            pending++;
                        }
                    }
                }
                _bucketSizes[bucket] = 0;
                current++;
            }
        }

        private void Push(int bucket, int cell)
        {
            int size = _bucketSizes[bucket];
            int[] items = _buckets[bucket];
            if (size == items.Length)
            {
                Array.Resize(ref items, size * 2);
                _buckets[bucket] = items;
            }
            items[size] = cell;
            _bucketSizes[bucket] = size + 1;
        }
    }
}
