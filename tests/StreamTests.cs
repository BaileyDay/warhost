using System;
using System.Collections.Generic;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    /// <summary>
    /// A crowd on the move streams: every soldier makes its own way to its own place round
    /// the spot the crowd was sent to (Simulation.CrowdHome). These pin what that was
    /// built for, after a player found that groups "path as a group instead of
    /// individuals" and that pathing was "awful around buildings".
    /// </summary>
    public class StreamTests
    {
        private readonly ITestOutputHelper _output;

        public StreamTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static double M(int raw) { return raw / 65536.0; }

        /// <summary>A generated map with only side 0's two starting crowds on it, wherever <paramref name="place"/> puts them.</summary>
        private static Simulation Town(MapStyle style, ulong seed, out TeamState mine, out TeamState theirs, bool atTheirs = false)
        {
            SimConfig config = TestData.Config();
            MapGenOptions options = new MapGenOptions { Players = 3, Seed = seed, Style = style };
            ScenarioDef s = MapGenerator.Generate(options, config);
            TeamState enemy = new Simulation(config, s).TeamInfo(1);
            List<RegimentSpawn> keep = new List<RegimentSpawn>();
            foreach (RegimentSpawn r in s.Regiments)
            {
                if (r.Team != 0) continue;
                RegimentSpawn spawn = r;
                if (atTheirs)
                {
                    // In front of the enemy's town, one either side of its front door.
                    double length = Math.Sqrt((double)enemy.FaceX * enemy.FaceX + (double)enemy.FaceY * enemy.FaceY);
                    double fx = enemy.FaceX / length, fy = enemy.FaceY / length, side = keep.Count == 0 ? -14 : 14;
                    spawn.X = Fix.FromRaw((int)((M(enemy.TownX) + fx * 62 - fy * side) * 65536));
                    spawn.Y = Fix.FromRaw((int)((M(enemy.TownY) + fy * 62 + fx * side) * 65536));
                }
                keep.Add(spawn);
            }
            s.Regiments = keep.ToArray();
            Simulation sim = new Simulation(config, s);
            mine = sim.TeamInfo(0);
            theirs = sim.TeamInfo(1);
            return sim;
        }

        private static int[] Everyone(Simulation sim)
        {
            List<int> list = new List<int>();
            for (int i = 0; i < sim.HighWater; i++) if (sim.Alive[i] && sim.Team[i] == 0) list.Add(i);
            return list.ToArray();
        }

        /// <summary>A place <paramref name="ahead"/> metres out of a town's front (negative: behind it).</summary>
        private static void Beside(TeamState town, double ahead, out Fix x, out Fix y)
        {
            double length = Math.Sqrt((double)town.FaceX * town.FaceX + (double)town.FaceY * town.FaceY);
            x = Fix.FromRaw((int)((M(town.TownX) + town.FaceX / length * ahead) * 65536));
            y = Fix.FromRaw((int)((M(town.TownY) + town.FaceY / length * ahead) * 65536));
        }

        private static int Within(Simulation sim, int[] soldiers, Fix x, Fix y, double metres)
        {
            int n = 0;
            foreach (int i in soldiers)
            {
                double dx = M(sim.PosX[i]) - M(x.Raw), dy = M(sim.PosY[i]) - M(y.Raw);
                if (dx * dx + dy * dy <= metres * metres) n++;
            }
            return n;
        }

        /// <summary>The radius of the circle a crowd of this many stands in, in metres.</summary>
        private static double CrowdRadius(int count)
        {
            return Math.Sqrt(count * 113.0 / 355.0) * M(TestData.Config().SlotSpacing);
        }

        [Fact]
        public void OverOpenGround_ACrowdGetsThereAtASoldiersOwnPace()
        {
            // 300 soldiers in two crowds, picked together and sent 130 m straight out of
            // their town's front. A soldier marches at its speed times marchBoost; led by
            // an anchor at marchSpeedFactor they used to take a fifth longer than that.
            Simulation sim = Town(MapStyle.Open, 5, out TeamState mine, out _);
            int[] all = Everyone(sim);
            Beside(mine, 130, out Fix x, out Fix y);
            SimConfig config = sim.Config;
            double metresATick = M(config.Units[sim.UnitType[all[0]]].SpeedPerTick) * M(config.MarchBoost);
            double furthest = 0;
            foreach (int i in all) furthest = Math.Max(furthest, Math.Sqrt(Math.Pow(M(sim.PosX[i]) - M(x.Raw), 2) + Math.Pow(M(sim.PosY[i]) - M(y.Raw), 2)));
            int walk = (int)(furthest / metresATick);

            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));
            TestData.Run(sim, walk * 110 / 100);
            int there = Within(sim, all, x, y, CrowdRadius(all.Length) + 4);
            _output.WriteLine(there + " of " + all.Length + " there after " + sim.CurrentTick + " ticks (a straight walk for the furthest is " + walk + ")");
            Assert.True(there >= all.Length * 95 / 100, "only " + there + " of " + all.Length + " had arrived");
        }

        [Fact]
        public void SentBehindTheirOwnTown_SoldiersGoRoundTheHeadquartersOnBothSides()
        {
            // The crowds stand in front of the town and are sent to a spot behind it. Led
            // by one anchor on one route, everybody squeezed past the same side of the
            // headquarters. Finding their own way, those nearer the other side take it.
            Simulation sim = Town(MapStyle.Open, 5, out TeamState mine, out _);
            int[] all = Everyone(sim);
            Beside(mine, -70, out Fix x, out Fix y);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));

            // Which side of the headquarters each soldier is on when it comes level with it.
            bool[] counted = new bool[sim.HighWater];
            int left = 0, right = 0;
            for (int t = 0; t < 1200; t++)
            {
                sim.Tick();
                foreach (int i in all)
                {
                    if (counted[i]) continue;
                    long dx = (long)sim.PosX[i] - mine.TownX, dy = (long)sim.PosY[i] - mine.TownY;
                    if (dx * mine.FaceX + dy * mine.FaceY > 0) continue;        // still in front of it
                    counted[i] = true;
                    if (dx * mine.FaceY - dy * mine.FaceX > 0) left++; else right++;
                }
            }
            int there = Within(sim, all, x, y, CrowdRadius(all.Length) + 4);
            _output.WriteLine(left + " went round one side and " + right + " the other; " + there + " of " + all.Length + " there after a minute");
            Assert.True(left >= all.Length / 5 && right >= all.Length / 5, left + " one side, " + right + " the other");
            Assert.Equal(all.Length, there);
        }

        [Fact]
        public void WhereTheCrowdStops_ItFillsItsCircleEvenly_AndStandsStill()
        {
            // The same march. Soldiers arrive in two files from two directions; they must
            // still end as one crowd with no hole in the middle and nobody on top of anybody.
            // (A first version aimed each soldier at where it stood in the crowd, and the
            // files wrapped round the spot in a ring.)
            Simulation sim = Town(MapStyle.Open, 5, out TeamState mine, out _);
            int[] all = Everyone(sim);
            Beside(mine, -70, out Fix x, out Fix y);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));
            TestData.Run(sim, 1600);

            Regiment crowd = sim.Regiments[sim.RegimentOf[all[0]]];
            Assert.True(crowd.Arrived);
            double radius = CrowdRadius(all.Length);
            int inner = Within(sim, all, Fix.FromRaw(crowd.CentroidX), Fix.FromRaw(crowd.CentroidY), radius / 3);
            int even = all.Length / 9;
            List<double> nearest = new List<double>();
            int moving = 0;
            foreach (int i in all)
            {
                double best = double.MaxValue;
                foreach (int j in all)
                {
                    if (j == i) continue;
                    double dx = M(sim.PosX[i]) - M(sim.PosX[j]), dy = M(sim.PosY[i]) - M(sim.PosY[j]);
                    best = Math.Min(best, dx * dx + dy * dy);
                }
                nearest.Add(Math.Sqrt(best));
                if (Math.Abs(sim.VelX[i]) + Math.Abs(sim.VelY[i]) > 300) moving++;
            }
            nearest.Sort();
            _output.WriteLine("inner third of the circle holds " + inner + " (even would be " + even + "); nearest friend "
                + nearest[nearest.Count / 10].ToString("F2") + " m for the closest tenth; " + moving + " still moving");
            Assert.InRange(inner, even * 6 / 10, even * 16 / 10);
            Assert.True(nearest[nearest.Count / 10] > 0.8, "a tenth of the crowd stands within " + nearest[nearest.Count / 10].ToString("F2") + " m of a friend");
            Assert.True(moving <= all.Length / 50, moving + " soldiers are still shuffling a minute and a half on");
        }

        [Fact]
        public void ACrowdThatHasSettled_KeepsItsPlacesWhenMovedOn()
        {
            // Every soldier has a place of its own in the crowd that goes with it from
            // order to order, so a crowd already together walks as it stands: nobody has
            // to cross to the other side of it, however often it is moved.
            Simulation sim = Town(MapStyle.Open, 5, out TeamState mine, out _);
            int[] all = Everyone(sim);
            Beside(mine, 100, out Fix x, out Fix y);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));
            TestData.Run(sim, 1200);
            Regiment before = sim.Regiments[sim.RegimentOf[all[0]]];
            Assert.True(before.Arrived);
            double[] offX = new double[sim.HighWater], offY = new double[sim.HighWater];
            foreach (int i in all) { offX[i] = M(sim.PosX[i] - before.CentroidX); offY[i] = M(sim.PosY[i] - before.CentroidY); }

            Beside(mine, 150, out x, out y);
            sim.Enqueue(Command.ToSoldiers(sim.CurrentTick + 1, 0, 1, CommandType.Move, all, x, y));
            double worstOnTheWay = 0;
            for (int t = 0; t < 900; t++)
            {
                sim.Tick();
                Regiment now = sim.Regiments[sim.RegimentOf[all[0]]];
                foreach (int i in all)
                {
                    double dx = M(sim.PosX[i] - now.CentroidX) - offX[i], dy = M(sim.PosY[i] - now.CentroidY) - offY[i];
                    worstOnTheWay = Math.Max(worstOnTheWay, Math.Sqrt(dx * dx + dy * dy));
                }
            }
            Assert.True(sim.Regiments[sim.RegimentOf[all[0]]].Arrived);
            _output.WriteLine("the furthest any soldier strayed from its place in the crowd: " + worstOnTheWay.ToString("F1") + " m");
            Assert.True(worstOnTheWay < 4, "a soldier strayed " + worstOnTheWay.ToString("F1") + " m from its place in the crowd");
        }

        [Fact]
        public void RoundAnEnemysTown_ACrowdKeepsMoving()
        {
            // Within 50 m of enemy buildings nobody marches at the faster pace, and a crowd
            // used to move there as one stiff disc behind an anchor that stopped for
            // stragglers caught on corners: 138 m round the town took a minute and a half.
            // A soldier's plain walk of that is 69 seconds.
            Simulation sim = Town(MapStyle.Open, 5, out _, out TeamState theirs, atTheirs: true);
            int[] all = Everyone(sim);
            Beside(theirs, -70, out Fix x, out Fix y);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));
            double reach = CrowdRadius(all.Length) + 4;
            int halfBy = -1, allBy = -1;
            for (int t = 1; t <= 2400 && allBy < 0; t++)
            {
                sim.Tick();
                if (t % 20 != 0) continue;
                int there = Within(sim, all, x, y, reach);
                if (halfBy < 0 && there * 2 >= all.Length) halfBy = t;
                if (there == all.Length) allBy = t;
            }
            _output.WriteLine("half there by tick " + halfBy + ", all by " + allBy);
            Assert.True(halfBy > 0 && halfBy <= 1640, "half the crowd took until tick " + halfBy);
            Assert.True(allBy > 0 && allBy <= 1900, "the last of the crowd took until tick " + allBy);
        }

        [Fact]
        public void InDeepForest_NobodyIsLostInADeadEnd()
        {
            // Woods from edge to edge and a winding road: a straight line toward the
            // destination runs into a bay of the forest at every bend. Soldiers walk
            // straight only where it gets them nearer by the road's own reckoning.
            Simulation sim = Town(MapStyle.Forest, 11, out TeamState mine, out _);
            int[] all = Everyone(sim);
            Beside(mine, 230, out Fix x, out Fix y);
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, x, y));
            TestData.Run(sim, 2600);
            Regiment crowd = sim.Regiments[sim.RegimentOf[all[0]]];
            int there = Within(sim, all, Fix.FromRaw(crowd.TargetX), Fix.FromRaw(crowd.TargetY), CrowdRadius(all.Length) + 6);
            _output.WriteLine(there + " of " + all.Length + " there after " + sim.CurrentTick + " ticks");
            Assert.True(crowd.Arrived);
            Assert.Equal(all.Length, there);
        }

        [Fact]
        public void LargeCrowdOrderedJustBehindABuilding_DoesNotStopOnTheWrongSide()
        {
            // A 12m building sits between a 500-soldier crowd (CrowdRadius ~13m) and a
            // destination 4m behind the building. Without a clear-LOS check on the early
            // CrowdRadius stop, soldiers approaching the front face stopped dead on the
            // wrong side of the building.
            SimConfig config = TestData.Config();
            ScenarioDef s = new ScenarioDef
            {
                Name = "behind-building",
                TeamCount = 2,
                Seed = 7,
                MapWidth = 128,
                MapHeight = 128,
                Blocked = new[] { new CellRect(29, 29, 6, 6, TerrainKind.Plot) }, // x=58..70, y=58..70
                Regiments = new[]
                {
                    new RegimentSpawn
                    {
                        Team = 0, Unit = "human", Count = 500,
                        X = Fix.FromInt(36), Y = Fix.FromInt(64),
                        FaceX = Fix.One, FaceY = Fix.Zero,
                        Formation = Formation.Mob, Mode = RegimentMode.Hold,
                    },
                },
            };
            Simulation sim = new Simulation(config, s);
            int[] all = Everyone(sim);
            // Destination 4m behind the building (x=74, y=64).
            sim.Enqueue(Command.ToSoldiers(1, 0, 0, CommandType.Move, all, Fix.FromInt(74), Fix.FromInt(64)));
            TestData.Run(sim, 900);

            int wrongSide = 0;
            foreach (int i in all)
            {
                // Building spans x = 58..70; anyone still west of x = 58 is stuck on the wrong side.
                if (M(sim.PosX[i]) < 58.0) wrongSide++;
            }
            Regiment crowd = sim.Regiments[sim.RegimentOf[all[0]]];
            _output.WriteLine(wrongSide + " of " + all.Length + " left on wrong side; arrived=" + crowd.Arrived);
            Assert.Equal(0, wrongSide);
            Assert.True(crowd.Arrived, "crowd beside a building should arrive without stalling for StreamWaitLimit");
        }

        [Fact]
        public void FlowFieldSample_NeverSteersIntoABuildingFrontFaceOrCorner()
        {
            // A 6x6 building at cells (29..34, 29..34). Destination is directly south of it.
            MapGrid map = new MapGrid(128, 128, 2, new[] { new CellRect(29, 29, 6, 6, TerrainKind.Plot) });
            FlowFieldCache cache = new FlowFieldCache(map, 4);
            FlowField field = cache.Get(42 * map.Width + 32);

            int cellRaw = 1 << map.CellShift;
            // Sample every half-cell along the north face and around the north-west/north-east corners.
            for (int sy = 28 * 2; sy <= 30 * 2; sy++)
            {
                for (int sx = 28 * 2; sx <= 36 * 2; sx++)
                {
                    int x = sx * (cellRaw / 2) + cellRaw / 4;
                    int y = sy * (cellRaw / 2) + cellRaw / 4;
                    if (map.IsBlockedCell(x >> map.CellShift, y >> map.CellShift)) continue;
                    if (!cache.Sample(field, x, y, out int dx, out int dy)) continue;
                    int nextX = x + (int)((long)dx * (cellRaw / 2) / Fix.OneRaw);
                    int nextY = y + (int)((long)dy * (cellRaw / 2) / Fix.OneRaw);
                    Assert.False(map.IsBlockedCell(nextX >> map.CellShift, nextY >> map.CellShift),
                        $"Sample at ({x / 65536.0:F1}, {y / 65536.0:F1}) steered into a blocked cell");
                }
            }
        }
    }
}
