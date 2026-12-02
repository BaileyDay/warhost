using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Warhost.Tests
{
    /// <summary>
    /// Scans the /sim source for things the determinism rules forbid (see CLAUDE.md).
    /// It is a tripwire, not a proof: it catches the obvious slip, such as a stray
    /// float or a Math call, the moment it is written.
    /// </summary>
    public class SimPurityTests
    {
        private static readonly (string Pattern, string Why)[] Banned =
        {
            (@"\b(float|double|decimal)\b|\bSystem\s*\.\s*(Single|Double|Half|Decimal)\b", "floating point in /sim"),
            (@"\bMathF?\s*\.", "System.Math / MathF in /sim (use Fix)"),
            (@"\bRandom\b", "System.Random in /sim (use the sim's seeded RNG)"),
            (@"\b(DateTime|DateTimeOffset|Stopwatch|Environment\s*\.\s*TickCount\w*)\b", "wall-clock time in /sim"),
            (@"\bSystem\s*\.\s*Threading\b|\b(Thread|Task|Parallel|ThreadPool)\b", "threads in /sim"),
            (@"\bSystem\s*\.\s*Linq\b", "LINQ in /sim"),
            (@"\busing\s+Godot\b|\bGodot\s*\.", "Godot types in /sim"),
        };

        [Fact]
        public void SimSource_ContainsNothingBanned()
        {
            string simDir = Path.Combine(FindRepoRoot(), "sim");
            List<string> problems = new List<string>();
            int filesChecked = 0;

            foreach (string file in Directory.GetFiles(simDir, "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(simDir, file);
                if (relative.StartsWith("bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                if (relative.StartsWith("obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;

                filesChecked++;
                string[] lines = StripCommentsAndStrings(File.ReadAllText(file)).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    foreach ((string pattern, string why) in Banned)
                    {
                        if (Regex.IsMatch(lines[i], pattern))
                        {
                            problems.Add(relative + ":" + (i + 1) + ": " + why + " -> " + lines[i].Trim());
                        }
                    }
                }
            }

            Assert.True(filesChecked > 0, "No sim source files found under " + simDir);
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }

        [Fact]
        public void SimProject_DoesNotReferenceGodot()
        {
            string csproj = File.ReadAllText(Path.Combine(FindRepoRoot(), "sim", "Warhost.Sim.csproj"));
            csproj = Regex.Replace(csproj, "<!--.*?-->", "", RegexOptions.Singleline);
            Assert.DoesNotContain("Godot", csproj);
            Assert.DoesNotContain("PackageReference", csproj);
            Assert.DoesNotContain("ProjectReference", csproj);
        }

        [Theory]
        [InlineData("float x = 1;")]
        [InlineData("double Speed;")]
        [InlineData("int r = (int)Math.Sqrt(v);")]
        [InlineData("var t = MathF.Sin(a);")]
        [InlineData("var rng = new Random();")]
        [InlineData("long now = DateTime.Now.Ticks;")]
        [InlineData("using System.Linq;")]
        [InlineData("using System.Threading.Tasks;")]
        [InlineData("using Godot;")]
        [InlineData("Parallel.For(0, n, Step);")]
        public void Scanner_FlagsBannedCode(string line)
        {
            Assert.True(IsBanned(line), "Scanner missed: " + line);
        }

        [Theory]
        [InlineData("int raw = a.Raw;")]
        [InlineData("// no float here, the word is in a comment")]
        [InlineData("string s = \"float\";")]
        [InlineData("/* Math.Sqrt is banned */ int x = 0;")]
        [InlineData("int shift = BitOperations.LeadingZeroCount(v);")]
        [InlineData("Fix half = Fix.Half;")]
        public void Scanner_AllowsCleanCode(string line)
        {
            Assert.False(IsBanned(line), "Scanner wrongly flagged: " + line);
        }

        private static bool IsBanned(string source)
        {
            string code = StripCommentsAndStrings(source);
            foreach ((string pattern, string _) in Banned)
            {
                if (Regex.IsMatch(code, pattern)) return true;
            }
            return false;
        }

        /// <summary>Blanks out comments and string/char literals, keeping line breaks.</summary>
        private static string StripCommentsAndStrings(string source)
        {
            const string pattern =
                @"//[^\n]*" +                       // line comment (includes /// doc comments)
                @"|/\*.*?\*/" +                     // block comment
                @"|@""(?:[^""]|"""")*""" +          // verbatim string
                @"|""(?:\\.|[^""\\\n])*""" +        // regular string
                @"|'(?:\\.|[^'\\\n])+'";            // char literal
            return Regex.Replace(
                source,
                pattern,
                m => Regex.Replace(m.Value, @"[^\n]", " "),
                RegexOptions.Singleline);
        }

        private static string FindRepoRoot()
        {
            DirectoryInfo? dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Warhost.sln"))) return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Could not find Warhost.sln above " + AppContext.BaseDirectory);
        }
    }
}
