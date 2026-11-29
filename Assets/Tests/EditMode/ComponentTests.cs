using System.Linq;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    /// <summary>Shelves, doors and plates, assemblers, tool racks, presses, and reaching with GRAB d / DROP d.</summary>
    public class ComponentTests
    {
        static string Graph(Simulation sim) => string.Join("\n", sim.Failure.WaitGraph.Select(e => e.ToString()));

        // ---- parsing ----

        [Test]
        public void ParsesEveryComponent()
        {
            var level = TestUtil.Level(
                "#########\n#1SdD.P.#\n#.M.H...#\n#A#####Z#\n#########",
                "input A: values 1; batch 2\noutput Z: accept all; tools hammer\nshelf S: capacity 3; stack\ndoor D:\n" +
                "assembler M: from W E; time 4; add 1\nrack H: tool hammer\npress P: period 5; down 2");
            Assert.That(level.Shelves[0].Capacity, Is.EqualTo(3));
            Assert.That(level.Shelves[0].Stack, Is.True);
            Assert.That(level.Doors[0].Plates, Is.EqualTo(new[] { new Int2(3, 1) }));
            Assert.That(level.Machines[0].Bays, Is.EqualTo(new[] { Dir.W, Dir.E }));
            Assert.That(level.Machines[0].Time, Is.EqualTo(4));
            Assert.That(level.Racks[0].Tool, Is.EqualTo("hammer"));
            Assert.That(level.Presses[0].Period, Is.EqualTo(5));
            Assert.That(level.Outputs[0].Tools, Is.EqualTo(new[] { "hammer" }));
            Assert.That(level.Inputs[0].Batch, Is.EqualTo(2));
            Assert.That(level.TileAt(new Int2(3, 1)), Is.EqualTo(TileKind.Plate));
            Assert.That(level.IsSolid(new Int2(2, 1)), Is.True, "shelf");
            Assert.That(level.IsSolid(new Int2(6, 1)), Is.False, "press");
        }

        [TestCase("#1D.#\n#A.Z#", "door D:", "has no plates")]
        [TestCase("#1d.#\n#A.Z#", "", "no 'door D'")]
        [TestCase("#1H.#\n#A.Z#", "rack H: tool hammer\nrack J: tool hammer", "not on the map")]
        [TestCase("#1M.#\n#A.Z#", "assembler M: time 2", "needs 'from")]
        [TestCase("#1P.#\n#A.Z#", "press P: period 3; down 3", "at least one tick")]
        public void RejectsBadComponents(string map, string decls, string message)
        {
            var ex = Assert.Throws<LevelFormatException>(() => TestUtil.Level(map, "input A: values 1\noutput Z: accept all\n" + decls));
            Assert.That(ex.Message, Does.Contain(message));
        }

        [Test]
        public void ToolsMustBeOnARack()
        {
            var ex = Assert.Throws<LevelFormatException>(() => TestUtil.Level("#1.#\n#AZ#", "input A: values 1\noutput Z: accept all; tools saw"));
            Assert.That(ex.Message, Does.Contain("No rack holds"));
        }

        [Test]
        public void BatchesArriveTogether()
        {
            var level = TestUtil.Level("#1A#\n#.Z#", "input A: values 1 2 3 4; batch 2; gap 5\noutput Z: accept all");
            var spawns = Evaluator.VisibleCase(level, 0).Spawns[0];
            Assert.That(spawns.Select(s => s.Tick), Is.EqualTo(new[] { 0, 0, 5, 5 }));
        }

        // ---- reaching ----

        [Test]
        public void ReachingGrabsFromAnInputAndDeliversToAnOutput()
        {
            var level = TestUtil.Level("#####\n#A1Z#\n#####", "input A: values 4\noutput Z: accept all");
            var sim = TestUtil.Sim(level, "GRAB W\nDROP E");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
            Assert.That(sim.State.Tick, Is.EqualTo(2));
        }

        [Test]
        public void TwoRobotsShareOneInput()
        {
            var level = TestUtil.Level("#####\n#1A2#\n##Z##\n#####", "input A: values 4 7; batch 2\noutput Z: accept all");
            var sim = TestUtil.Sim(level, "GRAB E", "GRAB W");
            sim.Step();
            Assert.That(sim.State.Robots[0].Held, Is.EqualTo(0), "ties go to the lower robot number");
            Assert.That(sim.State.Robots[1].Held, Is.EqualTo(1));
        }

        [Test]
        public void OnlyArrivedCratesAreShared()
        {
            var level = TestUtil.Level("#####\n#1A2#\n##Z##\n#####", "input A: values 4 7; gap 3\noutput Z: accept all");
            var sim = TestUtil.Sim(level, "WAIT 1\nGRAB E", "GRAB W");
            TestUtil.Steps(sim, 2);
            Assert.That(sim.State.Robots[1].Held, Is.EqualTo(0), "robot 2 has waited longest");
            Assert.That(sim.State.Robots[0].Blocked, Is.EqualTo(BlockReason.Input));
        }

        [Test]
        public void ReachingIntoNothingIsAnError()
        {
            var sim = TestUtil.Sim(TestUtil.Level(TestUtil.Room), "GRAB S");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.RuntimeError));
            Assert.That(sim.Failure.Message, Does.Contain("no input, shelf or assembler"));
        }

        // ---- shelves ----

        const string ShelfMap = "#######\n#A1S2Z#\n#######";

        [Test]
        public void ShelfPassesCratesBetweenRobots()
        {
            var level = TestUtil.Level(ShelfMap, "input A: values 5 6 7\noutput Z: accept all; ordered\nshelf S: capacity 1");
            var sim = TestUtil.Sim(level,
                "REPEAT 3\n  MOVE W\n  GRAB\n  MOVE E\n  DROP E\nEND",
                "REPEAT 3\n  GRAB W\n  MOVE E\n  DROP\n  MOVE W\nEND");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
        }

        [Test]
        public void FullShelfMakesTheDropperWait()
        {
            var level = TestUtil.Level(ShelfMap, "input A: values 5 6\noutput Z: accept all\nshelf S: capacity 1");
            var sim = TestUtil.Sim(level, "REPEAT 2\n  MOVE W\n  GRAB\n  MOVE E\n  DROP E\nEND", "WAIT 20");
            TestUtil.Steps(sim, 8);
            Assert.That(sim.State.Robots[0].Blocked, Is.EqualTo(BlockReason.Shelf));
            Assert.That(sim.State.Shelves[0].Count, Is.EqualTo(1));
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            Assert.That(Graph(sim), Does.Contain("room on shelf S, which is full"));
        }

        [Test]
        public void StackShelfGivesTheNewestCrateFirst()
        {
            var level = TestUtil.Level(ShelfMap, "input A: values 5 6\noutput Z: accept all\nshelf S: capacity 2; stack");
            var sim = TestUtil.Sim(level, "REPEAT 2\n  MOVE W\n  GRAB\n  MOVE E\n  DROP E\nEND", "WAIT 8\nGRAB W");
            TestUtil.Steps(sim, 9);
            Assert.That(sim.CrateValue(sim.State.Robots[1].Held), Is.EqualTo(6));
        }

        [Test]
        public void AGrabNeverSeesASameTickDrop()
        {
            var level = TestUtil.Level(ShelfMap, "input A: values 5\noutput Z: accept all\nshelf S: capacity 1");
            var sim = TestUtil.Sim(level, "MOVE W\nGRAB\nMOVE E\nDROP E", "WAIT 3\nGRAB W");
            TestUtil.Steps(sim, 4);
            Assert.That(sim.State.Shelves[0].Count, Is.EqualTo(1));
            Assert.That(sim.State.Robots[1].Held, Is.EqualTo(-1));
            Assert.That(sim.State.Robots[1].Blocked, Is.EqualTo(BlockReason.Shelf));
            sim.Step();
            Assert.That(sim.State.Robots[1].Held, Is.EqualTo(0));
        }

        [Test]
        public void ShelvesAreSolid()
        {
            var level = TestUtil.Level(ShelfMap, "input A: values 5\noutput Z: accept all\nshelf S: capacity 1");
            var sim = TestUtil.Sim(level, "MOVE E");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("drove into a shelf"));
        }

        // ---- doors and plates ----

        const string DoorMap = "######\n#1.D.#\n#2d###\n######\n#A##Z#\n######";

        static LevelDef DoorLevel() => TestUtil.Level(DoorMap, "input A: values 1\noutput Z: accept all\ndoor D:");

        [Test]
        public void ClosedDoorIsAWall()
        {
            var sim = TestUtil.Sim(DoorLevel(), "MOVE E 2");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Collision));
            Assert.That(sim.Failure.Message, Does.Contain("closed door"));
        }

        [Test]
        public void PlateOpensTheDoorAndItStaysOpenWhileOccupied()
        {
            var sim = TestUtil.Sim(DoorLevel(), "MOVE E 3", "MOVE E\nMOVE W\nWAIT 5");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.Status, Is.EqualTo(SimStatus.Running), sim.Failure?.ToString());
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(4, 1)), "robot 2 left the plate as robot 1 entered the doorway");
        }

        [Test]
        public void DoorOpensOnlyFromTheNextTick()
        {
            // Robot 2 steps onto the plate in the same tick robot 1 drives at the door.
            var sim = TestUtil.Sim(DoorLevel(), "MOVE E 2", "WAIT 1\nMOVE E\nWAIT 5");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("closed door"));
            Assert.That(sim.Failure.Tick, Is.EqualTo(1));
        }

        [Test]
        public void BlockedSeesAClosedDoorAndOnSeesThePlate()
        {
            // Robot 2 only reaches the plate at the end of tick 1, so the door is shut when robot 1 looks.
            var sim = TestUtil.Sim(DoorLevel(), "MOVE E\nJIF BLOCKED E shut\nHALT\nshut: WAIT 3", "WAIT 1\nMOVE E\nJIF ON D yes\nHALT\nyes: WAIT 3");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(4));
            Assert.That(sim.CurrentInstr(1).Value.Line, Is.EqualTo(5));
        }

        [Test]
        public void CantDropInADoorway()
        {
            var sim = TestUtil.Sim(DoorLevel(), "MOVE E\nWAIT 1\nMOVE E\nDROP", "MOVE E\nWAIT 9");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.RuntimeError));
        }

        // ---- assemblers ----

        const string MachineMap = "#######\n#A1M2B#\n###3###\n###Z###\n#######";

        static LevelDef MachineLevel(string machine = "assembler M: from W E; time 2") =>
            TestUtil.Level(MachineMap, "input A: values 2\ninput B: values 5\noutput Z: accept =7\n" + machine);

        [Test]
        public void AssemblerJoinsTwoPartsIntoOne()
        {
            var sim = TestUtil.Sim(MachineLevel(), "MOVE W\nGRAB\nMOVE E\nDROP E", "MOVE E\nGRAB\nMOVE W\nDROP W", "GRAB N\nMOVE S\nDROP");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
            Assert.That(sim.State.MadeValues, Is.EqualTo(new[] { 7 }));
            Assert.That(sim.State.Consumed, Is.EqualTo(2));
            Assert.That(sim.State.Delivered, Is.EqualTo(1));
        }

        [Test]
        public void AssemblerTakesItsTime()
        {
            var sim = TestUtil.Sim(MachineLevel(), "MOVE W\nGRAB\nMOVE E\nDROP E", "MOVE E\nGRAB\nMOVE W\nDROP W", "GRAB N");
            TestUtil.Steps(sim, 4); // both parts in at the end of tick 3
            Assert.That(sim.State.Machines[0].Timer, Is.EqualTo(2));
            TestUtil.Steps(sim, 2);
            Assert.That(sim.State.Machines[0].Product, Is.EqualTo(2));
            Assert.That(sim.State.Robots[2].Held, Is.EqualTo(-1), "made this tick, takeable from the next");
            sim.Step();
            Assert.That(sim.State.Robots[2].Held, Is.EqualTo(2));
            Assert.That(sim.CrateValue(2), Is.EqualTo(7));
        }

        [Test]
        public void MissingPartDeadlocksWithAClearWaitGraph()
        {
            var sim = TestUtil.Sim(MachineLevel(), "MOVE W\nGRAB\nMOVE E\nDROP E", "", "GRAB N");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            Assert.That(Graph(sim), Does.Contain("assembler M to finish, but it has 1 of 2 parts"));
        }

        [Test]
        public void AssemblerOnlyLoadsFromItsBays()
        {
            var sim = TestUtil.Sim(MachineLevel("assembler M: from W; time 2"), "", "MOVE E\nGRAB\nMOVE W\nDROP W");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("only takes parts from the west"));
        }

        [Test]
        public void AddChangesTheValue()
        {
            var level = TestUtil.Level(MachineMap, "input A: values 2\ninput B: values 5\noutput Z: accept =10\nassembler M: from W E; time 1; add 3");
            var sim = TestUtil.Sim(level, "MOVE W\nGRAB\nMOVE E\nDROP E", "MOVE E\nGRAB\nMOVE W\nDROP W", "GRAB N\nMOVE S\nDROP");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
        }

        // ---- tool racks ----

        const string BenchMap = "##A##\n#H1I#\n##Z##\n#####";

        static LevelDef BenchLevel() => TestUtil.Level(BenchMap,
            "input A: values 3\noutput Z: accept all; tools hammer saw\nrack H: tool hammer\nrack I: tool saw");

        [Test]
        public void DeliveringNeedsBothTools()
        {
            var sim = TestUtil.Sim(BenchLevel(), "GRAB N\nLOCK hammer\nLOCK saw\nDROP S\nUNLOCK saw\nUNLOCK hammer");
            TestUtil.Steps(sim, 3);
            Assert.That(sim.ToolHolder(sim.State, 0), Is.EqualTo(0), "robot 1 has the hammer");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
        }

        [Test]
        public void DeliveringWithoutAToolIsAnError()
        {
            var sim = TestUtil.Sim(BenchLevel(), "GRAB N\nLOCK hammer\nDROP S");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("needs the saw"));
        }

        [Test]
        public void ToolsAreTakenAtTheirRack()
        {
            var level = TestUtil.Level("#######\n#H.1.A#\n#####Z#\n#######", "input A: values 1\noutput Z: accept all\nrack H: tool hammer");
            var sim = TestUtil.Sim(level, "LOCK hammer");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("next to rack H"));
        }

        [Test]
        public void OppositeOrderDeadlocksOnTools()
        {
            var level = TestUtil.Level("####\n#1H#\n#I2#\n####\n#AZ#\n####",
                "input A: values 1\noutput Z: accept all\nrack H: tool hammer\nrack I: tool saw");
            var sim = TestUtil.Sim(level, "LOCK hammer\nLOCK saw", "LOCK saw\nLOCK hammer");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Deadlock));
            Assert.That(Graph(sim), Does.Contain("Robot 1 waits for the saw (held by robot 2)"));
            Assert.That(Graph(sim), Does.Contain("Robot 2 waits for the hammer (held by robot 1)"));
        }

        // ---- presses ----

        const string PressMap = "#######\n#A1P.Z#\n#######";

        static LevelDef PressLevel() => TestUtil.Level(PressMap, "input A: values 1\noutput Z: accept all\npress P: period 4; down 1");

        [Test]
        public void PressCrushesARobotUnderIt()
        {
            // Case 0 starts the cycle at 0: down in frames 3, 7, 11...
            var sim = TestUtil.Sim(PressLevel(), "MOVE E\nWAIT 5");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Crushed));
            Assert.That(sim.Failure.Tick, Is.EqualTo(2));
        }

        [Test]
        public void DrivingStraightAcrossBetweenStrokesIsSafe()
        {
            var sim = TestUtil.Sim(PressLevel(), "MOVE E 2\nWAIT 5");
            TestUtil.Steps(sim, 4);
            Assert.That(sim.Status, Is.EqualTo(SimStatus.Running), sim.Failure?.ToString());
        }

        [TestCase(0, 4, "safe: moving at tick 1 puts you there in frame 2, which is up")]
        [TestCase(1, 3, "not safe: you'd be there in frame 3, which is down")]
        [TestCase(2, 4, "safe again: frame 4 is up")]
        public void SafeLooksOneTickAhead(int wait, int expectedLine, string why)
        {
            var sim = TestUtil.Sim(PressLevel(), (wait > 0 ? "WAIT " + wait + "\n" : "") + "JIF SAFE E ok\nHALT\nok: HALT");
            TestUtil.Steps(sim, wait + 1);
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(expectedLine - (wait > 0 ? 0 : 1)), why);
        }

        [Test]
        public void WaitingForSafeThenCrossingNeverGetsCrushed()
        {
            var level = TestUtil.Level(PressMap, "input A: values 1 2 3\noutput Z: accept all\npress P: period 5; down 2");
            var solution = new Solution(new[] { "MOVE W\nREPEAT\n  GRAB\n  MOVE E\n  w: JIF !SAFE E w\n  MOVE E 3\n  DROP\n  MOVE W\n  v: JIF !SAFE W v\n  MOVE W 3\nEND" });
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var ev = Evaluator.Evaluate(level, CompiledSolution.Compile(level, solution), seed);
                Assert.That(ev.Passed, Is.True, "seed " + seed + ": " + ev.FirstFailure?.Failure);
            }
        }

        [Test]
        public void PressPhaseVariesByCase()
        {
            var level = PressLevel();
            Assert.That(Evaluator.VisibleCase(level, 0).PressPhases, Is.EqualTo(new[] { 0 }));
            var phases = Enumerable.Range(1, 12).Select(i => Evaluator.HiddenCase(level, (ulong)i * 7919).PressPhases[0]).Distinct().Count();
            Assert.That(phases, Is.GreaterThan(1));
        }

        [Test]
        public void CantDropOnAPress()
        {
            var sim = TestUtil.Sim(PressLevel(), "MOVE W\nGRAB\nMOVE E 2\nDROP");
            sim.Run();
            Assert.That(sim.Failure.Message, Does.Contain("on a press"));
        }
    }
}
