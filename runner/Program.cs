using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Warhost.Sim;

namespace Warhost.Runner
{
    /// <summary>
    /// Runs the simulation with no game window.
    ///
    ///   run     scenario [--ticks N] [--record file] [--ai easy|medium|hard]   print the state hash every few ticks
    ///
    /// A scenario is a name from data/scenarios, a path to a file, or a generated map
    /// written as generated:PLAYERS:SEED (for example generated:4:1234).
    ///
    ///   replay  file                                    play a recording and check every hash
    ///   bench   [scenario] [--ticks N]                  time the ticks and each step inside them
    ///   balance show | duel | card | matches | trace | search    measure the units and peoples against each other (see Balance.cs)
    ///
    /// Add --data DIR to any command to use a data folder other than the repository's.
    /// Hashes go to standard output and nothing else does, so two runs can be compared
    /// with a plain text diff. Exit code 0 is success, 1 a failed check, 2 a usage error.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception e) when (e is FormatException || e is IOException || e is ArgumentException)
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 2;
            }
        }

        private static int Run(string[] args)
        {
            string command = args.Length > 0 ? args[0] : "";
            // Measuring the units against each other has options of its own: see Balance.cs.
            if (command == "balance") return Balance.Run(args.AsSpan(1).ToArray(), FindDataDir());
            string? target = null, dataDir = null, recordTo = null;
            int ticks = -1;
            AiLevel level = AiLevel.Medium;
            for (int i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--ticks": ticks = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "--data": dataDir = Next(args, ref i); break;
                    case "--record": recordTo = Next(args, ref i); break;
                    case "--ai":
                        if (!Enum.TryParse(Next(args, ref i), true, out level) || !Enum.IsDefined(typeof(AiLevel), level))
                            return Usage("--ai is easy, medium or hard");
                        break;
                    default:
                        if (args[i].StartsWith("--", StringComparison.Ordinal)) return Usage("unknown option " + args[i]);
                        if (target != null) return Usage("unexpected argument " + args[i]);
                        target = args[i];
                        break;
                }
            }

            GameData data = new GameData(dataDir ?? FindDataDir());
            switch (command)
            {
                case "run":
                    if (target == null) return Usage("run needs a scenario");
                    return RunScenario(data, target, ticks < 0 ? 1000 : ticks, recordTo, level);
                case "replay":
                    if (target == null) return Usage("replay needs a file");
                    return PlayReplay(data, target);
                case "bench":
                    return Benchmark(data, target ?? "benchmark_10k", ticks < 0 ? 1200 : ticks);
                default:
                    return Usage(command.Length == 0 ? "no command given" : "unknown command " + command);
            }
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new ArgumentException(args[i] + " needs a value");
            return args[++i];
        }

        private static int Usage(string problem)
        {
            Console.Error.WriteLine("error: " + problem);
            Console.Error.WriteLine("usage: run <scenario> [--ticks N] [--record file] [--ai easy|medium|hard] | replay <file> | bench [scenario] [--ticks N]   (any: --data DIR)");
            return 2;
        }

        /// <summary>The repository's data folder, found by walking up from here.</summary>
        private static string FindDataDir()
        {
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                DirectoryInfo? dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    string candidate = Path.Combine(dir.FullName, "data");
                    if (File.Exists(Path.Combine(candidate, "sim.json"))) return candidate;
                    dir = dir.Parent;
                }
            }
            throw new IOException("cannot find a data folder (one containing sim.json). Pass --data DIR.");
        }

        // ---- run ----------------------------------------------------------------------------------

        private static int RunScenario(GameData data, string scenarioName, int ticks, string? recordTo, AiLevel level)
        {
            Simulation sim = data.Start(scenarioName, out ulong fingerprint, out AiDirector ai, level);
            ReplayRecorder recorder = new ReplayRecorder();

            Console.WriteLine("0 " + sim.ComputeHash().ToString("X16", CultureInfo.InvariantCulture));
            for (int t = 0; t < ticks; t++)
            {
                ai.BeforeTick(sim);
                sim.Tick();
                recorder.AfterTick(sim);
                if (sim.LastHashTick == sim.CurrentTick)
                {
                    Console.WriteLine(sim.CurrentTick.ToString(CultureInfo.InvariantCulture) + " "
                        + sim.LastHash.ToString("X16", CultureInfo.InvariantCulture));
                }
            }

            Console.Error.WriteLine(Summary(sim));
            if (recordTo != null)
            {
                File.WriteAllText(recordTo, recorder.Finish(sim, data.NameOf(scenarioName), fingerprint).ToJson());
                Console.Error.WriteLine("recorded to " + recordTo);
            }
            return 0;
        }

        private static string Summary(Simulation sim)
        {
            string text = sim.ScenarioName + ": tick " + sim.CurrentTick + ", alive";
            for (int t = 0; t < sim.TeamCount; t++) text += " " + sim.AliveCount(t);
            if (sim.Buildings.Length > 0)
            {
                text += ", gold";
                for (int t = 0; t < sim.TeamCount; t++) text += " " + sim.Gold(t);
                text += ", mines";
                for (int t = 0; t < sim.TeamCount; t++)
                {
                    int held = 0;
                    foreach (CapturePoint point in sim.CapturePoints) if (point.Owner == t) held++;
                    text += " " + held;
                }
                text += ", headquarters";
                for (int t = 0; t < sim.TeamCount; t++) text += sim.IsDefeated(t) ? " fallen" : " standing";
                text += ", winner " + (sim.Winner < 0 ? "none yet" : "team " + sim.Winner);
            }
            return text + ", final hash " + sim.ComputeHash().ToString("X16", CultureInfo.InvariantCulture);
        }

        // ---- replay -------------------------------------------------------------------------------

        private static int PlayReplay(GameData data, string file)
        {
            Replay replay = Replay.FromJson(File.ReadAllText(file));
            // No AI here: its orders are in the recording like everyone else's.
            Simulation sim = data.Start(replay.Scenario, out ulong fingerprint, out _);
            if (fingerprint != replay.DataFingerprint)
            {
                Console.Error.WriteLine("FAILED: this replay was recorded with different tunables or a different version of the scenario.");
                return 1;
            }

            replay.QueueInto(sim);
            ReplayChecker checker = new ReplayChecker(replay);
            for (int t = 0; t < replay.Ticks && !checker.Diverged; t++)
            {
                sim.Tick();
                checker.AfterTick(sim);
            }

            if (checker.Diverged)
            {
                Console.Error.WriteLine("FAILED: state differs from the recording at tick " + checker.FirstMismatchTick
                    + " (" + checker.Matched + " earlier checks matched).");
                return 1;
            }
            Console.Error.WriteLine("OK: " + replay.Commands.Length + " commands, " + replay.Ticks + " ticks, all "
                + checker.Matched + " hash checks matched. " + Summary(sim));
            return 0;
        }

        // ---- bench --------------------------------------------------------------------------------

        private sealed class PhaseTimer : ITickObserver
        {
            public readonly long[] Total = new long[8];
            private long _last;

            public void StartTick()
            {
                _last = Stopwatch.GetTimestamp();
            }

            public void PhaseDone(TickPhase phase)
            {
                long now = Stopwatch.GetTimestamp();
                Total[(int)phase] += now - _last;
                _last = now;
            }
        }

        private static int Benchmark(GameData data, string scenarioName, int ticks)
        {
            Simulation sim = data.Start(scenarioName, out _, out AiDirector ai);
            int soldiers = sim.TotalAlive;
            PhaseTimer timer = new PhaseTimer();
            sim.Observer = timer;

            double[] ms = new double[ticks];
            int fighting = 0;
            double fightingMs = 0;
            int firstLoss = -1;
            for (int t = 0; t < ticks; t++)
            {
                ai.BeforeTick(sim);
                long start = Stopwatch.GetTimestamp();
                timer.StartTick();
                sim.Tick();
                ms[t] = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                if (firstLoss < 0 && sim.TotalAlive < soldiers) firstLoss = t;
                if (sim.HitCount > 0)
                {
                    fighting++;
                    fightingMs += ms[t];
                }
            }

            double total = 0, worst = 0;
            int worstTick = 0;
            for (int t = 0; t < ticks; t++)
            {
                total += ms[t];
                // The very first ticks include the runtime compiling the code: not counted as "worst".
                if (t >= 20 && ms[t] > worst) { worst = ms[t]; worstTick = t + 1; }
            }
            double[] sorted = (double[])ms.Clone();
            Array.Sort(sorted);

            CultureInfo inv = CultureInfo.InvariantCulture;
            Console.WriteLine(sim.ScenarioName + ": " + soldiers + " soldiers, " + ticks + " ticks");
            Console.WriteLine("  average " + (total / ticks).ToString("F3", inv) + " ms   median " + sorted[ticks / 2].ToString("F3", inv)
                + " ms   99th percentile " + sorted[ticks * 99 / 100].ToString("F3", inv) + " ms   worst " + worst.ToString("F3", inv)
                + " ms (tick " + worstTick + ")");
            if (fighting > 0)
            {
                Console.WriteLine("  ticks with fighting: " + fighting + ", average " + (fightingMs / fighting).ToString("F3", inv)
                    + " ms. First loss at tick " + (firstLoss + 1) + ".");
            }
            Console.WriteLine("  survivors: " + Summary(sim));
            Console.WriteLine("  where the time goes (average per tick):");
            long all = 0;
            foreach (long phase in timer.Total) all += phase;
            for (int p = 0; p < timer.Total.Length; p++)
            {
                double phaseMs = timer.Total[p] * 1000.0 / Stopwatch.Frequency / ticks;
                double share = all > 0 ? timer.Total[p] * 100.0 / all : 0;
                Console.WriteLine("    " + ((TickPhase)p).ToString().PadRight(10) + phaseMs.ToString("F3", inv).PadLeft(8) + " ms  "
                    + share.ToString("F0", inv).PadLeft(3) + "%");
            }
            return 0;
        }
    }

    /// <summary>Reads tunables and scenarios from a data folder.</summary>
    internal sealed class GameData
    {
        private readonly string _dir;
        private readonly string _simJson, _unitsJson;

        public GameData(string dir)
        {
            _dir = dir;
            _simJson = File.ReadAllText(Path.Combine(dir, "sim.json"));
            _unitsJson = File.ReadAllText(Path.Combine(dir, "units.json"));
        }

        /// <summary>True for a generated map's name, such as "generated:4:1234" (players, then seed).</summary>
        private static bool IsGenerated(string scenario)
        {
            return scenario.StartsWith(MapGenerator.DescriptorPrefix, StringComparison.Ordinal);
        }

        /// <summary>A scenario may be given as a name ("battlefield") or as a path to a file.</summary>
        private string PathOf(string scenario)
        {
            if (File.Exists(scenario)) return scenario;
            string inData = Path.Combine(_dir, "scenarios", scenario + ".json");
            if (File.Exists(inData)) return inData;
            throw new IOException("no scenario '" + scenario + "' (looked for " + inData + ")");
        }

        public string NameOf(string scenario)
        {
            return IsGenerated(scenario) ? scenario : Path.GetFileNameWithoutExtension(PathOf(scenario));
        }

        /// <summary>Starts a scenario, with a computer player for every side the scenario marks as one.</summary>
        public Simulation Start(string scenario, out ulong fingerprint, out AiDirector ai, AiLevel level = AiLevel.Medium)
        {
            SimConfig config = JsonLoader.LoadConfig(_simJson, _unitsJson);
            ScenarioDef def;
            if (IsGenerated(scenario))
            {
                // A generated map has no file: its name is the whole recipe.
                if (!MapGenerator.TryParseDescriptor(scenario, out MapGenOptions options))
                    throw new FormatException("a generated map is named generated:<players 2-8>:<seed>, got '" + scenario + "'");
                def = MapGenerator.Generate(options, config);
                fingerprint = Replay.Fingerprint(_simJson, _unitsJson, scenario);
            }
            else
            {
                string scenarioJson = File.ReadAllText(PathOf(scenario));
                fingerprint = Replay.Fingerprint(_simJson, _unitsJson, scenarioJson);
                def = JsonLoader.LoadScenario(scenarioJson);
            }
            ai = new AiDirector(def, -1, level);
            return new Simulation(config, def);
        }
    }
}
