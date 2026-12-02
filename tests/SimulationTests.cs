using System;
using System.Collections.Generic;
using System.Diagnostics;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    public class SimulationTests
    {
        private readonly ITestOutputHelper _output;

        public SimulationTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static Fix F(int v) { return Fix.FromInt(v); }

        private static long Dist2(Simulation sim, int a, int b)
        {
            long dx = (long)sim.PosX[a] - sim.PosX[b], dy = (long)sim.PosY[a] - sim.PosY[b];
            return dx * dx + dy * dy;
        }

        /// <summary>Largest distance, in raw Fix, between any living soldier of a regiment and its slot.</summary>
        private static int WorstSlotError(Simulation sim, int regiment)
        {
            long worst = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!sim.Alive[i] || sim.RegimentOf[i] != regiment) continue;
                sim.GetSlot(i, out int sx, out int sy);
                long dx = (long)sim.PosX[i] - sx, dy = (long)sim.PosY[i] - sy;
                long d2 = dx * dx + dy * dy;
                if (d2 > worst) worst = d2;
            }
            return (int)Fix.SqrtFloor((ulong)worst);
        }

        // ---- determinism ---------------------------------------------------------------------

        [Fact]
        public void SameInputsGiveSameHashesEveryTick()
        {
            SimConfig config = TestData.Config();
            Simulation a = new Simulation(config, TestData.Scenario("line_vs_column"));
            Simulation b = new Simulation(config, TestData.Scenario("line_vs_column"));
            Assert.Equal(a.ComputeHash(), b.ComputeHash());

            for (int t = 0; t < 600; t++)
            {
                a.Tick();
                b.Tick();
                Assert.Equal(a.ComputeHash(), b.ComputeHash());
            }
            Assert.True(a.TotalAlive < 600, "the test should cover real combat, not just marching");
        }

        [Fact]
        public void DifferentSeedGivesDifferentRun()
        {
            SimConfig config = TestData.Config();
            ScenarioDef s1 = TestData.Scenario("line_vs_column");
            ScenarioDef s2 = TestData.Scenario("line_vs_column");
            s2.Seed = s1.Seed + 1;
            Simulation a = new Simulation(config, s1);
            Simulation b = new Simulation(config, s2);
            TestData.Run(a, 400);
            TestData.Run(b, 400);
            Assert.NotEqual(a.ComputeHash(), b.ComputeHash());
        }

        [Fact]
        public void HashIsTakenEveryTenTicks()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(50, 200, 300));
            TestData.Run(sim, 9);
            Assert.Equal(0, sim.LastHashTick);
            sim.Tick();
            Assert.Equal(10, sim.LastHashTick);
            Assert.Equal(sim.ComputeHash(), sim.LastHash);
            TestData.Run(sim, 15);
            Assert.Equal(20, sim.LastHashTick);
        }

        // ---- commands ------------------------------------------------------------------------

        [Fact]
        public void MoveOrder_RegimentArrivesFormsUpAndHolds()
        {
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Slots), TestData.Duel(100, 100, 400));
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(140), F(300), attack: false));

            sim.Tick();
            Assert.Equal(RegimentMode.Move, sim.Regiments[0].Mode);
            Assert.False(sim.Regiments[0].Arrived);

            TestData.Run(sim, 1200);
            Regiment reg = sim.Regiments[0];
            Assert.True(reg.Arrived);
            Assert.Equal(RegimentMode.Hold, reg.Mode);
            Assert.Equal(F(140).Raw, reg.AnchorX);
            Assert.Equal(F(300).Raw, reg.AnchorY);
            Assert.Equal(100, sim.AliveCount(0));
            // Everyone standing on their slot, to within a twentieth of a unit.
            Assert.True(WorstSlotError(sim, 0) < Fix.OneRaw / 20, "worst slot error " + WorstSlotError(sim, 0));
        }

        [Fact]
        public void OrdersFromTheWrongPlayerAreIgnored()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(50, 200, 300));
            sim.Enqueue(Command.Move(1, 1, 0, 0, F(100), F(100), attack: false));     // red tries to move blue
            TestData.Run(sim, 5);
            Assert.True(sim.Regiments[0].Arrived);
            Assert.Equal(F(200).Raw, sim.Regiments[0].AnchorX);
        }

        [Fact]
        public void OrdersApplyOnTheirTick_InSequenceOrder()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(50, 200, 300));
            // Queued out of order on purpose. Sequence 2 must be applied last and win.
            sim.Enqueue(Command.Move(5, 0, 2, 0, F(220), F(256), attack: false));
            sim.Enqueue(Command.Move(5, 0, 1, 0, F(100), F(100), attack: false));

            TestData.Run(sim, 4);
            Assert.True(sim.Regiments[0].Arrived, "nothing should happen before tick 5");
            sim.Tick();
            Assert.False(sim.Regiments[0].Arrived);
            Assert.Equal(F(220).Raw, sim.Regiments[0].TargetX);
        }

        [Fact]
        public void LateOrdersRunOnTheNextTick()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(50, 200, 300));
            TestData.Run(sim, 10);
            sim.Enqueue(Command.Move(3, 0, 0, 0, F(220), F(256), attack: false));       // tick 3 is long gone
            sim.Tick();
            Assert.Equal(F(220).Raw, sim.Regiments[0].TargetX);
        }

        [Fact]
        public void FormationOrderReshapesTheRegiment()
        {
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Slots), TestData.Duel(200, 200, 400));
            Assert.Equal(50, sim.Regiments[0].Columns);

            sim.Enqueue(Command.SetFormation(1, 0, 0, 0, Formation.Deep));
            TestData.Run(sim, 800);
            Regiment reg = sim.Regiments[0];
            Assert.Equal(Formation.Deep, reg.Formation);
            Assert.Equal(8, reg.Columns);
            Assert.Equal(25, reg.Rows);
            Assert.True(WorstSlotError(sim, 0) < Fix.OneRaw / 4, "worst slot error " + WorstSlotError(sim, 0));
        }

        [Fact]
        public void HoldOrderStopsAMarch()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(50, 200, 400));
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(300), F(256), attack: false));
            TestData.Run(sim, 60);
            sim.Enqueue(Command.Hold(0, 0, 1, 0));
            TestData.Run(sim, 2);
            Regiment reg = sim.Regiments[0];
            Assert.True(reg.Arrived);
            Assert.Equal(RegimentMode.Hold, reg.Mode);
            Assert.True(reg.AnchorX > F(200).Raw && reg.AnchorX < F(300).Raw);
        }

        [Fact]
        public void AboutFace_TurnsOnTheSpotInsteadOfCounterMarching()
        {
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Slots), TestData.Duel(200, 200, 400));
            int[] startX = sim.PosX.ToArray(), startY = sim.PosY.ToArray();

            // Blue faces +x. Order it straight backwards.
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(150), F(256), attack: false));
            TestData.Run(sim, 3);
            Assert.True(sim.Regiments[0].Reversed);
            Assert.True(sim.Regiments[0].FaceX < 0);

            // After three ticks nobody has needed to do more than start walking.
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Team[i] != 0) continue;
                long dx = (long)sim.PosX[i] - startX[i], dy = (long)sim.PosY[i] - startY[i];
                Assert.True(dx * dx + dy * dy < (long)Fix.OneRaw * Fix.OneRaw, "soldier " + i + " ran across the formation");
            }
        }

        // ---- fluid formations ----------------------------------------------------------------

        /// <summary>Closest any two living soldiers of a regiment stand to each other, raw Fix.</summary>
        private static int ClosestPair(Simulation sim, int regiment)
        {
            long best = long.MaxValue;
            for (int a = 0; a < sim.HighWater; a++)
            {
                if (!sim.Alive[a] || sim.RegimentOf[a] != regiment) continue;
                for (int b = a + 1; b < sim.HighWater; b++)
                {
                    if (!sim.Alive[b] || sim.RegimentOf[b] != regiment) continue;
                    long d = Dist2(sim, a, b);
                    if (d < best) best = d;
                }
            }
            return (int)Fix.SqrtFloor((ulong)best);
        }

        [Fact]
        public void Fluid_ARegimentAtRestFillsItsOutlineWithoutCrowding()
        {
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Fluid), TestData.Duel(200, 200, 400));
            TestData.Run(sim, 300);
            // Everyone inside the outline (to within a hand's breadth)...
            Assert.True(WorstSlotError(sim, 0) < Fix.OneRaw / 5, "furthest outside the outline: " + WorstSlotError(sim, 0));
            // ...nobody standing in anybody...
            Assert.True(ClosestPair(sim, 0) >= 2 * sim.Config.SoldierRadius * 9 / 10, "closest pair: " + ClosestPair(sim, 0));
            // ...and nobody still shuffling about.
            long fastest = 0;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Team[i] != 0) continue;
                long v = (long)sim.VelX[i] * sim.VelX[i] + (long)sim.VelY[i] * sim.VelY[i];
                if (v > fastest) fastest = v;
            }
            Assert.True(fastest < 400L * 400L, "a soldier is still moving at " + Fix.SqrtFloor((ulong)fastest) + " raw a tick");
        }

        [Fact]
        public void Fluid_SoldiersHaveNoGridToStandOn()
        {
            // In a slot formation every soldier of a rank shares one coordinate. In a
            // fluid one they do not: count the distinct x positions in a 200-strong line.
            Simulation slots = new Simulation(TestData.Config(FormationStyle.Slots), TestData.Duel(200, 200, 400));
            Simulation fluid = new Simulation(TestData.Config(FormationStyle.Fluid), TestData.Duel(200, 200, 400));
            TestData.Run(slots, 200);
            TestData.Run(fluid, 200);
            Assert.True(DistinctX(slots) <= 8, "slots: " + DistinctX(slots));
            Assert.True(DistinctX(fluid) > 100, "fluid: " + DistinctX(fluid));
        }

        private static int DistinctX(Simulation sim)
        {
            HashSet<int> seen = new HashSet<int>();
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (sim.Alive[i] && sim.Team[i] == 0) seen.Add(sim.PosX[i] >> 10);     // to the nearest 1/64 of a metre
            }
            return seen.Count;
        }

        [Fact]
        public void Fluid_ARegimentMarchesArrivesAndSettles()
        {
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Fluid), TestData.Duel(150, 100, 400));
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(180), F(330), attack: false));
            TestData.Run(sim, 1100);
            Regiment reg = sim.Regiments[0];
            Assert.True(reg.Arrived);
            Assert.Equal(RegimentMode.Hold, reg.Mode);
            Assert.Equal(150, sim.AliveCount(0));
            Assert.True(WorstSlotError(sim, 0) < Fix.OneRaw / 4, "furthest outside the outline: " + WorstSlotError(sim, 0));
            Assert.True(ClosestPair(sim, 0) >= 2 * sim.Config.SoldierRadius * 9 / 10, "closest pair: " + ClosestPair(sim, 0));
        }

        [Fact]
        public void Fluid_ChangingFormationIsQuick()
        {
            // Wide to deep. With slots this takes up to 30 seconds, because soldiers must
            // cross each other to reach particular places. Flowing into a new outline
            // should be done in well under half that.
            Simulation sim = new Simulation(TestData.Config(FormationStyle.Fluid), TestData.Duel(200, 200, 400));
            TestData.Run(sim, 100);
            sim.Enqueue(Command.SetFormation(0, 0, 0, 0, Formation.Deep));
            int settledAt = -1;
            for (int t = 0; t < 600 && settledAt < 0; t++)
            {
                sim.Tick();
                if (t > 5 && WorstSlotError(sim, 0) < Fix.OneRaw / 4) settledAt = t;
            }
            Assert.True(settledAt >= 0, "never settled into the new outline");
            Assert.True(settledAt < 260, "took " + settledAt + " ticks");
            Assert.Equal(8, sim.Regiments[0].Columns);
        }

        // ---- movement and terrain ------------------------------------------------------------

        [Fact]
        public void SoldiersNeverLeaveTheMapOrEnterWalls()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("chokepoint"));
            int radius = sim.Config.SoldierRadius;
            for (int t = 0; t < 900; t++)
            {
                sim.Tick();
                if (t % 10 != 0) continue;
                for (int i = 0; i < sim.HighWater; i++)
                {
                    if (!sim.Alive[i]) continue;
                    int x = sim.PosX[i], y = sim.PosY[i];
                    Assert.InRange(x, radius, sim.Map.WidthRaw - radius);
                    Assert.InRange(y, radius, sim.Map.HeightRaw - radius);
                    Assert.False(sim.Map.IsBlockedCell(x >> sim.Map.CellShift, y >> sim.Map.CellShift),
                        "soldier " + i + " is inside a wall at tick " + sim.CurrentTick);
                }
            }
            Assert.True(sim.AliveCount(1) < 400, "the attackers should have got through the gap and into the fight");
        }

        [Fact]
        public void ArmyOnTheWrongSideOfAWall_FindsTheGap()
        {
            ScenarioDef s = TestData.Scenario("chokepoint");
            // One blue regiment in a wide line, well off to one side of the gap, so the
            // straight line to its target goes through the wall. No defenders.
            RegimentSpawn blue = s.Regiments[0];
            blue.Y = F(200);
            blue.Formation = Formation.Wide;
            s.Regiments = new[] { blue };
            s.Orders = new[] { s.Orders[0] };
            Simulation sim = new Simulation(TestData.Config(), s);

            TestData.Run(sim, 2400);
            Assert.True(sim.Regiments[0].Arrived);
            int wallRight = 258 << 16;
            for (int i = 0; i < sim.HighWater; i++)
            {
                Assert.True(sim.PosX[i] > wallRight, "soldier " + i + " is still behind the wall");
            }
            Assert.True(WorstSlotError(sim, 0) < Fix.OneRaw / 4, "worst slot error " + WorstSlotError(sim, 0));
            Assert.True(sim.FlowFieldBuilds >= 1);
        }

        [Fact]
        public void BodiesDoNotStack()
        {
            // March a regiment, then check that nobody is standing inside anybody else.
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(200, 200, 420));
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(230), F(290), attack: false));
            sim.Enqueue(Command.SetFormation(1, 0, 1, 0, Formation.Deep));
            int touching = 2 * sim.Config.SoldierRadius;
            // Soldiers shoulder past each other while re-forming, so brief overlap is
            // expected. Standing more than half inside someone is not.
            long tooClose = (long)(touching / 2) * (touching / 2);

            for (int t = 0; t < 600; t++)
            {
                sim.Tick();
                if (t % 20 != 0) continue;
                for (int a = 0; a < 200; a++)
                {
                    for (int b = a + 1; b < 200; b++)
                    {
                        Assert.True(Dist2(sim, a, b) >= tooClose, "soldiers " + a + " and " + b + " overlap at tick " + sim.CurrentTick);
                    }
                }
            }
        }

        // ---- combat --------------------------------------------------------------------------

        [Fact]
        public void NoContactNoDamage()
        {
            // Two regiments holding 100 units apart never touch, so nobody may be hurt.
            Simulation sim = new Simulation(TestData.Config(), TestData.Duel(100, 200, 300));
            TestData.Run(sim, 400);
            Assert.Equal(100, sim.AliveCount(0));
            Assert.Equal(100, sim.AliveCount(1));
            for (int i = 0; i < sim.HighWater; i++) Assert.Equal(sim.Config.Units[0].MaxHp, sim.Hp[i]);
        }

        [Fact]
        public void DamageOnlyEverComesFromATouchingEnemy()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("head_on"));
            long contact = sim.Config.ContactRange;
            int[] hpBefore = new int[sim.Capacity];
            int[] x = new int[sim.Capacity], y = new int[sim.Capacity];
            bool[] aliveBefore = new bool[sim.Capacity];
            int hitsSeen = 0;

            for (int t = 0; t < 500; t++)
            {
                sim.Hp.CopyTo(hpBefore);
                sim.PosX.CopyTo(x);
                sim.PosY.CopyTo(y);
                sim.Alive.CopyTo(aliveBefore);
                int n = sim.HighWater;
                sim.Tick();

                for (int i = 0; i < n; i++)
                {
                    if (!aliveBefore[i]) continue;
                    bool hurt = !sim.Alive[i] || sim.Hp[i] < hpBefore[i];
                    if (!hurt) continue;
                    hitsSeen++;

                    // Somebody on the other team must have been within contact range when the tick began.
                    bool touched = false;
                    for (int j = 0; j < n && !touched; j++)
                    {
                        if (!aliveBefore[j] || sim.Team[j] == sim.Team[i]) continue;
                        long dx = (long)x[j] - x[i], dy = (long)y[j] - y[i];
                        if (dx * dx + dy * dy <= contact * contact) touched = true;
                    }
                    Assert.True(touched, "soldier " + i + " was hurt at tick " + sim.CurrentTick + " with no enemy touching it");
                }
            }
            Assert.True(hitsSeen > 100, "expected a real fight, saw " + hitsSeen + " hits");
        }

        [Fact]
        public void AttackMove_FightsToTheFinish()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("line_vs_column"));
            TestData.Run(sim, 3000);
            Assert.True(sim.AliveCount(0) == 0 || sim.AliveCount(1) == 0,
                "blue " + sim.AliveCount(0) + ", red " + sim.AliveCount(1));
        }

        [Fact]
        public void MirroredArmies_NeitherSideHasABuiltInEdge()
        {
            // The same head-on fight with the teams swapped must give the same result with
            // the colours swapped. If it does not, something favours a team number or a
            // side of the map.
            SimConfig config = TestData.Config();
            ScenarioDef normal = TestData.Scenario("head_on");
            ScenarioDef swapped = TestData.Scenario("head_on");
            for (int i = 0; i < swapped.Regiments.Length; i++) swapped.Regiments[i].Team = (byte)(1 - swapped.Regiments[i].Team);

            Simulation a = new Simulation(config, normal);
            Simulation b = new Simulation(config, swapped);
            TestData.Run(a, 1500);
            TestData.Run(b, 1500);
            Assert.Equal(a.AliveCount(0), b.AliveCount(1));
            Assert.Equal(a.AliveCount(1), b.AliveCount(0));
        }

        [Fact]
        public void DeadSoldiersAreReportedAndTheirSlotsReused()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("head_on"));
            int deaths = 0;
            for (int t = 0; t < 600; t++)
            {
                sim.Tick();
                deaths += sim.DeathCount;
            }
            Assert.True(deaths > 0);
            Assert.Equal(600 - deaths, sim.TotalAlive);
        }

        [Fact]
        public void EveryLandedBlowIsReported_AndReportingChangesNothing()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("head_on"));
            long contact = sim.Config.ContactRange;
            int damagePerBlow = sim.Config.Units[0].DamageAgainst(sim.Config.Units[0].Defense);
            int blows = 0;
            int[] hpBefore = new int[sim.Capacity], x = new int[sim.Capacity], y = new int[sim.Capacity];
            bool[] aliveBefore = new bool[sim.Capacity];
            Dictionary<(int, int), int> blowsAt = new Dictionary<(int, int), int>();

            for (int t = 0; t < 600; t++)
            {
                sim.Hp.CopyTo(hpBefore);
                sim.PosX.CopyTo(x);
                sim.PosY.CopyTo(y);
                sim.Alive.CopyTo(aliveBefore);
                int n = sim.HighWater;
                sim.Tick();
                blows += sim.HitCount;

                // Count the reported blows by where the victim stood when the tick began.
                blowsAt.Clear();
                for (int h = 0; h < sim.HitCount; h++)
                {
                    long fx = sim.HitFromX[h], fy = sim.HitFromY[h];
                    Assert.True(fx * fx + fy * fy <= contact * contact, "a blow was reported from beyond contact range");
                    (int, int) at = (sim.HitX[h], sim.HitY[h]);
                    blowsAt[at] = blowsAt.TryGetValue(at, out int c) ? c + 1 : 1;
                }

                // Every soldier's lost health is accounted for by the blows reported on it.
                int matched = 0;
                for (int i = 0; i < n; i++)
                {
                    if (!aliveBefore[i]) continue;
                    blowsAt.TryGetValue((x[i], y[i]), out int received);
                    matched += received;
                    if (sim.Alive[i])
                    {
                        Assert.Equal(received * damagePerBlow, hpBefore[i] - sim.Hp[i]);
                    }
                    else
                    {
                        Assert.True(received * damagePerBlow >= hpBefore[i], "soldier " + i + " died without enough reported blows");
                    }
                }
                Assert.Equal(sim.HitCount, matched);        // no blow reported on empty ground
            }
            Assert.True(blows > 100, "expected a real fight, saw " + blows + " blows");

            // Reading the reports has no effect: the state matches a run nobody looked at.
            Simulation untouched = new Simulation(TestData.Config(), TestData.Scenario("head_on"));
            TestData.Run(untouched, 600);
            Assert.Equal(untouched.ComputeHash(), sim.ComputeHash());
        }

        // ---- stats ---------------------------------------------------------------------------

        /// <summary>One soldier of each of two unit types, standing touching, holding.</summary>
        private static Simulation Pair(UnitStats blue, UnitStats red)
        {
            SimConfig config = TestData.Config();
            blue.Name = "blue";
            red.Name = "red";
            config.Units = new[] { blue, red };
            ScenarioDef s = new ScenarioDef();
            s.Name = "pair";
            s.Regiments = new[]
            {
                new RegimentSpawn { Team = 0, Unit = "blue", X = Fix.FromRatio(2000, 10), Y = F(256), FaceX = Fix.One, Count = 1, Mode = RegimentMode.Hold },
                new RegimentSpawn { Team = 1, Unit = "red", X = Fix.FromRatio(2008, 10), Y = F(256), FaceX = -Fix.One, Count = 1, Mode = RegimentMode.Hold },
            };
            return new Simulation(config, s);
        }

        private static UnitStats Stats(int health, int attack, int defense, int cooldownTicks)
        {
            return new UnitStats { MaxHp = health, Attack = attack, Defense = defense, CooldownTicks = cooldownTicks, SpeedPerTick = Fix.FromRatio(1, 10).Raw };
        }

        [Fact]
        public void ABlowDoesAttackMinusDefense()
        {
            // Blue hits for 30 into 5 armour: 25 a blow. Red hits for 12 into 8 armour: 4 a blow.
            Simulation sim = Pair(Stats(1000, 30, 8, 10), Stats(1000, 12, 5, 10));
            int[] before = sim.Hp.ToArray();
            for (int t = 0; t < 100; t++)
            {
                sim.Tick();
                int blueLost = before[0] - sim.Hp[0], redLost = before[1] - sim.Hp[1];
                Assert.True(blueLost == 0 || blueLost == 4, "blue lost " + blueLost);
                Assert.True(redLost == 0 || redLost == 25, "red lost " + redLost);
                before = sim.Hp.ToArray();
            }
            Assert.True(sim.Hp[0] < 1000 && sim.Hp[1] < 1000, "both should have been hit");
        }

        [Fact]
        public void ArmourNeverStopsABlowCompletely()
        {
            // Red's attack is far below blue's defense. Each blow still does 1.
            Simulation sim = Pair(Stats(50, 10, 99, 10), Stats(50, 3, 0, 10));
            TestData.Run(sim, 60);
            Assert.InRange(sim.Hp[0], 40, 49);
            Assert.Equal(UnitStats.MinimumDamage, new UnitStats { Attack = 3 }.DamageAgainst(99));
            Assert.Equal(1, new UnitStats { Attack = 0 }.DamageAgainst(0));
        }

        [Fact]
        public void AttackSpeedIsTicksBetweenSwings()
        {
            // Same damage per blow. Blue swings every 5 ticks, red every 20: blue lands four times as many.
            Simulation sim = Pair(Stats(100000, 10, 0, 5), Stats(100000, 10, 0, 20));
            TestData.Run(sim, 400);
            int blueBlows = (100000 - sim.Hp[1]) / 10, redBlows = (100000 - sim.Hp[0]) / 10;
            Assert.InRange(blueBlows, 78, 82);
            Assert.InRange(redBlows, 19, 21);
        }

        [Fact]
        public void ArmourFavoursHeavyHitsOverFastOnes()
        {
            // Two attackers with the same damage per second on bare flesh: 10 every 5 ticks
            // and 40 every 20. Against 8 points of armour the fast one does 2 per blow, the
            // slow one 32: the heavy hitter is now four times as effective.
            UnitStats armoured = Stats(100000, 0, 8, 1000);
            Simulation fast = Pair(Stats(100000, 10, 0, 5), armoured);
            Simulation heavy = Pair(Stats(100000, 40, 0, 20), armoured);
            TestData.Run(fast, 400);
            TestData.Run(heavy, 400);
            int fastDamage = 100000 - fast.Hp[1], heavyDamage = 100000 - heavy.Hp[1];
            Assert.InRange(fastDamage, 2 * 78, 2 * 82);
            Assert.InRange(heavyDamage, 32 * 19, 32 * 21);
        }

        [Fact]
        public void FasterUnitsCoverMoreGround()
        {
            SimConfig config = TestData.Config();
            UnitStats slow = config.Units[0], quick = config.Units[0];
            slow.Name = "slow";
            quick.Name = "quick";
            quick.SpeedPerTick = slow.SpeedPerTick * 2;
            config.Units = new[] { slow, quick };
            ScenarioDef s = TestData.Duel(20, 100, 400);
            s.Regiments[0].Unit = "slow";
            s.Regiments[1].Unit = "quick";
            s.Regiments[1].X = F(100);
            s.Regiments[1].Y = F(300);
            s.Regiments[1].FaceX = Fix.One;
            Simulation sim = new Simulation(config, s);
            sim.Enqueue(Command.Move(1, 0, 0, 0, F(300), F(256), attack: false));
            sim.Enqueue(Command.Move(1, 1, 0, 1, F(300), F(300), attack: false));
            TestData.Run(sim, 200);
            int slowTravel = sim.Regiments[0].AnchorX - F(100).Raw, quickTravel = sim.Regiments[1].AnchorX - F(100).Raw;
            Assert.InRange(quickTravel, slowTravel * 19 / 10, slowTravel * 21 / 10);
        }

        // ---- performance ---------------------------------------------------------------------

        [Fact]
        public void TwoThousandSoldiers_TickStaysUnderBudget()
        {
            // M1 target: under 5 ms per tick with 2,000 soldiers. This runs the sandbox with
            // every regiment attack-moving into the middle, so most ticks are full melee.
            SimConfig config = TestData.Config();
            ScenarioDef s = TestData.Scenario("sandbox");
            Simulation sim = new Simulation(config, s);
            Assert.Equal(2000, sim.TotalAlive);
            for (int r = 0; r < sim.RegimentCount; r++)
            {
                Regiment reg = sim.Regiments[r];
                sim.Enqueue(Command.Move(1, reg.Team, r, r, F(256), Fix.FromRaw(reg.AnchorY), attack: true));
            }

            TestData.Run(sim, 20);          // warm up the JIT
            Stopwatch watch = new Stopwatch();
            double total = 0, worst = 0;
            int ticks = 800;
            for (int t = 0; t < ticks; t++)
            {
                watch.Restart();
                sim.Tick();
                watch.Stop();
                double ms = watch.Elapsed.TotalMilliseconds;
                total += ms;
                if (ms > worst) worst = ms;
            }

            double average = total / ticks;
            _output.WriteLine("2,000 soldiers: average " + average.ToString("F3") + " ms, worst " + worst.ToString("F3")
                + " ms per tick. Survivors: blue " + sim.AliveCount(0) + ", red " + sim.AliveCount(1));
            Assert.True(sim.TotalAlive < 2000, "the armies should have met");
            Assert.True(average < 5.0, "average tick " + average.ToString("F3") + " ms is over the 5 ms budget");
        }
    }
}
