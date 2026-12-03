using System;
using System.Collections.Generic;
using System.Globalization;

namespace Warhost.Sim
{
    /// <summary>The lie of the land on a generated map.</summary>
    public enum MapStyle : byte
    {
        /// <summary>Open country with scattered rock and woods.</summary>
        Open = 0,
        /// <summary>
        /// Woods from edge to edge. Each town sits in its own clearing, and the only ways
        /// between them are a few narrow roads through the trees: every approach is a
        /// chokepoint, and armies cannot spread out until they reach a clearing.
        /// </summary>
        Forest = 1,
    }

    /// <summary>What kind of map to generate.</summary>
    public sealed class MapGenOptions
    {
        public MapStyle Style = MapStyle.Open;
        /// <summary>2 to 8.</summary>
        public int Players = 3;
        public ulong Seed = 1;
        /// <summary>Unit types handed out to players in turn. Shorter than Players is fine: it repeats.</summary>
        public string[] Factions = { "human", "orc", "elf" };
        public int StartingGold = 300;
        public int StartingBarracks = 1;
        public int StartingRegiments = 2;
        public int RegimentSize = 150;
    }

    /// <summary>
    /// Makes a match map from a seed and a number of players.
    ///
    /// Two promises:
    ///  - Deterministic. The same options give the same map on every machine, so players
    ///    in a networked game only need to agree on the seed. Whole-number maths and the
    ///    sim's own generator throughout.
    ///  - Fair. Towns sit evenly round a ring, and everything else (mines, rock, woods)
    ///    is laid out for one player's share of the circle and then repeated for each
    ///    player, turned to their position. Nobody gets the better ground.
    ///
    /// The map grows with the player count: the ring is sized so neighbouring towns are
    /// always about the same march apart, and the map is the ring plus a fixed margin.
    /// </summary>
    public static class MapGenerator
    {
        public const int MinPlayers = 2, MaxPlayers = 8;
        public const string DescriptorPrefix = "generated:";

        // Ring radius in metres for 2..8 players: neighbouring towns about 360 m apart.
        private static readonly int[] RingRadius = { 0, 0, 180, 208, 255, 306, 360, 415, 470 };
        private const int Margin = 300;                 // ground beyond the ring, each side
        private const int AreaPerBlob = 14000;          // square metres of map per piece of terrain
        private const int Attempts = 8;

        // A forest map: towns a little further apart, so there is road between their
        // clearings even with two players, and less ground beyond the ring, since nothing
        // out there but the flank mines is ever seen.
        private const int ForestExtraRadius = 70, ForestMargin = 190;

        /// <summary>Distance of the towns from the middle of the map, in metres.</summary>
        private static int Ring(int players, MapStyle style)
        {
            return RingRadius[players] + (style == MapStyle.Forest ? ForestExtraRadius : 0);
        }

        /// <summary>Map edge length in metres for a player count.</summary>
        public static int MapSize(int players, MapStyle style = MapStyle.Open)
        {
            int size = 2 * (Ring(players, style) + (style == MapStyle.Forest ? ForestMargin : Margin));
            return (size + 63) / 64 * 64;
        }

        /// <summary>
        /// A short name that identifies a generated map, such as "generated:4:1234", or
        /// "generated:4:1234:forest" for a style other than open country. Replays store it.
        /// </summary>
        public static string Describe(MapGenOptions options)
        {
            string text = DescriptorPrefix + options.Players.ToString(CultureInfo.InvariantCulture) + ":"
                + options.Seed.ToString(CultureInfo.InvariantCulture);
            // Who plays which people is part of the recipe too, when it is not the usual
            // order: "generated:4:1234:forest:orc+human+elf".
            bool usual = options.Factions.Length == DefaultFactions.Length;
            for (int i = 0; usual && i < DefaultFactions.Length; i++) usual = options.Factions[i] == DefaultFactions[i];
            if (!usual) return text + (options.Style == MapStyle.Forest ? ":forest:" : ":open:") + string.Join("+", options.Factions);
            return text + (options.Style == MapStyle.Forest ? ":forest" : "");
        }

        private static readonly string[] DefaultFactions = { "human", "orc", "elf" };

        public static bool TryParseDescriptor(string text, out MapGenOptions options)
        {
            options = new MapGenOptions();
            if (text == null || !text.StartsWith(DescriptorPrefix, StringComparison.Ordinal)) return false;
            string[] parts = text.Substring(DescriptorPrefix.Length).Split(':');
            if (parts.Length < 2 || parts.Length > 4) return false;
            if (parts.Length >= 3)
            {
                if (parts[2] == "forest") options.Style = MapStyle.Forest;
                else if (parts[2] != "open") return false;
            }
            if (parts.Length == 4)
            {
                string[] factions = parts[3].Split('+');
                for (int i = 0; i < factions.Length; i++)
                {
                    if (factions[i].Length == 0) return false;
                }
                options.Factions = factions;
            }
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out options.Players)) return false;
            if (!ulong.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out options.Seed)) return false;
            return options.Players >= MinPlayers && options.Players <= MaxPlayers;
        }

        /// <summary>
        /// Generates a map. Terrain is random, so a layout could in principle wall a town
        /// or a mine off: each candidate is checked, and if anything cannot be reached the
        /// next candidate (from the next number in the seed's sequence) is tried.
        /// </summary>
        public static ScenarioDef Generate(MapGenOptions options, SimConfig config)
        {
            if (options.Players < MinPlayers || options.Players > MaxPlayers)
                throw new ArgumentException("players must be " + MinPlayers + " to " + MaxPlayers);
            if (options.Players > Simulation.MaxTeams) throw new ArgumentException("more players than the simulation supports");
            if (options.Factions.Length == 0) throw new ArgumentException("at least one faction is needed");

            ScenarioDef? last = null;
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                last = Build(options, config, attempt);
                if (new Simulation(config, last).EverythingIsReachable()) return last;
            }
            // Every attempt had something cut off: fall back to open ground, which cannot.
            last!.Blocked = Array.Empty<CellRect>();
            return last;
        }

        private static ScenarioDef Build(MapGenOptions options, SimConfig config, int attempt)
        {
            int n = options.Players;
            SimRng rng = new SimRng(options.Seed * 2654435761UL + (ulong)attempt * 97UL + (ulong)n + (ulong)options.Style * 7919UL);
            int size = MapSize(n, options.Style);
            int radius = Ring(n, options.Style);
            int centre = size / 2;
            int share = AngleTable.Steps / n;                       // one player's slice of the circle
            int turn = rng.NextInt(AngleTable.Steps);               // the whole map is turned by a random amount

            ScenarioDef def = new ScenarioDef();
            def.Name = n + " players";
            def.Description = (options.Style == MapStyle.Forest ? "Deep forest for " : "Generated map for ") + n + " players, seed " + options.Seed.ToString(CultureInfo.InvariantCulture)
                + ". " + size + " m across. Take mines for gold, train soldiers, destroy the other headquarters.";
            def.Seed = options.Seed;
            def.TeamCount = n;
            def.MapWidth = size;
            def.MapHeight = size;

            // ---- towns, evenly round the ring, each facing the middle ----------------------
            int[] townX = new int[n], townY = new int[n];
            def.Towns = new TownDef[n];
            List<RegimentSpawn> regiments = new List<RegimentSpawn>();
            for (int k = 0; k < n; k++)
            {
                Polar(centre, radius, turn + k * share, out townX[k], out townY[k]);
                townX[k] = townX[k] / 2 * 2;
                townY[k] = townY[k] / 2 * 2;

                // A town faces straight along one axis: whichever points most nearly at the centre.
                int dx = centre - townX[k], dy = centre - townY[k];
                int faceX = 0, faceY = 0;
                if (Abs(dx) >= Abs(dy)) faceX = dx >= 0 ? 1 : -1; else faceY = dy >= 0 ? 1 : -1;

                string unit = options.Factions[k % options.Factions.Length];
                def.Towns[k] = new TownDef
                {
                    Team = (byte)k, Unit = unit, X = Fix.FromInt(townX[k]), Y = Fix.FromInt(townY[k]),
                    FaceX = faceX, FaceY = faceY, Gold = options.StartingGold, Barracks = options.StartingBarracks, Ai = true,
                };
                for (int r = 0; r < options.StartingRegiments; r++)
                {
                    int ahead = 30 + 8 * r;
                    regiments.Add(new RegimentSpawn
                    {
                        Team = (byte)k, Unit = unit, Count = options.RegimentSize, Formation = Formation.Wide, Mode = RegimentMode.Hold,
                        X = Fix.FromInt(townX[k] + faceX * ahead), Y = Fix.FromInt(townY[k] + faceY * ahead),
                        FaceX = Fix.FromInt(faceX), FaceY = Fix.FromInt(faceY),
                    });
                }
            }
            def.Regiments = regiments.ToArray();

            // ---- mines: the same set for every player --------------------------------------
            List<int> mineX = new List<int>(), mineY = new List<int>();
            void Mine(int x, int y)
            {
                // Two players' shares can put a mine on the same spot (the centre, with two players).
                for (int m = 0; m < mineX.Count; m++)
                {
                    if (Abs(mineX[m] - x) < 30 && Abs(mineY[m] - y) < 30) return;
                }
                mineX.Add(x);
                mineY.Add(y);
            }

            Mine(centre, centre);
            for (int k = 0; k < n; k++)
            {
                int angle = turn + k * share;
                Polar(centre, radius + 92, angle, out int hx, out int hy);              // safe, behind the town
                Mine(hx, hy);
                Polar(centre, radius + 7, angle + AngleTable.Steps * 27 / 360, out int sx, out int sy);     // off to one side
                Mine(sx, sy);
                Polar(centre, radius * 52 / 100, angle + share / 2, out int cx, out int cy);                // between neighbours, contested
                Mine(cx, cy);
                Polar(centre, radius + 127, angle + share / 2, out int fx, out int fy);                     // out on the flank
                Mine(fx, fy);
                if (n >= 5)
                {
                    Polar(centre, radius * 45 / 100, angle, out int ix, out int iy);    // bigger maps: something in the wide middle
                    Mine(ix, iy);
                }
            }
            def.MineX = new Fix[mineX.Count];
            def.MineY = new Fix[mineX.Count];
            for (int m = 0; m < mineX.Count; m++)
            {
                def.MineX[m] = Fix.FromInt(mineX[m]);
                def.MineY[m] = Fix.FromInt(mineY[m]);
            }

            if (options.Style == MapStyle.Forest)
            {
                def.Blocked = Forest(rng, config.CellSizeUnits, n, size, radius, centre, share, turn, def, townX, townY, mineX, mineY);
                return def;
            }

            // ---- rock and woods: placed for one share, repeated for every player ------------
            int cell = config.CellSizeUnits;
            int wanted = size * size / n / AreaPerBlob;
            int reach = size / 2 - 20;
            List<CellRect> blocked = new List<CellRect>();
            int[] copyX = new int[n], copyY = new int[n];
            for (int tries = 0, placed = 0; placed < wanted && tries < wanted * 12; tries++)
            {
                bool forest = rng.NextInt(100) < 55;
                int rx = forest ? 6 + rng.NextInt(10) : 2 + rng.NextInt(5);         // radii in cells
                int ry = forest ? 6 + rng.NextInt(10) : 2 + rng.NextInt(5);
                int angle = turn + rng.NextInt(share);
                // Square root of an even spread gives an even spread over area, not bunched at the centre.
                long inner = 40L * 40L, outer = (long)reach * reach;
                int distance = (int)Fix.SqrtFloor((ulong)(inner + (long)(rng.NextUInt() % (uint)(outer - inner))));
                int clearance = (rx > ry ? rx : ry) * cell;                          // the blob's own reach, in metres

                bool fits = true;
                for (int k = 0; k < n && fits; k++)
                {
                    Polar(centre, distance, angle + k * share, out copyX[k], out copyY[k]);
                    fits = Clear(copyX[k], copyY[k], clearance, def, townX, townY, mineX, mineY);
                }
                if (!fits) continue;

                for (int k = 0; k < n; k++)
                {
                    JsonLoader.AddEllipse(blocked, copyX[k] / cell, copyY[k] / cell, rx, ry, forest ? TerrainKind.Forest : TerrainKind.Rock);
                }
                placed++;
            }
            def.Blocked = blocked.ToArray();
            return def;
        }

        // ---- the deep forest ---------------------------------------------------------------------

        private const int TownClearing = 74;            // metres of open ground round a headquarters
        private const int MineClearing = 22;
        private const int CentreClearing = 40;
        private const int RoadHalfWidth = 9;            // roads are 18 m wide: about twenty men abreast

        /// <summary>
        /// Woods everywhere, with clearings and roads cut out of them. The cutting is
        /// worked out once, as distances and angles from the middle of the map, and
        /// repeated for every player turned to their place, so everyone has the same
        /// roads in front of them.
        ///
        /// Each player gets: a clearing for the town and the ground in front of it; a
        /// winding road to the middle; a road to each neighbour that passes the mine they
        /// will fight over; and a clearing and a track for every other mine.
        /// </summary>
        private static CellRect[] Forest(SimRng rng, int cell, int n, int size, int radius, int centre, int share, int turn,
            ScenarioDef def, int[] townX, int[] townY, List<int> mineX, List<int> mineY)
        {
            int cells = size / cell;
            bool[] open = new bool[cells * cells];

            // How far the roads wander off the straight line, as a turn about the middle of
            // the map. Drawn once: the same wander for every player.
            int wander = share / 9;
            int bendA = rng.NextInt(2 * wander + 1) - wander, bendB = rng.NextInt(2 * wander + 1) - wander;
            int bendC = rng.NextInt(2 * wander + 1) - wander, bendD = rng.NextInt(2 * wander + 1) - wander;
            int pushC = 74 + rng.NextInt(16), pushD = 74 + rng.NextInt(16);        // percent of the ring radius

            Circle(open, cells, cell, centre, centre, CentreClearing);
            for (int m = 0; m < mineX.Count; m++) Circle(open, cells, cell, mineX[m], mineY[m], MineClearing);

            for (int k = 0; k < n; k++)
            {
                int angle = turn + k * share;
                int tx = townX[k], ty = townY[k];

                // The town, and the ground in front of it where regiments form up.
                Circle(open, cells, cell, tx, ty, TownClearing);
                // (Barracks muster their regiments in rows up to about 120 m out, 60 m wide.)
                Road(open, cells, cell, tx, ty, tx + def.Towns[k].FaceX * 95, ty + def.Towns[k].FaceY * 95, 44);

                // The road to the middle, in three legs. On the bigger maps it passes the inner mine.
                Polar(centre, radius * 70 / 100, angle + bendA, out int a1x, out int a1y);
                Polar(centre, radius * (n >= 5 ? 45 : 36) / 100, angle + (n >= 5 ? 0 : bendB), out int a2x, out int a2y);
                Road(open, cells, cell, tx, ty, a1x, a1y, RoadHalfWidth);
                Road(open, cells, cell, a1x, a1y, a2x, a2y, RoadHalfWidth);
                Road(open, cells, cell, a2x, a2y, centre, centre, RoadHalfWidth);

                // The road to the next town round the ring, by way of the mine between the two.
                int next = (k + 1) % n;
                Polar(centre, radius * 52 / 100, angle + share / 2, out int midX, out int midY);
                Polar(centre, radius * pushC / 100, angle + share / 4 + bendC, out int c1x, out int c1y);
                Polar(centre, radius * pushD / 100, angle + share * 3 / 4 + bendD, out int c2x, out int c2y);
                Road(open, cells, cell, tx, ty, c1x, c1y, RoadHalfWidth);
                Road(open, cells, cell, c1x, c1y, midX, midY, RoadHalfWidth);
                Road(open, cells, cell, midX, midY, c2x, c2y, RoadHalfWidth);
                Road(open, cells, cell, c2x, c2y, townX[next], townY[next], RoadHalfWidth);

                // Tracks to the player's own mines: the one behind the town, the one to the
                // side, and from there out to the one on the flank.
                Polar(centre, radius + 92, angle, out int behindX, out int behindY);
                Polar(centre, radius + 7, angle + AngleTable.Steps * 27 / 360, out int sideX, out int sideY);
                Polar(centre, radius + 127, angle + share / 2, out int flankX, out int flankY);
                Road(open, cells, cell, tx, ty, behindX, behindY, RoadHalfWidth);
                Road(open, cells, cell, tx, ty, sideX, sideY, RoadHalfWidth);
                Road(open, cells, cell, sideX, sideY, flankX, flankY, RoadHalfWidth - 2);
            }

            // Everything not cut open is woods. One box per run of cells in a row, with
            // runs that repeat exactly on the row below folded into the box above.
            List<CellRect> woods = new List<CellRect>();
            List<int> above = new List<int>(), current = new List<int>();
            for (int y = 0; y < cells; y++)
            {
                current.Clear();
                int x = 0;
                while (x < cells)
                {
                    if (open[y * cells + x]) { x++; continue; }
                    int start = x;
                    while (x < cells && !open[y * cells + x]) x++;

                    int found = -1;
                    for (int a = 0; a < above.Count && found < 0; a++)
                    {
                        CellRect up = woods[above[a]];
                        if (up.X == start && up.W == x - start) found = above[a];
                    }
                    if (found >= 0)
                    {
                        CellRect grown = woods[found];
                        grown.H++;
                        woods[found] = grown;
                    }
                    else
                    {
                        found = woods.Count;
                        woods.Add(new CellRect(start, y, x - start, 1, TerrainKind.Forest));
                    }
                    current.Add(found);
                }
                List<int> swap = above;
                above = current;
                current = swap;
            }
            return woods.ToArray();
        }

        /// <summary>Opens every cell whose middle is within the radius of a point. All in metres.</summary>
        private static void Circle(bool[] open, int cells, int cell, int x, int y, int radius)
        {
            Road(open, cells, cell, x, y, x, y, radius);
        }

        /// <summary>Opens every cell whose middle is within a distance of the line from a to b. All in metres.</summary>
        private static void Road(bool[] open, int cells, int cell, int ax, int ay, int bx, int by, int halfWidth)
        {
            int x0 = ((ax < bx ? ax : bx) - halfWidth) / cell - 1, x1 = ((ax > bx ? ax : bx) + halfWidth) / cell + 1;
            int y0 = ((ay < by ? ay : by) - halfWidth) / cell - 1, y1 = ((ay > by ? ay : by) + halfWidth) / cell + 1;
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            if (x1 > cells - 1) x1 = cells - 1;
            if (y1 > cells - 1) y1 = cells - 1;

            // Measured in half metres, so a cell's middle is a whole number.
            long pax = 2L * ax, pay = 2L * ay, abx = 2L * (bx - ax), aby = 2L * (by - ay);
            long length2 = abx * abx + aby * aby;
            long limit = 4L * halfWidth * halfWidth;
            for (int cy = y0; cy <= y1; cy++)
            {
                for (int cx = x0; cx <= x1; cx++)
                {
                    long apx = 2L * cx * cell + cell - pax, apy = 2L * cy * cell + cell - pay;
                    long along = apx * abx + apy * aby;
                    bool inside;
                    if (length2 == 0 || along <= 0)
                    {
                        inside = apx * apx + apy * apy <= limit;
                    }
                    else if (along >= length2)
                    {
                        long bpx = apx - abx, bpy = apy - aby;
                        inside = bpx * bpx + bpy * bpy <= limit;
                    }
                    else
                    {
                        long cross = apx * aby - apy * abx;
                        inside = cross * cross <= limit * length2;
                    }
                    if (inside) open[cy * cells + cx] = true;
                }
            }
        }

        /// <summary>True if a piece of terrain here leaves towns, their approaches, mines and the roads between neighbours open.</summary>
        private static bool Clear(int x, int y, int clearance, ScenarioDef def, int[] townX, int[] townY, List<int> mineX, List<int> mineY)
        {
            int n = townX.Length;
            for (int k = 0; k < n; k++)
            {
                // The town itself, with room to walk all the way round it.
                if (Near(x, y, townX[k], townY[k], 80 + clearance)) return false;
                // The ground in front of it, where regiments form up and attackers arrive.
                int aheadX = townX[k] + def.Towns[k].FaceX * 130, aheadY = townY[k] + def.Towns[k].FaceY * 130;
                if (NearSegment(x, y, townX[k], townY[k], aheadX, aheadY, 48 + clearance)) return false;
                // The straight road to the next town round the ring.
                int next = (k + 1) % n;
                if (NearSegment(x, y, townX[k], townY[k], townX[next], townY[next], 24 + clearance)) return false;
            }
            for (int m = 0; m < mineX.Count; m++)
            {
                if (Near(x, y, mineX[m], mineY[m], 26 + clearance)) return false;
            }
            return true;
        }

        private static void Polar(int centre, int distance, int step, out int x, out int y)
        {
            x = centre + (int)((long)distance * AngleTable.Cos(step) / Fix.OneRaw);
            y = centre + (int)((long)distance * AngleTable.Sin(step) / Fix.OneRaw);
        }

        private static int Abs(int v)
        {
            return v < 0 ? -v : v;
        }

        private static bool Near(int x, int y, int px, int py, int distance)
        {
            long dx = x - px, dy = y - py;
            return dx * dx + dy * dy < (long)distance * distance;
        }

        /// <summary>True if (x, y) is within the distance of the segment from a to b.</summary>
        private static bool NearSegment(int x, int y, int ax, int ay, int bx, int by, int distance)
        {
            long abx = bx - ax, aby = by - ay;
            long apx = x - ax, apy = y - ay;
            long length2 = abx * abx + aby * aby;
            long along = apx * abx + apy * aby;
            long limit = (long)distance * distance;
            if (length2 == 0 || along <= 0) return apx * apx + apy * apy < limit;
            if (along >= length2) return Near(x, y, bx, by, distance);
            // Squared distance to the line is cross^2 / length^2. Compare without dividing.
            long cross = apx * aby - apy * abx;
            return cross * cross < limit * length2;
        }
    }
}
