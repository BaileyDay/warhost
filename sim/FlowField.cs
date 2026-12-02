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
        private const int BucketCount = 16;            // must exceed the largest step cost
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
