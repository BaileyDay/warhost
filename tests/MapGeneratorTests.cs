using System;
using System.Globalization;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    /// <summary>Generated maps: the same on every machine, fair to every player, and bigger with more players.</summary>
    public class MapGeneratorTests
    {
        private readonly ITestOutputHelper _output;

        public MapGeneratorTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static ScenarioDef Make(int players, ulong seed)
        {
            return MapGenerator.Generate(new MapGenOptions { Players = players, Seed = seed }, TestData.Config());
        }

        private static long Distance(int ax, int ay, int bx, int by)
        {
            long dx = ax - bx, dy = ay - by;
            return (long)Fix.SqrtFloor((ulong)(dx * dx + dy * dy));
        }

        // ---- the angle table ----------------------------------------------------------------------

        [Fact]
        public void AngleTable_IsACircleThatDividesEvenlyForEveryPlayerCount()
        {
            for (int n = MapGenerator.MinPlayers; n <= MapGenerator.MaxPlayers; n++) Assert.Equal(0, AngleTable.Steps % n);

            Assert.Equal(Fix.OneRaw, AngleTable.Cos(0));
            Assert.Equal(0, AngleTable.Sin(0));
            Assert.Equal(Fix.OneRaw, AngleTable.Sin(AngleTable.Steps / 4));
            Assert.Equal(-Fix.OneRaw, AngleTable.Cos(AngleTable.Steps / 2));
            Assert.Equal(AngleTable.Cos(5), AngleTable.Cos(5 + AngleTable.Steps));      // wraps round
            Assert.Equal(AngleTable.Cos(5), AngleTable.Cos(-5));

            for (int step = 0; step < AngleTable.Steps; step++)
            {
                long c = AngleTable.Cos(step), s = AngleTable.Sin(step);
                long length2 = c * c + s * s;
                long one2 = (long)Fix.OneRaw * Fix.OneRaw;
                Assert.InRange(length2, one2 - 2 * Fix.OneRaw, one2 + 2 * Fix.OneRaw);  // unit length, to the last digit
            }
        }

        // ---- every player count ---------------------------------------------------------------------

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        [InlineData(8)]
        public void EveryPlayerGetsATownOnOpenGroundThatEveryoneCanReach(int players)
        {
            SimConfig config = TestData.Config();
            ScenarioDef def = Make(players, 20261202);
            Simulation sim = new Simulation(config, def);

            Assert.Equal(players, sim.TeamCount);
            Assert.Equal(players, def.Towns.Length);
            Assert.Equal(MapGenerator.MapSize(players), def.MapWidth);
            Assert.Equal(def.MapWidth / config.CellSizeUnits, sim.Map.Width);
            Assert.True(sim.EverythingIsReachable(), "something on the map is walled off");
            Assert.True(def.Blocked.Length > 0, "the map has no terrain at all");

            int size = def.MapWidth << 16;
            string[] factions = { "human", "orc", "elf" };
            for (int t = 0; t < players; t++)
            {
                TeamState team = sim.TeamInfo(t);
                Assert.True(team.HasTown);
                Assert.Equal(factions[t % 3], config.Units[team.UnitType].Name);
                Assert.Equal(300, team.Gold);
                Assert.Equal(300, sim.AliveCount(t));
                // Well inside the map, with room behind it.
                Assert.InRange(team.TownX, 200 << 16, size - (200 << 16));
                Assert.InRange(team.TownY, 200 << 16, size - (200 << 16));
                // Facing into the map: the centre is ahead of the town, not behind it.
                long ahead = (long)(size / 2 - team.TownX) * team.FaceX + (long)(size / 2 - team.TownY) * team.FaceY;
                Assert.True(ahead > 0, "town " + t + " faces away from the middle");
            }

            // Neighbours round the ring are about the same march apart whatever the player count.
            for (int t = 0; t < players; t++)
            {
                TeamState a = sim.TeamInfo(t), b = sim.TeamInfo((t + 1) % players);
                long metres = Distance(a.TownX, a.TownY, b.TownX, b.TownY) >> 16;
                Assert.InRange(metres, 330, 400);
            }

            // Nobody and nothing starts inside rock or woods.
            for (int i = 0; i < sim.HighWater; i++)
            {
                Assert.False(sim.Map.IsBlockedCell(sim.PosX[i] >> sim.Map.CellShift, sim.PosY[i] >> sim.Map.CellShift), "a soldier starts inside terrain");
            }
            foreach (CapturePoint mine in sim.CapturePoints.ToArray())
            {
                Assert.False(sim.Map.IsBlockedCell(mine.X >> sim.Map.CellShift, mine.Y >> sim.Map.CellShift));
            }
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(8)]
        public void TheMapIsFair_EveryPlayerHasTheSameMinesTheSameDistanceAway(int players)
        {
            Simulation sim = new Simulation(TestData.Config(), Make(players, 99));
            long[][] nearest = new long[players][];
            for (int t = 0; t < players; t++)
            {
                TeamState team = sim.TeamInfo(t);
                long[] distances = new long[sim.CapturePoints.Length];
                for (int m = 0; m < distances.Length; m++)
                {
                    distances[m] = Distance(team.TownX, team.TownY, sim.CapturePoints[m].X, sim.CapturePoints[m].Y) >> 16;
                }
                Array.Sort(distances);
                nearest[t] = distances;
            }

            // Compare each player's four nearest mines with the first player's. Towns snap
            // to whole metres and mines to cell centres, so allow a few metres of rounding.
            for (int t = 1; t < players; t++)
            {
                for (int m = 0; m < 4; m++)
                {
                    Assert.InRange(nearest[t][m], nearest[0][m] - 6, nearest[0][m] + 6);
                }
            }
        }

        [Fact]
        public void MoreGroundAndMoreMinesForMorePlayers()
        {
            int previousSize = 0, previousMines = 0;
            for (int players = MapGenerator.MinPlayers; players <= MapGenerator.MaxPlayers; players++)
            {
                ScenarioDef def = Make(players, 5);
                _output.WriteLine(players + " players: " + def.MapWidth + " m across, " + def.MineX.Length + " mines, "
                    + (def.Blocked.Length) + " rows of terrain");
                Assert.True(def.MapWidth > previousSize, players + " players got a map no bigger than " + (players - 1));
                Assert.True(def.MineX.Length > previousMines, players + " players got no more mines than " + (players - 1));
                Assert.Equal(0, def.MapWidth % 64);
                // At least three mines each, so there is always something to fight over.
                Assert.True(def.MineX.Length >= 3 * players);
                previousSize = def.MapWidth;
                previousMines = def.MineX.Length;
            }
        }

        // ---- the same everywhere --------------------------------------------------------------------

        [Fact]
        public void TheSameSeedGivesTheSameMap_ADifferentSeedADifferentOne()
        {
            SimConfig config = TestData.Config();
            ulong a = new Simulation(config, Make(4, 1234)).ComputeHash();
            ulong again = new Simulation(config, Make(4, 1234)).ComputeHash();
            Assert.Equal(a, again);

            ScenarioDef one = Make(4, 1234), other = Make(4, 1235);
            bool sameTerrain = one.Blocked.Length == other.Blocked.Length;
            for (int i = 0; sameTerrain && i < one.Blocked.Length; i++)
            {
                sameTerrain = one.Blocked[i].X == other.Blocked[i].X && one.Blocked[i].Y == other.Blocked[i].Y;
            }
            Assert.False(sameTerrain, "two different seeds produced identical terrain");
        }

        [Fact]
        public void AMapIsNamedByItsRecipe()
        {
            MapGenOptions options = new MapGenOptions { Players = 6, Seed = 18446744073709551615UL };
            string name = MapGenerator.Describe(options);
            Assert.Equal("generated:6:18446744073709551615", name);
            Assert.True(MapGenerator.TryParseDescriptor(name, out MapGenOptions back));
            Assert.Equal(6, back.Players);
            Assert.Equal(options.Seed, back.Seed);

            foreach (string bad in new[] { "generated:1:5", "generated:9:5", "generated:4", "generated:4:x", "generated:4:-1", "war", "generated:4:5:6", "" })
            {
                Assert.False(MapGenerator.TryParseDescriptor(bad, out _), bad);
            }
            Assert.Throws<ArgumentException>(() => Make(1, 1));
            Assert.Throws<ArgumentException>(() => Make(9, 1));
        }

        [Fact]
        public void AGeneratedMatchPlays_AndIsTheSameInAnotherProcess()
        {
            // Four computer players on a generated map: here, and in a process of its own.
            const int ticks = 1500;
            SimConfig config = TestData.Config();
            MapGenOptions options = new MapGenOptions { Players = 4, Seed = 7 };
            ScenarioDef def = MapGenerator.Generate(options, config);
            Simulation sim = new Simulation(config, def);
            AiDirector ai = new AiDirector(def);
            Assert.Equal(4, ai.Count);

            System.Text.StringBuilder here = new System.Text.StringBuilder();
            here.Append("0 ").Append(sim.ComputeHash().ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
            for (int t = 0; t < ticks; t++)
            {
                ai.BeforeTick(sim);
                sim.Tick();
                if (sim.LastHashTick == sim.CurrentTick)
                {
                    here.Append(sim.CurrentTick.ToString(CultureInfo.InvariantCulture)).Append(' ')
                        .Append(sim.LastHash.ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
                }
            }

            string elsewhere = DeterminismTests.RunnerOutput("run", MapGenerator.Describe(options), "--ticks", ticks.ToString(CultureInfo.InvariantCulture));
            Assert.True(elsewhere.Replace("\r\n", "\n") == here.ToString(), "another process generated or played the map differently");

            // The computer players found the mines the generator put down.
            int touched = 0;
            foreach (CapturePoint mine in sim.CapturePoints.ToArray()) if (mine.Owner >= 0 || mine.Taker >= 0) touched++;
            Assert.True(touched >= 4, "only " + touched + " mines were gone for");
            for (int t = 0; t < 4; t++) Assert.True(sim.AliveCount(t) > 300, "player " + t + " trained nobody");
        }

        [Fact]
        public void EightSidesCanShareOneSimulation()
        {
            Simulation sim = new Simulation(TestData.Config(), Make(8, 3));
            Assert.Equal(8, sim.TeamCount);
            TestData.Run(sim, 100);
            Assert.Equal(8 * 300, sim.TotalAlive);
            // Each second, every side is paid by its own headquarters.
            for (int t = 0; t < 8; t++) Assert.Equal(300 + 5 * sim.Config.HqIncome, sim.Gold(t));
        }
    }
}
