using System;
using System.IO;
using Warhost.Sim;

namespace Warhost.Tests
{
    /// <summary>Loads the real /data files, so tests run against the shipped tunables.</summary>
    internal static class TestData
    {
        public static string RepoRoot()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Warhost.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not find Warhost.sln above " + AppContext.BaseDirectory);
        }

        public static string DataPath(params string[] parts)
        {
            string path = Path.Combine(RepoRoot(), "data");
            foreach (string part in parts) path = Path.Combine(path, part);
            return path;
        }

        public static SimConfig Config()
        {
            return JsonLoader.LoadConfig(File.ReadAllText(DataPath("sim.json")), File.ReadAllText(DataPath("units.json")));
        }

        /// <summary>The shipped tunables, but with the formation style a test needs.</summary>
        public static SimConfig Config(FormationStyle style)
        {
            SimConfig config = Config();
            config.FormationStyle = style;
            return config;
        }

        public static ScenarioDef Scenario(string name)
        {
            return JsonLoader.LoadScenario(File.ReadAllText(DataPath("scenarios", name + ".json")));
        }

        /// <summary>Two regiments on an empty map, for tests that need a simple setup.</summary>
        public static ScenarioDef Duel(int count, int blueX, int redX, RegimentMode mode = RegimentMode.Hold)
        {
            ScenarioDef s = new ScenarioDef();
            s.Name = "duel";
            s.Seed = 7;
            s.Regiments = new[]
            {
                new RegimentSpawn { Team = 0, Unit = "human", X = Fix.FromInt(blueX), Y = Fix.FromInt(256), FaceX = Fix.One, FaceY = Fix.Zero, Count = count, Formation = Formation.Wide, Mode = mode },
                new RegimentSpawn { Team = 1, Unit = "human", X = Fix.FromInt(redX), Y = Fix.FromInt(256), FaceX = -Fix.One, FaceY = Fix.Zero, Count = count, Formation = Formation.Wide, Mode = mode },
            };
            return s;
        }

        public static void Run(Simulation sim, int ticks)
        {
            for (int i = 0; i < ticks; i++) sim.Tick();
        }
    }
}
