using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Warhost.Sim;

namespace Warhost.Runner
{
    /// <summary>
    /// Measures how the units and the three peoples stand against each other. Measurement
    /// only: it changes nothing, and the numbers in data/README.md ("Balance") come from it.
    ///
    ///   balance show                                    the unit table as the sim reads it
    ///   balance duel human:300 orc:300                  one fight, both ways round
    ///   balance duel human:210,human_archer:90 orc:300  armies are unit:count, comma separated
    ///   balance card                                    every standard fight (about 70), a few seconds
    ///   balance matches [--seeds 10] [--skip 0] [--level medium] [--pair human,elf] [--players 2] [--style open]
    ///                                                   whole matches between computer players (--skip 10: ten other maps)
    ///   balance trace generated:2:7932:open:human+orc   one match, a line every --every ticks
    ///   balance search --vary orc.health=130,140 --want "orc:300|human:300|12"
    ///                                                   try every combination, rank by distance from the targets
    ///
    /// Any of them: --units FILE (another units.json), --set unit.stat=value (health, attack,
    /// defense, cooldown, speed, range) or --set riderCost=N, --form mob|wide, --gap METRES.
    ///
    /// A fight is two armies on open ground, foot and riders in front and shooters behind,
    /// attack-moving at each other. Its score is the share of the winner's gold still
    /// standing at the end, averaged over both ways round: + the first army won, - the second.
    /// Fights run side by side on several threads. That is fine here: each has its own
    /// simulation, and nothing in /sim is shared between them.
    /// </summary>
    internal static class Balance
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly string[] Peoples = { "human", "orc", "elf" };
        private const int Threads = 14;

        private static string _dataDir = "";
        private static string? _unitsFile;
        private static string _onlyPair = "";
        private static readonly List<string> _sets = new List<string>();
        private static readonly List<string> _vary = new List<string>();
        private static readonly List<string> _want = new List<string>();

        public static int Run(string[] args, string defaultDataDir)
        {
            string command = args.Length > 0 ? args[0] : "";
            List<string> free = new List<string>();
            Dictionary<string, string> opt = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) { free.Add(args[i]); continue; }
                if (i + 1 >= args.Length) throw new ArgumentException(args[i] + " needs a value");
                string value = args[++i];
                switch (args[i - 1])
                {
                    case "--set": _sets.Add(value); break;
                    case "--vary": _vary.Add(value); break;
                    case "--want": _want.Add(value); break;
                    default: opt[args[i - 1].Substring(2)] = value; break;
                }
            }
            _dataDir = opt.GetValueOrDefault("data", defaultDataDir);
            _unitsFile = opt.GetValueOrDefault("units");
            _onlyPair = opt.GetValueOrDefault("pair", "");
            Formation form = opt.GetValueOrDefault("form", "mob") == "wide" ? Formation.Wide : Formation.Mob;
            int gap = int.Parse(opt.GetValueOrDefault("gap", "110"), Inv);

            switch (command)
            {
                case "show":
                    Show();
                    return 0;
                case "duel":
                    if (free.Count != 2) throw new ArgumentException("duel needs two armies, such as human:300 orc:300");
                    Console.WriteLine(Describe(free[0], free[1], RunBothWays(free[0], free[1], form, gap)));
                    return 0;
                case "card":
                    return Card(form, gap);
                case "search":
                    return Search(form, gap, int.Parse(opt.GetValueOrDefault("top", "15"), Inv));
                case "matches":
                    return Matches(int.Parse(opt.GetValueOrDefault("seeds", "10"), Inv), int.Parse(opt.GetValueOrDefault("skip", "0"), Inv), opt.GetValueOrDefault("level", "medium"),
                        int.Parse(opt.GetValueOrDefault("ticks", "30000"), Inv), opt.GetValueOrDefault("style", "open"),
                        int.Parse(opt.GetValueOrDefault("players", "2"), Inv));
                case "trace":
                    if (free.Count != 1) throw new ArgumentException("trace needs a generated map, such as generated:2:7932:open:human+orc");
                    return Trace(free[0], opt.GetValueOrDefault("level", "medium"), int.Parse(opt.GetValueOrDefault("ticks", "30000"), Inv),
                        int.Parse(opt.GetValueOrDefault("every", "1000"), Inv));
                default:
                    throw new ArgumentException("balance is followed by show, duel, card, search, matches or trace");
            }
        }

        // ---- tunables ---------------------------------------------------------------------------

        /// <summary>The shipped tunables with any --units file and --set values applied. A fresh copy every time.</summary>
        private static SimConfig Config(IEnumerable<string>? extra = null)
        {
            string simJson = File.ReadAllText(Path.Combine(_dataDir, "sim.json"));
            string unitsJson = File.ReadAllText(_unitsFile ?? Path.Combine(_dataDir, "units.json"));
            SimConfig c = JsonLoader.LoadConfig(simJson, unitsJson);
            foreach (string set in extra == null ? _sets : _sets.Concat(extra))
            {
                string[] kv = set.Split('=');
                if (kv.Length != 2) throw new ArgumentException("--set is unit.stat=value, got " + set);
                string[] path = kv[0].Split('.');
                decimal value = decimal.Parse(kv[1], Inv);
                if (path.Length == 1)
                {
                    switch (path[0])
                    {
                        case "riderCost": c.RiderCost = (int)value; break;
                        case "soldierCost": c.SoldierCost = (int)value; break;
                        case "hqFood": c.HqFood = (int)value; break;
                        case "farmFood": c.FarmFood = (int)value; break;
                        case "farmCost": c.FarmCost = (int)value; break;
                        default: throw new ArgumentException("unknown setting " + path[0]);
                    }
                    continue;
                }
                int u = c.FindUnit(path[0]);
                if (u < 0) throw new ArgumentException("no unit " + path[0]);
                ref UnitStats s = ref c.Units[u];
                switch (path[1])
                {
                    case "health": s.MaxHp = (int)value; break;
                    case "attack": s.Attack = (int)value; break;
                    case "defense": s.Defense = (int)value; break;
                    case "food": s.Food = (int)value; break;
                    case "cooldown": s.CooldownTicks = (int)value; break;
                    // Near enough for trying things out. A value that is kept goes into units.json, which is read exactly.
                    case "speed": s.SpeedPerTick = (int)(value * Fix.OneRaw / c.TickRate); break;
                    case "range": s.Range = (int)(value * Fix.OneRaw); break;
                    default: throw new ArgumentException("unknown stat " + path[1]);
                }
            }
            return c;
        }

        private static bool IsRider(string unit) { return unit.EndsWith("_rider", StringComparison.Ordinal); }
        private static bool IsArcher(string unit) { return unit.EndsWith("_archer", StringComparison.Ordinal); }

        private static int CostOf(SimConfig c, string unit)
        {
            return IsRider(unit) ? c.RiderCost : c.SoldierCost;
        }

        private static void Show()
        {
            SimConfig c = Config();
            Console.WriteLine("unit            health attack defense swing  speed range cost   blows to kill it: " + string.Join(" ", Peoples) + " foot");
            foreach (UnitStats s in c.Units)
            {
                double speed = s.SpeedPerTick * (double)c.TickRate / Fix.OneRaw;
                string blows = "";
                foreach (string p in Peoples)
                {
                    int foot = c.FindUnit(p);
                    if (foot < 0) continue;
                    blows += ((s.MaxHp + c.Units[foot].DamageAgainst(s.Defense) - 1) / c.Units[foot].DamageAgainst(s.Defense)).ToString(Inv).PadLeft(6);
                }
                Console.WriteLine(s.Name.PadRight(15) + s.MaxHp.ToString(Inv).PadLeft(7) + s.Attack.ToString(Inv).PadLeft(7)
                    + s.Defense.ToString(Inv).PadLeft(8) + s.CooldownTicks.ToString(Inv).PadLeft(6) + speed.ToString("F2", Inv).PadLeft(7)
                    + (s.Range / (double)Fix.OneRaw).ToString("F0", Inv).PadLeft(6) + CostOf(c, s.Name).ToString(Inv).PadLeft(5) + "   " + blows);
            }
        }

        // ---- fights -----------------------------------------------------------------------------

        private struct Group
        {
            public string Unit;
            public int Count;
        }

        private struct Outcome
        {
            /// <summary>Share of each army's gold still standing: a first way round, b first way round, then the same swapped.</summary>
            public double A1, B1, A2, B2;
            public int Ticks1, Ticks2;

            /// <summary>+ the first army won, - the second; the size is the share of the winner's gold left.</summary>
            public double Score { get { return ((A1 - B1) + (A2 - B2)) / 2; } }
        }

        private static Group[] Parse(string army)
        {
            string[] parts = army.Split(',');
            Group[] groups = new Group[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                string[] kv = parts[i].Split(':');
                if (kv.Length != 2) throw new ArgumentException("an army is unit:count,unit:count, got " + army);
                groups[i] = new Group { Unit = kv[0], Count = int.Parse(kv[1], Inv) };
            }
            return groups;
        }

        private static double Value(SimConfig c, Group[] army)
        {
            double value = 0;
            foreach (Group g in army) value += (double)g.Count * CostOf(c, g.Unit);
            return value;
        }

        /// <summary>Left army against right army on open ground. Returns the gold still standing on each side, and how long it took.</summary>
        private static void Fight(SimConfig c, Group[] left, Group[] right, Formation form, int gap, out double leftGold, out double rightGold, out int ticks)
        {
            List<RegimentSpawn> spawns = new List<RegimentSpawn>();
            List<ScenarioOrder> orders = new List<ScenarioOrder>();
            const int Cx = 256, Cy = 256;

            void Place(Group[] army, byte team, int dir)
            {
                // Foot and riders in front, shooters behind them: how anyone would draw up.
                int back = 0;
                foreach (bool shooters in new[] { false, true })
                {
                    List<Group> regs = new List<Group>();
                    foreach (Group g in army)
                    {
                        int unit = c.FindUnit(g.Unit);
                        if (unit < 0) throw new ArgumentException("no unit " + g.Unit);
                        if ((c.Units[unit].Range > 0) != shooters) continue;
                        // Regiments of at most 250, side by side.
                        int parts = (g.Count + 249) / 250, remaining = g.Count;
                        for (int p = 0; p < parts; p++)
                        {
                            int n = remaining / (parts - p);
                            regs.Add(new Group { Unit = g.Unit, Count = n });
                            remaining -= n;
                        }
                    }
                    if (regs.Count == 0) continue;
                    for (int k = 0; k < regs.Count; k++)
                    {
                        int y = Cy + (int)((k - (regs.Count - 1) / 2.0) * 26);
                        int x = Cx + dir * (gap / 2 + back);
                        spawns.Add(new RegimentSpawn
                        {
                            Team = team, Unit = regs[k].Unit, X = Fix.FromInt(x), Y = Fix.FromInt(y),
                            FaceX = Fix.FromInt(-dir), FaceY = Fix.Zero, Count = regs[k].Count, Formation = form, Mode = RegimentMode.Hold,
                        });
                        orders.Add(new ScenarioOrder
                        {
                            Tick = 1, Regiment = spawns.Count - 1, Type = CommandType.AttackMove,
                            X = Fix.FromInt(Cx - dir * (gap / 2)), Y = Fix.FromInt(y), Formation = form,
                        });
                    }
                    back += 22;
                }
            }
            Place(left, 0, -1);
            Place(right, 1, 1);

            ScenarioDef def = new ScenarioDef { Name = "balance", Seed = 11, TeamCount = 2, Regiments = spawns.ToArray(), Orders = orders.ToArray() };
            Simulation sim = new Simulation(c, def);
            int quiet = 0;
            for (ticks = 0; ticks < 12000; ticks++)
            {
                sim.Tick();
                if (sim.AliveCount(0) == 0 || sim.AliveCount(1) == 0) break;
                quiet = sim.HitCount == 0 ? quiet + 1 : 0;
                if (ticks > 1500 && quiet > 1200) break;        // nobody is finding anybody
            }

            leftGold = 0;
            rightGold = 0;
            ReadOnlySpan<bool> alive = sim.Alive;
            ReadOnlySpan<byte> team = sim.Team, type = sim.UnitType;
            for (int i = 0; i < sim.HighWater; i++)
            {
                if (!alive[i]) continue;
                int cost = CostOf(c, c.Units[type[i]].Name);
                if (team[i] == 0) leftGold += cost; else rightGold += cost;
            }
        }

        /// <summary>Fights a against b with a on the left, and again with a on the right.</summary>
        private static Outcome RunBothWays(string a, string b, Formation form, int gap, IEnumerable<string>? extra = null)
        {
            SimConfig c1 = Config(extra), c2 = Config(extra);
            Group[] ga = Parse(a), gb = Parse(b);
            double va = Value(c1, ga), vb = Value(c1, gb);
            Outcome o = default;
            Fight(c1, ga, gb, form, gap, out double a1, out double b1, out o.Ticks1);
            Fight(c2, gb, ga, form, gap, out double b2, out double a2, out o.Ticks2);
            o.A1 = a1 / va; o.B1 = b1 / vb; o.A2 = a2 / va; o.B2 = b2 / vb;
            return o;
        }

        private static string Pct(double share) { return (share * 100).ToString("F0", Inv).PadLeft(3); }

        private static string Describe(string a, string b, Outcome r)
        {
            return a + "  v  " + b + "    left in gold: " + Pct(r.A1) + "% v " + Pct(r.B1) + "% (" + r.Ticks1 / 20 + " s)   swapped: "
                + Pct(r.A2) + "% v " + Pct(r.B2) + "% (" + r.Ticks2 / 20 + " s)   score " + (r.Score * 100).ToString("F0", Inv);
        }

        // ---- the standard set of fights ---------------------------------------------------------

        private static int Card(Formation form, int gap)
        {
            Show();
            Console.WriteLine();
            Console.WriteLine("Score: + the row won, - the column won; the size is the share of the winner's gold still standing.");
            SimConfig c = Config();
            string[] P = Peoples;
            int rider = c.RiderCost;
            List<string> titles = new List<string>();
            List<List<string[]>> sections = new List<List<string[]>>();

            // which: 0 every pairing, 1 each people against the next, 2 each people against itself
            void Section(string title, int which, Func<string, string, string[]> make)
            {
                List<string[]> rows = new List<string[]>();
                for (int i = 0; i < 3; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        if (which == 1 && j != (i + 1) % 3) continue;
                        if (which == 2 && j != i) continue;
                        string[] m = make(P[i], P[j]);
                        rows.Add(new[] { P[i] + " v " + P[j], m[0], m[1] });
                    }
                }
                titles.Add(title);
                sections.Add(rows);
            }

            Section("Foot against foot, 300 each", 1, (a, b) => new[] { a + ":300", b + ":300" });
            Section("Riders against riders, 1500 gold each", 1, (a, b) => new[] { a + "_rider:" + 1500 / rider, b + "_rider:" + 1500 / rider });
            Section("Archers against archers, 300 each", 1, (a, b) => new[] { a + "_archer:300", b + "_archer:300" });
            Section("Foot (row) against archers (column), 300 each", 0, (a, b) => new[] { a + ":300", b + "_archer:300" });
            Section("Foot (row) against archers (column), 800 each", 2, (a, b) => new[] { a + ":800", b + "_archer:800" });
            Section("Riders (row) against archers (column), 1500 gold each", 0, (a, b) => new[] { a + "_rider:" + 1500 / rider, b + "_archer:300" });
            Section("Riders (row) against archers (column), 4000 gold each", 2, (a, b) => new[] { a + "_rider:" + 4000 / rider, b + "_archer:800" });
            Section("Riders (row) against foot (column), 1500 gold each", 0, (a, b) => new[] { a + "_rider:" + 1500 / rider, b + ":300" });
            Section("300 foot (row) against 210 foot and 90 archers of the same people", 2, (a, b) => new[] { a + ":300", b + ":210," + b + "_archer:90" });
            Section("Foot and archers 70/30, 3000 gold each", 1, (a, b) => new[] { a + ":420," + a + "_archer:180", b + ":420," + b + "_archer:180" });
            Section("Foot, archers, riders 55/25/20, 3000 gold each", 1, (a, b) => new[]
            {
                a + ":330," + a + "_archer:150," + a + "_rider:" + 600 / rider, b + ":330," + b + "_archer:150," + b + "_rider:" + 600 / rider,
            });
            Section("Foot, archers, riders 55/25/20, 1000 gold each", 1, (a, b) => new[]
            {
                a + ":110," + a + "_archer:50," + a + "_rider:" + 200 / rider, b + ":110," + b + "_archer:50," + b + "_rider:" + 200 / rider,
            });

            List<int[]> jobs = new List<int[]>();
            for (int s = 0; s < sections.Count; s++) for (int r = 0; r < sections[s].Count; r++) jobs.Add(new[] { s, r });
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Threads }, job =>
            {
                string[] row = sections[job[0]][job[1]];
                Outcome o = RunBothWays(row[1], row[2], form, gap);
                row[1] = (o.Score * 100).ToString("F0", Inv).PadLeft(5) + "   (" + Pct(o.A1) + "/" + Pct(o.B1) + "  " + Pct(o.A2) + "/" + Pct(o.B2) + ")  "
                    + (o.Ticks1 / 20).ToString(Inv).PadLeft(3) + " s";
            });
            for (int s = 0; s < sections.Count; s++)
            {
                Console.WriteLine(titles[s]);
                foreach (string[] row in sections[s]) Console.WriteLine("  " + row[0].PadRight(14) + row[1]);
            }
            return 0;
        }

        /// <summary>Tries every combination of the --vary values and ranks them by how close the --want fights come to their targets.</summary>
        private static int Search(Formation form, int gap, int top)
        {
            if (_vary.Count == 0 || _want.Count == 0)
                throw new ArgumentException("search needs --vary unit.stat=a,b,c and --want \"army|army|target score\"");
            string[] names = _vary.Select(v => v.Split('=')[0]).ToArray();
            string[][] values = _vary.Select(v => v.Split('=')[1].Split(',')).ToArray();
            string[][] wants = _want.Select(w => w.Split('|')).ToArray();
            List<int[]> combos = new List<int[]>();
            void Each(int depth, int[] current)
            {
                if (depth == names.Length) { combos.Add((int[])current.Clone()); return; }
                for (int k = 0; k < values[depth].Length; k++) { current[depth] = k; Each(depth + 1, current); }
            }
            Each(0, new int[names.Length]);
            Console.Error.WriteLine(combos.Count + " combinations of " + wants.Length + " fights");

            double[] error = new double[combos.Count];
            string[] text = new string[combos.Count];
            Parallel.For(0, combos.Count, new ParallelOptions { MaxDegreeOfParallelism = Threads }, n =>
            {
                List<string> extra = new List<string>();
                string line = "";
                for (int d = 0; d < names.Length; d++)
                {
                    extra.Add(names[d] + "=" + values[d][combos[n][d]]);
                    line += values[d][combos[n][d]].PadLeft(5);
                }
                line += "  |";
                double sum = 0;
                foreach (string[] w in wants)
                {
                    double target = double.Parse(w[2], Inv);
                    double score = RunBothWays(w[0], w[1], form, gap, extra).Score * 100;
                    sum += (score - target) * (score - target);
                    line += score.ToString("F0", Inv).PadLeft(5);
                }
                error[n] = sum;
                text[n] = line + "  | off by " + Math.Sqrt(sum / wants.Length).ToString("F1", Inv);
            });
            Console.WriteLine(string.Join(" ", names) + "  | scores, wanted " + string.Join(" ", wants.Select(w => w[2])));
            foreach (int n in Enumerable.Range(0, combos.Count).OrderBy(n => error[n]).Take(top)) Console.WriteLine(text[n]);
            return 0;
        }

        // ---- whole matches ----------------------------------------------------------------------

        private static Simulation StartMatch(string name, AiLevel level, out AiDirector ai, out SimConfig c)
        {
            c = Config();
            if (!MapGenerator.TryParseDescriptor(name, out MapGenOptions options))
                throw new FormatException("a generated map is named generated:<players 2-8>:<seed>, got '" + name + "'");
            ScenarioDef def = MapGenerator.Generate(options, c);
            for (int t = 0; t < def.Towns.Length; t++) def.Towns[t].Ai = true;
            ai = new AiDirector(def, -1, level);
            return new Simulation(c, def);
        }

        /// <summary>Computer players of one level against each other, every pairing of peoples from both seats, on several maps.</summary>
        private static int Matches(int seeds, int skip, string levelName, int maxTicks, string style, int players)
        {
            if (!Enum.TryParse(levelName, true, out AiLevel level)) throw new ArgumentException("--level is easy, medium or hard");
            List<string[]> setups = new List<string[]>();
            if (players == 2)
            {
                for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) if (i != j) setups.Add(new[] { Peoples[i], Peoples[j] });
            }
            else if (players == 3)
            {
                setups.Add(new[] { "human", "orc", "elf" }); setups.Add(new[] { "human", "elf", "orc" });
                setups.Add(new[] { "orc", "human", "elf" }); setups.Add(new[] { "orc", "elf", "human" });
                setups.Add(new[] { "elf", "human", "orc" }); setups.Add(new[] { "elf", "orc", "human" });
            }
            else throw new ArgumentException("--players is 2 or 3");
            if (_onlyPair.Length > 0) setups = setups.Where(s => _onlyPair.Split(',').All(o => s.Contains(o))).ToList();

            List<KeyValuePair<string[], int>> jobs = new List<KeyValuePair<string[], int>>();
            foreach (string[] setup in setups) for (int seed = skip + 1; seed <= skip + seeds; seed++) jobs.Add(new KeyValuePair<string[], int>(setup, seed * 7919 + 13));

            Dictionary<string, int> wins = new Dictionary<string, int>(), played = new Dictionary<string, int>();
            SortedDictionary<string, int[]> pairs = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
            List<string> log = new List<string>();
            object gate = new object();
            Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = Threads }, job =>
            {
                string[] setup = job.Key;
                string name = "generated:" + players + ":" + job.Value + ":" + style + ":" + string.Join("+", setup);
                Simulation sim = StartMatch(name, level, out AiDirector ai, out _);
                int tick = 0;
                for (; tick < maxTicks && sim.Winner < 0; tick++) { ai.BeforeTick(sim); sim.Tick(); }
                string winner = sim.Winner < 0 ? "none" : setup[sim.Winner];
                lock (gate)
                {
                    foreach (string p in setup) played[p] = played.GetValueOrDefault(p) + 1;
                    wins[winner] = wins.GetValueOrDefault(winner) + 1;
                    if (players == 2)
                    {
                        bool inOrder = string.CompareOrdinal(setup[0], setup[1]) < 0;
                        string key = inOrder ? setup[0] + " v " + setup[1] : setup[1] + " v " + setup[0];
                        if (!pairs.ContainsKey(key)) pairs[key] = new int[3];
                        if (sim.Winner < 0) pairs[key][2]++;
                        else if ((sim.Winner == 0) == inOrder) pairs[key][0]++;
                        else pairs[key][1]++;
                    }
                    string alive = "";
                    for (int t = 0; t < players; t++) alive += " " + sim.AliveCount(t);
                    log.Add(name.PadRight(46) + " winner " + winner.PadRight(6) + " tick " + tick.ToString(Inv).PadLeft(6) + "  alive" + alive);
                }
            });
            log.Sort(StringComparer.Ordinal);
            foreach (string line in log) Console.WriteLine(line);
            Console.WriteLine();
            foreach (KeyValuePair<string, int[]> pair in pairs)
                Console.WriteLine(pair.Key.PadRight(16) + pair.Value[0] + " : " + pair.Value[1] + "   (no winner in " + pair.Value[2] + ")");
            foreach (string p in Peoples) Console.WriteLine(p.PadRight(6) + " won " + wins.GetValueOrDefault(p) + " of " + played.GetValueOrDefault(p));
            Console.WriteLine("no winner: " + wins.GetValueOrDefault("none"));
            return 0;
        }

        /// <summary>One match between computer players, with each side's army, gold, mines and losses printed as it goes.</summary>
        private static int Trace(string name, string levelName, int maxTicks, int every)
        {
            if (!Enum.TryParse(levelName, true, out AiLevel level)) throw new ArgumentException("--level is easy, medium or hard");
            Simulation sim = StartMatch(name, level, out AiDirector ai, out SimConfig c);
            int players = ai.Count;
            // Losses are counted for every team number a death can carry, the goblins' included.
            long[] dead = new long[256];
            Console.WriteLine("tick   | for each side: foot/archers/riders alive, food eaten/food it has, gold, mines held, dead so far");
            for (int tick = 0; tick < maxTicks && sim.Winner < 0; tick++)
            {
                ai.BeforeTick(sim);
                sim.Tick();
                for (int k = 0; k < sim.DeathCount; k++) dead[sim.DeathTeam[k]]++;
                if ((tick + 1) % every != 0 && sim.Winner < 0) continue;

                string line = (tick + 1).ToString(Inv).PadLeft(6) + " |";
                ReadOnlySpan<bool> alive = sim.Alive;
                ReadOnlySpan<byte> team = sim.Team, type = sim.UnitType;
                for (int t = 0; t < players; t++)
                {
                    int foot = 0, archers = 0, riders = 0, held = 0;
                    for (int i = 0; i < sim.HighWater; i++)
                    {
                        if (!alive[i] || team[i] != t) continue;
                        string unit = c.Units[type[i]].Name;
                        if (IsArcher(unit)) archers++; else if (IsRider(unit)) riders++; else foot++;
                    }
                    foreach (CapturePoint point in sim.CapturePoints) if (point.Owner == t) held++;
                    line += "  " + foot.ToString(Inv).PadLeft(4) + "/" + archers.ToString(Inv).PadLeft(4) + "/" + riders.ToString(Inv).PadLeft(3)
                        + " f" + sim.FoodUsed(t).ToString(Inv).PadLeft(4) + "/" + sim.FoodCap(t).ToString(Inv).PadLeft(4)
                        + " g" + sim.Gold(t).ToString(Inv).PadLeft(5) + " m" + held + " d" + dead[t].ToString(Inv).PadLeft(5) + " |";
                }
                Console.WriteLine(line);
            }
            Console.WriteLine(sim.Winner < 0 ? "no winner yet" : "winner: side " + sim.Winner);
            return 0;
        }
    }
}
