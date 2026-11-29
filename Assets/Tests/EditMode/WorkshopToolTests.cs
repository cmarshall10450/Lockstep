using System.Linq;
using Lockstep.Playback;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    /// <summary>The playback data behind the workshop tools: random cases, live waits, robot lanes, line lookups.</summary>
    public class WorkshopToolTests
    {
        static PlaybackController Run(string[] code, string map = TestUtil.Room, string extra = "input A: values 1\noutput Z: accept all")
        {
            var pb = new PlaybackController(TestUtil.Level(map, extra));
            Assert.That(pb.Run(new Solution(code), 0), Is.True);
            return pb;
        }

        [Test]
        public void RandomCasesUseTheGivenSeed()
        {
            var level = TestUtil.LoadLevel("06-rush-hour");
            var pb = new PlaybackController(level);
            var solution = Solution.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(TestUtil.SolutionsDir, "06-rush-hour.lks")));
            Assert.That(pb.RunRandom(solution, 12345), Is.True);
            Assert.That(pb.Seed, Is.EqualTo(12345UL));
            Assert.That(pb.CaseIndex, Is.EqualTo(-1));
            Assert.That(pb.Sim.Status, Is.EqualTo(SimStatus.Won));
        }

        [Test]
        public void WaitsDescribeLocksAndHolders()
        {
            var pb = Run(new[] { "LOCK m\nWAIT 5", "WAIT 1\nLOCK m" });
            pb.Seek(1.2);
            Assert.That(pb.DescribeWaits(), Is.EqualTo(new[] { "Robot 2 waits for lock 'm' (held by robot 1)" }));
            pb.Seek(0.2);
            Assert.That(pb.DescribeWaits(), Is.Empty);
        }

        [Test]
        public void LanesShowMovingWorkingWaitingAndHalted()
        {
            var pb = Run(new[] { "MOVE S\nWAIT 1\nAWAIT go", "WAIT 2\nSIGNAL go" });
            LaneState[] lane = pb.Lanes()[0];
            // The signal sent on tick 2 lands on tick 3, so robot 1 waits for exactly one tick.
            Assert.That(lane.Take(4), Is.EqualTo(new[] { LaneState.Moving, LaneState.Working, LaneState.Waiting, LaneState.Working }));
            Assert.That(pb.Lanes()[1].Last(), Is.EqualTo(LaneState.Halted));
        }

        [Test]
        public void LineAtFollowsThePc()
        {
            var pb = Run(new[] { "MOVE S\nMOVE N\nMOVE S" });
            Assert.That(Enumerable.Range(0, 3).Select(f => pb.LineAt(f, 0)), Is.EqualTo(new[] { 1, 2, 3 }));
        }
    }
}
