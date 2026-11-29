using System;
using System.IO;
using Lockstep.Sim;

namespace Lockstep.Cli
{
    /// <summary>
    /// Console runner for playing and debugging levels without Unity.
    ///   lockstep show  level.txt
    ///   lockstep run   level.txt solution.lks [--case N] [--seed S] [--trace]
    ///   lockstep eval  level.txt solution.lks [--hidden-seed S]
    /// </summary>
    static class Program
    {
        static int Main(string[] args)
        {
            try
            {
                if (args.Length < 2) return Usage();
                LevelDef level = LevelParser.Parse(File.ReadAllText(args[1]));

                switch (args[0])
                {
                    case "show":
                        return Show(level);
                    case "run":
                        if (args.Length < 3) return Usage();
                        return RunOne(level, Load(level, args[2]), args);
                    case "eval":
                        if (args.Length < 3) return Usage();
                        return Eval(level, Load(level, args[2]), args);
                    default:
                        return Usage();
                }
            }
            catch (LevelFormatException e)
            {
                Console.Error.WriteLine("Level error: " + e.Message);
                return 2;
            }
            catch (IOException e)
            {
                Console.Error.WriteLine(e.Message);
                return 2;
            }
        }

        static int Usage()
        {
            Console.Error.WriteLine("usage:");
            Console.Error.WriteLine("  lockstep show <level.txt>");
            Console.Error.WriteLine("  lockstep run  <level.txt> <solution.lks> [--case N] [--seed S] [--trace]");
            Console.Error.WriteLine("  lockstep eval <level.txt> <solution.lks> [--hidden-seed S]");
            return 2;
        }

        static CompiledSolution Load(LevelDef level, string path)
        {
            var compiled = CompiledSolution.Compile(level, Solution.Parse(File.ReadAllText(path)));
            if (compiled.HasErrors)
            {
                foreach (var e in compiled.Errors) Console.Error.WriteLine(e);
                Environment.Exit(1);
            }
            return compiled;
        }

        static int Show(LevelDef level)
        {
            Console.WriteLine(level.Title + " (" + level.Id + ")");
            if (!string.IsNullOrEmpty(level.Brief)) Console.WriteLine(level.Brief);
            Console.WriteLine("Robots: " + level.RobotCount + "   Allowed: " +
                (level.Allowed == null ? "all" : string.Join(" ", level.Allowed)));
            for (int y = 0; y < level.Height; y++)
            {
                var row = new char[level.Width];
                for (int x = 0; x < level.Width; x++) row[x] = level.GlyphAt(new Int2(x, y));
                for (int i = 0; i < level.RobotCount; i++)
                    if (level.RobotStarts[i].Y == y) row[level.RobotStarts[i].X] = (char)('1' + i);
                Console.WriteLine(new string(row));
            }
            var tc = Evaluator.VisibleCase(level, 0);
            for (int i = 0; i < level.Inputs.Length; i++)
            {
                Console.Write("Input " + level.Inputs[i].Id + " (case 0):");
                foreach (var c in tc.Spawns[i]) Console.Write(" " + c.Value + "@t" + c.Tick);
                Console.WriteLine();
            }
            return 0;
        }

        static int RunOne(LevelDef level, CompiledSolution solution, string[] args)
        {
            bool trace = Array.IndexOf(args, "--trace") >= 0;
            int index = 0;
            string caseArg = Option(args, "--case");
            if (caseArg != null) index = int.Parse(caseArg);
            string seedArg = Option(args, "--seed");

            TestCase tc = seedArg != null
                ? Evaluator.HiddenCase(level, ulong.Parse(seedArg))
                : Evaluator.VisibleCase(level, index);

            var sim = new Simulation(level, tc, solution);
            if (trace) Console.WriteLine(BoardPrinter.Render(sim));
            while (sim.Status == SimStatus.Running)
            {
                sim.Step();
                if (trace) Console.WriteLine(BoardPrinter.Render(sim));
            }
            if (!trace) Console.WriteLine(BoardPrinter.Render(sim));

            if (sim.Status == SimStatus.Won)
            {
                Console.WriteLine("Solved in " + sim.State.Tick + " ticks.");
                return 0;
            }
            Report(sim.Failure);
            return 1;
        }

        static int Eval(LevelDef level, CompiledSolution solution, string[] args)
        {
            string seedArg = Option(args, "--hidden-seed");
            ulong seed = seedArg != null ? ulong.Parse(seedArg) : (ulong)DateTime.UtcNow.Ticks;
            Evaluation ev = Evaluator.Evaluate(level, solution, seed);
            foreach (var c in ev.Cases)
            {
                string name = c.Case.Hidden ? "hidden (seed " + c.Case.Seed + ")" : "case " + c.Case.Index;
                Console.WriteLine(name.PadRight(32) + (c.Status == SimStatus.Won ? "pass  " + c.Ticks + " ticks" : "FAIL  " + c.Failure));
            }
            if (!ev.Passed) return 1;
            Console.WriteLine("Score: " + ev.Score);
            return 0;
        }

        static void Report(Failure f)
        {
            Console.WriteLine("FAILED: " + f);
            foreach (var e in f.WaitGraph) Console.WriteLine("  " + e);
        }

        static string Option(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }
    }
}
