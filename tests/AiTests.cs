using System;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;
using static Warhost.Tests.AiKit;

namespace Warhost.Tests
{
    /// <summary>A map and a way of playing it out that the computer player's tests share.</summary>
    public static class AiKit
    {
        public static Fix F(int v) { return Fix.FromInt(v); }

        /// <summary>
        /// Two towns of the same people facing each other, each with the two regiments a
        /// generated map starts a side with, and four mines: one beside each town and two
        /// between them. The same for both, so only the players differ.
        /// </summary>
        public static ScenarioDef Mirror(string unit = "human", int soldiers = 150)
        {
            ScenarioDef s = new ScenarioDef();
            s.Name = "mirror";
            s.Seed = 11;
            s.TeamCount = 2;
            s.Towns = new[]
            {
                new TownDef { Team = 0, Unit = unit, X = F(130), Y = F(256), FaceX = 1, FaceY = 0, Gold = 300, Barracks = 1, Ai = true },
                new TownDef { Team = 1, Unit = unit, X = F(382), Y = F(256), FaceX = -1, FaceY = 0, Gold = 300, Barracks = 1, Ai = true },
            };
            s.MineX = new[] { F(130), F(382), F(256), F(256) };
            s.MineY = new[] { F(150), F(362), F(190), F(322) };
            if (soldiers > 0)
            {
                s.Regiments = new[]
                {
                    new RegimentSpawn { Team = 0, Unit = unit, X = F(175), Y = F(240), FaceX = Fix.One, Count = soldiers, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                    new RegimentSpawn { Team = 0, Unit = unit, X = F(175), Y = F(272), FaceX = Fix.One, Count = soldiers, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                    new RegimentSpawn { Team = 1, Unit = unit, X = F(337), Y = F(240), FaceX = -Fix.One, Count = soldiers, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                    new RegimentSpawn { Team = 1, Unit = unit, X = F(337), Y = F(272), FaceX = -Fix.One, Count = soldiers, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                };
            }
            return s;
        }

        /// <summary>Plays a match with a computer player of the given level on each side (null: nobody plays that side).</summary>
        public static Simulation Play(ScenarioDef scenario, SimConfig config, AiLevel? blue, AiLevel? red, int maxTicks)
        {
            Simulation sim = new Simulation(config, scenario);
            SimpleAi? a = blue.HasValue ? new SimpleAi(0, blue.Value) : null;
            SimpleAi? b = red.HasValue ? new SimpleAi(1, red.Value) : null;
            for (int t = 0; t < maxTicks && sim.Winner < 0; t++)
            {
                a?.Think(sim);
                b?.Think(sim);
                sim.Tick();
            }
            return sim;
        }

        public static int Count(Simulation sim, int team, BuildingKind kind)
        {
            int n = 0;
            foreach (Building b in sim.Buildings.ToArray()) if (b.Alive && b.Team == team && b.Kind == kind) n++;
            return n;
        }

        public static int Archers(Simulation sim, int team)
        {
            int archer = sim.Config.FindArcherFor(sim.TeamInfo(team).UnitType), n = 0;
            for (int i = 0; i < sim.HighWater; i++) if (sim.Alive[i] && sim.Team[i] == team && sim.UnitType[i] == archer) n++;
            return n;
        }

        public static int Riders(Simulation sim, int team)
        {
            int rider = sim.Config.FindRiderFor(sim.TeamInfo(team).UnitType), n = 0;
            for (int i = 0; i < sim.HighWater; i++) if (sim.Alive[i] && sim.Team[i] == team && sim.UnitType[i] == rider) n++;
            return n;
        }

        public static int Mines(Simulation sim, int team)
        {
            int n = 0;
            foreach (CapturePoint p in sim.CapturePoints.ToArray()) if (p.Owner == team) n++;
            return n;
        }
    }

    // Three classes, not one: each plays whole matches, and classes run side by side.

    /// <summary>The computer player at its three levels: what each does.</summary>
    public class AiTests
    {
        private readonly ITestOutputHelper _output;

        public AiTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Theory]
        [InlineData(AiLevel.Easy)]
        [InlineData(AiLevel.Medium)]
        [InlineData(AiLevel.Hard)]
        public void EveryLevelBeatsASideThatDoesNothing(AiLevel level)
        {
            Simulation sim = Play(Mirror(soldiers: 0), TestData.Config(), level, null, 30000);
            _output.WriteLine(level + " won at tick " + sim.CurrentTick);
            Assert.Equal(0, sim.Winner);
        }

        [Fact]
        public void AMediumComputerAnswersAnEnemyAtItsGates_AndAnEasyOneDoesNot()
        {
            foreach (AiLevel level in new[] { AiLevel.Medium, AiLevel.Easy })
            {
                // Blue has one regiment at home. A red regiment stands sixty metres from blue's town, doing nothing.
                ScenarioDef s = Mirror(soldiers: 0);
                s.Regiments = new[]
                {
                    new RegimentSpawn { Team = 0, Unit = "human", X = F(150), Y = F(300), FaceX = Fix.One, Count = 120, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                    new RegimentSpawn { Team = 1, Unit = "human", X = F(190), Y = F(256), FaceX = -Fix.One, Count = 60, Formation = Formation.Mob, Mode = RegimentMode.Hold },
                };
                Simulation sim = Play(s, TestData.Config(), level, null, 3);
                Regiment home = sim.Regiments[0], raiders = sim.Regiments[1];
                long dx = (long)home.GoalX - raiders.CentroidX, dy = (long)home.GoalY - raiders.CentroidY;
                bool sentAtThem = dx * dx + dy * dy < ((long)F(20).Raw * F(20).Raw);
                Assert.Equal(level == AiLevel.Medium, sentAtThem);
            }
        }

        [Fact]
        public void TheSamePositionAlwaysGetsTheSameOrders()
        {
            // The computer player uses no chance and no clock: the same match twice is the same match.
            ulong first = Play(Mirror("orc"), TestData.Config(), AiLevel.Hard, AiLevel.Medium, 3000).ComputeHash();
            ulong second = Play(Mirror("orc"), TestData.Config(), AiLevel.Hard, AiLevel.Medium, 3000).ComputeHash();
            Assert.Equal(first, second);
        }

        [Fact]
        public void TheDirectorGivesEveryComputerPlayerTheLevelAsked()
        {
            ScenarioDef s = Mirror();
            Assert.Equal(AiLevel.Medium, new AiDirector(s).Player(0).Level);
            AiDirector hard = new AiDirector(s, humanTeam: 0, level: AiLevel.Hard);
            Assert.Equal(1, hard.Count);
            Assert.Equal(AiLevel.Hard, hard.Player(0).Level);
            Assert.Equal(AiLevel.Hard, hard.Level);
        }
    }

    /// <summary>The computer player and the things there are to build and hold: ranges, stables, goblin camps.</summary>
    public class AiUnitTests
    {
        private readonly ITestOutputHelper _output;

        public AiUnitTests(ITestOutputHelper output)
        {
            _output = output;
        }

        // When each level builds: an easy player at once, whatever the enemy is doing; a
        // better one when it is safe to, or when its patience runs out. So in these matches
        // between two of the same level, easy has its range first. One side of the two is
        // enough: the other may have been beaten by then.
        [Theory]
        [InlineData(AiLevel.Easy, 6000)]
        [InlineData(AiLevel.Medium, 8000)]
        [InlineData(AiLevel.Hard, 5500)]
        public void EveryLevelBuildsAnArcheryRangeAndFieldsArchers(AiLevel level, int byTick)
        {
            Simulation sim = Play(Mirror(), TestData.Config(), level, level, byTick);
            int withArchers = 0;
            for (int team = 0; team < 2; team++)
            {
                _output.WriteLine(level + " side " + team + ": " + Archers(sim, team) + " archers of " + sim.AliveCount(team) + ", " + Mines(sim, team) + " mines");
                if (Count(sim, team, BuildingKind.ArcheryRange) == 0 || Archers(sim, team) == 0) continue;
                withArchers++;
                // The mix it is after: some archers, never most of the army (checked while there is an army to speak of).
                if (sim.AliveCount(team) >= 100) Assert.True(Archers(sim, team) * 2 < sim.AliveCount(team), level + " side " + team + " is mostly archers");
            }
            Assert.True(withArchers >= 1, level + ": neither side has a range and archers by tick " + byTick);
        }

        [Theory]
        [InlineData(AiLevel.Easy, 9000)]
        [InlineData(AiLevel.Medium, 12000)]
        [InlineData(AiLevel.Hard, 12000)]
        public void EveryLevelBuildsAStablesAndFieldsAFewRiders(AiLevel level, int byTick)
        {
            Simulation sim = Play(Mirror(), TestData.Config(), level, level, byTick);
            int withRiders = 0;
            for (int team = 0; team < 2; team++)
            {
                _output.WriteLine(level + " side " + team + ": " + Riders(sim, team) + " riders of " + sim.AliveCount(team));
                if (Count(sim, team, BuildingKind.Stables) == 0 || Riders(sim, team) == 0) continue;
                withRiders++;
                // A few. They cost twice what a soldier does.
                if (sim.AliveCount(team) >= 100) Assert.True(Riders(sim, team) * 4 < sim.AliveCount(team), level + " side " + team + " is a quarter riders or more");
            }
            Assert.True(withRiders >= 1, level + ": neither side has a stables and riders by tick " + byTick);
        }

        [Theory]
        [InlineData(AiLevel.Easy)]
        [InlineData(AiLevel.Medium)]
        [InlineData(AiLevel.Hard)]
        public void AGoblinCampIsTakenAndThenGarrisoned_ExceptByAnEasyPlayer(AiLevel level)
        {
            // The mirror map with a goblin camp in the very middle, and nobody playing red.
            // (Two computers used to play this, and whether one of them held the camp for
            // long turned on who won the brawl over it, not on anything this test is about:
            // it failed when soldiers were made to find their own way, with both sides'
            // parties reaching the camp in the same second and wearing each other out.)
            ScenarioDef s = Mirror();
            s.MineX = new[] { F(130), F(382), F(256), F(256), F(256) };
            s.MineY = new[] { F(150), F(362), F(190), F(322), F(256) };
            s.MineIsGoblinCamp = new[] { false, false, false, false, true };
            Simulation sim = new Simulation(TestData.Config(), s);
            SimpleAi blue = new SimpleAi(0, level);
            int held = 0, garrisoned = 0;
            for (int t = 0; t < 10000 && sim.Winner < 0; t++)
            {
                blue.Think(sim);
                sim.Tick();
                if (t % 20 != 0) continue;              // a look a second is plenty
                CapturePoint camp = sim.CapturePoints[4];
                if (camp.Owner < 0 || camp.Owner >= 2) continue;
                held += 20;
                ReadOnlySpan<Regiment> regiments = sim.Regiments;
                for (int r = 0; r < regiments.Length; r++)
                {
                    if (!regiments[r].Alive || regiments[r].Team != camp.Owner || regiments[r].Count < 10) continue;
                    if (regiments[r].GoalX != camp.X || regiments[r].GoalY != camp.Y) continue;
                    garrisoned += 20;
                    break;
                }
            }
            _output.WriteLine(level + ": camp held for " + held + " ticks, with a regiment posted on it for " + garrisoned);
            if (level == AiLevel.Easy)
            {
                Assert.Equal(0, garrisoned);        // it never goes for the camp; if it holds it, its army walked over it
            }
            else
            {
                Assert.True(held > 1000, level + " held the camp for only " + held + " ticks");
                // Medium keeps a regiment on it. Hard is asked only to take it: with its army
                // out on an attack it may have nobody at home big enough to post, and the
                // goblins, who wander now and come back, get the camp again.
                if (level == AiLevel.Medium) Assert.True(garrisoned * 2 > held, level + " left the camp it held unguarded most of the time");
            }
        }
    }

    /// <summary>When the computer marches on a town, and whose.</summary>
    public class AiMarchTests
    {
        private readonly ITestOutputHelper _output;

        public AiMarchTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private const int MinesFirstUntil = 7200;       // AiProfile.MinesFirstUntil for medium and hard

        [Theory]
        [InlineData(AiLevel.Medium)]
        [InlineData(AiLevel.Hard)]
        public void ItTakesItsShareOfTheMinesBeforeItMarchesOnATown(AiLevel level)
        {
            // A generated map for two, nobody playing side 0: nine mines, so a share is four.
            // (Before this rule, medium marched on the idle side two and a half minutes in, holding two.)
            SimConfig config = TestData.Config();
            MapGenOptions options = new MapGenOptions { Players = 2, Seed = 7 };
            Simulation sim = new Simulation(config, MapGenerator.Generate(options, config));
            SimpleAi ai = new SimpleAi(1, level);
            int share = sim.CapturePoints.Length / 2;
            Assert.Equal(4, share);

            while (ai.Target < 0 && sim.CurrentTick < 12000)
            {
                ai.Think(sim);
                if (ai.Target < 0) sim.Tick();
            }
            _output.WriteLine(level + " chose a town to march on at tick " + sim.CurrentTick + ", holding " + Mines(sim, 1) + " mines");
            Assert.Equal(0, ai.Target);
            Assert.True(Mines(sim, 1) >= share || sim.CurrentTick >= MinesFirstUntil,
                level + " marched at tick " + sim.CurrentTick + " holding " + Mines(sim, 1) + " of its " + share + " mines");
        }

        [Fact]
        public void WithNoMinesToBeHad_ItWaitsForTheClockAndThenGoes()
        {
            // Red does nothing but stand 2000 strong on every mine, more than blue can send
            // a party against (even combining regiments). Blue has gold for an army big enough
            // to march whatever red has, long before six minutes are up: only the mines rule
            // holds it, and only the clock lets it go.
            ScenarioDef s = Mirror();
            s.Towns[0].Gold = 6000;
            RegimentSpawn[] spawns = new RegimentSpawn[2 + s.MineX.Length];
            spawns[0] = s.Regiments[0];
            spawns[1] = s.Regiments[1];
            for (int m = 0; m < s.MineX.Length; m++)
            {
                spawns[2 + m] = new RegimentSpawn { Team = 1, Unit = "human", X = s.MineX[m], Y = s.MineY[m], FaceX = -Fix.One, Count = 2000, Formation = Formation.Mob, Mode = RegimentMode.Hold };
            }
            s.Regiments = spawns;

            Simulation sim = new Simulation(TestData.Config(), s);
            SimpleAi ai = new SimpleAi(0, AiLevel.Medium);
            int armyAtFiveMinutes = 0;
            while (ai.Target < 0 && sim.CurrentTick < 12000)
            {
                ai.Think(sim);
                if (sim.CurrentTick == 6000) armyAtFiveMinutes = sim.AliveCount(0);
                if (ai.Target < 0) sim.Tick();
            }
            _output.WriteLine("chose a town at tick " + sim.CurrentTick + " holding " + Mines(sim, 0) + " mines; " + armyAtFiveMinutes + " soldiers at five minutes");
            Assert.Equal(0, Mines(sim, 0));
            Assert.True(armyAtFiveMinutes >= 700, "blue had only " + armyAtFiveMinutes + " soldiers at five minutes: the army, not the mines rule, was what kept it at home");
            Assert.InRange(sim.CurrentTick, MinesFirstUntil, MinesFirstUntil + 100);
            Assert.Equal(1, ai.Target);
        }

        [Fact]
        public void NeighboursWhoAreEquallyNearAreSharedOut()
        {
            // Three towns round a ring, each 360 m from both the others give or take a metre,
            // and nobody playing side 0. Before, that metre sent both computers at side 0.
            SimConfig config = TestData.Config();
            MapGenOptions options = new MapGenOptions { Players = 3, Seed = 5 };
            Simulation sim = new Simulation(config, MapGenerator.Generate(options, config));
            SimpleAi one = new SimpleAi(1, AiLevel.Medium), two = new SimpleAi(2, AiLevel.Medium);
            int first = -1, second = -1;
            while ((first < 0 || second < 0) && sim.CurrentTick < 14000 && sim.Winner < 0)
            {
                one.Think(sim);
                two.Think(sim);
                if (first < 0) first = one.Target;
                if (second < 0) second = two.Target;
                sim.Tick();
            }
            _output.WriteLine("side 1 first marched on side " + first + ", side 2 on side " + second + ", by tick " + sim.CurrentTick);
            Assert.Equal(2, first);
            Assert.Equal(0, second);
        }
    }

    /// <summary>One level of computer player against another.</summary>
    public class AiMatchTests
    {
        private readonly ITestOutputHelper _output;

        public AiMatchTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void AHardComputerBeatsAnEasyOne_MoreOftenThanNot()
        {
            // The same people and the same ground for both, so only the playing differs.
            // Three matches, one for each people, the hard player starting on a different
            // side each time. Best of three, not three of three: who wins one match on one
            // map turns on small things, and nobody should have to keep that exact. (Hard
            // against medium is closer still; it is measured in data/README.md, not asserted.)
            string[] people = { "human", "orc", "elf" };
            int won = 0;
            for (int n = 0; n < people.Length; n++)
            {
                int hardSide = n % 2;
                Simulation sim = Play(Mirror(people[n]), TestData.Config(),
                    hardSide == 0 ? AiLevel.Hard : AiLevel.Easy, hardSide == 1 ? AiLevel.Hard : AiLevel.Easy, 40000);
                _output.WriteLine(people[n] + ", hard on side " + hardSide + ": winner " + sim.Winner + " at tick " + sim.CurrentTick);
                if (sim.Winner == hardSide) won++;
            }
            Assert.True(won >= 2, "hard won only " + won + " of 3 against easy");
        }
    }
}
