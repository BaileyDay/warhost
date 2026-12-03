using System;
using Warhost.Sim;
using Xunit;

namespace Warhost.Tests
{
    /// <summary>Routes round terrain, and formations that fit themselves to the ground.</summary>
    public class PathTests
    {
        private static Fix F(int v) { return Fix.FromInt(v); }

        /// <summary>A 128 m square with a wall down the middle and one gap in it.</summary>
        private static MapGrid WalledMap(int gapCells = 5)
        {
            // Cells are 2 m: the wall is at cell x = 31..32, the gap starts at cell y = 30.
            return new MapGrid(128, 128, 2, new[]
            {
                new CellRect(31, 0, 2, 30),
                new CellRect(31, 30 + gapCells, 2, 64 - 30 - gapCells),
            });
        }

        private static ScenarioDef OneRegiment(string scenario, int index, Formation? formation = null)
        {
            ScenarioDef s = TestData.Scenario(scenario);
            RegimentSpawn r = s.Regiments[index];
            if (formation != null) r.Formation = formation.Value;
            s.Regiments = new[] { r };
            s.Orders = Array.Empty<ScenarioOrder>();
            s.Towns = Array.Empty<TownDef>();
            s.MineX = Array.Empty<Fix>();
            s.MineY = Array.Empty<Fix>();
            return s;
        }

        private static void Order(Simulation sim, int x, int y)
        {
            sim.Enqueue(Command.Move(sim.CurrentTick + 1, sim.Regiments[0].Team, 0, 0, F(x), F(y), attack: false));
        }

        [Fact]
        public void Clearance_CountsCellsToTheNearestWall()
        {
            MapGrid map = WalledMap();
            Assert.Equal(0, map.ClearanceOfCell(31, 5));                // inside the wall
            Assert.Equal(0, map.ClearanceOfCell(-1, 5));                // off the map
            Assert.Equal(10, map.ClearanceOfCell(30, 5));               // touching the wall
            Assert.Equal(20, map.ClearanceOfCell(29, 5));
            Assert.Equal(50, map.ClearanceOfCell(26, 5));
            Assert.Equal(10, map.ClearanceOfCell(0, 20));               // the map edge is a wall too
            Assert.Equal(30, map.ClearanceOfCell(2, 20));
            Assert.Equal(14, map.ClearanceOfCell(30, 30));              // diagonal from the gap's corner
        }

        [Fact]
        public void CorridorClear_AsksForAWalkwayNotJustALine()
        {
            MapGrid map = WalledMap();
            int y = map.CellCenter(32);                                 // through the middle of the gap
            int ax = map.CellCenter(10), bx = map.CellCenter(50);
            Assert.True(map.SegmentClear(ax, y, bx, y));
            Assert.True(map.CorridorClear(ax, y, bx, y, 1));
            Assert.True(map.CorridorClear(ax, y, bx, y, 30));           // three cells either side in a five-cell gap
            Assert.False(map.CorridorClear(ax, y, bx, y, 40));          // but not four
            Assert.False(map.CorridorClear(ax, map.CellCenter(10), bx, map.CellCenter(10), 1));     // straight through the wall
        }

        [Fact]
        public void FlowField_KeepsOffWallsWhereThereIsRoom()
        {
            // An open map with one square rock. A walker going past it should swing wide
            // of the corner instead of scraping round it.
            MapGrid map = new MapGrid(128, 128, 2, new[] { new CellRect(28, 20, 8, 20) });
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(40 * map.Width + 32);           // straight below the rock's middle

            int cell = 10 * map.Width + 32;                             // straight above it
            int least = int.MaxValue, steps = 0;
            while (field.Direction[cell] != FlowField.NoDirection && steps++ < 500)
            {
                byte d = field.Direction[cell];
                cell += Math.Sign(FlowField.DirY[d]) * map.Width + Math.Sign(FlowField.DirX[d]);
                int cy = cell / map.Width;
                if (cy >= 20 && cy < 40) least = Math.Min(least, map.ClearanceOfCell(cell % map.Width, cy));
            }
            Assert.Equal(40 * map.Width + 32, cell);
            Assert.True(least >= 20, "route passed " + least + " from the rock");
        }

        [Fact]
        public void FlowField_StillUsesANarrowGapWhenItIsTheOnlyWay()
        {
            MapGrid map = WalledMap(gapCells: 1);
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(32 * map.Width + 50);
            Assert.NotEqual(FlowField.Unreached, field.Cost[32 * map.Width + 10]);
        }

        [Fact]
        public void Sample_BlendsNeighbouringCellsIntoAUnitVector()
        {
            MapGrid map = new MapGrid(128, 128, 2, new[] { new CellRect(28, 20, 8, 20) });
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(40 * map.Width + 32);

            int offAxis = 0;
            for (int cy = 2; cy < 62; cy += 3)
            {
                for (int cx = 2; cx < 62; cx += 3)
                {
                    if (map.IsBlockedCell(cx, cy)) continue;
                    // Sample at the corner where four cells meet: the blend of all four.
                    int x = (cx + 1) << map.CellShift, y = (cy + 1) << map.CellShift;
                    if (!cache.Sample(field, x, y, out int dx, out int dy)) continue;
                    double length = Math.Sqrt((double)dx * dx + (double)dy * dy) / Fix.OneRaw;
                    Assert.InRange(length, 0.999, 1.001);
                    bool axis = dx == 0 || dy == 0 || Math.Abs(dx) == Math.Abs(dy);
                    if (!axis) offAxis++;
                }
            }
            Assert.True(offAxis > 20, "only " + offAxis + " samples were anything but one of the eight grid directions");
        }

        [Fact]
        public void OpenGround_TheRouteIsOneStraightLine()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(100, 100, 400));
            Order(sim, 180, 300);
            TestData.Run(sim, 3);
            Assert.Equal(1, sim.WaypointCount(0));
            sim.GetWaypoint(0, 0, out int x, out int y);
            Assert.Equal(F(180).Raw, x);
            Assert.Equal(F(300).Raw, y);
            Assert.Equal(0, sim.FlowFieldBuilds);
        }

        [Fact]
        public void BlockedLine_TheRouteIsAFewStraightLegsThatNeverCrossAWall()
        {
            Simulation sim = new Simulation(TestData.Config(), OneRegiment("war", 0));
            Regiment start = sim.Regiments[0];
            Order(sim, 662, 616);                                       // the orc town, behind rock and woods
            TestData.Run(sim, 3);

            int count = sim.WaypointCount(0);
            Assert.InRange(count, 2, 12);
            int px = start.AnchorX, py = start.AnchorY;
            for (int w = 0; w < count; w++)
            {
                sim.GetWaypoint(0, w, out int x, out int y);
                Assert.True(sim.Map.SegmentClear(px, py, x, y), "leg " + w + " crosses blocked ground");
                px = x;
                py = y;
            }
            Assert.Equal(F(662).Raw, px);
            Assert.Equal(F(616).Raw, py);
        }

        [Fact]
        public void LongMarchRoundTerrain_Arrives()
        {
            // This march used to stop for ever part of the way: a few soldiers caught on
            // rock held the whole regiment back.
            Simulation sim = new Simulation(TestData.Config(), OneRegiment("war", 0));
            Order(sim, 662, 616);
            TestData.Run(sim, 2700);
            Assert.True(sim.Regiments[0].Arrived, "anchor at " + sim.Regiments[0].AnchorX / 65536 + "," + sim.Regiments[0].AnchorY / 65536);
            AssertNobodyLeftBehind(sim, 12);
        }

        [Theory]
        [InlineData(5, 3)]
        [InlineData(8, 11)]
        public void GeneratedMap_ARegimentCanMarchFromItsTownToTheCentre(int players, int seed)
        {
            SimConfig config = TestData.Config();
            ScenarioDef s = MapGenerator.Generate(new MapGenOptions { Players = players, Seed = (ulong)seed }, config);
            RegimentSpawn r = s.Regiments[0];
            int centre = s.MapWidth / 2;
            s.Regiments = new[] { r };
            s.Towns = Array.Empty<TownDef>();
            s.MineX = Array.Empty<Fix>();
            s.MineY = Array.Empty<Fix>();
            Simulation sim = new Simulation(config, s);
            Order(sim, centre, centre);

            int ticks = 0;
            while (!sim.Regiments[0].Arrived || ticks < 5)
            {
                sim.Tick();
                Assert.True(++ticks < 9000, "still marching after 9,000 ticks");
            }
            TestData.Run(sim, 200);
            AssertNobodyLeftBehind(sim, 8);
        }

        [Fact]
        public void WithAnEnemyNear_TheFormationNarrowsForAGapAndSpreadsOutAgain()
        {
            // A few enemies stand off to one side beyond the wall: too far to fight, near
            // enough that the regiment is not marching loose and has to keep its shape.
            ScenarioDef s = OneRegiment("chokepoint", 0, Formation.Wide);
            s.Regiments = new[]
            {
                s.Regiments[0],
                new RegimentSpawn { Team = 1, Unit = "human", X = F(270), Y = F(320), FaceX = -Fix.One, FaceY = Fix.Zero, Count = 10, Formation = Formation.Wide, Mode = RegimentMode.Hold },
            };
            Simulation sim = new Simulation(TestData.Config(), s);
            int full = sim.Regiments[0].Columns;
            Order(sim, 300, 257);

            int narrowest = int.MaxValue;
            for (int t = 0; t < 1500; t++)
            {
                sim.Tick();
                narrowest = Math.Min(narrowest, sim.Regiments[0].Columns);
            }
            Assert.True(sim.Regiments[0].Arrived);
            // The gap is 10 m: no more than ten files fit through it.
            Assert.InRange(narrowest, 3, 10);
            Assert.Equal(full, sim.Regiments[0].Columns);
            Assert.Equal(200, sim.AliveCount(0));
            Assert.Equal(10, sim.AliveCount(1));
        }

        [Fact]
        public void MarchingLoose_ABigRegimentPoursThroughAGapAndFormsUpBeyond()
        {
            // 500 men in a line 125 m wide, sent through a 10 m gap from off to one side.
            // Marching in formation this took over 3,000 ticks.
            ScenarioDef s = OneRegiment("chokepoint", 0, Formation.Wide);
            s.Regiments[0].Count = 500;
            s.Regiments[0].Y = F(200);
            Simulation sim = new Simulation(TestData.Config(), s);
            int full = sim.Regiments[0].Columns;
            Order(sim, 300, 257);

            bool wasLoose = false;
            for (int t = 0; t < 1600; t++)
            {
                sim.Tick();
                Regiment reg = sim.Regiments[0];
                if (reg.Loose)
                {
                    wasLoose = true;
                    Assert.Equal(full, reg.Columns);        // nobody squeezes the formation on a loose march
                }
            }
            Assert.True(wasLoose);
            Assert.True(sim.Regiments[0].Arrived);
            Assert.False(sim.Regiments[0].Loose);
            int wallRight = 258 << 16;
            for (int i = 0; i < sim.HighWater; i++)
            {
                Assert.True(sim.PosX[i] > wallRight, "soldier " + i + " is still behind the wall");
            }
            AssertNobodyLeftBehind(sim, 6);
        }

        [Fact]
        public void MarchingLoose_ABigRegimentIsNoSlowerThanASmallOne()
        {
            int Arrival(int men)
            {
                ScenarioDef s = OneRegiment("war", 0);
                s.Regiments[0].Count = men;
                Simulation sim = new Simulation(TestData.Config(), s);
                Order(sim, 662, 616);
                int t = 0;
                while (!sim.Regiments[0].Arrived)
                {
                    sim.Tick();
                    Assert.True(++t < 6000, men + " men still marching after 6,000 ticks");
                }
                TestData.Run(sim, 150);
                AssertNobodyLeftBehind(sim, 10);
                return t;
            }
            int small = Arrival(50), big = Arrival(500);
            Assert.True(big <= small + 20, "50 men took " + small + " ticks, 500 took " + big);
        }

        [Fact]
        public void Formation_StandingOnOpenGroundKeepsItsFullWidth()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(200, 100, 400));
            int full = sim.Regiments[0].Columns;
            Order(sim, 200, 256);
            for (int t = 0; t < 900; t++)
            {
                sim.Tick();
                Assert.Equal(full, sim.Regiments[0].Columns);
            }
            Assert.True(sim.Regiments[0].Arrived);
        }

        [Fact]
        public void TheAnchorNeverWaitsForEver()
        {
            // Whatever happens to the soldiers, an anchor that is not arriving and not
            // fighting keeps making ground.
            Simulation sim = new Simulation(TestData.Config(), OneRegiment("battlefield", 1));
            Order(sim, 316, 300);
            int stillFor = 0, lastX = 0, lastY = 0;
            for (int t = 0; t < 3000 && !sim.Regiments[0].Arrived; t++)
            {
                sim.Tick();
                Regiment reg = sim.Regiments[0];
                stillFor = reg.AnchorX == lastX && reg.AnchorY == lastY ? stillFor + 1 : 0;
                lastX = reg.AnchorX;
                lastY = reg.AnchorY;
                Assert.True(stillFor <= 70, "anchor stood still for " + stillFor + " ticks at tick " + t);
            }
            Assert.True(sim.Regiments[0].Arrived);
        }

        [Fact]
        public void ANewOrderReplacesTheRoute()
        {
            Simulation sim = new Simulation(TestData.Config(), OneRegiment("war", 0));
            Order(sim, 662, 616);
            TestData.Run(sim, 200);
            Assert.True(sim.WaypointCount(0) > 1);

            Regiment reg = sim.Regiments[0];
            Order(sim, reg.AnchorX / 65536 - 10, reg.AnchorY / 65536);      // just behind it, in the open
            TestData.Run(sim, 3);
            Assert.Equal(1, sim.WaypointCount(0));

            sim.Enqueue(Command.Hold(sim.CurrentTick + 1, reg.Team, 1, 0));
            TestData.Run(sim, 3);
            Assert.Equal(0, sim.WaypointCount(0));
            Assert.True(sim.Regiments[0].Arrived);
        }

        [Fact]
        public void TwoRunsPlanTheSameRoutes()
        {
            ulong Play()
            {
                Simulation sim = new Simulation(TestData.Config(), OneRegiment("war", 0));
                Order(sim, 662, 616);
                TestData.Run(sim, 1200);
                return sim.ComputeHash();
            }
            Assert.Equal(Play(), Play());
        }

        // ---- attack-move goes after what it can see ----

        /// <summary>Blue at (200, 256) and red at (redX, redY), on open ground unless walls are given.</summary>
        private static Simulation Standoff(int redX, int redY, RegimentMode redMode = RegimentMode.Hold, CellRect[]? walls = null)
        {
            ScenarioDef s = TestData.Duel(60, 200, redX, redMode);
            s.Regiments[1].Y = F(redY);
            if (walls != null) s.Blocked = walls;
            return new Simulation(TestData.Config(), s);
        }

        [Fact]
        public void AttackMove_GoesAfterAnEnemyStandingOffToOneSide_ThenCarriesOn()
        {
            // Red stands 30 m to the side of where blue is sent: far outside the 8 m at
            // which soldiers pick their own fights. Blue used to arrive and stand there.
            Simulation sim = Standoff(230, 286);
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(230), F(256), attack: true));
            TestData.Run(sim, 3000);

            Assert.True(sim.AliveCount(0) == 0 || sim.AliveCount(1) == 0, "both sides still stand: " + sim.AliveCount(0) + " v " + sim.AliveCount(1));
            if (sim.AliveCount(0) > 0)
            {
                // With nobody left to fight it finishes the order it was given.
                Regiment blue = sim.Regiments[0];
                Assert.False(blue.Pursuing);
                Assert.True(blue.Arrived);
                Assert.Equal(F(230).Raw, blue.AnchorX);
                Assert.Equal(F(256).Raw, blue.AnchorY);
            }
        }

        [Fact]
        public void AttackMove_LeavesAloneWhatIsOutOfReach()
        {
            Simulation sim = Standoff(230, 340);            // 84 m to the side
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(230), F(256), attack: true));
            TestData.Run(sim, 1500);
            Assert.True(sim.Regiments[0].Arrived);
            Assert.False(sim.Regiments[0].Pursuing);
            Assert.Equal(60, sim.AliveCount(0));
            Assert.Equal(60, sim.AliveCount(1));
        }

        [Fact]
        public void AttackMove_DoesNotChaseWhatIsBehindAWall()
        {
            // A long wall between the two, 20 m apart: in reach, but not in sight.
            CellRect[] wall = { new CellRect(60, 133, 110, 2) };       // y = 266..270 m, x = 120..340 m
            Simulation sim = Standoff(230, 290, RegimentMode.Hold, wall);
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(230), F(256), attack: true));
            TestData.Run(sim, 1500);
            Assert.True(sim.Regiments[0].Arrived);
            Assert.False(sim.Regiments[0].Pursuing);
            Assert.Equal(60, sim.AliveCount(0));
            Assert.Equal(60, sim.AliveCount(1));
        }

        [Theory]
        [InlineData(false)]     // a plain move
        [InlineData(true)]      // standing on hold
        public void OnlyAttackMovePursues(bool hold)
        {
            Simulation sim = Standoff(230, 286);
            if (!hold) sim.Enqueue(Command.Move(1, 0, 0, 0, F(230), F(256), attack: false));
            TestData.Run(sim, 1500);
            Assert.False(sim.Regiments[0].Pursuing);
            Assert.Equal(60, sim.AliveCount(0));
            Assert.Equal(60, sim.AliveCount(1));
        }

        [Fact]
        public void ANewOrderCallsOffAPursuit()
        {
            Simulation sim = Standoff(230, 290);
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(215), F(256), attack: true));
            int t = 0;
            while (!sim.Regiments[0].Pursuing)
            {
                sim.Tick();
                Assert.True(++t < 600, "never went after the enemy");
            }
            sim.Enqueue(Command.Move(sim.CurrentTick + 1, 0, 1, 0, F(150), F(256), attack: false));
            TestData.Run(sim, 900);
            Regiment blue = sim.Regiments[0];
            Assert.False(blue.Pursuing);
            Assert.True(blue.Arrived);
            Assert.Equal(F(150).Raw, blue.AnchorX);
            Assert.Equal(60, sim.AliveCount(1));
        }

        [Theory]
        [InlineData("head_on")]
        [InlineData("flank")]
        public void ABattleIsFoughtToAFinish_NobodyIsLeftStandingApart(string scenario)
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario(scenario));
            TestData.Run(sim, 3000);
            Assert.True(sim.AliveCount(0) == 0 || sim.AliveCount(1) == 0, sim.AliveCount(0) + " v " + sim.AliveCount(1) + " still standing");
        }

        private static void AssertNobodyLeftBehind(Simulation sim, int metres)
        {
            Regiment reg = sim.Regiments[0];
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!sim.Alive[i]) continue;
                double dx = (sim.PosX[i] - reg.AnchorX) / 65536.0, dy = (sim.PosY[i] - reg.AnchorY) / 65536.0;
                double far = Math.Sqrt(dx * dx + dy * dy);
                double allowed = metres + Math.Max(reg.Columns, reg.Rows) * 0.6;
                Assert.True(far < allowed, "soldier " + i + " is " + far.ToString("F0") + " m from the regiment");
            }
        }
    }
}
