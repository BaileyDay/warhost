using System;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    /// <summary>M3: towns, gold, mines, barracks, reinforcements, headquarters and the computer opponent.</summary>
    public class EconomyTests
    {
        private readonly ITestOutputHelper _output;

        public EconomyTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static Fix F(int v) { return Fix.FromInt(v); }

        /// <summary>
        /// Two towns facing each other across the default map: blue humans at x = 150,
        /// red orcs at x = 362. One mine in the middle, one beside blue's town. No armies
        /// unless a test adds them.
        /// </summary>
        private static ScenarioDef TwoTowns(int gold = 1000, int barracks = 1)
        {
            ScenarioDef s = new ScenarioDef();
            s.Name = "two towns";
            s.Seed = 5;
            s.TeamCount = 2;
            s.Towns = new[]
            {
                new TownDef { Team = 0, Unit = "human", X = F(150), Y = F(256), FaceX = 1, FaceY = 0, Gold = gold, Barracks = barracks, Ai = true },
                new TownDef { Team = 1, Unit = "orc", X = F(362), Y = F(256), FaceX = -1, FaceY = 0, Gold = gold, Barracks = barracks, Ai = true },
            };
            s.MineX = new[] { F(256), F(150) };
            s.MineY = new[] { F(256), F(150) };
            return s;
        }

        private static RegimentSpawn Regiment(byte team, string unit, int x, int y, int count, RegimentMode mode = RegimentMode.Hold)
        {
            return new RegimentSpawn { Team = team, Unit = unit, X = F(x), Y = F(y), FaceX = team == 0 ? Fix.One : -Fix.One, Count = count, Formation = Formation.Wide, Mode = mode };
        }

        private static int FirstBarracks(Simulation sim, int team)
        {
            for (int id = 0; id < sim.Buildings.Length; id++)
            {
                if (sim.Buildings[id].Team == team && sim.Buildings[id].Kind == BuildingKind.Barracks) return id;
            }
            return -1;
        }

        private static int Soldiers(Simulation sim, int regiment, bool enRoute)
        {
            int n = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Alive[i] && sim.RegimentOf[i] == regiment && sim.EnRoute[i] == enRoute) n++;
            }
            return n;
        }

        // ---- towns -----------------------------------------------------------------------------------

        [Fact]
        public void War_ThreeTownsAreLaidOutOnOpenGround()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("war"));
            Assert.Equal(1024 / 2, sim.Map.Width);
            Assert.Equal(3, sim.TeamCount);
            Assert.Equal(18, sim.Plots.Length);
            Assert.Equal(13, sim.CapturePoints.Length);

            string[] factions = { "human", "orc", "elf" };
            for (int t = 0; t < 3; t++)
            {
                TeamState team = sim.TeamInfo(t);
                Assert.True(team.HasTown);
                Assert.Equal(300, team.Gold);
                Assert.Equal(factions[t], sim.Config.Units[team.UnitType].Name);
                Building hq = sim.Buildings[team.Headquarters];
                Assert.True(hq.Alive && hq.Kind == BuildingKind.Headquarters && hq.Hp == sim.Config.HqHealth);
                // The spot attackers are sent to is open ground just outside it.
                Assert.False(sim.Map.IsBlockedCell(team.ApproachX >> sim.Map.CellShift, team.ApproachY >> sim.Map.CellShift));
                Assert.Equal(1, CountBuildings(sim, t, BuildingKind.Barracks));
                Assert.Equal(5, sim.FreePlots(t));
                Assert.Equal(300, sim.AliveCount(t));
            }

            // Plots and headquarters block movement, and nothing overlaps: three towns of
            // an 8 x 8 headquarters and six 6 x 6 plots, on top of the map's own rock and woods.
            int plotCells = 0;
            for (int y = 0; y < sim.Map.Height; y++)
            {
                for (int x = 0; x < sim.Map.Width; x++)
                {
                    if (sim.Map.KindAt(x, y) == TerrainKind.Plot) plotCells++;
                }
            }
            Assert.Equal(3 * (64 + 6 * 36), plotCells);

            foreach (Plot plot in sim.Plots.ToArray())
            {
                Assert.True(sim.Map.IsBlockedCell(plot.CellX, plot.CellY));
                Assert.False(sim.Map.IsBlockedCell(plot.DoorX >> sim.Map.CellShift, plot.DoorY >> sim.Map.CellShift), "a barracks door opens into something solid");
                Assert.False(sim.Map.IsBlockedCell(plot.MusterX >> sim.Map.CellShift, plot.MusterY >> sim.Map.CellShift), "a muster point is on something solid");
            }
            foreach (CapturePoint mine in sim.CapturePoints.ToArray())
            {
                Assert.False(sim.Map.IsBlockedCell(mine.X >> sim.Map.CellShift, mine.Y >> sim.Map.CellShift));
                Assert.Equal(-1, mine.Owner);
            }
            // Nobody starts inside terrain.
            for (int i = 0; i < sim.HighWater; i++)
            {
                Assert.False(sim.Map.IsBlockedCell(sim.PosX[i] >> sim.Map.CellShift, sim.PosY[i] >> sim.Map.CellShift));
            }
        }

        private static int CountBuildings(Simulation sim, int team, BuildingKind kind)
        {
            int n = 0;
            foreach (Building b in sim.Buildings.ToArray()) if (b.Alive && b.Team == team && b.Kind == kind) n++;
            return n;
        }

        [Fact]
        public void TownsFaceAnyOfTheFourWays()
        {
            foreach ((int fx, int fy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                ScenarioDef s = TwoTowns();
                s.Towns = new[] { new TownDef { Team = 0, Unit = "human", X = F(256), Y = F(256), FaceX = fx, FaceY = fy, Gold = 0 } };
                s.TeamCount = 1;
                Simulation sim = new Simulation(TestData.Config(), s);
                TeamState team = sim.TeamInfo(0);
                // The approach point is in front: further along the facing than the town centre.
                long ahead = (long)(team.ApproachX - team.TownX) * fx + (long)(team.ApproachY - team.TownY) * fy;
                Assert.True(ahead > 0, "facing (" + fx + ", " + fy + ")");
                Assert.Equal(6, sim.FreePlots(0));
                foreach (Plot plot in sim.Plots.ToArray())
                {
                    // New soldiers gather just outside the door of the building that trained them.
                    long dx = (long)plot.MusterX - plot.DoorX, dy = (long)plot.MusterY - plot.DoorY;
                    Assert.True(dx * dx + dy * dy <= (long)F(14).Raw * F(14).Raw, "a gathering place is not beside its own door");
                    Assert.False(sim.Map.IsBlockedCell(plot.MusterX >> sim.Map.CellShift, plot.MusterY >> sim.Map.CellShift), "a gathering place is on blocked ground");
                }
            }
        }

        // ---- gold ------------------------------------------------------------------------------------

        [Fact]
        public void TheHeadquartersPaysEverySecond()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 0));
            TestData.Run(sim, 200);         // ten seconds
            Assert.Equal(10 * sim.Config.HqIncome, sim.Gold(0));
            Assert.Equal(sim.Config.HqIncome, sim.IncomePerSecond(0));
        }

        [Fact]
        public void StandingOnAMineTakesIt_AndItThenPays()
        {
            ScenarioDef s = TwoTowns(gold: 0);
            s.Regiments = new[] { Regiment(0, "human", 256, 256, 100) };       // well over the 30 that count
            Simulation sim = new Simulation(TestData.Config(), s);
            int needed = (sim.Config.CaptureThreshold + sim.Config.CaptureRateCap - 1) / sim.Config.CaptureRateCap;

            TestData.Run(sim, needed - 1);
            Assert.Equal(-1, sim.CapturePoints[0].Owner);
            Assert.Equal(0, sim.CapturePoints[0].Taker);
            TestData.Run(sim, 2);
            Assert.Equal(0, sim.CapturePoints[0].Owner);
            Assert.Equal(sim.Config.HqIncome + sim.Config.MineIncome, sim.IncomePerSecond(0));
            Assert.Equal(-1, sim.CapturePoints[1].Owner);                       // the other mine is untouched

            int before = sim.Gold(0);
            TestData.Run(sim, 20 * 5);
            Assert.Equal(before + 5 * (sim.Config.HqIncome + sim.Config.MineIncome), sim.Gold(0));
        }

        [Fact]
        public void FewerSoldiersTakeAMineMoreSlowly()
        {
            ScenarioDef s = TwoTowns();
            s.Regiments = new[] { Regiment(0, "human", 256, 256, 10) };
            Simulation sim = new Simulation(TestData.Config(), s);
            TestData.Run(sim, 400);
            // Ten soldiers add ten a tick: 4,000 of the 6,000 needed after 400 ticks.
            Assert.Equal(-1, sim.CapturePoints[0].Owner);
            Assert.InRange(sim.CapturePoints[0].Progress, 3900, 4000);
            TestData.Run(sim, 210);
            Assert.Equal(0, sim.CapturePoints[0].Owner);
        }

        [Fact]
        public void AMineWithTwoSidesOnItGoesToNobody()
        {
            ScenarioDef s = TwoTowns();
            // Both sides on the mine but a few metres apart, both told to hold: they stand off.
            s.Regiments = new[] { Regiment(0, "human", 250, 256, 30), Regiment(1, "orc", 262, 256, 30) };
            s.Regiments[0].Formation = Formation.Deep;
            s.Regiments[1].Formation = Formation.Deep;
            Simulation sim = new Simulation(TestData.Config(), s);
            sim.Tick();
            Assert.True(sim.CapturePoints[0].Contested);
            TestData.Run(sim, 20);
            Assert.Equal(-1, sim.CapturePoints[0].Owner);
            Assert.Equal(0, sim.CapturePoints[0].Progress);
        }

        [Fact]
        public void TakingAMineBackMeansUndoingTheOtherSideFirst()
        {
            // Blue gets part of the way and leaves. Red then has to wear blue's progress
            // down to nothing before any of its own counts.
            SimConfig config = TestData.Config();
            config.CaptureThreshold = 60000;            // slow, so there is time to watch it happen
            ScenarioDef s = TwoTowns();
            s.Regiments = new[] { Regiment(0, "human", 256, 256, 60), Regiment(1, "orc", 256, 400, 60) };
            Simulation sim = new Simulation(config, s);

            TestData.Run(sim, 100);
            Assert.Equal(0, sim.CapturePoints[0].Taker);
            Assert.Equal(3000, sim.CapturePoints[0].Progress);
            sim.Enqueue(Command.Move(0, 0, 0, 0, F(256), F(100), attack: false));
            sim.Enqueue(Command.Move(0, 1, 0, 1, F(256), F(256), attack: false));

            int bluePeak = 0, wornDownTicks = 0, redStartedAt = -1;
            int previous = sim.CapturePoints[0].Progress;
            for (int t = 0; t < 3000 && redStartedAt < 0; t++)
            {
                sim.Tick();
                CapturePoint mine = sim.CapturePoints[0];
                if (mine.Taker == 0 && mine.Progress > bluePeak) bluePeak = mine.Progress;
                if (mine.Taker == 0 && mine.Progress < previous) wornDownTicks++;
                if (mine.Taker == 1) redStartedAt = sim.CurrentTick;
                previous = mine.Progress;
            }
            Assert.True(bluePeak >= 3000);
            Assert.True(redStartedAt > 0, "red never got to start its own capture");
            // Thirty a tick off blue's progress: it cannot have vanished faster than that.
            Assert.True(wornDownTicks >= bluePeak / config.CaptureRateCap, "blue's progress disappeared in " + wornDownTicks + " ticks");
            Assert.Equal(-1, sim.CapturePoints[0].Owner);
        }

        // ---- building --------------------------------------------------------------------------------

        [Fact]
        public void BuildingABarracksCostsGoldTakesTimeAndUsesTheNextPlot()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000, barracks: 0));
            Assert.Equal(6, sim.FreePlots(0));
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Barracks));
            sim.Tick();

            Assert.Equal(1000 - sim.Config.BarracksCost, sim.Gold(0));
            Assert.Equal(5, sim.FreePlots(0));
            int id = FirstBarracks(sim, 0);
            Assert.True(id >= 0);
            Assert.False(sim.Buildings[id].Working);
            Assert.Equal(sim.Plots[sim.Buildings[id].Plot].Building, id);

            TestData.Run(sim, sim.Config.BarracksBuildTicks);
            Assert.True(sim.Buildings[id].Working);
            // Both sides were paid the same income meanwhile: the only difference is the price.
            Assert.Equal(sim.Gold(0) + sim.Config.BarracksCost, sim.Gold(1));
        }

        [Fact]
        public void NoGoldNoBarracks_AndNoMorePlotsThanTheTownHas()
        {
            Simulation poor = new Simulation(TestData.Config(), TwoTowns(gold: 399, barracks: 0));
            poor.Enqueue(Command.Build(1, 0, 0, BuildingKind.Barracks));
            poor.Tick();
            Assert.Equal(399, poor.Gold(0));
            Assert.Equal(6, poor.FreePlots(0));

            Simulation rich = new Simulation(TestData.Config(), TwoTowns(gold: 100000, barracks: 0));
            for (int n = 0; n < 8; n++) rich.Enqueue(Command.Build(1, 0, n, BuildingKind.Barracks));
            rich.Tick();
            Assert.Equal(0, rich.FreePlots(0));
            Assert.Equal(6, CountBuildings(rich, 0, BuildingKind.Barracks));
            Assert.Equal(100000 - 6 * rich.Config.BarracksCost, rich.Gold(0));  // the seventh and eighth cost nothing
        }

        [Fact]
        public void ArchersAreTrainedAtAnArcheryRangeAndNowhereElse()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000, barracks: 1));
            SimConfig config = sim.Config;
            int barracks = FirstBarracks(sim, 0);
            int archerType = config.FindArcherFor(config.FindUnit("human"));
            Assert.NotEqual(config.FindUnit("human"), archerType);

            // No range yet. A barracks asked for archers trains none and keeps no gold.
            // (Both sides are paid the same income, so red's gold is the yardstick throughout.)
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.TrainArchers, barracks, 10));
            sim.Tick();
            Assert.Equal(sim.Gold(1), sim.Gold(0));
            Assert.Equal(0, sim.Buildings[barracks].QueuedArchers);

            // The range costs its price and takes the next free plot.
            Assert.Equal(5, sim.FreePlots(0));
            sim.Enqueue(Command.Build(2, 0, 1, BuildingKind.ArcheryRange));
            sim.Tick();
            Assert.Equal(sim.Gold(1) - config.ArcheryRangeCost, sim.Gold(0));
            Assert.Equal(4, sim.FreePlots(0));
            Assert.Equal(1, CountBuildings(sim, 0, BuildingKind.ArcheryRange));
            int range = -1;
            for (int id = 0; id < sim.Buildings.Length; id++) if (sim.Buildings[id].Team == 0 && sim.Buildings[id].Kind == BuildingKind.ArcheryRange) range = id;
            Assert.False(sim.Buildings[range].Working);

            // It does not train foot soldiers, and it does train archers.
            sim.Enqueue(Command.ToBarracks(3, 0, 2, CommandType.Train, range, 10));
            sim.Enqueue(Command.ToBarracks(3, 0, 3, CommandType.TrainArchers, range, 10));
            sim.Tick();
            Assert.Equal(sim.Gold(1) - config.ArcheryRangeCost - 10 * config.SoldierCost, sim.Gold(0));
            Assert.Equal(0, sim.Buildings[range].Queued);
            Assert.Equal(10, sim.Buildings[range].QueuedArchers);

            // Nobody comes out until it is built; then ten archers do, and nothing else.
            TestData.Run(sim, config.ArcheryRangeBuildTicks - 5);
            Assert.Equal(0, sim.AliveCount(0));
            TestData.Run(sim, 5 + 12 * config.BarracksSpawnTicks);
            Assert.True(sim.Buildings[range].Working);
            Assert.Equal(10, sim.AliveCount(0));
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Alive[i] && sim.Team[i] == 0) Assert.Equal(archerType, sim.UnitType[i]);
            }
            Assert.Equal(0, sim.Buildings[range].QueuedArchers);
        }

        [Fact]
        public void AnArcheryRangeKeepsTrainingArchersWhenToldTo()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000, barracks: 0));
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.ArcheryRange));
            sim.Tick();
            int range = 0;
            for (int id = 0; id < sim.Buildings.Length; id++) if (sim.Buildings[id].Team == 0 && sim.Buildings[id].Kind == BuildingKind.ArcheryRange) range = id;
            sim.Enqueue(Command.ToBarracks(2, 0, 1, CommandType.AutoTrain, range, 1));
            TestData.Run(sim, sim.Config.ArcheryRangeBuildTicks + 20 * sim.Config.BarracksSpawnTicks);

            int archerType = sim.Config.FindArcherFor(sim.Config.FindUnit("human"));
            int archers = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!sim.Alive[i] || sim.Team[i] != 0) continue;
                Assert.Equal(archerType, sim.UnitType[i]);
                archers++;
            }
            Assert.True(archers >= 15, "only " + archers + " archers came out");
        }

        [Fact]
        public void ARallyWaypointHasNewSoldiersFormUpThere_AndHomeBringsTheNextOnesBack()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000, barracks: 1));
            int barracks = FirstBarracks(sim, 0);
            int homeX = sim.Buildings[barracks].MusterX, homeY = sim.Buildings[barracks].MusterY;
            Assert.False(sim.Buildings[barracks].Waypoint);

            // A place eighty metres out in front of blue's town.
            sim.Enqueue(Command.RallyPoint(1, 0, 0, barracks, F(230), F(256)));
            sim.Enqueue(Command.ToBarracks(1, 0, 1, CommandType.Train, barracks, 10));
            TestData.Run(sim, 1500);

            Building b = sim.Buildings[barracks];
            Assert.True(b.Waypoint);
            Assert.True(Math.Abs(b.MusterX - F(230).Raw) < F(4).Raw && Math.Abs(b.MusterY - F(256).Raw) < F(4).Raw, "the waypoint is not where it was put");
            int out1 = b.MusterRegiment;
            Assert.True(out1 >= 0);
            Assert.Equal(10, Soldiers(sim, out1, enRoute: false));       // all ten walked out and joined
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!sim.Alive[i] || sim.Team[i] != 0) continue;
                long dx = (long)sim.PosX[i] - b.MusterX, dy = (long)sim.PosY[i] - b.MusterY;
                Assert.True(dx * dx + dy * dy < (long)F(20).Raw * F(20).Raw, "a soldier is not at the waypoint");
            }

            // Home again. The ten stay where they are; the next lot gather outside the barracks.
            sim.Enqueue(Command.ToBarracks(sim.CurrentTick + 1, 0, 2, CommandType.Rally, barracks, -1));
            sim.Enqueue(Command.ToBarracks(sim.CurrentTick + 1, 0, 3, CommandType.Train, barracks, 5));
            TestData.Run(sim, 400);
            b = sim.Buildings[barracks];
            Assert.False(b.Waypoint);
            Assert.Equal(homeX, b.MusterX);
            Assert.Equal(homeY, b.MusterY);
            Assert.NotEqual(out1, b.MusterRegiment);
            Assert.Equal(10, Soldiers(sim, out1, enRoute: false));
            Assert.Equal(5, sim.Regiments[b.MusterRegiment].Count + sim.Regiments[b.MusterRegiment].EnRoute);
        }

        // ---- goblin camps ----------------------------------------------------------------------------

        [Fact]
        public void GoblinsWanderAboutTheirCamp_ButNotFarFromIt_AndSomeAlwaysStayOnIt()
        {
            // The middle mine is a goblin camp. Nobody else is on the map.
            ScenarioDef s = TwoTowns();
            s.MineIsGoblinCamp = new[] { true, false };
            Simulation sim = new Simulation(TestData.Config(), s);
            SimConfig config = sim.Config;
            CapturePoint camp = sim.CapturePoints[0];
            Assert.Equal(config.GoblinInitialCount, sim.AliveCount(Simulation.CreepTeam));

            long leash = (long)F(config.GoblinWanderRadius + 16).Raw, leash2 = leash * leash;
            long stray = (long)F(12).Raw, stray2 = stray * stray;
            long home = (long)F(config.CaptureRadius >> 16).Raw, home2 = home * home;
            int wandering = 0, looks = 0, stoodStill = 0, moving = 0;
            System.Collections.Generic.HashSet<long> spots = new System.Collections.Generic.HashSet<long>();
            for (int t = 0; t < 2400; t++)
            {
                sim.Tick();
                if (t % 20 != 0) continue;
                looks++;
                int onCamp = 0, away = 0;
                for (int i = 0; i < sim.HighWater; i++)
                {
                    if (!sim.Alive[i] || sim.Team[i] != Simulation.CreepTeam) continue;
                    long dx = (long)sim.PosX[i] - camp.X, dy = (long)sim.PosY[i] - camp.Y;
                    long d2 = dx * dx + dy * dy;
                    Assert.True(d2 <= leash2, "a goblin strayed " + (Math.Sqrt(d2) / 65536.0).ToString("F0") + " m from its camp at tick " + t);
                    if (d2 <= home2) onCamp++;
                    if (d2 > stray2) away++;
                }
                Assert.True(onCamp > 0, "nobody was left on the camp at tick " + t);
                if (away > 0) wandering++;

                ReadOnlySpan<Regiment> regiments = sim.Regiments;
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (!regiments[r].Alive || regiments[r].Team != Simulation.CreepTeam || r == camp.CampRegiment) continue;
                    spots.Add(((long)regiments[r].GoalX << 32) ^ (uint)regiments[r].GoalY);
                    if (regiments[r].Arrived) stoodStill++; else moving++;
                }
                camp = sim.CapturePoints[0];
            }
            _output.WriteLine("goblins away from the camp in " + wandering + " of " + looks + " looks; bands seen standing " + stoodStill + " times and walking " + moving
                + "; " + spots.Count + " different spots; " + sim.AliveCount(Simulation.CreepTeam) + " goblins after " + sim.CapturePoints[0].Wave + " waves");

            Assert.True(wandering * 3 > looks, "goblins were away from the camp in only " + wandering + " of " + looks + " looks");
            // Naturally: they go to many different places, and spend time both walking and standing about.
            Assert.True(spots.Count >= 8, "the bands only ever went to " + spots.Count + " spots");
            Assert.True(stoodStill > looks / 4 && moving > looks / 4, "standing " + stoodStill + ", walking " + moving);
            // Nobody was there to fight: none have died, and two more lots have come.
            Assert.Equal(3, sim.CapturePoints[0].Wave);
            Assert.Equal(config.GoblinInitialCount * 3 + config.GoblinWaveStep * 3, sim.AliveCount(Simulation.CreepTeam));
        }

        // ---- training and reinforcements -------------------------------------------------------------

        [Fact]
        public void TrainedSoldiersWalkOutAndGatherOutsideTheirBuilding()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000));
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 20));
            sim.Tick();
            Assert.Equal(1000 - 20 * sim.Config.SoldierCost, sim.Gold(0));
            Assert.Equal(1, sim.AliveCount(0));                                 // the first is out of the door at once

            TestData.Run(sim, 19 * sim.Config.BarracksSpawnTicks);
            Assert.Equal(20, sim.AliveCount(0));
            Assert.Equal(0, sim.Buildings[barracks].Queued);
            TestData.Run(sim, 60);
            Assert.Equal(20, sim.AliveCount(0));                                // and no more than were paid for

            int regiment = sim.Buildings[barracks].MusterRegiment;
            Assert.True(regiment >= 0 && sim.Regiments[regiment].Alive);
            Assert.Equal("human", sim.Config.Units[sim.Regiments[regiment].UnitType].Name);
            // It gathers at the barracks's own gathering place, a few steps from its door.
            Building built = sim.Buildings[barracks];
            Assert.Equal(built.MusterX, sim.Regiments[regiment].AnchorX);
            Assert.Equal(built.MusterY, sim.Regiments[regiment].AnchorY);
            long doorX = (long)built.MusterX - built.DoorX, doorY = (long)built.MusterY - built.DoorY;
            Assert.True(doorX * doorX + doorY * doorY <= (long)F(14).Raw * F(14).Raw, "the gathering place is not beside the door");

            TestData.Run(sim, 900);
            Assert.Equal(20, Soldiers(sim, regiment, enRoute: false));          // everyone arrived and fell in
            Assert.Equal(0, Soldiers(sim, regiment, enRoute: true));
            Assert.Equal(20, sim.Regiments[regiment].Count);
        }

        [Fact]
        public void TrainingStopsWhenTheGoldRunsOut()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 52));
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 500));
            sim.Tick();
            Assert.Equal(10, sim.Buildings[barracks].Queued + sim.AliveCount(0));  // 52 gold buys 10 at 5 each
            Assert.Equal(2, sim.Gold(0));
        }

        [Fact]
        public void AutoTrainSpendsGoldAsItComesIn_AndNeverMoreThanThereIs()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 100));
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.AutoTrain, barracks, 1));
            int lowest = int.MaxValue;
            for (int t = 0; t < 1200; t++)
            {
                sim.Tick();
                if (sim.Gold(0) < lowest) lowest = sim.Gold(0);
            }
            Assert.True(lowest >= 0, "gold went negative: " + lowest);
            // 100 to start plus 5 a second for a minute is 400 gold: 80 soldiers.
            Assert.InRange(sim.AliveCount(0), 76, 80);
            Assert.Equal(0, sim.AliveCount(1));                                 // red never asked

            sim.Enqueue(Command.ToBarracks(0, 0, 1, CommandType.AutoTrain, barracks, 0));
            TestData.Run(sim, 5);
            int count = sim.AliveCount(0);
            TestData.Run(sim, 400);
            Assert.Equal(count, sim.AliveCount(0));                             // switched off: no more
        }

        [Fact]
        public void AFullMusterRegimentIsLeftAlone_AndASecondIsStarted()
        {
            SimConfig config = TestData.Config();
            config.MusterRegimentSize = 30;
            Simulation sim = new Simulation(config, TwoTowns(gold: 5000));
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 45));
            TestData.Run(sim, 45 * config.BarracksSpawnTicks + 5);

            int alive = 0, first = -1, second = -1;
            for (int r = 0; r < sim.RegimentCount; r++)
            {
                if (!sim.Regiments[r].Alive) continue;
                alive++;
                if (first < 0) first = r; else second = r;
            }
            Assert.Equal(2, alive);
            Assert.Equal(30, sim.Regiments[first].Count + sim.Regiments[first].EnRoute);
            Assert.Equal(15, sim.Regiments[second].Count + sim.Regiments[second].EnRoute);
            Assert.NotEqual(sim.Regiments[first].AnchorX, sim.Regiments[second].AnchorX);   // not formed on top of the first
        }

        [Fact]
        public void ARegimentThatMarchesOffIsNotFedFromHome_UnlessToldTo()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 5000));
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 20));
            TestData.Run(sim, 400);
            int first = sim.Buildings[barracks].MusterRegiment;
            Assert.Equal(20, sim.Regiments[first].Count);

            // March it away, then train more: they form a new regiment at home.
            sim.Enqueue(Command.Move(0, 0, 1, first, F(256), F(400), attack: false));
            TestData.Run(sim, 10);
            sim.Enqueue(Command.ToBarracks(0, 0, 2, CommandType.Train, barracks, 10));
            TestData.Run(sim, 300);
            int second = sim.Buildings[barracks].MusterRegiment;
            Assert.NotEqual(first, second);
            Assert.Equal(20, sim.Regiments[first].Count + sim.Regiments[first].EnRoute);

            // Now rally on the first: the next ten walk out to it, wherever it is.
            sim.Enqueue(Command.ToBarracks(0, 0, 3, CommandType.Rally, barracks, first));
            sim.Enqueue(Command.ToBarracks(0, 0, 4, CommandType.Train, barracks, 10));
            TestData.Run(sim, 80);
            Assert.True(Soldiers(sim, first, enRoute: true) > 0, "reinforcements should be on the road");
            TestData.Run(sim, 2500);
            Assert.Equal(30, sim.Regiments[first].Count);
            Assert.Equal(0, Soldiers(sim, first, enRoute: true));
            Assert.Equal(10, sim.Regiments[second].Count);

            // And back to mustering at home.
            sim.Enqueue(Command.ToBarracks(0, 0, 5, CommandType.Rally, barracks, -1));
            sim.Enqueue(Command.ToBarracks(0, 0, 6, CommandType.Train, barracks, 5));
            TestData.Run(sim, 600);
            Assert.Equal(30, sim.Regiments[first].Count);
        }

        [Fact]
        public void ReinforcementsOnTheRoadCanBeCutDown()
        {
            // Blue's regiment is far to the north. Red is drawn up in a line right across the road to it.
            ScenarioDef s = TwoTowns(gold: 5000);
            s.Regiments = new[] { Regiment(0, "human", 210, 60, 50), Regiment(1, "orc", 194, 150, 150) };
            s.Regiments[1].FaceX = Fix.Zero;
            s.Regiments[1].FaceY = Fix.One;
            Simulation sim = new Simulation(TestData.Config(), s);
            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Rally, barracks, 0));
            sim.Enqueue(Command.ToBarracks(1, 0, 1, CommandType.Train, barracks, 60));

            TestData.Run(sim, 3000);
            int arrived = sim.Regiments[0].Count - 50;
            int stillWalking = Soldiers(sim, 0, enRoute: true);
            _output.WriteLine("of 60 sent: " + arrived + " arrived, " + stillWalking + " still on the road, red has " + sim.AliveCount(1) + " of 150 left");
            Assert.True(arrived + stillWalking < 60, "none of the reinforcements were lost on the way");
            Assert.True(sim.AliveCount(1) < 150, "the stream should have fought back when attacked");
        }

        [Fact]
        public void ADeadRegimentsNumberIsReused()
        {
            ScenarioDef s = TwoTowns(gold: 5000);
            s.Regiments = new[] { Regiment(0, "human", 250, 256, 5, RegimentMode.Hold), Regiment(1, "orc", 256, 256, 120, RegimentMode.AttackMove) };
            Simulation sim = new Simulation(TestData.Config(), s);
            TestData.Run(sim, 400);
            Assert.False(sim.Regiments[0].Alive);                               // blue's five are gone

            int barracks = FirstBarracks(sim, 0);
            sim.Enqueue(Command.ToBarracks(0, 0, 0, CommandType.Train, barracks, 5));
            TestData.Run(sim, 60);
            Assert.Equal(0, sim.Buildings[barracks].MusterRegiment);            // the new regiment took the old one's number
            Assert.True(sim.Regiments[0].Alive);
            Assert.Equal(2, sim.RegimentCount);
        }

        // ---- headquarters ----------------------------------------------------------------------------

        [Fact]
        public void PullingDownAHeadquartersWinsTheGame()
        {
            SimConfig config = TestData.Config();
            config.HqHealth = 8000;
            ScenarioDef s = TwoTowns(gold: 0, barracks: 0);
            s.Regiments = new[] { Regiment(0, "human", 300, 256, 200) };
            Simulation sim = new Simulation(config, s);
            TeamState red = sim.TeamInfo(1);
            sim.Enqueue(Command.Move(1, 0, 0, 0, Fix.FromRaw(red.ApproachX), Fix.FromRaw(red.ApproachY), attack: true));

            int firstHit = -1;
            for (int t = 0; t < 4000 && sim.Winner < 0; t++)
            {
                sim.Tick();
                if (firstHit < 0 && sim.Buildings[red.Headquarters].Hp < config.HqHealth) firstHit = sim.CurrentTick;
            }
            Assert.True(firstHit > 0, "nobody ever struck the headquarters");
            Assert.Equal(0, sim.Winner);
            Assert.True(sim.IsDefeated(1));
            Assert.False(sim.IsDefeated(0));
            Assert.False(sim.Buildings[red.Headquarters].Alive);
            Assert.Equal(200, sim.AliveCount(0));                               // a building does not fight back
            // The ruin still blocks the way: the ground never changes.
            Assert.True(sim.Map.IsBlockedCell(sim.Buildings[red.Headquarters].CellX, sim.Buildings[red.Headquarters].CellY));

            // The loser can do nothing more, and nobody is paid once it is over.
            int gold = sim.Gold(1), winnerGold = sim.Gold(0);
            sim.Enqueue(Command.Build(0, 1, 0, BuildingKind.Barracks));
            TestData.Run(sim, 100);
            Assert.Equal(gold, sim.Gold(1));
            Assert.Equal(winnerGold, sim.Gold(0));
        }

        [Fact]
        public void SoldiersOnlyHurtABuildingTheyAreTouching()
        {
            ScenarioDef s = TwoTowns(gold: 0, barracks: 0);
            // Holding 20 m short of red's headquarters: close, but not touching.
            s.Regiments = new[] { Regiment(0, "human", 330, 256, 100) };
            Simulation sim = new Simulation(TestData.Config(), s);
            TestData.Run(sim, 300);
            Assert.Equal(sim.Config.HqHealth, sim.Buildings[sim.TeamInfo(1).Headquarters].Hp);
        }

        // ---- the computer opponent ---------------------------------------------------------------------

        /// <summary>Plays a two-town match with one side run by the computer and the other doing nothing at all.</summary>
        private static int PlayOut(ScenarioDef scenario, SimConfig config, int idleTeam, int maxTicks, out Simulation sim)
        {
            sim = new Simulation(config, scenario);
            AiDirector ai = new AiDirector(scenario, humanTeam: idleTeam);
            for (int t = 0; t < maxTicks && sim.Winner < 0; t++)
            {
                ai.BeforeTick(sim);
                sim.Tick();
            }
            return sim.Winner;
        }

        [Fact]
        public void AMatchAgainstTheComputerCanBeWonAndLost()
        {
            // Leave a side with nobody playing it and the computer on the other side comes
            // and pulls its headquarters down. That is a lost match if the idle side was
            // yours, and a won one if it was theirs.
            SimConfig config = TestData.Config();
            config.HqHealth = 20000;                    // a shorter siege, to keep the test quick

            int winner = PlayOut(TwoTowns(gold: 300), config, idleTeam: 0, maxTicks: 12000, out Simulation lost);
            _output.WriteLine("blue idle: winner " + winner + " at tick " + lost.CurrentTick + ", soldiers " + lost.AliveCount(0) + " v " + lost.AliveCount(1));
            Assert.Equal(1, winner);
            Assert.True(lost.IsDefeated(0));

            winner = PlayOut(TwoTowns(gold: 300), config, idleTeam: 1, maxTicks: 12000, out Simulation won);
            _output.WriteLine("red idle: winner " + winner + " at tick " + won.CurrentTick + ", soldiers " + won.AliveCount(0) + " v " + won.AliveCount(1));
            Assert.Equal(0, winner);
            Assert.True(won.IsDefeated(1));
        }

        [Fact]
        public void TheComputerRunsItsTown()
        {
            ScenarioDef s = TwoTowns(gold: 300);
            s.Regiments = new[] { Regiment(0, "human", 185, 256, 60), Regiment(1, "orc", 327, 256, 60) };
            Simulation sim = new Simulation(TestData.Config(), s);
            AiDirector ai = new AiDirector(s);
            Assert.Equal(2, ai.Count);
            for (int t = 0; t < 2400; t++)
            {
                ai.BeforeTick(sim);
                sim.Tick();
            }
            for (int team = 0; team < 2; team++)
            {
                Assert.True(sim.Buildings[FirstBarracks(sim, team)].AutoTrain, "team " + team + " never switched training on");
                Assert.True(sim.AliveCount(team) > 60, "team " + team + " trained nobody");
            }
            // Between them they have gone for the mines.
            int held = 0;
            foreach (CapturePoint mine in sim.CapturePoints.ToArray()) if (mine.Owner >= 0 || mine.Taker >= 0 || mine.Contested) held++;
            Assert.True(held > 0, "nobody went near a mine");
        }

        [Fact]
        public void APersonsSideIsLeftAlone()
        {
            ScenarioDef s = TwoTowns();
            Assert.Equal(1, new AiDirector(s, humanTeam: 0).Count);
            Assert.Equal(1, new AiDirector(s, humanTeam: 0).Player(0).Team);
            s.Towns[1].Ai = false;
            Assert.Equal(0, new AiDirector(s, humanTeam: 0).Count);
        }

        // ---- marching and big regiments ----------------------------------------------------------------

        [Fact]
        public void ARegimentWithNoEnemyNearMarchesFaster()
        {
            // The same march twice: once alone on the map, once with an enemy standing close by.
            ScenarioDef alone = TestData.Duel(40, 100, 480);
            alone.Regiments[1].Y = F(60);                                       // red is far away in a corner
            ScenarioDef watched = TestData.Duel(40, 100, 140);
            watched.Regiments[1].Y = F(300);                                    // red is 44 m to the side

            Simulation a = new Simulation(TestData.Config(), alone);
            Simulation b = new Simulation(TestData.Config(), watched);
            a.Enqueue(Command.Move(1, 0, 0, 0, F(100), F(100), attack: false));
            b.Enqueue(Command.Move(1, 0, 0, 0, F(100), F(100), attack: false));
            TestData.Run(a, 200);
            TestData.Run(b, 200);

            int free = (256 << 16) - a.Regiments[0].AnchorY, careful = (256 << 16) - b.Regiments[0].AnchorY;
            Assert.True(a.Regiments[0].Marching);
            Assert.InRange(free, careful * 13 / 10, careful * 16 / 10);        // marchBoost is 1.5
        }

        [Fact]
        public void AVeryLargeLineGetsDeeperAsWellAsWider()
        {
            FormationLayout.Dimensions(Formation.Wide, 250, 4, 8, out int columns, out int rows);
            Assert.Equal(4, rows);
            FormationLayout.Dimensions(Formation.Wide, 1000, 4, 8, out columns, out rows);
            Assert.True(rows >= 7 && columns <= 150, columns + " x " + rows);
        }

        [Fact]
        public void Demolish_FreesPlot_RefundsHalfBuildAndFullQueue_AndRefusesHq()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("war"));
            int hq = -1, barracks = -1;
            for (int id = 0; id < sim.Buildings.Length; id++)
            {
                if (sim.Buildings[id].Team != 0) continue;
                if (sim.Buildings[id].Kind == BuildingKind.Headquarters) hq = id;
                if (sim.Buildings[id].Kind == BuildingKind.Barracks) barracks = id;
            }
            Assert.True(hq >= 0 && barracks >= 0);

            // Queue 10 soldiers (50 gold), then demolish the barracks and try to demolish HQ.
            int freeBefore = sim.FreePlots(0);
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 10));
            TestData.Run(sim, 2);
            int goldAfterTrain = sim.Gold(0);
            int queued = sim.Buildings[barracks].Queued;
            Assert.True(queued > 0);

            sim.Enqueue(Command.Demolish(sim.CurrentTick + 1, 0, 1, barracks));
            sim.Enqueue(Command.Demolish(sim.CurrentTick + 1, 0, 2, hq));
            TestData.Run(sim, 2);

            Assert.False(sim.Buildings[barracks].Alive);
            Assert.True(sim.Buildings[hq].Alive, "HQ must never be demolished");
            Assert.Equal(freeBefore + 1, sim.FreePlots(0));
            int expectedRefund = sim.Config.BarracksCost / 2 + queued * sim.Config.SoldierCost;
            Assert.Equal(goldAfterTrain + expectedRefund, sim.Gold(0));
        }

        [Fact]
        public void BarracksTier2Upgrade_UnlocksHumanGuards()
        {
            SimConfig config = TestData.Config();
            Simulation sim = new Simulation(config, TwoTowns(gold: 1000));
            int barracks = FirstBarracks(sim, 0);
            int guardUnit = config.FindGuardFor(sim.TeamInfo(0).UnitType);
            Assert.True(guardUnit >= 0);

            // Cannot train guards before upgrading.
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.TrainGuards, barracks, 5));
            TestData.Run(sim, 2);
            Assert.Equal(0, sim.Buildings[barracks].QueuedGuards);

            // Upgrade barracks to Tier 2.
            sim.Enqueue(Command.UpgradeBarracks(sim.CurrentTick + 1, 0, 1, barracks));
            TestData.Run(sim, config.BarracksTier2BuildTicks + 5);
            Assert.Equal(2, sim.Buildings[barracks].Tier);

            // Now train 5 Footsoldiers (each costs GuardCost and eats 2 food).
            int foodBefore = sim.FoodUsed(0);
            sim.Enqueue(Command.ToBarracks(sim.CurrentTick + 1, 0, 2, CommandType.TrainGuards, barracks, 5));
            TestData.Run(sim, 5 * config.GuardSpawnTicks + 10);

            int guards = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Alive[i] && sim.Team[i] == 0 && sim.UnitType[i] == guardUnit) guards++;
            }
            Assert.Equal(5, guards);
            Assert.Equal(foodBefore + 5 * config.Units[guardUnit].Food, sim.FoodUsed(0));
        }

        [Fact]
        public void FarmUpgrade_StacksFoodUpToThreeTimes()
        {
            SimConfig config = TestData.Config();
            Simulation sim = new Simulation(config, TwoTowns(gold: 2000));
            int capStart = sim.FoodCap(0);

            // Build a farm.
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Farm));
            TestData.Run(sim, config.FarmBuildTicks + 5);
            int farm = -1;
            for (int id = 0; id < sim.Buildings.Length; id++)
            {
                if (sim.Buildings[id].Alive && sim.Buildings[id].Team == 0 && sim.Buildings[id].Kind == BuildingKind.Farm) { farm = id; break; }
            }
            Assert.True(farm >= 0);
            Assert.Equal(capStart + config.FarmFood, sim.FoodCap(0));

            // Upgrade it 3 times (Tier 1 -> 2 -> 3 -> 4).
            for (int u = 1; u <= config.FarmMaxUpgrades; u++)
            {
                sim.Enqueue(Command.UpgradeBarracks(sim.CurrentTick + 1, 0, u, farm));
                TestData.Run(sim, config.FarmUpgradeBuildTicks + 5);
                Assert.Equal(1 + u, sim.Buildings[farm].Tier);
                Assert.Equal(capStart + config.FarmFood + u * config.FarmUpgradeFood, sim.FoodCap(0));
            }

            // A 4th upgrade must be ignored (no gold taken, tier stays at 1 + FarmMaxUpgrades).
            int goldBeforeExtra = sim.Gold(0);
            sim.Enqueue(Command.UpgradeBarracks(sim.CurrentTick + 1, 0, 99, farm));
            TestData.Run(sim, 2);
            Assert.Equal(1 + config.FarmMaxUpgrades, sim.Buildings[farm].Tier);
            Assert.Equal(0, sim.Buildings[farm].UpgradeTicksLeft);
            Assert.True(sim.Gold(0) >= goldBeforeExtra);
        }
    }
}
