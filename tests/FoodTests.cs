using System;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    /// <summary>
    /// Food and farms (the first part of M4): a side can keep only as big an army as its
    /// headquarters and its farms can feed, and a farm is a building it puts on a town plot.
    /// </summary>
    public class FoodTests
    {
        private readonly ITestOutputHelper _output;

        public FoodTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static Fix F(int v) { return Fix.FromInt(v); }

        /// <summary>Two towns facing each other, blue humans and red orcs, each with a barracks. No armies unless a test adds them.</summary>
        private static ScenarioDef TwoTowns(int gold = 10000)
        {
            ScenarioDef s = new ScenarioDef();
            s.Name = "two towns";
            s.Seed = 5;
            s.TeamCount = 2;
            s.Towns = new[]
            {
                new TownDef { Team = 0, Unit = "human", X = F(150), Y = F(256), FaceX = 1, FaceY = 0, Gold = gold, Barracks = 1, Ai = true },
                new TownDef { Team = 1, Unit = "orc", X = F(362), Y = F(256), FaceX = -1, FaceY = 0, Gold = gold, Barracks = 1, Ai = true },
            };
            return s;
        }

        private static RegimentSpawn Regiment(byte team, string unit, int x, int y, int count, RegimentMode mode = RegimentMode.Hold)
        {
            return new RegimentSpawn { Team = team, Unit = unit, X = F(x), Y = F(y), FaceX = team == 0 ? Fix.One : -Fix.One, Count = count, Formation = Formation.Mob, Mode = mode };
        }

        private static int First(Simulation sim, int team, BuildingKind kind)
        {
            for (int id = 0; id < sim.Buildings.Length; id++)
            {
                if (sim.Buildings[id].Team == team && sim.Buildings[id].Kind == kind) return id;
            }
            return -1;
        }

        /// <summary>What a side's living soldiers eat, counted from scratch.</summary>
        private static int Recount(Simulation sim, int team)
        {
            int food = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Alive[i] && sim.Team[i] == team) food += sim.Config.Units[sim.UnitType[i]].Food;
            }
            return food;
        }

        // ---- what a side can feed -------------------------------------------------------------------

        [Fact]
        public void TheShippedData_HasRidersEatingForTwo_AndEveryoneElseForOne()
        {
            SimConfig config = TestData.Config();
            Assert.True(config.HqFood > 0 && config.FarmFood > 0 && config.FarmCost > 0 && config.FarmBuildTicks > 0 && config.FarmHealth > 0);
            foreach (string people in new[] { "human", "orc", "elf" })
            {
                int foot = config.FindUnit(people);
                Assert.Equal(1, config.Units[foot].Food);
                Assert.Equal(1, config.Units[config.FindArcherFor(foot)].Food);
                Assert.Equal(2, config.Units[config.FindRiderFor(foot)].Food);
            }
            // A side starts a generated match with fewer soldiers than its headquarters feeds.
            MapGenOptions start = new MapGenOptions();
            Assert.True(start.StartingRegiments * start.RegimentSize < config.HqFood);
        }

        [Fact]
        public void AHeadquartersFeedsSoMany_AndEachFinishedFarmSoManyMore()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns(gold: 1000));
            SimConfig config = sim.Config;
            Assert.Equal(config.HqFood, sim.FoodCap(0));
            Assert.Equal(0, sim.FoodUsed(0));
            Assert.Equal(config.HqFood, sim.FoodFree(0));

            // A farm costs its price and takes the next free plot, like any other building.
            Assert.Equal(5, sim.FreePlots(0));
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Farm));
            sim.Tick();
            Assert.Equal(sim.Gold(1) - config.FarmCost, sim.Gold(0));
            Assert.Equal(4, sim.FreePlots(0));
            int farm = First(sim, 0, BuildingKind.Farm);
            Assert.True(farm >= 0);
            Assert.Equal(config.FarmHealth, sim.Buildings[farm].Hp);
            Assert.False(sim.Buildings[farm].Trains);

            // It feeds nobody until it is finished.
            TestData.Run(sim, config.FarmBuildTicks - 2);
            Assert.False(sim.Buildings[farm].Working);
            Assert.Equal(config.HqFood, sim.FoodCap(0));
            TestData.Run(sim, 2);
            Assert.True(sim.Buildings[farm].Working);
            Assert.Equal(config.HqFood + config.FarmFood, sim.FoodCap(0));
            Assert.Equal(config.HqFood, sim.FoodCap(1));                        // red built nothing

            // A second one feeds as many again. It pays no gold: both sides still earn the same.
            sim.Enqueue(Command.Build(0, 0, 1, BuildingKind.Farm));
            TestData.Run(sim, config.FarmBuildTicks + 2);
            Assert.Equal(config.HqFood + 2 * config.FarmFood, sim.FoodCap(0));
            Assert.Equal(sim.IncomePerSecond(1), sim.IncomePerSecond(0));
            Assert.Equal(sim.Gold(1) - 2 * config.FarmCost, sim.Gold(0));
        }

        [Fact]
        public void ASideWithNoTownFeedsNobody_AndNothingIsAskedOfIt()
        {
            // The test scenarios with no towns: armies of any size, and no food to speak of.
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(300, 200, 312));
            Assert.Equal(0, sim.FoodCap(0));
            Assert.Equal(300, sim.FoodUsed(0));
            Assert.Equal(0, sim.FoodFree(0));
        }

        [Fact]
        public void EverySoldierEatsOne_ARiderTwo_AndTheDeadNothing()
        {
            ScenarioDef s = TwoTowns();
            s.Regiments = new[]
            {
                Regiment(0, "human", 230, 256, 100, RegimentMode.AttackMove),
                Regiment(0, "human_rider", 230, 290, 20, RegimentMode.AttackMove),
                Regiment(0, "human_archer", 215, 256, 30, RegimentMode.AttackMove),
                Regiment(1, "orc", 262, 256, 120, RegimentMode.AttackMove),
                Regiment(1, "orc_rider", 262, 290, 15, RegimentMode.AttackMove),
            };
            Simulation sim = new Simulation(TestData.Config(), s);
            Assert.Equal(100 + 2 * 20 + 30, sim.FoodUsed(0));
            Assert.Equal(120 + 2 * 15, sim.FoodUsed(1));

            // Through a fight the running count never drifts from a count made from scratch.
            int startedWith = sim.TotalAlive;
            for (int t = 0; t < 900; t++)
            {
                sim.Tick();
                Assert.Equal(Recount(sim, 0), sim.FoodUsed(0));
                Assert.Equal(Recount(sim, 1), sim.FoodUsed(1));
            }
            Assert.True(sim.TotalAlive < startedWith - 50, "there was no fight to speak of: " + sim.TotalAlive + " of " + startedWith + " left");
        }

        // ---- training against it --------------------------------------------------------------------

        [Fact]
        public void NobodyIsPaidForWhoCannotBeFed()
        {
            SimConfig config = TestData.Config();
            config.HqFood = 20;
            Simulation sim = new Simulation(config, TwoTowns());
            int barracks = First(sim, 0, BuildingKind.Barracks);

            // Five hundred asked for, twenty paid for: the rest of the gold stays in the purse.
            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 500));
            sim.Tick();
            Assert.Equal(20, sim.Buildings[barracks].Queued + sim.AliveCount(0));
            Assert.Equal(sim.Gold(1) - 20 * config.SoldierCost, sim.Gold(0));
            Assert.Equal(0, sim.FoodFree(0));

            // Asking again gets nothing and costs nothing, and "keep training" trains nobody.
            sim.Enqueue(Command.ToBarracks(0, 0, 1, CommandType.Train, barracks, 500));
            sim.Enqueue(Command.ToBarracks(0, 0, 2, CommandType.AutoTrain, barracks, 1));
            TestData.Run(sim, 40 * config.BarracksSpawnTicks);
            Assert.Equal(20, sim.AliveCount(0));
            Assert.Equal(0, sim.Buildings[barracks].Queued);
            Assert.Equal(sim.Gold(1) - 20 * config.SoldierCost, sim.Gold(0));

            // A farm, and training goes on by itself up to what the two of them feed.
            config.FarmFood = 15;
            sim.Enqueue(Command.Build(0, 0, 3, BuildingKind.Farm));
            TestData.Run(sim, config.FarmBuildTicks + 40 * config.BarracksSpawnTicks);
            Assert.Equal(35, sim.AliveCount(0));
            Assert.Equal(sim.Gold(1) - 35 * config.SoldierCost - config.FarmCost, sim.Gold(0));
        }

        [Fact]
        public void ARiderNeedsFoodForTwo()
        {
            SimConfig config = TestData.Config();
            config.HqFood = 21;
            Simulation sim = new Simulation(config, TwoTowns(gold: 20000));
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Stables));
            TestData.Run(sim, config.StablesBuildTicks + 2);
            int stables = First(sim, 0, BuildingKind.Stables), barracks = First(sim, 0, BuildingKind.Barracks);
            Assert.True(sim.Buildings[stables].Working);

            // Twenty-one to eat: ten riders, and one mouth over that no rider can have.
            sim.Enqueue(Command.ToBarracks(0, 0, 1, CommandType.TrainRiders, stables, 500));
            sim.Tick();
            Assert.Equal(10, sim.Buildings[stables].QueuedRiders + sim.AliveCount(0));
            Assert.Equal(1, sim.FoodFree(0));

            // A foot soldier can.
            sim.Enqueue(Command.ToBarracks(0, 0, 2, CommandType.Train, barracks, 500));
            TestData.Run(sim, 30 * config.BarracksSpawnTicks);
            Assert.Equal(11, sim.AliveCount(0));
            Assert.Equal(21, sim.FoodUsed(0));
            Assert.Equal(0, sim.FoodFree(0));
        }

        [Fact]
        public void SoldiersPaidForAtOneDoorHaveFirstCallOnTheFood()
        {
            // A queue at the barracks and "keep training" at a second barracks: the second
            // must not take the food the first has been paid for.
            SimConfig config = TestData.Config();
            config.HqFood = 30;
            Simulation sim = new Simulation(config, TwoTowns(gold: 20000));
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Barracks));
            TestData.Run(sim, config.BarracksBuildTicks + 2);
            int first = First(sim, 0, BuildingKind.Barracks), second = -1;
            for (int id = 0; id < sim.Buildings.Length; id++)
            {
                if (id != first && sim.Buildings[id].Team == 0 && sim.Buildings[id].Kind == BuildingKind.Barracks) second = id;
            }
            Assert.True(second >= 0 && sim.Buildings[second].Working);

            int before = sim.Gold(0) - sim.Gold(1);
            sim.Enqueue(Command.ToBarracks(0, 0, 1, CommandType.Train, first, 30));
            sim.Enqueue(Command.ToBarracks(0, 0, 2, CommandType.AutoTrain, second, 1));
            TestData.Run(sim, 60 * config.BarracksSpawnTicks);
            Assert.Equal(30, sim.AliveCount(0));
            Assert.Equal(before - 30 * config.SoldierCost, sim.Gold(0) - sim.Gold(1));     // thirty paid for, not one more
        }

        [Fact]
        public void AnArmyBiggerThanCanBeFedIsKept_ButNotAddedTo()
        {
            // More soldiers than food: what a side has when a farm of its is pulled down.
            SimConfig config = TestData.Config();
            config.HqFood = 10;
            ScenarioDef s = TwoTowns();
            s.Regiments = new[] { Regiment(0, "human", 200, 256, 50) };
            Simulation sim = new Simulation(config, s);
            int barracks = First(sim, 0, BuildingKind.Barracks);
            Assert.Equal(50, sim.FoodUsed(0));
            Assert.Equal(0, sim.FoodFree(0));

            sim.Enqueue(Command.ToBarracks(1, 0, 0, CommandType.Train, barracks, 25));
            sim.Enqueue(Command.ToBarracks(1, 0, 1, CommandType.AutoTrain, barracks, 1));
            TestData.Run(sim, 400);
            Assert.Equal(50, sim.AliveCount(0));                                // nobody starved, nobody joined
            Assert.Equal(sim.Gold(1), sim.Gold(0));                             // and nothing was paid
        }

        [Fact]
        public void AFarmThatIsPulledDownFeedsNobody_AndItsPlotCanBeBuiltOnAgain()
        {
            SimConfig config = TestData.Config();
            config.FarmHealth = 3000;
            ScenarioDef s = TwoTowns();
            Simulation probe = new Simulation(config, s);
            probe.Enqueue(Command.Build(1, 0, 0, BuildingKind.Farm));
            probe.Tick();
            Building site = probe.Buildings[First(probe, 0, BuildingKind.Farm)];

            // The same match again, with red raiders standing by: they are sent to the farm's door.
            s.Regiments = new[] { Regiment(1, "orc", 256, 256, 80) };
            Simulation sim = new Simulation(config, s);
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Farm));
            TestData.Run(sim, config.FarmBuildTicks + 2);
            int farm = First(sim, 0, BuildingKind.Farm);
            Assert.Equal(config.HqFood + config.FarmFood, sim.FoodCap(0));
            Assert.Equal(4, sim.FreePlots(0));

            Plot plot = sim.Plots[site.Plot];
            sim.Enqueue(Command.Move(0, 1, 0, 0, Fix.FromRaw(plot.DoorX), Fix.FromRaw(plot.DoorY), attack: true));
            for (int t = 0; t < 3000 && sim.Buildings[farm].Alive; t++) sim.Tick();
            Assert.False(sim.Buildings[farm].Alive, "the raiders never pulled the farm down");
            Assert.Equal(config.HqFood, sim.FoodCap(0));
            Assert.False(sim.IsDefeated(0));                                    // a farm is not a headquarters
            // Ruins can be built over. (The raiders may have had the barracks down on their way.)
            int ruins = 0;
            foreach (Building b in sim.Buildings.ToArray()) if (b.Team == 0 && b.Plot >= 0 && !b.Alive) ruins++;
            Assert.Equal(4 + ruins, sim.FreePlots(0));

            int free = sim.FreePlots(0);
            sim.Enqueue(Command.Build(0, 0, 1, BuildingKind.Farm));
            sim.Tick();
            Assert.Equal(free - 1, sim.FreePlots(0));
            TestData.Run(sim, config.FarmBuildTicks + 2);
            // The new one stands or it does not, as the raiders please; what it feeds follows.
            int standing = 0;
            foreach (Building b in sim.Buildings.ToArray()) if (b.Team == 0 && b.Kind == BuildingKind.Farm && b.Working) standing++;
            Assert.Equal(config.HqFood + standing * config.FarmFood, sim.FoodCap(0));
        }

        [Fact]
        public void AFarmTakesNoTrainingOrders()
        {
            Simulation sim = new Simulation(TestData.Config(), TwoTowns());
            sim.Enqueue(Command.Build(1, 0, 0, BuildingKind.Farm));
            TestData.Run(sim, sim.Config.FarmBuildTicks + 2);
            int farm = First(sim, 0, BuildingKind.Farm);
            int before = sim.Gold(0) - sim.Gold(1);

            sim.Enqueue(Command.ToBarracks(0, 0, 1, CommandType.Train, farm, 10));
            sim.Enqueue(Command.ToBarracks(0, 0, 2, CommandType.TrainArchers, farm, 10));
            sim.Enqueue(Command.ToBarracks(0, 0, 3, CommandType.TrainRiders, farm, 10));
            sim.Enqueue(Command.ToBarracks(0, 0, 4, CommandType.AutoTrain, farm, 1));
            TestData.Run(sim, 200);
            Assert.Equal(0, sim.AliveCount(0));
            Assert.Equal(before, sim.Gold(0) - sim.Gold(1));
            Assert.False(sim.Buildings[farm].AutoTrain);
        }

        [Fact]
        public void ADefeatedSideFeedsNobody()
        {
            SimConfig config = TestData.Config();
            config.HqHealth = 4000;
            ScenarioDef s = TwoTowns();
            s.Regiments = new[] { Regiment(0, "human", 300, 256, 200) };
            Simulation sim = new Simulation(config, s);
            TeamState red = sim.TeamInfo(1);
            sim.Enqueue(Command.Move(1, 0, 0, 0, Fix.FromRaw(red.ApproachX), Fix.FromRaw(red.ApproachY), attack: true));
            for (int t = 0; t < 4000 && sim.Winner < 0; t++) sim.Tick();
            Assert.Equal(0, sim.Winner);
            Assert.Equal(0, sim.FoodCap(1));
            Assert.Equal(config.HqFood, sim.FoodCap(0));
        }

        // ---- the computer player --------------------------------------------------------------------

        [Theory]
        [InlineData(AiLevel.Easy)]
        [InlineData(AiLevel.Medium)]
        [InlineData(AiLevel.Hard)]
        public void TheComputerBuildsAFarmWhenItsArmyHasGrownToWhatItCanFeed(AiLevel level)
        {
            // Blue is played by the computer; red has its soldiers and nobody to order
            // them. Blue starts with 300 soldiers and food for 400, so before it can
            // outnumber red by enough to march it has to put up a farm. It builds one
            // when it needs it and not before, and it keeps plots back for the buildings
            // it has not put up yet.
            Simulation sim = new Simulation(TestData.Config(), AiKit.Mirror());
            SimpleAi blue = new SimpleAi(0, level);
            int firstFarm = -1, most = 0;
            for (int t = 0; t < 8000 && sim.Winner < 0; t++)
            {
                blue.Think(sim);
                sim.Tick();
                int farms = AiKit.Count(sim, 0, BuildingKind.Farm);
                if (farms > 0 && firstFarm < 0)
                {
                    firstFarm = sim.CurrentTick;
                    // Not before it was needed: its army was close to what a headquarters feeds.
                    Assert.True(sim.FoodFree(0) < 100, level + " built a farm with food for " + sim.FoodFree(0) + " more soldiers");
                }
                if (farms > most) most = farms;
            }
            _output.WriteLine(level + ": first farm at tick " + firstFarm + ", " + most + " at most, eating " + sim.FoodUsed(0) + " of " + sim.FoodCap(0)
                + " at tick " + sim.CurrentTick + ", " + sim.FreePlots(0) + " plots free");
            Assert.True(firstFarm > 0, level + " never built a farm");
            Assert.True(most <= 2, level + " built " + most + " farms: no room left for a range, a stables and a second barracks");
        }
    }
}
