using System;
using System.Numerics;

namespace Warhost.Sim
{
    /// <summary>
    /// Static terrain: a grid of open and blocked cells. Never changes during a match.
    /// Coordinates passed in are raw Fix world units unless a parameter says "cell".
    /// </summary>
    public sealed class MapGrid
    {
        /// <summary>Size in cells.</summary>
        public readonly int Width;
        public readonly int Height;
        /// <summary>Cell edge length in whole world units (a power of two).</summary>
        public readonly int CellSizeUnits;
        /// <summary>raw &gt;&gt; CellShift gives the cell coordinate.</summary>
        public readonly int CellShift;
        /// <summary>Map size, raw Fix.</summary>
        public readonly int WidthRaw;
        public readonly int HeightRaw;

        private readonly bool[] _blocked;
        private readonly TerrainKind[] _kind;
        // _prefix[(y) * (Width + 1) + x] = number of blocked cells in [0, x) x [0, y).
        private readonly int[] _prefix;
        private readonly int _blockedCount;
        // Per cell: how far it is from the nearest blocked cell or map edge, in path-cost
        // units (10 per cell straight, 14 diagonal). 0 for a blocked cell.
        private readonly int[] _clearance;

        /// <summary>Clearance of one cell's width: the unit the clearance field is measured in.</summary>
        public const int ClearancePerCell = 10;

        public MapGrid(int widthUnits, int heightUnits, int cellSizeUnits, ReadOnlySpan<CellRect> blockedRects)
        {
            if (cellSizeUnits <= 0 || (cellSizeUnits & (cellSizeUnits - 1)) != 0)
                throw new ArgumentException("cellSize must be a power of two, got " + cellSizeUnits);
            if (widthUnits % cellSizeUnits != 0 || heightUnits % cellSizeUnits != 0)
                throw new ArgumentException("map size must be a multiple of cellSize");

            CellSizeUnits = cellSizeUnits;
            CellShift = Fix.FractionalBits + BitOperations.TrailingZeroCount(cellSizeUnits);
            Width = widthUnits / cellSizeUnits;
            Height = heightUnits / cellSizeUnits;
            WidthRaw = widthUnits << Fix.FractionalBits;
            HeightRaw = heightUnits << Fix.FractionalBits;

            _blocked = new bool[Width * Height];
            _kind = new TerrainKind[Width * Height];
            for (int r = 0; r < blockedRects.Length; r++)
            {
                CellRect rect = blockedRects[r];
                for (int y = rect.Y; y < rect.Y + rect.H; y++)
                {
                    if (y < 0 || y >= Height) continue;
                    for (int x = rect.X; x < rect.X + rect.W; x++)
                    {
                        if (x < 0 || x >= Width) continue;
                        _blocked[y * Width + x] = true;
                        // Later rectangles win where they overlap earlier ones.
                        _kind[y * Width + x] = rect.Kind == TerrainKind.Open ? TerrainKind.Rock : rect.Kind;
                    }
                }
            }

            _prefix = new int[(Width + 1) * (Height + 1)];
            for (int y = 0; y < Height; y++)
            {
                int rowSum = 0;
                for (int x = 0; x < Width; x++)
                {
                    if (_blocked[y * Width + x]) rowSum++;
                    _prefix[(y + 1) * (Width + 1) + (x + 1)] = _prefix[y * (Width + 1) + (x + 1)] + rowSum;
                }
            }
            _blockedCount = _prefix[Height * (Width + 1) + Width];

            // Distance to the nearest wall, by two sweeps over the grid (a chamfer
            // distance: exact enough, and all whole numbers). The map edge counts as a wall.
            _clearance = new int[Width * Height];
            const int Far = 1 << 20;
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    int i = y * Width + x;
                    if (_blocked[i]) { _clearance[i] = 0; continue; }
                    int best = Far;
                    if (x == 0 || y == 0 || x == Width - 1 || y == Height - 1) best = ClearancePerCell;
                    if (x > 0) best = Min(best, _clearance[i - 1] + 10);
                    if (y > 0)
                    {
                        best = Min(best, _clearance[i - Width] + 10);
                        if (x > 0) best = Min(best, _clearance[i - Width - 1] + 14);
                        if (x < Width - 1) best = Min(best, _clearance[i - Width + 1] + 14);
                    }
                    _clearance[i] = best;
                }
            }
            for (int y = Height - 1; y >= 0; y--)
            {
                for (int x = Width - 1; x >= 0; x--)
                {
                    int i = y * Width + x;
                    if (_blocked[i]) continue;
                    int best = _clearance[i];
                    if (x < Width - 1) best = Min(best, _clearance[i + 1] + 10);
                    if (y < Height - 1)
                    {
                        best = Min(best, _clearance[i + Width] + 10);
                        if (x < Width - 1) best = Min(best, _clearance[i + Width + 1] + 14);
                        if (x > 0) best = Min(best, _clearance[i + Width - 1] + 14);
                    }
                    _clearance[i] = best;
                }
            }
        }

        private static int Min(int a, int b)
        {
            return a < b ? a : b;
        }

        /// <summary>
        /// How far a cell is from the nearest wall or map edge: 10 per cell (so 10 means
        /// the wall is the very next cell). 0 for a blocked cell or one off the map.
        /// </summary>
        public int ClearanceOfCell(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= Width || cy >= Height) return 0;
            return _clearance[cy * Width + cx];
        }

        /// <summary>Clearance at a world position (raw Fix), in the same units.</summary>
        public int ClearanceAt(int x, int y)
        {
            return ClearanceOfCell(x >> CellShift, y >> CellShift);
        }

        /// <summary>
        /// True if every cell the straight segment passes through has at least the given
        /// clearance. With a minimum of 1 this is the same question as
        /// <see cref="SegmentClear"/>; with more, it asks for a walkway of some width.
        /// </summary>
        public bool CorridorClear(int ax, int ay, int bx, int by, int minClearance)
        {
            if (minClearance < 1) minClearance = 1;
            long dx = (long)bx - ax;
            long dy = (long)by - ay;
            long adx = dx < 0 ? -dx : dx;
            long ady = dy < 0 ? -dy : dy;
            long longest = adx > ady ? adx : ady;
            int steps = (int)(longest >> (CellShift - 2)) + 1;
            for (int s = 0; s <= steps; s++)
            {
                int x = ax + (int)(dx * s / steps);
                int y = ay + (int)(dy * s / steps);
                if (ClearanceOfCell(x >> CellShift, y >> CellShift) < minClearance) return false;
            }
            return true;
        }

        public int CellCount { get { return Width * Height; } }
        public int BlockedCount { get { return _blockedCount; } }

        public bool IsBlockedCell(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= Width || cy >= Height) return true;
            return _blocked[cy * Width + cx];
        }

        public bool IsBlockedIndex(int cell)
        {
            return _blocked[cell];
        }

        /// <summary>
        /// What a cell is made of. Every kind except Open blocks movement in exactly the
        /// same way: the kind only tells the view what to draw there. Off the map is Open.
        /// </summary>
        public TerrainKind KindAt(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= Width || cy >= Height) return TerrainKind.Open;
            return _kind[cy * Width + cx];
        }

        /// <summary>Cell index of a world position. The position must be inside the map.</summary>
        public int CellIndexOf(int x, int y)
        {
            return (y >> CellShift) * Width + (x >> CellShift);
        }

        /// <summary>World position of a cell's centre, raw Fix.</summary>
        public int CellCenter(int cellCoordinate)
        {
            return (cellCoordinate << CellShift) + (1 << (CellShift - 1));
        }

        /// <summary>Number of blocked cells in the inclusive cell rectangle. Clamped to the map.</summary>
        public int CountBlocked(int cx0, int cy0, int cx1, int cy1)
        {
            if (cx0 < 0) cx0 = 0;
            if (cy0 < 0) cy0 = 0;
            if (cx1 >= Width) cx1 = Width - 1;
            if (cy1 >= Height) cy1 = Height - 1;
            if (cx0 > cx1 || cy0 > cy1) return 0;
            int stride = Width + 1;
            return _prefix[(cy1 + 1) * stride + (cx1 + 1)]
                 - _prefix[cy0 * stride + (cx1 + 1)]
                 - _prefix[(cy1 + 1) * stride + cx0]
                 + _prefix[cy0 * stride + cx0];
        }

        /// <summary>
        /// True if the straight segment between two world points crosses no blocked cell.
        /// Open ground answers in constant time: the walk along the segment only happens
        /// when a blocked cell lies inside the segment's bounding box.
        /// </summary>
        public bool SegmentClear(int ax, int ay, int bx, int by)
        {
            if (_blockedCount == 0) return true;

            int cax = ax >> CellShift, cay = ay >> CellShift;
            int cbx = bx >> CellShift, cby = by >> CellShift;
            int minX = cax < cbx ? cax : cbx, maxX = cax < cbx ? cbx : cax;
            int minY = cay < cby ? cay : cby, maxY = cay < cby ? cby : cay;
            if (CountBlocked(minX, minY, maxX, maxY) == 0) return true;

            // Sample every quarter cell. Fine enough that a 1-cell wall cannot be skipped.
            long dx = (long)bx - ax;
            long dy = (long)by - ay;
            long adx = dx < 0 ? -dx : dx;
            long ady = dy < 0 ? -dy : dy;
            long longest = adx > ady ? adx : ady;
            int steps = (int)(longest >> (CellShift - 2)) + 1;
            for (int s = 0; s <= steps; s++)
            {
                int x = ax + (int)(dx * s / steps);
                int y = ay + (int)(dy * s / steps);
                if (IsBlockedCell(x >> CellShift, y >> CellShift)) return false;
            }
            return true;
        }

        /// <summary>
        /// The open cell nearest to the given cell (itself if open). Searches outward in
        /// square rings with a fixed scan order. Returns -1 if the map has no open cell.
        /// </summary>
        public int NearestOpenCell(int cx, int cy)
        {
            if (cx < 0) cx = 0;
            if (cy < 0) cy = 0;
            if (cx >= Width) cx = Width - 1;
            if (cy >= Height) cy = Height - 1;
            if (!_blocked[cy * Width + cx]) return cy * Width + cx;

            int maxRing = Width > Height ? Width : Height;
            for (int ring = 1; ring <= maxRing; ring++)
            {
                int best = -1;
                long bestDist = long.MaxValue;
                for (int y = cy - ring; y <= cy + ring; y++)
                {
                    if (y < 0 || y >= Height) continue;
                    bool edgeRow = y == cy - ring || y == cy + ring;
                    int step = edgeRow ? 1 : 2 * ring;
                    for (int x = cx - ring; x <= cx + ring; x += step)
                    {
                        if (x < 0 || x >= Width) continue;
                        if (_blocked[y * Width + x]) continue;
                        long ddx = x - cx, ddy = y - cy;
                        long d = ddx * ddx + ddy * ddy;
                        if (d < bestDist)
                        {
                            bestDist = d;
                            best = y * Width + x;
                        }
                    }
                }
                if (best >= 0) return best;
            }
            return -1;
        }
    }

    /// <summary>What a map cell is made of.</summary>
    public enum TerrainKind : byte
    {
        /// <summary>Walkable ground.</summary>
        Open = 0,
        /// <summary>Impassable rock: boulders, ridges, walls.</summary>
        Rock = 1,
        /// <summary>Impassable woodland.</summary>
        Forest = 2,
        /// <summary>A building plot in a town: impassable whether empty, built on or in ruins.</summary>
        Plot = 3,
    }

    /// <summary>A rectangle of blocked cells: top-left cell, size in cells, and what it is made of.</summary>
    public struct CellRect
    {
        public int X;
        public int Y;
        public int W;
        public int H;
        public TerrainKind Kind;

        public CellRect(int x, int y, int w, int h, TerrainKind kind = TerrainKind.Rock)
        {
            X = x;
            Y = y;
            W = w;
            H = h;
            Kind = kind;
        }
    }
}
