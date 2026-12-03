using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Warhost.Sim;
using Xunit;
using Xunit.Abstractions;

namespace Warhost.Tests
{
    /// <summary>
    /// M2: the same inputs must give the same state, bit for bit, every time and in every
    /// process. Lockstep multiplayer and replays both rest on this.
    /// </summary>
    public class DeterminismTests
    {
        private const string LongWar = "long_war";
        private const int LongWarTicks = 5200;

        private readonly ITestOutputHelper _output;

        public DeterminismTests(ITestOutputHelper output)
        {
            _output = output;
        }

        private static Fix F(int v) { return Fix.FromInt(v); }

        // ---- the headless runner, launched as a separate process -------------------------------------

        private sealed class RunnerResult
        {
            public int ExitCode;
            public string Output = "";
            public string Errors = "";
        }

        private static RunnerResult Runner(params string[] args)
        {
            string dll = Path.Combine(AppContext.BaseDirectory, "Warhost.Runner.dll");
            Assert.True(File.Exists(dll), "the runner was not built next to the tests: " + dll);

            // The test host is itself "dotnet", so use the same one to launch the runner.
            string? host = Environment.ProcessPath;
            if (host == null || !Path.GetFileNameWithoutExtension(host).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) host = "dotnet";

            ProcessStartInfo info = new ProcessStartInfo(host)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            info.ArgumentList.Add(dll);
            foreach (string arg in args) info.ArgumentList.Add(arg);
            info.ArgumentList.Add("--data");
            info.ArgumentList.Add(TestData.DataPath());

            using Process process = Process.Start(info)!;
            // Read both streams while it runs, or a full pipe would stall it.
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> errors = process.StandardError.ReadToEndAsync();
            Assert.True(process.WaitForExit(180000), "the runner did not finish in three minutes");
            return new RunnerResult { ExitCode = process.ExitCode, Output = output.Result, Errors = errors.Result };
        }

        /// <summary>Runs the headless runner as a separate process and returns what it printed. Fails the test if it failed.</summary>
        internal static string RunnerOutput(params string[] args)
        {
            RunnerResult result = Runner(args);
            Assert.True(result.ExitCode == 0, "the runner failed: " + result.Errors);
            return result.Output;
        }

        /// <summary>The runner's "tick hash" lines for a scenario, as the same text built in this process.</summary>
        private static string HashesInThisProcess(string scenario, int ticks, out int[] deathsByQuarter)
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario(scenario));
            deathsByQuarter = new int[4];
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            text.Append("0 ").Append(sim.ComputeHash().ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
            for (int t = 0; t < ticks; t++)
            {
                sim.Tick();
                deathsByQuarter[Math.Min(3, t * 4 / ticks)] += sim.DeathCount;
                if (sim.LastHashTick == sim.CurrentTick)
                {
                    text.Append(sim.CurrentTick.ToString(CultureInfo.InvariantCulture)).Append(' ')
                        .Append(sim.LastHash.ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
                }
            }
            return text.ToString();
        }

        private static string Normalize(string text)
        {
            return text.Replace("\r\n", "\n");
        }

        // ---- determinism ---------------------------------------------------------------------------------

        [Fact]
        public void LongWar_SameHashesInThisProcessAndInTwoSeparateOnes()
        {
            // Three independent runs of a 5,200-tick, three-army war: one here, two in
            // processes of their own, started side by side.
            Task<RunnerResult> first = Task.Run(() => Runner("run", LongWar, "--ticks", LongWarTicks.ToString(CultureInfo.InvariantCulture)));
            Task<RunnerResult> second = Task.Run(() => Runner("run", LongWar, "--ticks", LongWarTicks.ToString(CultureInfo.InvariantCulture)));
            string here = HashesInThisProcess(LongWar, LongWarTicks, out int[] deathsByQuarter);

            Assert.Equal(0, first.Result.ExitCode);
            Assert.Equal(0, second.Result.ExitCode);
            string a = Normalize(first.Result.Output), b = Normalize(second.Result.Output);

            int lines = a.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
            Assert.Equal(LongWarTicks / 10 + 1, lines);                 // a hash at tick 0 and every 10 ticks after
            Assert.True(a == b, "two separate processes produced different hashes");
            Assert.True(a == here, "a separate process produced different hashes from this one");

            // It only proves something if the war was really being fought the whole way through.
            _output.WriteLine("deaths by quarter of the run: " + string.Join(", ", deathsByQuarter));
            for (int q = 0; q < 4; q++)
            {
                Assert.True(deathsByQuarter[q] >= 50, "quarter " + (q + 1) + " of the run had only " + deathsByQuarter[q] + " deaths");
            }
        }

        [Fact]
        public void War_WithTheEconomyAndComputerPlayers_IsTheSameInEveryProcess()
        {
            // The full match: three towns, mines, barracks, reinforcements, three computer
            // players giving orders. Two separate processes and this one must agree, and a
            // recording of it (the computer players' orders included) must replay exactly
            // with no computer players running at all.
            const int ticks = 3000;
            string folder = Path.Combine(Path.GetTempPath(), "warhost-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string recording = Path.Combine(folder, "war.json");
                Task<RunnerResult> first = Task.Run(() => Runner("run", "war", "--ticks", ticks.ToString(CultureInfo.InvariantCulture), "--record", recording));
                Task<RunnerResult> second = Task.Run(() => Runner("run", "war", "--ticks", ticks.ToString(CultureInfo.InvariantCulture)));

                ScenarioDef scenario = TestData.Scenario("war");
                Simulation sim = new Simulation(TestData.Config(), scenario);
                AiDirector ai = new AiDirector(scenario);
                Assert.Equal(3, ai.Count);
                System.Text.StringBuilder here = new System.Text.StringBuilder();
                here.Append("0 ").Append(sim.ComputeHash().ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
                for (int t = 0; t < ticks; t++)
                {
                    ai.BeforeTick(sim);
                    sim.Tick();
                    if (sim.LastHashTick == sim.CurrentTick)
                    {
                        here.Append(sim.CurrentTick.ToString(CultureInfo.InvariantCulture)).Append(' ')
                            .Append(sim.LastHash.ToString("X16", CultureInfo.InvariantCulture)).Append('\n');
                    }
                }

                Assert.Equal(0, first.Result.ExitCode);
                Assert.Equal(0, second.Result.ExitCode);
                Assert.True(Normalize(first.Result.Output) == Normalize(second.Result.Output), "two separate processes disagreed");
                Assert.True(Normalize(first.Result.Output) == here.ToString(), "a separate process disagreed with this one");

                // It was a real game: orders were given, soldiers trained, mines changed hands, men died.
                Assert.True(sim.CommandLog.Length > 10, "the computer players gave only " + sim.CommandLog.Length + " orders");
                int owned = 0;
                foreach (CapturePoint mine in sim.CapturePoints.ToArray()) if (mine.Owner >= 0) owned++;
                Assert.True(owned >= 3, "only " + owned + " mines were taken");
                int trained = 0;
                for (int t = 0; t < 3; t++) trained += sim.AliveCount(t);
                Assert.True(trained > 900 || sim.HighWater > 1200, "hardly anyone was trained");

                RunnerResult replayed = Runner("replay", recording);
                Assert.True(replayed.ExitCode == 0, "the recording did not replay: " + replayed.Errors);
                Assert.Contains("all 300 hash checks matched", replayed.Errors);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void WatchingATickDoesNotChangeIt()
        {
            // The observer used for timing must leave the simulation exactly as it was.
            SimConfig config = TestData.Config();
            Simulation plain = new Simulation(config, TestData.Scenario("head_on"));
            Simulation watched = new Simulation(config, TestData.Scenario("head_on"));
            CountingObserver observer = new CountingObserver();
            watched.Observer = observer;

            TestData.Run(plain, 500);
            TestData.Run(watched, 500);
            Assert.Equal(plain.ComputeHash(), watched.ComputeHash());
            Assert.Equal(500 * 8, observer.Calls);                      // eight steps a tick
            Assert.Equal(TickPhase.Hash, observer.Last);
        }

        private sealed class CountingObserver : ITickObserver
        {
            public int Calls;
            public TickPhase Last;

            public void PhaseDone(TickPhase phase)
            {
                // Each step must report in order.
                if (Calls > 0) Assert.Equal(((int)Last + 1) % 8, (int)phase);
                Last = phase;
                Calls++;
            }
        }

        // ---- replays ---------------------------------------------------------------------------------------

        /// <summary>
        /// Plays the battlefield the way a person at the keyboard would: orders given at
        /// odd moments, to all three armies, including a late one and a pointless one.
        /// </summary>
        private static Replay RecordASession(out ulong finalHash)
        {
            SimConfig config = TestData.Config();
            Simulation sim = new Simulation(config, TestData.Scenario("battlefield"));
            ReplayRecorder recorder = new ReplayRecorder();
            int[] sequence = new int[3];

            void Order(Func<int, byte, int, Command> make, byte player)
            {
                sim.Enqueue(make(sim.CurrentTick + 1, player, sequence[player]++));
            }

            for (int t = 0; t < 1500; t++)
            {
                if (t == 5) Order((tick, p, s) => Command.Move(tick, p, s, 0, F(256), F(222), attack: true), 0);
                if (t == 5) Order((tick, p, s) => Command.Move(tick, p, s, 4, F(256), F(222), attack: true), 1);
                if (t == 40) Order((tick, p, s) => Command.SetFormation(tick, p, s, 8, Formation.Wedge), 2);
                if (t == 120) Order((tick, p, s) => Command.Move(tick, p, s, 9, F(256), F(300), attack: true), 2);
                if (t == 300) Order((tick, p, s) => Command.Move(tick, p, s, 1, F(240), F(330), attack: false), 0);
                if (t == 301) Order((tick, p, s) => Command.Move(tick, p, s, 9, F(100), F(100), attack: false), 0);    // not blue's regiment: ignored
                if (t == 450) Order((tick, p, s) => Command.Hold(tick, p, s, 1), 0);
                if (t == 600) Order((tick, p, s) => Command.Move(tick, p, s, 5, F(256), F(290), attack: true), 1);
                if (t == 600) sim.Enqueue(Command.Move(3, 1, sequence[1]++, 6, F(230), F(250), attack: true));         // asks for a tick long gone
                if (t == 900) Order((tick, p, s) => Command.Move(tick, p, s, 10, F(300), F(260), attack: true), 2);
                if (t == 1100) Order((tick, p, s) => Command.SetFormation(tick, p, s, 2, Formation.Deep), 0);
                sim.Tick();
                recorder.AfterTick(sim);
            }

            finalHash = sim.ComputeHash();
            Assert.True(sim.TotalAlive < 3000, "the recorded session should include fighting");
            return recorder.Finish(sim, "battlefield", 0xABCDEF);
        }

        private static Simulation PlayBack(Replay replay, out ReplayChecker checker)
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario(replay.Scenario));
            replay.QueueInto(sim);
            checker = new ReplayChecker(replay);
            for (int t = 0; t < replay.Ticks; t++)
            {
                sim.Tick();
                checker.AfterTick(sim);
            }
            return sim;
        }

        [Fact]
        public void ARecordedSessionPlaysBackIdentically()
        {
            Replay recorded = RecordASession(out ulong finalHash);
            Assert.Equal(11, recorded.Commands.Length);
            Assert.Equal(150, recorded.CheckTicks.Length);              // every 10 ticks for 1,500
            // The command that asked for tick 3 at tick 600 is stored with the tick it really ran on.
            Assert.Contains(recorded.Commands, c => c.Regiment == 6 && c.Tick == 601);

            // Through text and back, as it would be from a file.
            Replay loaded = Replay.FromJson(recorded.ToJson());
            Assert.Equal(recorded.Scenario, loaded.Scenario);
            Assert.Equal(recorded.DataFingerprint, loaded.DataFingerprint);
            Assert.Equal(recorded.Ticks, loaded.Ticks);
            Assert.Equal(recorded.CheckHashes, loaded.CheckHashes);

            Simulation replayed = PlayBack(loaded, out ReplayChecker checker);
            Assert.False(checker.Diverged, "playback differed at tick " + checker.FirstMismatchTick);
            Assert.True(checker.Complete);
            Assert.Equal(150, checker.Matched);
            Assert.Equal(finalHash, replayed.ComputeHash());
        }

        [Fact]
        public void AChangedOrderIsCaught()
        {
            Replay replay = Replay.FromJson(RecordASession(out _).ToJson());

            // Nudge one order's destination by a single metre: the orcs' attack given at tick 600.
            // (Its target is open ground. An order onto rock is moved to the nearest open cell,
            // which would quietly absorb so small a change.)
            int changed = Array.FindIndex(replay.Commands, c => c.Regiment == 5 && c.Type == CommandType.AttackMove);
            Assert.True(changed >= 0);
            Assert.Equal(601, replay.Commands[changed].Tick);
            replay.Commands[changed].X += Fix.OneRaw;

            PlayBack(replay, out ReplayChecker checker);
            Assert.True(checker.Diverged, "a changed order went unnoticed");
            Assert.True(checker.FirstMismatchTick >= replay.Commands[changed].Tick,
                "the run cannot differ before the changed order takes effect");
            Assert.Equal(60, checker.Matched);          // every check up to tick 600 still matched
        }

        [Fact]
        public void AMissingOrderIsCaught()
        {
            Replay replay = Replay.FromJson(RecordASession(out _).ToJson());
            List<Command> fewer = new List<Command>(replay.Commands);
            fewer.RemoveAt(0);
            replay.Commands = fewer.ToArray();

            PlayBack(replay, out ReplayChecker checker);
            Assert.True(checker.Diverged);
        }

        [Fact]
        public void FingerprintFollowsTheData()
        {
            ulong a = Replay.Fingerprint("sim", "units", "scenario");
            Assert.Equal(a, Replay.Fingerprint("sim", "units", "scenario"));
            Assert.NotEqual(a, Replay.Fingerprint("sim", "units", "scenario "));
            Assert.NotEqual(a, Replay.Fingerprint("sim", "unit", "sscenario"));        // moving a letter between files is a change
            Assert.NotEqual(a, Replay.Fingerprint("units", "sim", "scenario"));        // so is swapping them
            // The same file checked out with Windows line endings is the same data.
            Assert.Equal(Replay.Fingerprint("a\nb", "c"), Replay.Fingerprint("a\r\nb", "c"));
        }

        [Fact]
        public void BadReplayFilesAreRefused()
        {
            Assert.ThrowsAny<Exception>(() => Replay.FromJson("{ \"format\": 99, \"scenario\": \"x\", \"data\": \"0\", \"ticks\": 0, \"commands\": [], \"hashes\": [] }"));
            Assert.ThrowsAny<Exception>(() => Replay.FromJson("{ \"format\": 1, \"scenario\": \"x\", \"data\": \"0\", \"ticks\": 0, \"commands\": [\"1 2 3\"], \"hashes\": [] }"));
            Assert.ThrowsAny<Exception>(() => Replay.FromJson("not json"));
        }

        // ---- the runner's own commands -----------------------------------------------------------------------

        [Fact]
        public void Runner_RecordsAndVerifiesAReplay_AndRejectsATamperedOne()
        {
            string folder = Path.Combine(Path.GetTempPath(), "warhost-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string file = Path.Combine(folder, "war.json");
                RunnerResult run = Runner("run", "flank", "--ticks", "700", "--record", file);
                Assert.Equal(0, run.ExitCode);
                Assert.True(File.Exists(file));

                RunnerResult good = Runner("replay", file);
                Assert.True(good.ExitCode == 0, "a genuine replay was rejected: " + good.Errors);
                Assert.Contains("OK", good.Errors);

                // Change one recorded hash: the runner must notice and say which tick.
                Replay replay = Replay.FromJson(File.ReadAllText(file));
                Assert.True(replay.CheckHashes.Length == 70);
                replay.CheckHashes[40] ^= 1;
                string tampered = Path.Combine(folder, "tampered.json");
                File.WriteAllText(tampered, replay.ToJson());
                RunnerResult bad = Runner("replay", tampered);
                Assert.Equal(1, bad.ExitCode);
                Assert.Contains("tick " + replay.CheckTicks[40], bad.Errors);

                // A replay made against other data is refused outright.
                replay.CheckHashes[40] ^= 1;
                replay.DataFingerprint ^= 1;
                string stale = Path.Combine(folder, "stale.json");
                File.WriteAllText(stale, replay.ToJson());
                RunnerResult old = Runner("replay", stale);
                Assert.Equal(1, old.ExitCode);
                Assert.Contains("different", old.Errors);
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [Fact]
        public void Runner_ExplainsBadCommands()
        {
            Assert.Equal(2, Runner("dance").ExitCode);
            Assert.Equal(2, Runner("run").ExitCode);
            RunnerResult missing = Runner("run", "no_such_scenario");
            Assert.Equal(2, missing.ExitCode);
            Assert.Contains("no_such_scenario", missing.Errors);
        }

        [Fact]
        public void BenchmarkScenarioIsTenThousandSoldiers()
        {
            Simulation sim = new Simulation(TestData.Config(), TestData.Scenario("benchmark_10k"));
            Assert.Equal(10000, sim.TotalAlive);
            Assert.Equal(5000, sim.AliveCount(0));
            Assert.Equal(40, sim.RegimentCount);
            TestData.Run(sim, 30);
            Assert.Equal(10000, sim.TotalAlive);        // nobody starts inside terrain or on top of an enemy
        }
    }
}
