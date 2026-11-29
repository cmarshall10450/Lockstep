using System.Collections.Generic;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    /// <summary>MOVE counts, REPEAT blocks and the BLOCKED / ON conditions.</summary>
    public class LanguageTests
    {
        static RobotProgram Compile(string src, ICollection<Op> allowed = null) =>
            Compiler.Compile(src, new SymbolTable(), allowed);

        static string Errors(RobotProgram p) => string.Join("\n", p.Diagnostics);

        static LevelDef Room() => TestUtil.Level(TestUtil.Room);

        // ---- compiling ----

        [Test]
        public void MoveTakesAnOptionalTileCount()
        {
            var p = Compile("MOVE E 5\nMOVE W");
            Assert.That(p.HasErrors, Is.False, Errors(p));
            Assert.That(p.Instructions[0].Arg, Is.EqualTo(5));
            Assert.That(p.Instructions[1].Arg, Is.EqualTo(1));
            Assert.That(p.Size, Is.EqualTo(2), "MOVE E 5 counts once");
        }

        [TestCase("MOVE E 0")]
        [TestCase("MOVE E -2")]
        [TestCase("MOVE E lots")]
        [TestCase("MOVE E 10000")]
        public void MoveCountMustBeAPositiveWholeNumber(string src)
        {
            var p = Compile(src);
            Assert.That(p.HasErrors, Is.True);
            Assert.That(p.Diagnostics[0].Column, Is.EqualTo(8));
        }

        [Test]
        public void RepeatCountsTowardsSizeButEndDoesNot()
        {
            var p = Compile("REPEAT 3\n  MOVE E\n  GRAB\nEND");
            Assert.That(p.HasErrors, Is.False, Errors(p));
            Assert.That(p.Size, Is.EqualTo(3));
            Assert.That(p.LoopSlots, Is.EqualTo(1));
        }

        [Test]
        public void ForeverLoopsNeedNoCounter()
        {
            var p = Compile("REPEAT\n  MOVE E\nEND");
            Assert.That(p.HasErrors, Is.False, Errors(p));
            Assert.That(p.LoopSlots, Is.EqualTo(0));
        }

        [Test]
        public void NestedCountedLoopsGetOneCounterPerLevel()
        {
            var p = Compile("REPEAT 2\n  REPEAT 3\n    WAIT 1\n  END\n  REPEAT 4\n    WAIT 1\n  END\nEND");
            Assert.That(p.HasErrors, Is.False, Errors(p));
            Assert.That(p.LoopSlots, Is.EqualTo(2), "sibling blocks share a counter");
        }

        [Test]
        public void EndWithoutRepeat()
        {
            var p = Compile("MOVE E\nEND");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Line, Is.EqualTo(2));
            Assert.That(p.Diagnostics[0].Message, Does.Contain("END without a REPEAT"));
        }

        [Test]
        public void RepeatWithoutEnd()
        {
            var p = Compile("REPEAT 2\n  MOVE E");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Line, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Message, Does.Contain("no END"));
        }

        [Test]
        public void EmptyRepeatIsAnError()
        {
            var p = Compile("REPEAT\n  ; nothing\n  here:\nEND");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Message, Does.Contain("nothing to repeat"));
        }

        [Test]
        public void ABadLineInsideRepeatIsNotAlsoAnEmptyBlock()
        {
            var p = Compile("REPEAT\n  MOVE Q\nEND");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Line, Is.EqualTo(2));
        }

        [Test]
        public void CantJumpIntoARepeatBlock()
        {
            var p = Compile("JMP inside\nREPEAT 2\n  inside: MOVE E\nEND");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Message, Does.Contain("into a REPEAT"));
        }

        [Test]
        public void CanJumpOutOfAndWithinARepeatBlock()
        {
            var p = Compile("REPEAT\n  top: JIF HELD done\n  JMP top\nEND\ndone: HALT");
            Assert.That(p.HasErrors, Is.False, Errors(p));
        }

        [Test]
        public void RepeatAndEndFollowTheAllowList()
        {
            var p = Compile("REPEAT 2\n  MOVE E\nEND", new HashSet<Op> { Op.Move });
            Assert.That(p.Diagnostics.Length, Is.EqualTo(2));
            Assert.That(p.Diagnostics[0].Message, Does.Contain("REPEAT isn't available"));
            Assert.That(p.Diagnostics[1].Message, Does.Contain("END isn't available"));

            p = Compile("REPEAT 2\n  MOVE E\nEND", new HashSet<Op> { Op.Move, Op.Repeat });
            Assert.That(p.HasErrors, Is.False, Errors(p));
        }

        [Test]
        public void LevelAllowLineWithRepeatAllowsEnd()
        {
            var level = LevelParser.Parse("id: t\ntitle: T\nallow: MOVE REPEAT\n\nmap:\n#1AZ#\n\ninput A: values 1\noutput Z: accept all");
            Assert.That(level.IsAllowed(Op.End), Is.True);
            Assert.That(level.IsAllowed(Op.Jmp), Is.False);
        }

        [Test]
        public void SensorConditionsTakeAnOperand()
        {
            var p = Compile("a: JIF BLOCKED E a\nJIF !blocked n a\nJIF ON A a\nJIF !ON z a");
            Assert.That(p.HasErrors, Is.False, Errors(p));
            Assert.That(p.Instructions[0].Cond.Kind, Is.EqualTo(ConditionKind.Blocked));
            Assert.That(p.Instructions[0].Cond.Value, Is.EqualTo((int)Dir.E));
            Assert.That(p.Instructions[1].Cond.Negated, Is.True);
            Assert.That(p.Instructions[2].Cond.Kind, Is.EqualTo(ConditionKind.On));
            Assert.That(p.Instructions[3].Cond.Value, Is.EqualTo((int)'Z'));
            Assert.That(p.Instructions[0].Cond.ToString(), Is.EqualTo("BLOCKED E"));
        }

        [TestCase("a: JIF BLOCKED Q a", 16)]
        [TestCase("a: JIF ON 3 a", 11)]
        [TestCase("a: JIF ON AB a", 11)]
        [TestCase("a: JIF BLOCKED a", 4)]
        [TestCase("a: JIF HELD E a", 4)]
        public void BadSensorConditions(string src, int column)
        {
            var p = Compile(src);
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1), Errors(p));
            Assert.That(p.Diagnostics[0].Column, Is.EqualTo(column));
        }

        // ---- running ----

        [Test]
        public void MoveWithACountMovesOneTilePerTick()
        {
            var sim = TestUtil.Sim(Room(), "MOVE E 2\nMOVE S");
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(2, 1)));
            Assert.That(sim.State.Robots[0].Pc, Is.EqualTo(0));
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(3, 1)));
            Assert.That(sim.State.Robots[0].Pc, Is.EqualTo(1));
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(3, 2)));
        }

        [Test]
        public void ALongMoveStillCollidesTileByTile()
        {
            var sim = TestUtil.Sim(Room(), "MOVE E 5", "WAIT 50");
            sim.Run();
            Assert.That(sim.Failure.Kind, Is.EqualTo(FailureKind.Collision));
            Assert.That(sim.Failure.Tick, Is.EqualTo(2), "robot 2 is three tiles away");
            Assert.That(sim.Failure.Lines, Is.EqualTo(new[] { 1, 1 }));
        }

        [Test]
        public void CountedRepeatRunsItsBodyThatManyTimesAndTakesNoTicks()
        {
            var sim = TestUtil.Sim(Room(), "REPEAT 2\n  MOVE E\nEND\nMOVE S");
            Assert.That(sim.State.Robots[0].Pc, Is.EqualTo(1), "starts on the first real instruction");
            TestUtil.Steps(sim, 2);
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(3, 1)));
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(4));
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(3, 2)));
        }

        [Test]
        public void NestedRepeatsMultiply()
        {
            var sim = TestUtil.Sim(Room(), "REPEAT 2\n  REPEAT 3\n    WAIT 1\n  END\nEND\nMOVE S");
            TestUtil.Steps(sim, 6);
            Assert.That(sim.State.Robots[0].Pos.Y, Is.EqualTo(1));
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(6));
            sim.Step();
            Assert.That(sim.State.Robots[0].Pos.Y, Is.EqualTo(2));
        }

        [Test]
        public void ForeverRepeatLoopsWithoutCostingATick()
        {
            var sim = TestUtil.Sim(Room(), "REPEAT\n  MOVE S\n  MOVE N\nEND");
            TestUtil.Steps(sim, 4);
            Assert.That(sim.Status, Is.EqualTo(SimStatus.Running));
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(1, 1)));
            Assert.That(sim.State.Robots[0].Pc, Is.EqualTo(1));
            Assert.That(sim.State.Robots[0].Halted, Is.False);
        }

        [Test]
        public void ReenteringARepeatResetsItsCount()
        {
            // The inner loop runs twice on each of the outer loop's two passes: 4 ticks of WAIT.
            var sim = TestUtil.Sim(Room(), "REPEAT 2\n  REPEAT 2\n    WAIT 1\n  END\nEND\nMOVE S");
            TestUtil.Steps(sim, 4);
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(6));
        }

        [Test]
        public void HistoryKeepsEachTicksLoopCounters()
        {
            var level = Room();
            var compiled = CompiledSolution.Compile(level, new Solution(new[] { "REPEAT 3\n  WAIT 1\nEND\nMOVE S" }));
            var sim = new Simulation(level, Evaluator.VisibleCase(level, 0), compiled, recordHistory: true);
            TestUtil.Steps(sim, 2);
            Assert.That(sim.History[0].Robots[0].Loops[0], Is.EqualTo(3));
            Assert.That(sim.History[1].Robots[0].Loops[0], Is.EqualTo(2));
            Assert.That(sim.History[2].Robots[0].Loops[0], Is.EqualTo(1));
        }

        [Test]
        public void BlockedSeesWalls()
        {
            var sim = TestUtil.Sim(Room(), "JIF BLOCKED N wall\nHALT\nwall: MOVE S");
            TestUtil.Steps(sim, 2);
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(1, 2)));
        }

        [Test]
        public void BlockedSeesRobotsWhereTheyStartedTheTick()
        {
            var level = TestUtil.Level("######\n#12..#\n######\n#A##Z#\n######");
            // Robot 2 drives away on the same tick, but robot 1 decides from start-of-tick state.
            var sim = TestUtil.Sim(level, "JIF BLOCKED E stuck\nHALT\nstuck: WAIT 5", "MOVE E");
            sim.Step();
            Assert.That(sim.CurrentInstr(0).Value.Line, Is.EqualTo(3));
            Assert.That(sim.State.Robots[1].Pos, Is.EqualTo(new Int2(3, 1)));
        }

        [Test]
        public void BlockedIsFalseOnOpenFloor()
        {
            var sim = TestUtil.Sim(Room(), "JIF BLOCKED S wall\nMOVE E\nwall: HALT");
            TestUtil.Steps(sim, 2);
            Assert.That(sim.State.Robots[0].Pos, Is.EqualTo(new Int2(2, 1)));
        }

        [Test]
        public void OnChecksThePadUnderTheRobot()
        {
            var level = TestUtil.Level("#####\n#1AZ#\n#####");
            var sim = TestUtil.Sim(level, "REPEAT\n  JIF ON A load\n  MOVE E\nEND\nload: GRAB\nMOVE E\nDROP");
            Assert.That(sim.Run(), Is.EqualTo(SimStatus.Won), sim.Failure?.ToString());
            Assert.That(sim.State.Tick, Is.EqualTo(6), "JIF, MOVE, JIF, GRAB, MOVE, DROP");
        }
    }
}
