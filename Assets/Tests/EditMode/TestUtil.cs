using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    static class TestUtil
    {
        /// <summary>
        /// A room with one input and one output walled off where no robot can reach them,
        /// so the run never wins by accident. Robots 1-3 stand on row 1.
        /// </summary>
        public const string Room =
            "#########\n" +
            "#1..2..3#\n" +
            "#.......#\n" +
            "#########\n" +
            "#A#####Z#\n" +
            "#########";

        public static LevelDef Level(string map, string extra = "input A: values 1\noutput Z: accept all", int tickLimit = 200)
        {
            return LevelParser.Parse(
                "id: test\ntitle: Test\nallow: all\ntick-limit: " + tickLimit + "\n\nmap:\n" + map + "\n\n" + extra);
        }

        public static Simulation Sim(LevelDef level, params string[] programs)
        {
            var compiled = CompiledSolution.Compile(level, new Solution(programs));
            Assert.That(compiled.HasErrors, Is.False, string.Join("\n", compiled.Errors));
            return new Simulation(level, Evaluator.VisibleCase(level, 0), compiled);
        }

        public static void Steps(Simulation sim, int count)
        {
            for (int i = 0; i < count; i++) sim.Step();
        }

        /// <summary>Repo root, found by walking up until Assets/Levels exists. Works in Unity (cwd = project) and dotnet test (cwd = bin).</summary>
        public static string Root
        {
            get
            {
                foreach (var start in new[] { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory })
                {
                    var dir = new DirectoryInfo(start);
                    while (dir != null)
                    {
                        if (Directory.Exists(Path.Combine(dir.FullName, "Assets", "Levels"))) return dir.FullName;
                        dir = dir.Parent;
                    }
                }
                throw new DirectoryNotFoundException("Couldn't find Assets/Levels above " + Directory.GetCurrentDirectory());
            }
        }

        public static string LevelsDir => Path.Combine(Root, "Assets", "Levels");
        public static string SolutionsDir => Path.Combine(Root, "Assets", "Tests", "EditMode", "Solutions");

        public static LevelDef LoadLevel(string id) => LevelParser.Parse(File.ReadAllText(Path.Combine(LevelsDir, id + ".txt")));

        public static CompiledSolution LoadSolution(LevelDef level, string name)
        {
            var compiled = CompiledSolution.Compile(level, Solution.Parse(File.ReadAllText(Path.Combine(SolutionsDir, name + ".lks"))));
            Assert.That(compiled.HasErrors, Is.False, string.Join("\n", compiled.Errors));
            return compiled;
        }

        public static string[] LevelIds =>
            Directory.GetFiles(LevelsDir, "*.txt").Select(Path.GetFileNameWithoutExtension).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    }
}
