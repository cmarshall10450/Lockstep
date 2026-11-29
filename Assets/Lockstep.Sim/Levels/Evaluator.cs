using System.Collections.Generic;

namespace Lockstep.Sim
{
    /// <summary>The three leaderboard metrics. Lower is better for all of them.</summary>
    public readonly struct Score
    {
        /// <summary>Ticks taken by the slowest visible test case.</summary>
        public readonly int Cycles;
        /// <summary>Total instructions across all robots.</summary>
        public readonly int Size;
        /// <summary>Robots that have any code.</summary>
        public readonly int Crew;

        public Score(int cycles, int size, int crew)
        {
            Cycles = cycles;
            Size = size;
            Crew = crew;
        }

        public override string ToString() => Cycles + " cycles, " + Size + " instructions, " + Crew + " robot(s)";
    }

    public sealed class CaseResult
    {
        public TestCase Case;
        public SimStatus Status;
        public int Ticks;
        public Failure Failure;
    }

    public sealed class Evaluation
    {
        public bool Passed;
        public CaseResult[] Cases;
        /// <summary>Only meaningful when Passed.</summary>
        public Score Score;

        public CaseResult FirstFailure
        {
            get
            {
                foreach (var c in Cases)
                    if (c.Status != SimStatus.Won) return c;
                return null;
            }
        }
    }

    public static class Evaluator
    {
        /// <summary>Visible case seeds are derived from the level id, so every player sees the same cases.</summary>
        public static ulong CaseSeed(LevelDef level, int index) => XorShift.Hash(level.Id, index);

        public static TestCase VisibleCase(LevelDef level, int index) =>
            TestCase.Build(level, index, CaseSeed(level, index), false);

        public static TestCase HiddenCase(LevelDef level, ulong seed) =>
            TestCase.Build(level, level.TestCount, seed, true);

        public static CaseResult Run(LevelDef level, TestCase testCase, CompiledSolution solution)
        {
            var sim = new Simulation(level, testCase, solution);
            sim.Run();
            return new CaseResult { Case = testCase, Status = sim.Status, Ticks = sim.State.Tick, Failure = sim.Failure };
        }

        /// <summary>
        /// Runs every visible case plus one hidden case. The hidden case stops solutions that are
        /// hard-coded to the visible timings; the caller picks its seed (random on submit, fixed in tests).
        /// </summary>
        public static Evaluation Evaluate(LevelDef level, CompiledSolution solution, ulong hiddenSeed)
        {
            var results = new List<CaseResult>();
            for (int i = 0; i < level.TestCount; i++) results.Add(Run(level, VisibleCase(level, i), solution));
            results.Add(Run(level, HiddenCase(level, hiddenSeed), solution));

            bool passed = true;
            int cycles = 0;
            foreach (var r in results)
            {
                if (r.Status != SimStatus.Won) passed = false;
                if (!r.Case.Hidden && r.Ticks > cycles) cycles = r.Ticks;
            }

            return new Evaluation
            {
                Passed = passed,
                Cases = results.ToArray(),
                Score = new Score(cycles, solution.Size, solution.Crew),
            };
        }
    }
}
