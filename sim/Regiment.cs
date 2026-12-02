namespace Warhost.Sim
{
    /// <summary>
    /// A regiment: the thing the player orders around. Its soldiers live in the
    /// simulation's soldier arrays and point back here by regiment id.
    /// All positions and vectors are raw Fix.
    /// </summary>
    public struct Regiment
    {
        // ---- persistent state (hashed) ------------------------------------------------
        public bool Alive;
        public byte Team;
        public byte UnitType;
        public Formation Formation;
        public RegimentMode Mode;
        /// <summary>True once the anchor has reached the target.</summary>
        public bool Arrived;
        /// <summary>
        /// Slot layout is mirrored front-to-back. Set when the regiment is ordered to go
        /// the opposite way, so soldiers turn on the spot instead of counter-marching
        /// through each other.
        /// </summary>
        public bool Reversed;

        /// <summary>Centre of the formation.</summary>
        public int AnchorX, AnchorY;
        /// <summary>Unit vector the formation currently faces.</summary>
        public int FaceX, FaceY;
        /// <summary>Unit vector the formation is turning toward.</summary>
        public int WantFaceX, WantFaceY;
        public int TargetX, TargetY;
        public int TargetCell;

        /// <summary>Soldiers that were chasing or fighting an enemy last tick.</summary>
        public int EngagedCount;
        /// <summary>Average position of the enemies those soldiers were after.</summary>
        public int FocusX, FocusY;

        // ---- derived every tick from the soldiers (not hashed) -------------------------
        /// <summary>Soldiers in the formation. Reinforcements still walking to it are counted in EnRoute.</summary>
        public int Count;
        public int EnRoute;
        /// <summary>No enemy is anywhere near, so the regiment marches at its faster pace.</summary>
        public bool Marching;
        /// <summary>How far the anchor moved this tick. Soldiers in a fluid formation move with it.</summary>
        public int VelX, VelY;
        public int Columns, Rows;
        public int CentroidX, CentroidY;
        public int MinX, MinY, MaxX, MaxY;
        /// <summary>An enemy regiment is close enough that soldiers should look for targets.</summary>
        public bool MayEngage;
        /// <summary>
        /// The straight line to the target is blocked, so the regiment is walking a route
        /// around terrain. Soldiers drop their slots and follow the route as a column.
        /// </summary>
        public bool Routing;
        /// <summary>Route cost at the anchor while <see cref="Routing"/>.</summary>
        public int AnchorRouteCost;

        // ---- scratch accumulators -------------------------------------------------------
        internal long SumX, SumY;
        internal long FocusSumX, FocusSumY;
        internal int EngagedNext;
    }

    /// <summary>Where each soldier stands in a formation.</summary>
    public static class FormationLayout
    {
        /// <summary>Number of files (columns) and ranks (rows) for a soldier count.</summary>
        public static void Dimensions(Formation formation, int count, int wideRanks, int deepFiles,
            out int columns, out int rows)
        {
            if (count <= 0)
            {
                columns = 1;
                rows = 0;
                return;
            }

            if (formation == Formation.Wedge)
            {
                // Row r holds 2r + 1 soldiers, so r rows hold r * r.
                rows = (int)Fix.SqrtFloor((ulong)(count - 1)) + 1;
                columns = 2 * rows - 1;
                return;
            }

            if (formation == Formation.Wide)
            {
                // A line is wideRanks deep until it gets very large, then it thickens as it
                // widens (about sixteen times as wide as deep), or a regiment of a thousand
                // would be a line a quarter of a kilometre long.
                int ranks = (int)Fix.SqrtFloor((ulong)(count / 16));
                if (ranks < wideRanks) ranks = wideRanks;
                columns = (count + ranks - 1) / ranks;
            }
            else
            {
                columns = count < deepFiles ? count : deepFiles;
            }
            if (columns < 1) columns = 1;
            rows = (count + columns - 1) / columns;
        }

        /// <summary>
        /// Position of the soldier with the given ordinal (0 = first), in half-spacings:
        /// lateral2 is to the right of centre, forward2 is ahead of centre. Multiply by
        /// half the slot spacing to get world distance.
        ///
        /// Rows are filled in a snake (left to right, then right to left), so when a
        /// soldier dies everyone behind it in the order shifts to an adjacent slot rather
        /// than running across the whole formation.
        /// </summary>
        public static void Slot(Formation formation, int ordinal, int count, int columns, int rows,
            out int lateral2, out int forward2)
        {
            int row, index, inRow;
            if (formation == Formation.Wedge)
            {
                row = (int)Fix.SqrtFloor((ulong)ordinal);
                index = ordinal - row * row;
                inRow = row == rows - 1 ? count - row * row : 2 * row + 1;
            }
            else
            {
                row = ordinal / columns;
                index = ordinal - row * columns;
                inRow = row == rows - 1 ? count - row * columns : columns;
            }

            if ((row & 1) == 1) index = inRow - 1 - index;
            lateral2 = 2 * index - (inRow - 1);
            forward2 = (rows - 1) - 2 * row;
        }
    }
}
