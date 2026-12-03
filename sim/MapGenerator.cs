using System;
using System.Collections.Generic;
using System.Globalization;

namespace Warhost.Sim
{
    /// <summary>What kind of map to generate.</summary>
    public sealed class MapGenOptions
    {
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

        /// <summary>Map edge length in metres for a player count.</summary>
        public static int MapSize(int players)
        {
            int size = 2 * (RingRadius[players] + Margin);
            return (size + 63) / 64 * 64;
        }

        /// <summary>A short name that identifies a generated map, such as "generated:4:1234". Replays store it.</summary>
        public static string Describe(MapGenOptions options)
        {
            return DescriptorPrefix + options.Players.ToString(CultureInfo.InvariantCulture) + ":"
                + options.Seed.ToString(CultureInfo.InvariantCulture);
        }

        public static bool TryParseDescriptor(string text, out MapGenOptions options)
        {
            options = new MapGenOptions();
            if (text == null || !text.StartsWith(DescriptorPrefix, StringComparison.Ordinal)) return false;
            string[] parts = text.Substring(DescriptorPrefix.Length).Split(':');
            if (parts.Length != 2) return false;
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
            SimRng rng = new SimRng(options.Seed * 2654435761UL + (ulong)attempt * 97UL + (ulong)n);
            int size = MapSize(n);
            int radius = RingRadius[n];
            int centre = size / 2;
            int share = AngleTable.Steps / n;                       // one player's slice of the circle
            int turn = rng.NextInt(AngleTable.Steps);               // the whole map is turned by a random amount

            ScenarioDef def = new ScenarioDef();
            def.Name = n + " players";
            def.Description = "Generated map for " + n + " players, seed " + options.Seed.ToString(CultureInfo.InvariantCulture)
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
