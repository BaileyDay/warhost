using System;
using System.Collections.Generic;
using Warhost.Sim;
using Xunit;

namespace Warhost.Tests
{
    /// <summary>Orders to soldiers picked by hand: they become one loose group, whatever they were in before.</summary>
    public class GroupTests
    {
        private static Fix F(int v) { return Fix.FromInt(v); }

        /// <summary>Two blue regiments of 60 side by side, and a red one far away.</summary>
        private static Simulation TwoBlue()
        {
            ScenarioDef s = TestData.Duel(60, 100, 400);
            RegimentSpawn second = s.Regiments[0];
            second.Y = F(300);
            s.Regiments = new[] { s.Regiments[0], second, s.Regiments[1] };
            return new Simulation(TestData.Config(), s);
        }

        private static int[] SoldiersOf(Simulation sim, int regiment, int take = int.MaxValue)
        {
            List<int> list = new List<int>();
            for (int i = 0; i < sim.HighWater && list.Count < take; i++)
            {
                if (sim.Alive[i] && sim.RegimentOf[i] == regiment) list.Add(i);
            }
            return list.ToArray();
        }

        private static int CountIn(Simulation sim, int regiment)
        {
            return SoldiersOf(sim, regiment).Length;
        }

        [Fact]
        public void PartOfARegiment_BecomesANewLooseGroup_AndTheRestStay()
        {
            Simulation sim = TwoBlue();
            int[] picked = SoldiersOf(sim, 0, take: 25);
            int groupsBefore = sim.RegimentCount;
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked, F(180), F(256)));
            TestData.Run(sim, 2);

            int group = sim.RegimentOf[picked[0]];
            Assert.NotEqual(0, group);
            Assert.Equal(groupsBefore + 1, sim.RegimentCount);
            foreach (int i in picked) Assert.Equal(group, sim.RegimentOf[i]);
            Assert.Equal(25, CountIn(sim, group));
            Assert.Equal(35, CountIn(sim, 0));
            Assert.Equal(Formation.Mob, sim.Regiments[group].Formation);
            Assert.Equal(RegimentMode.Move, sim.Regiments[group].Mode);

            // The new group marches off; the rest of the old regiment stays where it was.
            Regiment stay = sim.Regiments[0];
            TestData.Run(sim, 900);
            Assert.True(sim.Regiments[group].Arrived);
            Assert.Equal(F(180).Raw, sim.Regiments[group].AnchorX);
            Assert.Equal(stay.AnchorX, sim.Regiments[0].AnchorX);
            Assert.Equal(35, sim.Regiments[0].Count);
            foreach (int i in picked)
            {
                double dx = (sim.PosX[i] - F(180).Raw) / 65536.0, dy = (sim.PosY[i] - F(256).Raw) / 65536.0;
                Assert.True(Math.Sqrt(dx * dx + dy * dy) < 8, "soldier " + i + " is not with its group");
            }
        }

        [Fact]
        public void TwoWholeRegiments_AreMergedIntoOne_AndTheOtherIsStruckOff()
        {
            Simulation sim = TwoBlue();
            List<int> picked = new List<int>(SoldiersOf(sim, 0));
            picked.AddRange(SoldiersOf(sim, 1));
            int groupsBefore = sim.RegimentCount;
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked.ToArray(), F(160), F(280)));
            TestData.Run(sim, 3);

            Assert.Equal(groupsBefore, sim.RegimentCount);          // nothing new was made
            Assert.Equal(120, CountIn(sim, 0));
            Assert.Equal(0, CountIn(sim, 1));
            Assert.True(sim.Regiments[0].Alive);
            Assert.False(sim.Regiments[1].Alive);
            Assert.Equal(120, sim.Regiments[0].Count);
        }

        [Fact]
        public void AWholeRegiment_IsOrderedAsItIs()
        {
            Simulation sim = TwoBlue();
            int groupsBefore = sim.RegimentCount;
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.AttackMove, SoldiersOf(sim, 1), F(150), F(300)));
            TestData.Run(sim, 2);
            Assert.Equal(groupsBefore, sim.RegimentCount);
            Assert.Equal(60, CountIn(sim, 1));
            Assert.Equal(RegimentMode.AttackMove, sim.Regiments[1].Mode);
            Assert.Equal(Formation.Wide, sim.Regiments[1].Formation);       // it keeps what it was
        }

        [Fact]
        public void SoldiersThatAreNotYoursOrNotThere_ArePassedOver()
        {
            Simulation sim = TwoBlue();
            int[] mine = SoldiersOf(sim, 0, take: 10);
            int[] theirs = SoldiersOf(sim, 2, take: 10);
            List<int> picked = new List<int>(mine);
            picked.AddRange(theirs);
            picked.Add(-5);
            picked.Add(999999);
            picked.Add(mine[0]);                                    // twice
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked.ToArray(), F(150), F(256)));
            TestData.Run(sim, 2);

            int group = sim.RegimentOf[mine[0]];
            Assert.Equal(10, CountIn(sim, group));
            foreach (int i in theirs) Assert.Equal(2, sim.RegimentOf[i]);
            Assert.Equal(60, CountIn(sim, 2));

            // Nobody valid at all: nothing happens, and nothing is made.
            int groups = sim.RegimentCount;
            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 1, CommandType.Move, theirs, F(150), F(256)));
            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 2, CommandType.Move, Array.Empty<int>(), F(150), F(256)));
            TestData.Run(sim, 2);
            Assert.Equal(groups, sim.RegimentCount);
        }

        [Fact]
        public void HoldToPickedSoldiers_StopsJustThem()
        {
            Simulation sim = TwoBlue();
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(250), F(256), attack: false));
            TestData.Run(sim, 60);
            int[] picked = SoldiersOf(sim, 0, take: 20);
            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 1, CommandType.Hold, picked, Fix.Zero, Fix.Zero));
            TestData.Run(sim, 2);
            int group = sim.RegimentOf[picked[0]];
            Assert.NotEqual(0, group);
            Assert.Equal(RegimentMode.Hold, sim.Regiments[group].Mode);
            Assert.True(sim.Regiments[group].Arrived);
            Assert.False(sim.Regiments[0].Arrived);                 // the others march on
        }

        [Fact]
        public void AMobStandsInACrowd_NotInRanks()
        {
            Simulation sim = TwoBlue();
            int[] picked = SoldiersOf(sim, 0);
            int[] some = new int[40];
            Array.Copy(picked, some, 40);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, some, F(170), F(256)));
            TestData.Run(sim, 900);

            int group = sim.RegimentOf[some[0]];
            Regiment reg = sim.Regiments[group];
            Assert.True(reg.Arrived);
            // Forty men at a metre apiece fill a circle of about 3.6 m radius.
            HashSet<int> rows = new HashSet<int>();
            foreach (int i in some)
            {
                double dx = (sim.PosX[i] - reg.AnchorX) / 65536.0, dy = (sim.PosY[i] - reg.AnchorY) / 65536.0;
                Assert.True(Math.Sqrt(dx * dx + dy * dy) < 5.2, "soldier " + i + " stands " + Math.Sqrt(dx * dx + dy * dy).ToString("F1") + " m out");
                rows.Add((int)Math.Round(dx * 4));
            }
            Assert.True(rows.Count > 12, "they stand in only " + rows.Count + " distinct files");
        }

        [Fact]
        public void PickedSoldiersSurviveAReplay()
        {
            Simulation first = TwoBlue();
            first.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, SoldiersOf(first, 0, take: 30), F(200), F(240)));
            first.Enqueue(Command.ToSoldiers(40, 0, 1, CommandType.AttackMove, SoldiersOf(first, 1, take: 45), F(330), F(256)));
            TestData.Run(first, 1500);

            // The same orders, written out as a replay would store them and read back.
            Replay replay = new Replay { Scenario = "test", Ticks = 1500, Commands = first.CommandLog.ToArray() };
            Replay back = Replay.FromJson(replay.ToJson());
            Assert.Equal(2, back.Commands.Length);
            Assert.Equal(30, back.Commands[0].Soldiers!.Length);
            Assert.Equal(first.CommandLog[1].Soldiers, back.Commands[1].Soldiers);

            Simulation second = TwoBlue();
            back.QueueInto(second);
            TestData.Run(second, 1500);
            Assert.Equal(first.ComputeHash(), second.ComputeHash());
        }

        // ---- orders given with "do this next" ----

        private static Command Then(Simulation sim, int sequence, int[] soldiers, int x, int y, bool attack = false)
        {
            Command c = Command.ToSoldiers(sim.CurrentTick + 1, 0, sequence, attack ? CommandType.AttackMove : CommandType.Move, soldiers, F(x), F(y));
            c.Queued = true;
            return c;
        }

        [Fact]
        public void QueuedOrders_AreCarriedOutInTurn()
        {
            Simulation sim = TwoBlue();
            int[] picked = SoldiersOf(sim, 0, take: 30);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked, F(150), F(256)));
            TestData.Run(sim, 2);
            int group = sim.RegimentOf[picked[0]];
            sim.Enqueue(Then(sim, 1, picked, 150, 200));
            sim.Enqueue(Then(sim, 2, picked, 110, 200));
            TestData.Run(sim, 2);

            Assert.Equal(group, sim.RegimentOf[picked[0]]);         // still the same group
            Assert.Equal(2, sim.QueuedCount(group));
            Assert.Equal(F(150).Raw, sim.Regiments[group].GoalX);   // and still on its first order
            Assert.Equal(F(256).Raw, sim.Regiments[group].GoalY);

            // It visits each place in the order given.
            bool sawFirst = false, sawSecond = false;
            for (int t = 0; t < 3000 && !(sim.Regiments[group].Arrived && sim.QueuedCount(group) == 0); t++)
            {
                sim.Tick();
                Regiment reg = sim.Regiments[group];
                if (reg.AnchorX == F(150).Raw && reg.AnchorY == F(256).Raw) sawFirst = true;
                if (reg.AnchorX == F(150).Raw && reg.AnchorY == F(200).Raw)
                {
                    Assert.True(sawFirst, "went to the second place before the first");
                    sawSecond = true;
                }
            }
            Assert.True(sawFirst && sawSecond);
            Assert.Equal(F(110).Raw, sim.Regiments[group].AnchorX);
            Assert.Equal(F(200).Raw, sim.Regiments[group].AnchorY);
            Assert.Equal(0, sim.QueuedCount(group));
        }

        [Fact]
        public void AQueuedOrderToAnIdleGroup_StartsAtOnce()
        {
            Simulation sim = TwoBlue();
            int[] picked = SoldiersOf(sim, 1);
            sim.Enqueue(Then(sim, 0, picked, 150, 300));
            TestData.Run(sim, 2);
            Assert.Equal(0, sim.QueuedCount(1));
            Assert.False(sim.Regiments[1].Arrived);
            Assert.Equal(F(150).Raw, sim.Regiments[1].GoalX);
        }

        [Fact]
        public void APlainOrderOrAHold_DropsWhatWasQueued()
        {
            Simulation sim = TwoBlue();
            int[] picked = SoldiersOf(sim, 0);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked, F(180), F(256)));
            TestData.Run(sim, 2);
            sim.Enqueue(Then(sim, 1, picked, 180, 200));
            sim.Enqueue(Then(sim, 2, picked, 120, 200));
            TestData.Run(sim, 2);
            Assert.Equal(2, sim.QueuedCount(0));

            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 3, CommandType.Move, picked, F(130), F(256)));
            TestData.Run(sim, 2);
            Assert.Equal(0, sim.QueuedCount(0));
            Assert.Equal(F(130).Raw, sim.Regiments[0].GoalX);

            sim.Enqueue(Then(sim, 4, picked, 180, 200));
            TestData.Run(sim, 2);
            Assert.Equal(1, sim.QueuedCount(0));
            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 5, CommandType.Hold, picked, Fix.Zero, Fix.Zero));
            TestData.Run(sim, 2);
            Assert.Equal(0, sim.QueuedCount(0));
            Assert.True(sim.Regiments[0].Arrived);
        }

        [Fact]
        public void TheQueueHoldsEightOrders_AndSurvivesAReplay()
        {
            Simulation first = TwoBlue();
            int[] picked = SoldiersOf(first, 0);
            first.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, picked, F(140), F(256)));
            TestData.Run(first, 2);
            for (int k = 0; k < 12; k++) first.Enqueue(Then(first, 1 + k, picked, 140 + 4 * k, 240 - 3 * k, attack: k % 2 == 1));
            TestData.Run(first, 2);
            Assert.Equal(Simulation.MaxQueued, first.QueuedCount(0));
            first.GetQueued(0, 1, out int x, out int y, out bool attack);
            Assert.Equal(F(144).Raw, x);
            Assert.Equal(F(237).Raw, y);
            Assert.True(attack);
            TestData.Run(first, 1500);

            Replay back = Replay.FromJson(new Replay { Scenario = "test", Ticks = 1504, Commands = first.CommandLog.ToArray() }.ToJson());
            Assert.True(back.Commands[1].Queued);
            Assert.False(back.Commands[0].Queued);
            Simulation second = TwoBlue();
            back.QueueInto(second);
            TestData.Run(second, 1504);
            Assert.Equal(first.ComputeHash(), second.ComputeHash());
        }

        [Fact]
        public void GuardStance_PutsStandingUnitsIntoAttackMove_AndPursuesNearbyEnemies()
        {
            // Blue at x=200, red at x=228 (28m away — within pursueRange 40m, outside Hold's 2.5m).
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(40, 200, 228));
            int[] blue = SoldiersOf(sim, 0);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Guard, blue, Fix.Zero, Fix.Zero));
            TestData.Run(sim, 2);

            Regiment reg = sim.Regiments[sim.RegimentOf[blue[0]]];
            Assert.Equal(RegimentMode.AttackMove, reg.Mode);
            Assert.True(reg.Pursuing || reg.EngagedCount > 0 || !reg.Arrived);
            TestData.Run(sim, 400);
            Assert.True(sim.AliveCount(1) < 40, "guarding units should engage nearby enemies");
        }

        [Fact]
        public void AttackMove_DoesNotTurnAroundForEnemiesBehindIt()
        {
            // Blue at x=200, red 25m BEHIND blue at x=175. Blue attack-moves EAST to x=320.
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(40, 200, 175));
            int[] blue = SoldiersOf(sim, 0);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.AttackMove, blue, F(320), F(256)));
            TestData.Run(sim, 200);

            Regiment reg = sim.Regiments[sim.RegimentOf[blue[0]]];
            Assert.False(reg.Pursuing, "attack-moving units should not turn around for an enemy behind them");
            Assert.True(reg.CentroidX > F(210).Raw, "units should keep advancing east toward their goal");
        }

        [Fact]
        public void HoldingArchers_EngageEnemiesAtFullBowRange()
        {
            // Human archers (range 32m) on Hold at x=200; enemy foot on Hold 25m away at x=225.
            // Previously MayEngage only checked HoldEngageRange + 2m (4.5m), leaving Hold archers blind.
            ScenarioDef s = TestData.Duel(30, 200, 225);
            s.Regiments[0].Unit = "human_archer";
            s.Regiments[0].Mode = RegimentMode.Hold;
            s.Regiments[1].Mode = RegimentMode.Hold;
            Simulation sim = new Simulation(TestData.Config(), s);
            TestData.Run(sim, 800);
            Assert.True(sim.AliveCount(1) < 30, "holding archers should shoot enemies at 25m range");
        }
    }
}
