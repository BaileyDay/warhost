namespace Warhost.Sim
{
    /// <summary>
    /// A simple computer opponent. It keeps its barracks training, builds more when it
    /// can afford to, sends regiments to take the nearest mines it does not hold, and
    /// once enough soldiers have gathered marches them on the nearest enemy headquarters.
    ///
    /// It is not part of the simulation. It plays the way a person does: it looks at
    /// the state and queues commands, which are recorded like anyone else's. So a replay
    /// needs no AI at all, and in a networked game only one machine would run it.
    /// It follows the sim's rules all the same (whole numbers only, no randomness), so
    /// that the same position always produces the same orders.
    /// </summary>
    public sealed class SimpleAi
    {
        private const int ThinkEvery = 40;              // ticks: twice a second
        private const int MineParties = 2;              // mines it goes after at once
        private const int MinPartySize = 40;
        private const int MaxBarracks = 4;

        public readonly byte Team;
        /// <summary>Soldiers it gathers before marching on an enemy. Very large makes it passive.</summary>
        public int AttackSize = 400;

        // Starts high so its sequence numbers never collide with a person ordering the same side.
        private int _sequence = 1000000;

        public SimpleAi(byte team)
        {
            Team = team;
        }

        /// <summary>Call before every tick. It only acts every so often.</summary>
        public void Think(Simulation sim)
        {
            if (sim.CurrentTick % ThinkEvery != (Team * 7) % ThinkEvery) return;       // sides think on different ticks
            TeamState me = sim.TeamInfo(Team);
            if (!me.HasTown || me.Defeated) return;
            int tick = sim.CurrentTick + 1;

            RunTheTown(sim, tick);
            CommandTheArmy(sim, me, tick);
        }

        private void RunTheTown(Simulation sim, int tick)
        {
            int barracks = 0;
            bool building = false;
            var buildings = sim.Buildings;
            for (int id = 0; id < buildings.Length; id++)
            {
                Building b = buildings[id];
                if (b.Team != Team || b.Kind != BuildingKind.Barracks || !b.Alive) continue;
                barracks++;
                if (b.BuildTicksLeft > 0) building = true;
                else if (!b.AutoTrain) sim.Enqueue(Command.ToBarracks(tick, Team, _sequence++, CommandType.AutoTrain, id, 1));
            }

            // Another barracks once there is gold to spare, one at a time.
            if (!building && barracks < MaxBarracks && sim.FreePlots(Team) > 0
                && sim.Gold(Team) >= sim.Config.BarracksCost + 100)
            {
                sim.Enqueue(Command.Build(tick, Team, _sequence++, BuildingKind.Barracks));
            }
        }

        private void CommandTheArmy(Simulation sim, TeamState me, int tick)
        {
            var regiments = sim.Regiments;
            var points = sim.CapturePoints;

            // The nearest mines not yet ours.
            System.Span<int> wanted = stackalloc int[MineParties];
            int wantedCount = 0;
            for (int n = 0; n < MineParties; n++)
            {
                int best = -1;
                long bestDistance = long.MaxValue;
                for (int p = 0; p < points.Length; p++)
                {
                    if (points[p].Owner == Team) continue;
                    bool taken = false;
                    for (int k = 0; k < wantedCount; k++) taken |= wanted[k] == p;
                    if (taken) continue;
                    long d = Distance2(points[p].X, points[p].Y, me.TownX, me.TownY);
                    if (d < bestDistance) { bestDistance = d; best = p; }
                }
                if (best < 0) break;
                wanted[wantedCount++] = best;
            }

            // The enemy to march on: the nearest side still standing.
            int enemy = -1;
            long enemyDistance = long.MaxValue;
            for (int t = 0; t < sim.TeamCount; t++)
            {
                if (t == Team) continue;
                TeamState other = sim.TeamInfo(t);
                if (!other.HasTown || other.Defeated) continue;
                long d = Distance2(other.TownX, other.TownY, me.TownX, me.TownY);
                if (d < enemyDistance) { enemyDistance = d; enemy = t; }
            }
            TeamState target = enemy >= 0 ? sim.TeamInfo(enemy) : default;

            // Send a regiment to each wanted mine that nobody is already heading for.
            System.Span<bool> busy = stackalloc bool[regiments.Length];
            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive || reg.Team != Team) continue;
                if (enemy >= 0 && reg.TargetX == target.ApproachX && reg.TargetY == target.ApproachY) busy[r] = true;
            }
            for (int k = 0; k < wantedCount; k++)
            {
                CapturePoint point = points[wanted[k]];
                bool covered = false;
                for (int r = 0; r < regiments.Length && !covered; r++)
                {
                    Regiment reg = regiments[r];
                    if (!reg.Alive || reg.Team != Team || busy[r] || reg.Count == 0) continue;
                    if (reg.TargetX == point.X && reg.TargetY == point.Y)
                    {
                        covered = true;
                        busy[r] = true;
                    }
                }
                if (covered) continue;

                int nearest = -1;
                long nearestDistance = long.MaxValue;
                for (int r = 0; r < regiments.Length; r++)
                {
                    Regiment reg = regiments[r];
                    if (!reg.Alive || reg.Team != Team || busy[r] || reg.Count < MinPartySize) continue;
                    long d = Distance2(reg.CentroidX, reg.CentroidY, point.X, point.Y);
                    if (d < nearestDistance) { nearestDistance = d; nearest = r; }
                }
                if (nearest < 0) continue;
                busy[nearest] = true;
                sim.Enqueue(Command.Move(tick, Team, _sequence++, nearest, Fix.FromRaw(point.X), Fix.FromRaw(point.Y), attack: true));
            }

            // Everyone else gathers. Once there are enough of them, they all go.
            if (enemy < 0) return;
            int gathered = 0;
            for (int r = 0; r < regiments.Length; r++)
            {
                if (regiments[r].Alive && regiments[r].Team == Team && !busy[r]) gathered += regiments[r].Count;
            }
            if (gathered < AttackSize) return;
            for (int r = 0; r < regiments.Length; r++)
            {
                Regiment reg = regiments[r];
                if (!reg.Alive || reg.Team != Team || busy[r] || reg.Count < 20) continue;
                sim.Enqueue(Command.Move(tick, Team, _sequence++, r, Fix.FromRaw(target.ApproachX), Fix.FromRaw(target.ApproachY), attack: true));
            }
        }

        private static long Distance2(int ax, int ay, int bx, int by)
        {
            long dx = (long)ax - bx, dy = (long)ay - by;
            return dx * dx + dy * dy;
        }
    }

    /// <summary>Runs a <see cref="SimpleAi"/> for each side a scenario marks as computer-played.</summary>
    public sealed class AiDirector
    {
        private readonly SimpleAi[] _players;

        /// <param name="humanTeam">A side to leave alone because a person is playing it, or -1.</param>
        public AiDirector(ScenarioDef scenario, int humanTeam = -1)
        {
            int count = 0;
            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                if (scenario.Towns[t].Ai && scenario.Towns[t].Team != humanTeam) count++;
            }
            _players = new SimpleAi[count];
            count = 0;
            for (int t = 0; t < scenario.Towns.Length; t++)
            {
                if (scenario.Towns[t].Ai && scenario.Towns[t].Team != humanTeam) _players[count++] = new SimpleAi(scenario.Towns[t].Team);
            }
        }

        public int Count { get { return _players.Length; } }

        public SimpleAi Player(int index)
        {
            return _players[index];
        }

        /// <summary>Call before every tick.</summary>
        public void BeforeTick(Simulation sim)
        {
            for (int p = 0; p < _players.Length; p++) _players[p].Think(sim);
        }
    }
}
