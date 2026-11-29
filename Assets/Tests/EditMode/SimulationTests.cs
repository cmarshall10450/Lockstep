using System.Linq;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class SimulationTests
    {
        static LevelDef Room() => TestUtil.Level(TestUtil.Room);

        // ---- signals ----

        [Test]
        public void SignalIsVisibleOnTheNextTick()
        {
            var sim = TestUtil.Sim(Room(), "SIGNAL go", "AWAIT go\nMOVE S");
            sim.Step();
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(0), "same-tick signal must not wake the waiter");
            Assert.That(sim.State.Robots[1].Blocked, Is.EqualTo(BlockReason.Signal));
            Assert.That(sim.State.Semaphores[0], Is.EqualTo(1));
            sim.Step();
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(1));
            Assert.That(sim.State.Semaphores[0], Is.EqualTo(0));
        }

        [Test]
        public void SignalsCount()
        {
            var sim = TestUtil.Sim(Room(), "SIGNAL go\nSIGNAL go", "AWAIT go\nAWAIT go\nMOVE S");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(2));
            Assert.That(sim.State.Semaphores[0], Is.EqualTo(0));
        }

        [Test]
        public void LongestWaiterGetsTheSignal()
        {
            var sim = TestUtil.Sim(Room(), "WAIT 2\nSIGNAL go", "AWAIT go\nMOVE S", "WAIT 1\nAWAIT go\nMOVE S");
            TestUtil.Steps(sim, 4);
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(1), "robot 2 has waited since tick 0");
            Assert.That(sim.State.Robots[2].Pc, Is.EqualTo(1), "robot 3 is still on AWAIT");
            Assert.That(sim.State.Robots[2].Blocked, Is.EqualTo(BlockReason.Signal));
        }

        [Test]
        public void TiesGoToTheLowerRobotNumber()
        {
            var sim = TestUtil.Sim(Room(), "WAIT 1\nSIGNAL go", "AWAIT go\nMOVE S", "AWAIT go\nMOVE S");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(1));
            Assert.That(sim.State.Robots[2].Pc, Is.EqualTo(0));
        }

        // ---- locks ----

        [Test]
        public void LockIsMutuallyExclusiveAndReleasesNextTick()
        {
            var sim = TestUtil.Sim(Room(), "LOCK m\nWAIT 3\nUNLOCK m", "LOCK m\nMOVE S");
            sim.Step();
            Assert.That(sim.State.LockHolders[0], Is.EqualTo(0));
            Assert.That(sim.State.Robots[1].Blocked, Is.EqualTo(BlockReason.Lock));
            TestUtil.Steps(sim, 4); // WAIT x3, UNLOCK
            Assert.That(sim.State.LockHolders[0], Is.EqualTo(-1));
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(0), "the released lock isn't grabbable until the next tick");
            sim.Step();
            Assert.That(sim.State.LockHolders[0], Is.EqualTo(1));
            Assert.That(sim.State.Robots[1].Pc, Is.EqualTo(1));
        }

        [Test]
        public void UnlockWithoutHoldingIsAnError()
        {
            var sim = TestUtil.Sim(Room(), "MOVE S\nUNLOCK m");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.RuntimeError));
            Assert.That(sim.Failure.Lines, Is.EqualTo(new[] { 2 }));
            Assert.That(sim.Failure.Tick, Is.EqualTo(1));
        }

        [Test]
        public void LockingTwiceIsAnError()
        {
            var sim = TestUtil.Sim(Room(), "LOCK m\nLOCK m");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.RuntimeError));
        }

        // ---- deadlock ----

        [Test]
        public void CircularSignalWaitIsADeadlock()
        {
            var sim = TestUtil.Sim(Room(), "AWAIT a\nSIGNAL b", "AWAIT b\nSIGNAL a");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            Assert.That(sim.Failure.Tick, Is.EqualTo(0));
            Assert.That(sim.Failure.WaitGraph.Select(e => e.Resource), Is.EqualTo(new[] { "signal 'a'", "signal 'b'" }));
        }

        [Test]
        public void LockOrderInversionIsADeadlockWithHolders()
        {
            var sim = TestUtil.Sim(Room(), "LOCK x\nLOCK y", "LOCK y\nLOCK x");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            var edges = sim.Failure.WaitGraph;
            Assert.That(edges[0].Holder, Is.EqualTo(1), "robot 1 waits on y, held by robot 2");
            Assert.That(edges[1].Holder, Is.EqualTo(0));
        }

        [Test]
        public void WaitingOnAnInputWithMoreCratesComingIsNotADeadlock()
        {
            var level = TestUtil.Level("#A1Z#", "input A: values 1; start 10\noutput Z: accept all");
            var sim = TestUtil.Sim(level, "MOVE W\nGRAB\nMOVE E\nMOVE E\nDROP");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won));
            Assert.That(sim.State.Tick, Is.EqualTo(14));
        }

        // ---- crates ----

        [Test]
        public void GrabBlocksUntilTheCrateArrives()
        {
            var level = TestUtil.Level("#A1Z#", "input A: values 4 8; gap 12\noutput Z: accept all");
            var sim = TestUtil.Sim(level, "MOVE W\nloop:\nGRAB\nMOVE E\nMOVE E\nDROP\nMOVE W\nMOVE W\nJMP loop");
            // t0 W, t1 GRAB, t2 E, t3 E, t4 DROP, t5 W, t6 W, t7 JMP, t8..t11 GRAB blocked, t12 GRAB
            TestUtil.Steps(sim, 9);
            Assert.That(sim.State.Delivered, Is.EqualTo(1));
            Assert.That(sim.State.Robots[0].Blocked, Is.EqualTo(BlockReason.Input));
            Assert.That(sim.State.Robots[0].IsHolding, Is.False);
            TestUtil.Steps(sim, 4);
            Assert.That(sim.State.Robots[0].IsHolding, Is.True);
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won));
            Assert.That(sim.State.Tick, Is.EqualTo(16));
        }

        [Test]
        public void OutputRejectsFilteredValues()
        {
            var level = TestUtil.Level("#A1Z#", "input A: values 4 8\noutput Z: accept <5");
            var sim = TestUtil.Sim(level, "MOVE W\nloop:\nGRAB\nMOVE E\nMOVE E\nDROP\nMOVE W\nMOVE W\nJMP loop");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.WrongOutput));
            Assert.That(sim.Failure.Message, Does.Contain("only accepts <5"));
            Assert.That(sim.State.Delivered, Is.EqualTo(1));
        }

        [Test]
        public void OrderedOutputRejectsOutOfOrderCrates()
        {
            var level = TestUtil.Level("#A1Z2B#", "input A: values 1\ninput B: values 2\noutput Z: ordered");
            var sim = TestUtil.Sim(level,
                "MOVE W\nGRAB\nWAIT 3\nMOVE E\nMOVE E\nDROP",
                "MOVE E\nGRAB\nMOVE W\nMOVE W\nDROP\nMOVE E");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.WrongOutput), sim.Failure.ToString());
            Assert.That(sim.Failure.Robots, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void CratesCanBeHandedOffOnTheFloor()
        {
            var level = TestUtil.Level("#A1.2Z#", "input A: values 5\noutput Z: accept all");
            var sim = TestUtil.Sim(level,
                "MOVE W\nGRAB\nMOVE E\nDROP\nMOVE W\nSIGNAL ok",
                "AWAIT ok\nMOVE W\nMOVE W\nGRAB\nMOVE E\nMOVE E\nMOVE E\nDROP");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
        }

        [TestCase("GRAB", "no crate here")]
        [TestCase("DROP", "without carrying")]
        [TestCase("MOVE W\nGRAB\nGRAB", "already carrying")]
        [TestCase("MOVE W\nGRAB\nDROP", "onto an input")]
        [TestCase("MOVE W\nGRAB\nMOVE E\nDROP\nMOVE W\nGRAB\nMOVE E\nDROP", "onto another crate")]
        public void CrateRuntimeErrors(string program, string expected)
        {
            var level = TestUtil.Level("#A1.Z#", "input A: values 1 2\noutput Z: accept all");
            var sim = TestUtil.Sim(level, program);
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.RuntimeError));
            Assert.That(sim.Failure.Message, Does.Contain(expected));
        }

        [Test]
        public void JifReadsTheHeldValue()
        {
            var level = TestUtil.Level("#Y1AZ#", "input A: values 3 7\noutput Z: accept >5\noutput Y: accept <6");
            var sim = TestUtil.Sim(level,
                "loop:\nMOVE E\nGRAB\nMOVE W\nJIF >5 big\nMOVE W\nDROP\nMOVE E\nJMP loop\nbig:\nMOVE E\nMOVE E\nDROP\nMOVE W\nMOVE W\nJMP loop");
            // "big" walks back over A to Z; A is walkable.
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
        }

        // ---- timing and termination ----

        [Test]
        public void WaitTakesExactlyNTicks()
        {
            var sim = TestUtil.Sim(Room(), "WAIT 3\nMOVE S");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.State.Robots[0].Pc, Is.EqualTo(1));
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(1, 1)));
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(1, 2)));
        }

        [Test]
        public void InfiniteLoopTimesOut()
        {
            var level = TestUtil.Level(TestUtil.Room, tickLimit: 20);
            var sim = TestUtil.Sim(level, "l: WAIT 1\nJMP l");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Timeout));
            Assert.That(sim.State.Tick, Is.EqualTo(20));
        }

        [Test]
        public void AllRobotsHaltingEarlyIsStalled()
        {
            var sim = TestUtil.Sim(Room(), "MOVE S\nHALT", "", "");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Stalled));
        }

        // ---- history and determinism ----

        [Test]
        public void HistoryHasAnIndependentSnapshotPerTick()
        {
            var level = TestUtil.LoadLevel("06-rush-hour");
            var sim = new Simulation(level, Evaluator.VisibleCase(level, 1), TestUtil.LoadSolution(level, "06-rush-hour"), recordHistory: true);
            sim.Run();
            Assert.That(sim.History.Count, Is.EqualTo(sim.State.Tick + 1));
            Assert.That(sim.History[0].Robots[0].Pos, Is.EqualTo(level.RobotStarts[0]));
            Assert.That(sim.History[0].Delivered, Is.EqualTo(0));
            Assert.That(sim.History[sim.History.Count - 1].Delivered, Is.EqualTo(5));
        }

        [Test]
        public void SameSeedSameResult()
        {
            var level = TestUtil.LoadLevel("08-one-lane-bridge");
            var solution = TestUtil.LoadSolution(level, "08-one-lane-bridge");
            for (ulong seed = 1; seed <= 5; seed++)
            {
                var a = Evaluator.Run(level, Evaluator.HiddenCase(level, seed), solution);
                var b = Evaluator.Run(level, Evaluator.HiddenCase(level, seed), solution);
                Assert.That(a.Ticks, Is.EqualTo(b.Ticks));
            }
        }
    }
}
