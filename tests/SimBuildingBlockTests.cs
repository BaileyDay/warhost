using System;
using System.Collections.Generic;
using System.IO;
using Warhost.Sim;
using Xunit;

namespace Warhost.Tests
{
    public class FixParseTests
    {
        [Theory]
        [InlineData("0", 0)]
        [InlineData("1", 65536)]
        [InlineData("-1", -65536)]
        [InlineData("0.5", 32768)]
        [InlineData("0.4", 26214)]
        [InlineData("-0.4", -26214)]
        [InlineData("2.0", 131072)]
        [InlineData("0.9", 58982)]
        [InlineData("512", 33554432)]
        [InlineData("0.000015259", 1)]
        [InlineData("0.00001", 0)]
        public void ParsesDecimalsExactly(string text, int raw)
        {
            Assert.True(Fix.TryParse(text, out Fix value));
            Assert.Equal(raw, value.Raw);
        }

        [Fact]
        public void MatchesFromRatio()
        {
            Assert.True(Fix.TryParse("0.85", out Fix a));
            Assert.Equal(Fix.FromRatio(85, 100), a);
            Assert.True(Fix.TryParse("3.25", out Fix b));
            Assert.Equal(Fix.FromRatio(13, 4), b);
        }

        [Fact]
        public void SaturatesOutOfRange()
        {
            Assert.True(Fix.TryParse("99999999", out Fix big));
            Assert.Equal(Fix.MaxValue, big);
            Assert.True(Fix.TryParse("-99999999", out Fix small));
            Assert.Equal(Fix.MinValue, small);
        }

        [Theory]
        [InlineData("")]
        [InlineData("-")]
        [InlineData(".5")]
        [InlineData("1.")]
        [InlineData("1e3")]
        [InlineData("1,5")]
        [InlineData(" 1")]
        [InlineData("+1")]
        [InlineData("0.1234567890")]
        [InlineData("abc")]
        public void RejectsAnythingElse(string text)
        {
            Assert.False(Fix.TryParse(text, out _));
        }
    }

    public class SimRngTests
    {
        [Fact]
        public void SameSeedSameSequence()
        {
            SimRng a = new SimRng(42), b = new SimRng(42), c = new SimRng(43);
            bool anyDifferent = false;
            for (int i = 0; i < 1000; i++)
            {
                uint x = a.NextUInt();
                Assert.Equal(x, b.NextUInt());
                if (x != c.NextUInt()) anyDifferent = true;
            }
            Assert.True(anyDifferent);
        }

        [Fact]
        public void SequenceIsPinned()
        {
            // If these change, every existing replay and every lockstep match desyncs.
            SimRng rng = new SimRng(1);
            Assert.Equal(new uint[] { 3380776849u, 361947764u, 3223725655u }, new[] { rng.NextUInt(), rng.NextUInt(), rng.NextUInt() });
        }

        [Fact]
        public void NextIntStaysInRangeAndCoversIt()
        {
            SimRng rng = new SimRng(5);
            bool[] seen = new bool[10];
            for (int i = 0; i < 2000; i++)
            {
                int v = rng.NextInt(10);
                Assert.InRange(v, 0, 9);
                seen[v] = true;
            }
            Assert.DoesNotContain(false, seen);
            Assert.Equal(0, rng.NextInt(0));
            Assert.Equal(0, rng.NextInt(-5));
        }
    }

    public class FormationLayoutTests
    {
        [Theory]
        [InlineData(Formation.Wide)]
        [InlineData(Formation.Deep)]
        [InlineData(Formation.Wedge)]
        public void EverySoldierGetsItsOwnSlot(Formation formation)
        {
            foreach (int count in new[] { 1, 2, 3, 7, 8, 9, 50, 199, 200, 250, 1000 })
            {
                FormationLayout.Dimensions(formation, count, 4, 8, out int columns, out int rows);
                HashSet<(int, int)> used = new HashSet<(int, int)>();
                for (int k = 0; k < count; k++)
                {
                    FormationLayout.Slot(formation, k, count, columns, rows, out int lateral2, out int forward2);
                    Assert.True(used.Add((lateral2, forward2)), formation + " x" + count + ": ordinal " + k + " shares a slot");
                    Assert.InRange(forward2, -(rows - 1), rows - 1);
                }
            }
        }

        [Fact]
        public void WideIsFourRanksAndDeepIsEightFiles()
        {
            FormationLayout.Dimensions(Formation.Wide, 200, 4, 8, out int columns, out int rows);
            Assert.Equal(50, columns);
            Assert.Equal(4, rows);

            FormationLayout.Dimensions(Formation.Deep, 200, 4, 8, out columns, out rows);
            Assert.Equal(8, columns);
            Assert.Equal(25, rows);

            FormationLayout.Dimensions(Formation.Wedge, 200, 4, 8, out columns, out rows);
            Assert.Equal(15, rows);     // 14 full rows hold 196
        }

        [Fact]
        public void RowsSnake_SoNextOrdinalIsAlwaysAdjacentInFullRows()
        {
            int count = 200;
            FormationLayout.Dimensions(Formation.Wide, count, 4, 8, out int columns, out int rows);
            for (int k = 1; k < count; k++)
            {
                FormationLayout.Slot(Formation.Wide, k - 1, count, columns, rows, out int la, out int fa);
                FormationLayout.Slot(Formation.Wide, k, count, columns, rows, out int lb, out int fb);
                int step = Math.Abs(la - lb) + Math.Abs(fa - fb);
                Assert.Equal(2, step);      // exactly one slot spacing, sideways or back
            }
        }

        [Fact]
        public void WedgeHasItsPointInFront()
        {
            int count = 100;
            FormationLayout.Dimensions(Formation.Wedge, count, 4, 8, out int columns, out int rows);
            FormationLayout.Slot(Formation.Wedge, 0, count, columns, rows, out int lateral2, out int forward2);
            Assert.Equal(0, lateral2);
            Assert.Equal(rows - 1, forward2);
        }
    }

    public class MapGridTests
    {
        private static MapGrid WallWithGap()
        {
            // Vertical wall at cells x = 10..11, open at cells y = 8..9.
            return new MapGrid(64, 64, 2, new[] { new CellRect(10, 0, 2, 8), new CellRect(10, 10, 2, 22) });
        }

        private static int U(int units) { return units << 16; }

        [Fact]
        public void BlockedCellsAndCounts()
        {
            MapGrid map = WallWithGap();
            Assert.Equal(32, map.Width);
            Assert.Equal(17, map.CellShift);
            Assert.True(map.IsBlockedCell(10, 0));
            Assert.True(map.IsBlockedCell(11, 31));
            Assert.False(map.IsBlockedCell(10, 8));
            Assert.False(map.IsBlockedCell(9, 0));
            Assert.True(map.IsBlockedCell(-1, 0));       // off the map counts as blocked
            Assert.True(map.IsBlockedCell(0, 32));
            Assert.Equal(60, map.BlockedCount);
            Assert.Equal(60, map.CountBlocked(0, 0, 31, 31));
            Assert.Equal(0, map.CountBlocked(0, 0, 9, 31));
            Assert.Equal(4, map.CountBlocked(10, 6, 11, 9));
            Assert.Equal(60, map.CountBlocked(-5, -5, 99, 99));
        }

        [Fact]
        public void SegmentClear_SeesWallsAndGaps()
        {
            MapGrid map = WallWithGap();
            Assert.False(map.SegmentClear(U(4), U(4), U(40), U(4)));            // straight through the wall
            Assert.True(map.SegmentClear(U(4), U(4), U(16), U(4)));             // stops short of it
            Assert.True(map.SegmentClear(U(4), U(17), U(40), U(17)));           // straight through the gap
            Assert.True(map.SegmentClear(U(2), U(2), U(18), U(60)));            // same side, never touches it
            Assert.False(map.SegmentClear(U(4), U(4), U(40), U(60)));           // diagonal across the wall
            Assert.False(map.SegmentClear(U(40), U(60), U(4), U(4)));           // and the other way
        }

        [Fact]
        public void NearestOpenCell_StepsOffTheWall()
        {
            MapGrid map = WallWithGap();
            Assert.Equal(5 * 32 + 3, map.NearestOpenCell(3, 5));                // already open
            int cell = map.NearestOpenCell(10, 20);
            Assert.False(map.IsBlockedIndex(cell));
            Assert.Equal(20, cell / 32);
            Assert.Equal(9, cell % 32);
        }

        [Fact]
        public void TerrainKinds_AreRememberedButAllBlockTheSame()
        {
            MapGrid map = new MapGrid(64, 64, 2, new[]
            {
                new CellRect(2, 2, 3, 3),                           // kind left out: rock
                new CellRect(10, 10, 4, 4, TerrainKind.Forest),
                new CellRect(12, 12, 4, 4, TerrainKind.Rock),       // overlaps the forest: the later one wins
            });
            Assert.Equal(TerrainKind.Rock, map.KindAt(3, 3));
            Assert.Equal(TerrainKind.Forest, map.KindAt(10, 10));
            Assert.Equal(TerrainKind.Rock, map.KindAt(13, 13));
            Assert.Equal(TerrainKind.Open, map.KindAt(0, 0));
            Assert.Equal(TerrainKind.Open, map.KindAt(-1, 500));
            Assert.True(map.IsBlockedCell(3, 3));
            Assert.True(map.IsBlockedCell(10, 10));
            Assert.False(map.IsBlockedCell(0, 0));
        }

        [Fact]
        public void RejectsBadSizes()
        {
            Assert.Throws<ArgumentException>(() => new MapGrid(64, 64, 3, ReadOnlySpan<CellRect>.Empty));
            Assert.Throws<ArgumentException>(() => new MapGrid(63, 64, 2, ReadOnlySpan<CellRect>.Empty));
        }
    }

    public class FlowFieldTests
    {
        private static MapGrid WallWithGap()
        {
            return new MapGrid(64, 64, 2, new[] { new CellRect(10, 0, 2, 8), new CellRect(10, 10, 2, 22) });
        }

        /// <summary>Follows the field from a cell. Returns steps taken, or -1 if it never arrives.</summary>
        private static int Walk(MapGrid map, FlowField field, int cell, List<int>? visited = null)
        {
            for (int steps = 0; steps < map.CellCount; steps++)
            {
                visited?.Add(cell);
                if (cell == field.DestinationCell) return steps;
                byte d = field.Direction[cell];
                if (d == FlowField.NoDirection) return -1;
                int x = cell % map.Width + Math.Sign(FlowField.DirX[d]);
                int y = cell / map.Width + Math.Sign(FlowField.DirY[d]);
                Assert.False(map.IsBlockedCell(x, y), "field walked into a blocked cell");
                cell = y * map.Width + x;
            }
            return -1;
        }

        [Fact]
        public void EveryOpenCellReachesTheDestination()
        {
            MapGrid map = WallWithGap();
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            int destination = 20 * map.Width + 25;
            FlowField field = cache.Get(destination);

            for (int cell = 0; cell < map.CellCount; cell++)
            {
                if (map.IsBlockedIndex(cell)) continue;
                Assert.True(Walk(map, field, cell) >= 0, "cell " + cell + " cannot reach the destination");
            }
            Assert.Equal(FlowField.NoDirection, field.Direction[destination]);
        }

        [Fact]
        public void PathFromTheFarSideGoesThroughTheGap()
        {
            MapGrid map = WallWithGap();
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(20 * map.Width + 25);

            List<int> visited = new List<int>();
            int steps = Walk(map, field, 20 * map.Width + 3, visited);
            Assert.True(steps > 22, "a straight line would be 22 steps; the wall should force a detour");

            bool usedGap = false;
            foreach (int cell in visited)
            {
                int x = cell % map.Width, y = cell / map.Width;
                if ((x == 10 || x == 11) && (y == 8 || y == 9)) usedGap = true;
            }
            Assert.True(usedGap);
        }

        [Fact]
        public void OpenGroundIsAStraightShot()
        {
            MapGrid map = new MapGrid(64, 64, 2, ReadOnlySpan<CellRect>.Empty);
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(10 * map.Width + 20);
            Assert.Equal(15, Walk(map, field, 10 * map.Width + 5));     // along a row
            Assert.Equal(10, Walk(map, field, 20 * map.Width + 30));    // pure diagonal
        }

        [Fact]
        public void SealedOffCellsHaveNoDirection()
        {
            // A closed box of walls around cell (5, 5).
            MapGrid map = new MapGrid(64, 64, 2, new[]
            {
                new CellRect(4, 4, 3, 1), new CellRect(4, 6, 3, 1), new CellRect(4, 5, 1, 1), new CellRect(6, 5, 1, 1),
            });
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(20 * map.Width + 20);
            Assert.Equal(FlowField.NoDirection, field.Direction[5 * map.Width + 5]);
            Assert.NotEqual(FlowField.NoDirection, field.Direction[5 * map.Width + 8]);
        }

        [Fact]
        public void DiagonalStepsDoNotCutCorners()
        {
            // One blocked cell. The cell diagonally past its corner must step around it.
            MapGrid map = new MapGrid(64, 64, 2, new[] { new CellRect(10, 10, 1, 1) });
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(9 * map.Width + 10);        // directly above the block
            byte d = field.Direction[10 * map.Width + 11];          // directly right of the block
            Assert.True(FlowField.DirX[d] == 0 || FlowField.DirY[d] == 0, "squeezed diagonally past a wall corner");
        }

        [Fact]
        public void CacheReusesAndRebuildsIdentically()
        {
            MapGrid map = WallWithGap();
            FlowFieldCache cache = new FlowFieldCache(map, 2);
            byte[] first = (byte[])cache.Get(100).Direction.Clone();
            Assert.Equal(1, cache.BuildCount);
            cache.Get(100);
            Assert.Equal(1, cache.BuildCount);          // served from the cache

            cache.Get(200);
            cache.Get(300);                             // evicts the oldest: 100
            Assert.Equal(3, cache.BuildCount);
            Assert.Equal(first, cache.Get(100).Direction);
            Assert.Equal(4, cache.BuildCount);
        }
    }

    public class JsonLoaderTests
    {
        [Fact]
        public void LoadsTheShippedTunables()
        {
            SimConfig c = TestData.Config();
            Assert.Equal(20, c.TickRate);
            Assert.Equal(Fix.FromRatio(4, 10).Raw, c.SoldierRadius);
            Assert.Equal(Fix.FromRatio(9, 10).Raw, c.ContactRange);
            int human = c.FindUnit("human");
            Assert.True(human >= 0);
            Assert.Equal(100, c.Units[human].MaxHp);
            Assert.Equal(26, c.Units[human].Attack);
            Assert.Equal(6, c.Units[human].Defense);
            Assert.Equal("Humans", c.Units[human].Faction);
            Assert.Equal(Fix.OneRaw, c.Units[human].DrawWidth);
            Assert.True(c.FindUnit("orc") >= 0 && c.FindUnit("elf") >= 0);
            Assert.True(c.Units[c.FindUnit("orc")].DrawWidth > Fix.OneRaw);
            Assert.Equal(11, c.Units[human].CooldownTicks);
            Assert.Equal(20, c.Units[human].DamageAgainst(c.Units[human].Defense));      // five blows to kill its own kind
            // 2.0 units per second at 20 ticks per second.
            Assert.Equal(Fix.FromRatio(1, 10).Raw, c.Units[human].SpeedPerTick);
        }

        [Fact]
        public void TheThreeFactionsDifferTheWayTheyAreMeantTo()
        {
            SimConfig c = TestData.Config();
            UnitStats human = c.Units[c.FindUnit("human")], orc = c.Units[c.FindUnit("orc")], elf = c.Units[c.FindUnit("elf")];
            Assert.Equal(new[] { "Humans", "Orcs", "Elves" }, new[] { human.Faction, orc.Faction, elf.Faction });

            // Orcs: toughest, hardest hitting, slowest to swing and to march.
            Assert.True(orc.MaxHp > human.MaxHp && human.MaxHp > elf.MaxHp);
            Assert.True(orc.Attack > human.Attack && human.Attack > elf.Attack);
            Assert.True(orc.CooldownTicks > human.CooldownTicks && human.CooldownTicks > elf.CooldownTicks);
            Assert.True(orc.SpeedPerTick < human.SpeedPerTick && human.SpeedPerTick < elf.SpeedPerTick);
            // Humans carry the most armour.
            Assert.True(human.Defense > orc.Defense && human.Defense > elf.Defense);

            // Nobody is helpless against anybody: every blow in every pairing does real damage.
            foreach (UnitStats a in new[] { human, orc, elf })
            {
                foreach (UnitStats b in new[] { human, orc, elf })
                {
                    Assert.True(a.DamageAgainst(b.Defense) >= 10, a.Name + " barely scratches " + b.Name);
                }
            }
        }

        [Fact]
        public void ThreeArmiesCanAllFightEachOther()
        {
            // Send everyone at the middle of the plain and check all three sides take losses.
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("battlefield"));
            for (int r = 0; r < sim.RegimentCount; r++)
            {
                sim.Enqueue(Command.Move(1, sim.Regiments[r].Team, r, r, Fix.FromInt(256), Fix.FromInt(300), attack: true));
            }
            TestData.Run(sim, 1600);
            for (int t = 0; t < 3; t++) Assert.True(sim.AliveCount(t) < 1000, "team " + t + " never lost a soldier");
        }

        [Fact]
        public void EveryShippedScenarioLoadsAndStarts()
        {
            SimConfig c = TestData.Config();
            string[] files = Directory.GetFiles(TestData.DataPath("scenarios"), "*.json");
            Assert.NotEmpty(files);
            foreach (string file in files)
            {
                ScenarioDef s = JsonLoader.LoadScenario(File.ReadAllText(file));
                Simulation sim = new Simulation(c, s);
                Assert.True(sim.TotalAlive > 0, file);
                TestData.Run(sim, 5);
            }
        }

        [Fact]
        public void Blobs_BecomeSymmetricEllipsesOfCells()
        {
            List<CellRect> rects = new List<CellRect>();
            JsonLoader.AddEllipse(rects, 50, 40, 10, 5, TerrainKind.Forest);
            MapGrid map = new MapGrid(256, 256, 2, rects.ToArray());

            Assert.True(map.IsBlockedCell(50, 40));
            Assert.True(map.IsBlockedCell(60, 40) && map.IsBlockedCell(40, 40));        // full width on the middle row
            Assert.False(map.IsBlockedCell(61, 40) || map.IsBlockedCell(39, 40));
            Assert.True(map.IsBlockedCell(50, 45) && map.IsBlockedCell(50, 35));        // top and bottom tips
            Assert.False(map.IsBlockedCell(50, 46) || map.IsBlockedCell(50, 34));
            Assert.False(map.IsBlockedCell(60, 45));                                    // corners of the box stay open
            Assert.Equal(TerrainKind.Forest, map.KindAt(50, 40));

            // Mirror images in both directions.
            for (int dy = -6; dy <= 6; dy++)
            {
                for (int dx = -11; dx <= 11; dx++)
                {
                    bool here = map.IsBlockedCell(50 + dx, 40 + dy);
                    Assert.Equal(here, map.IsBlockedCell(50 - dx, 40 + dy));
                    Assert.Equal(here, map.IsBlockedCell(50 + dx, 40 - dy));
                }
            }

            // About pi * 10 * 5 = 157 cells, give or take the stair-stepped edge.
            Assert.InRange(map.BlockedCount, 140, 175);
        }

        [Fact]
        public void ScenarioTerrainKindsLoad()
        {
            ScenarioDef s = JsonLoader.LoadScenario(
                "{ \"name\": \"t\", \"blockedCells\": [[1, 1, 2, 2], [5, 5, 2, 2, \"forest\"]],"
                + " \"blockedBlobs\": [{ \"x\": 20, \"y\": 20, \"rx\": 3, \"kind\": \"rock\" }], \"regiments\": [] }");
            MapGrid map = new MapGrid(64, 64, 2, s.Blocked);
            Assert.Equal(TerrainKind.Rock, map.KindAt(1, 1));
            Assert.Equal(TerrainKind.Forest, map.KindAt(5, 5));
            Assert.Equal(TerrainKind.Rock, map.KindAt(20, 23));      // ry defaults to rx: a circle
            Assert.Equal(TerrainKind.Open, map.KindAt(20, 24));
            Assert.Throws<FormatException>(() => JsonLoader.LoadScenario(
                "{ \"name\": \"t\", \"blockedCells\": [[1, 1, 2, 2, \"lava\"]], \"regiments\": [] }"));
        }

        [Fact]
        public void BattlefieldArmiesStartOnOpenGroundWithAClearRunAtEachOther()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("battlefield"));
            Assert.Equal(3, sim.TeamCount);
            Assert.Equal(3000, sim.TotalAlive);
            // Blue humans, red orcs, green elves: 1,000 each, every regiment of its side's own kind.
            string[] expected = { "human", "orc", "elf" };
            for (int t = 0; t < 3; t++) Assert.Equal(1000, sim.AliveCount(t));
            foreach (Regiment reg in sim.Regiments.ToArray())
            {
                Assert.Equal(expected[reg.Team], sim.Config.Units[reg.UnitType].Name);
            }
            for (int i = 0; i < sim.HighWater; i++)
            {
                Assert.False(sim.Map.IsBlockedCell(sim.PosX[i] >> sim.Map.CellShift, sim.PosY[i] >> sim.Map.CellShift),
                    "soldier " + i + " starts inside terrain");
            }
            // Front regiments can see their opposite numbers across the plain.
            Assert.True(sim.Map.SegmentClear(204 << 16, 222 << 16, 308 << 16, 222 << 16));
            Assert.True(sim.Map.SegmentClear(204 << 16, 290 << 16, 308 << 16, 290 << 16));
            // The ridge really does have a way through, and only there.
            Assert.True(sim.Map.SegmentClear(200 << 16, 115 << 16, 312 << 16, 115 << 16));
            Assert.False(sim.Map.SegmentClear(200 << 16, 60 << 16, 312 << 16, 60 << 16));
            Assert.False(sim.Map.SegmentClear(200 << 16, 170 << 16, 312 << 16, 170 << 16));
        }

        [Fact]
        public void RejectsNumbersItCannotReadExactly()
        {
            string sim = File.ReadAllText(TestData.DataPath("sim.json"));
            string units = File.ReadAllText(TestData.DataPath("units.json"));
            Assert.Throws<FormatException>(() => JsonLoader.LoadConfig(sim.Replace("\"soldierRadius\": 0.4", "\"soldierRadius\": 4e-1"), units));
            Assert.Throws<FormatException>(() => JsonLoader.LoadConfig(sim.Replace("\"tickRate\": 20", "\"tickRate\": 20.5"), units));
            Assert.Throws<FormatException>(() => JsonLoader.LoadConfig(sim.Replace("\"tickRate\": 20,", ""), units));
        }
    }
}
