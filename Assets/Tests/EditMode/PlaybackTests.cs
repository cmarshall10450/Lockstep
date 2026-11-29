using System;
using System.IO;
using System.Linq;
using Lockstep.Playback;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class PlaybackTests
    {
        static PlaybackController Delivery()
        {
            var level = TestUtil.LoadLevel("01-delivery");
            var pb = new PlaybackController(level);
            var text = File.ReadAllText(Path.Combine(TestUtil.SolutionsDir, "01-delivery.lks"));
            Assert.That(pb.Run(Solution.Parse(text), 0), Is.True);
            return pb;
        }

        [Test]
        public void RunSimulatesTheWholeCaseUpFront()
        {
            var pb = Delivery();
            Assert.That(pb.HasRun, Is.True);
            Assert.That(pb.Playing, Is.True);
            Assert.That(pb.LastTick, Is.EqualTo(7));
            Assert.That(pb.Time, Is.EqualTo(0));
        }

        [Test]
        public void CompileErrorsMeanNoRun()
        {
            var pb = new PlaybackController(TestUtil.LoadLevel("01-delivery"));
            Assert.That(pb.Run(new Solution("FLY"), 0), Is.False);
            Assert.That(pb.HasRun, Is.False);
            Assert.That(pb.Compiled.HasErrors, Is.True);
        }

        [Test]
        public void RobotsMoveSmoothlyBetweenFrames()
        {
            var pb = Delivery();
            pb.Seek(0.5); // tick 0 is MOVE W from (2,1) to (1,1)
            Assert.That(pb.RobotPosition(0).X, Is.EqualTo(1.5f));
            Assert.That(pb.RobotPosition(0).Y, Is.EqualTo(1f));
        }

        [Test]
        public void UpdatePlaysAtTheSetSpeedAndStopsAtTheEnd()
        {
            var pb = Delivery();
            pb.TicksPerSecond = 4;
            pb.Update(0.5);
            Assert.That(pb.Time, Is.EqualTo(2));
            pb.Update(10);
            Assert.That(pb.Time, Is.EqualTo(7));
            Assert.That(pb.Playing, Is.False);
            Assert.That(pb.AtEnd, Is.True);
            Assert.That(pb.OutcomeText(), Is.EqualTo("Solved in 7 ticks"));
        }

        [Test]
        public void SteppingSnapsToWholeTicks()
        {
            var pb = Delivery();
            pb.Seek(2.3);
            pb.StepForward();
            Assert.That(pb.Time, Is.EqualTo(3));
            Assert.That(pb.Playing, Is.False);
            pb.StepBack();
            Assert.That(pb.Time, Is.EqualTo(2));
            pb.StepBack();
            Assert.That(pb.Time, Is.EqualTo(1));
            pb.Seek(-5);
            pb.StepBack();
            Assert.That(pb.Time, Is.EqualTo(0));
        }

        [Test]
        public void TogglePlayAtTheEndRestarts()
        {
            var pb = Delivery();
            pb.Seek(99);
            pb.Playing = false;
            pb.TogglePlay();
            Assert.That(pb.Time, Is.EqualTo(0));
            Assert.That(pb.Playing, Is.True);
        }

        [Test]
        public void CratesWaitAtTheInputThenFollowTheCarrier()
        {
            var pb = Delivery();
            pb.Seek(0);
            Assert.That(pb.WaitingAt(0), Is.EqualTo(1));
            var atInput = pb.Crates().Single();
            Assert.That(atInput.Place, Is.EqualTo(CratePlace.Input));
            Assert.That(atInput.Value, Is.EqualTo(7));

            pb.Seek(2.25); // grabbed on tick 1; moving east from (1,1) to (2,1) during tick 2
            Assert.That(pb.WaitingAt(0), Is.EqualTo(0));
            var carried = pb.Crates().Single();
            Assert.That(carried.Place, Is.EqualTo(CratePlace.Carried));
            Assert.That(carried.Carrier, Is.EqualTo(0));
            Assert.That(carried.Pos.X, Is.EqualTo(1.25f));

            pb.Seek(7);
            Assert.That(pb.Crates(), Is.Empty, "delivered crates disappear");
        }

        [Test]
        public void FloorCratesShowAtTheirTile()
        {
            var level = TestUtil.LoadLevel("06-rush-hour");
            var pb = new PlaybackController(level);
            pb.Run(Solution.Parse(File.ReadAllText(Path.Combine(TestUtil.SolutionsDir, "06-rush-hour.lks"))), 0);
            pb.Seek(6); // robot 1 dropped on the handoff tile during tick 5
            Assert.That(pb.Crates().Any(c => c.Place == CratePlace.Floor && c.Pos.X == 4f), Is.True);
            Assert.That(pb.DescribeSync(), Does.StartWith("ready="));
        }

        [Test]
        public void FailuresAreReportedAtTheEnd()
        {
            var level = TestUtil.LoadLevel("07-ping-pong");
            var pb = new PlaybackController(level);
            pb.Run(Solution.Parse(File.ReadAllText(Path.Combine(TestUtil.SolutionsDir, "07-ping-pong.no-prime.lks"))), 0);
            Assert.That(pb.ShowingFailure, Is.False);
            Assert.That(pb.OutcomeText(), Is.Empty, "no spoilers before the end");
            pb.Seek(pb.LastTick);
            Assert.That(pb.ShowingFailure, Is.True);
            Assert.That(pb.OutcomeText(), Does.StartWith("Deadlock at tick"));
            Assert.That(pb.OutcomeText(), Does.Contain("Robot 2 waits for signal 'ready'"));
            Assert.That(pb.DescribeRobot(1), Is.EqualTo("line 2 AWAIT  waiting for signal"));
            Assert.That(pb.RobotLine(1), Is.EqualTo(2));
        }

        [Test]
        public void LibraryLoadsEveryLevelInOrder()
        {
            var entries = LevelLibrary.LoadAll(TestUtil.LevelsDir);
            Assert.That(entries.Select(e => e.Level.Id), Is.EqualTo(TestUtil.LevelIds));
            Assert.That(entries.All(e => e.Error == null), Is.True);
        }

        [Test]
        public void LibraryKeepsBrokenLevelsWithTheirError()
        {
            string dir = TempDir();
            File.WriteAllText(Path.Combine(dir, "bad.txt"), "title: no id\nmap:\n#1#\n");
            var entry = LevelLibrary.LoadAll(dir).Single();
            Assert.That(entry.Level, Is.Null);
            Assert.That(entry.Error, Does.Contain("Missing 'id'"));
        }

        [Test]
        public void SolutionStorePadsStartersAndRoundTrips()
        {
            var level = TestUtil.LoadLevel("05-handoff");
            var store = new SolutionStore(TempDir());
            var fresh = store.Load(level);
            Assert.That(fresh.Sources.Count, Is.EqualTo(2));
            Assert.That(fresh.Sources[1], Does.StartWith("; robot 2"));

            fresh.Sources[0] = "MOVE W\nGRAB";
            store.Save(level.Id, fresh);
            Assert.That(store.Load(level).Sources[0], Is.EqualTo("MOVE W\nGRAB"));
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "lockstep-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
