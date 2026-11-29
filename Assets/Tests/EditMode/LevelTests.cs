using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class LevelTests
    {
        static IEnumerable<string> Levels => TestUtil.LevelIds;

        [TestCaseSource(nameof(Levels))]
        public void LevelParsesAndIdMatchesFileName(string id)
        {
            var level = TestUtil.LoadLevel(id);
            Assert.That(level.Id, Is.EqualTo(id));
            Assert.That(level.Title, Is.Not.Empty);
            Assert.That(level.Inputs, Is.Not.Empty);
            Assert.That(level.Outputs, Is.Not.Empty);
        }

        /// <summary>Every level must be solvable, against many hidden seeds, not just the visible cases.</summary>
        [TestCaseSource(nameof(Levels))]
        public void ReferenceSolutionPasses(string id)
        {
            var level = TestUtil.LoadLevel(id);
            var solution = TestUtil.LoadSolution(level, id);
            for (ulong seed = 1; seed <= 25; seed++)
            {
                var ev = Evaluator.Evaluate(level, solution, seed);
                var failed = ev.FirstFailure;
                Assert.That(ev.Passed, Is.True,
                    failed == null ? "" : "seed " + seed + ", case " + failed.Case.Index + ": " + failed.Failure);
            }
        }

        /// <summary>
        /// Every target is proven: some solution in Solutions (the reference, or extra files
        /// named &lt;id&gt;.&lt;anything&gt;.lks) meets it. Targets can be tight, never impossible.
        /// </summary>
        [TestCaseSource(nameof(Levels))]
        public void TargetsAreSetAndMetByAKnownSolution(string id)
        {
            var level = TestUtil.LoadLevel(id);
            Assert.That(level.Par.Cycles > 0 && level.Par.Size > 0 && level.Par.Crew > 0, Is.True, "every level needs cycles, size and crew targets");
            int cycles = int.MaxValue, size = int.MaxValue, crew = int.MaxValue;
            foreach (string file in System.IO.Directory.GetFiles(TestUtil.SolutionsDir, id + "*.lks"))
            {
                string name = System.IO.Path.GetFileNameWithoutExtension(file);
                if (name != id && !name.StartsWith(id + ".", System.StringComparison.Ordinal)) continue;
                var compiled = CompiledSolution.Compile(level, Solution.Parse(System.IO.File.ReadAllText(file)));
                var ev = Evaluator.Evaluate(level, compiled, 1);
                if (!ev.Passed) continue;
                cycles = System.Math.Min(cycles, ev.Score.Cycles);
                size = System.Math.Min(size, ev.Score.Size);
                crew = System.Math.Min(crew, ev.Score.Crew);
            }
            Assert.That(cycles, Is.LessThanOrEqualTo(level.Par.Cycles), "cycles target");
            Assert.That(size, Is.LessThanOrEqualTo(level.Par.Size), "size target");
            Assert.That(crew, Is.LessThanOrEqualTo(level.Par.Crew), "crew target");
        }

        [Test]
        public void ScoreForTheFirstLevel()
        {
            var level = TestUtil.LoadLevel("01-delivery");
            var ev = Evaluator.Evaluate(level, TestUtil.LoadSolution(level, "01-delivery"), 1);
            Assert.That(ev.Score.Cycles, Is.EqualTo(7));
            Assert.That(ev.Score.Size, Is.EqualTo(4), "MOVE E 4 counts once");
            Assert.That(ev.Score.Crew, Is.EqualTo(1));
        }

        // ---- the lesson each level is built around ----

        [Test]
        public void Crossroads_WithoutWaitingTheRobotsCrash()
        {
            var level = TestUtil.LoadLevel("04-crossroads");
            var result = Evaluator.Run(level, Evaluator.VisibleCase(level, 0), TestUtil.LoadSolution(level, "04-crossroads.no-wait"));
            Assert.That(result.Failure.Kind, Is.EqualTo(FailureKind.Collision));
            Assert.That(result.Failure.Position, Is.EqualTo(new Int2(3, 2)), "they meet in the middle of the crossing");
        }

        /// <summary>
        /// The core design beat: a handoff timed with WAIT works in Handoff and passes Rush Hour's
        /// first case, then breaks once crate arrival times vary. Only SIGNAL/AWAIT survives.
        /// </summary>
        [Test]
        public void RushHour_TimingWithWaitBreaksWhenArrivalsVary()
        {
            var handoff = TestUtil.LoadLevel("05-handoff");
            var rush = TestUtil.LoadLevel("06-rush-hour");
            Assert.That(Evaluator.Evaluate(handoff, TestUtil.LoadSolution(handoff, "05-handoff"), 1).Passed, Is.True);

            var waitBased = TestUtil.LoadSolution(rush, "05-handoff");
            Assert.That(Evaluator.Run(rush, Evaluator.VisibleCase(rush, 0), waitBased).Status, Is.EqualTo(SimStatus.Won),
                "case 0 has no jitter, so the first run looks fine");

            var jittered = Enumerable.Range(1, rush.TestCount - 1)
                .Select(i => Evaluator.Run(rush, Evaluator.VisibleCase(rush, i), waitBased));
            Assert.That(jittered.Any(r => r.Status == SimStatus.Failed), Is.True);
        }

        [Test]
        public void PingPong_WithoutPrimingTheSignalItDeadlocks()
        {
            var level = TestUtil.LoadLevel("07-ping-pong");
            var result = Evaluator.Run(level, Evaluator.VisibleCase(level, 0), TestUtil.LoadSolution(level, "07-ping-pong.no-prime"));
            Assert.That(result.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            Assert.That(result.Failure.WaitGraph.Select(e => e.Resource), Is.EquivalentTo(new[] { "signal 'free'", "signal 'ready'" }));
        }

        [Test]
        public void Bridge_WithoutTheLockRobotsCollide()
        {
            var level = TestUtil.LoadLevel("08-one-lane-bridge");
            var text = System.IO.File.ReadAllText(System.IO.Path.Combine(TestUtil.SolutionsDir, "08-one-lane-bridge.lks"));
            var unlocked = string.Join("\n", text.Split('\n').Where(l => !l.Contains("LOCK")));
            var compiled = CompiledSolution.Compile(level, Solution.Parse(unlocked));
            var result = Evaluator.Run(level, Evaluator.VisibleCase(level, 0), compiled);
            Assert.That(result.Failure.Kind, Is.EqualTo(FailureKind.Collision));
        }
    }
}
