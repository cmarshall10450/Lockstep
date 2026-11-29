using System.Collections.Generic;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class CompilerTests
    {
        static RobotProgram Compile(string src, ICollection<Op> allowed = null) =>
            Compiler.Compile(src, new SymbolTable(), allowed);

        [Test]
        public void CompilesInstructionsAndIgnoresCommentsAndBlankLines()
        {
            var p = Compile("; header\n\nmove e\nGRAB   ; pick up\n  DROP\n");
            Assert.That(p.HasErrors, Is.False);
            Assert.That(p.Size, Is.EqualTo(3));
            Assert.That(p.Instructions[0].Op, Is.EqualTo(Op.Move));
            Assert.That(p.Instructions[0].Dir, Is.EqualTo(Dir.E));
            Assert.That(p.Instructions[0].Line, Is.EqualTo(3));
            Assert.That(p.Instructions[2].Line, Is.EqualTo(5));
        }

        [Test]
        public void LabelsResolveForwardAndBackward()
        {
            var p = Compile("top:\n  JIF HELD end\n  JMP top\nend: HALT");
            Assert.That(p.HasErrors, Is.False);
            Assert.That(p.Instructions[0].Arg, Is.EqualTo(2), "forward to end");
            Assert.That(p.Instructions[1].Arg, Is.EqualTo(0), "back to top");
        }

        [Test]
        public void LabelWithoutSpaceBeforeInstruction()
        {
            var p = Compile("loop:MOVE N\nJMP loop");
            Assert.That(p.HasErrors, Is.False);
            Assert.That(p.Size, Is.EqualTo(2));
        }

        [Test]
        public void LabelAtEndPointsPastLastInstruction()
        {
            var p = Compile("JMP done\nMOVE N\ndone:");
            Assert.That(p.HasErrors, Is.False);
            Assert.That(p.Instructions[0].Arg, Is.EqualTo(2));
        }

        [Test]
        public void ParsesConditions()
        {
            var p = Compile("x: JIF >5 x\nJIF !HELD x\nJIF =-2 x\nJIF CRATE x");
            Assert.That(p.HasErrors, Is.False);
            Assert.That(p.Instructions[0].Cond.Kind, Is.EqualTo(ConditionKind.Greater));
            Assert.That(p.Instructions[0].Cond.Value, Is.EqualTo(5));
            Assert.That(p.Instructions[1].Cond.Negated, Is.True);
            Assert.That(p.Instructions[2].Cond.Value, Is.EqualTo(-2));
            Assert.That(p.Instructions[3].Cond.Kind, Is.EqualTo(ConditionKind.Crate));
        }

        [Test]
        public void ChannelsAreSharedAcrossRobotsAndCaseInsensitive()
        {
            var symbols = new SymbolTable();
            var a = Compiler.Compile("SIGNAL Red", symbols);
            var b = Compiler.Compile("AWAIT red\nAWAIT blue", symbols);
            Assert.That(a.Instructions[0].Arg, Is.EqualTo(b.Instructions[0].Arg));
            Assert.That(symbols.ChannelCount, Is.EqualTo(2));
        }

        [Test]
        public void ReportsUnknownInstructionWithPosition()
        {
            var p = Compile("MOVE N\n   JUMP x");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(1));
            Assert.That(p.Diagnostics[0].Line, Is.EqualTo(2));
            Assert.That(p.Diagnostics[0].Column, Is.EqualTo(4));
            Assert.That(p.Diagnostics[0].Length, Is.EqualTo(4));
        }

        [Test]
        public void ReportsDisallowedInstruction()
        {
            var p = Compile("SIGNAL go", new HashSet<Op> { Op.Move });
            Assert.That(p.Diagnostics[0].Message, Does.Contain("isn't available"));
        }

        [TestCase("MOVE", "Usage")]
        [TestCase("MOVE X", "direction")]
        [TestCase("WAIT 0", "WAIT")]
        [TestCase("WAIT soon", "WAIT")]
        [TestCase("GRAB N now", "Usage")]
        [TestCase("JMP nowhere", "No label")]
        [TestCase("JIF ~3 x\nx:", "condition")]
        [TestCase("a:\na:", "already defined")]
        [TestCase("SIGNAL 9lives", "valid channel")]
        public void ReportsErrors(string src, string expected)
        {
            var p = Compile(src);
            Assert.That(p.HasErrors, Is.True);
            Assert.That(p.Diagnostics[0].Message, Does.Contain(expected));
        }

        [Test]
        public void CollectsEveryErrorInOrder()
        {
            var p = Compile("BAD\nMOVE N\nJMP missing\nWAIT -1");
            Assert.That(p.Diagnostics.Length, Is.EqualTo(3));
            Assert.That(p.Diagnostics[0].Line, Is.EqualTo(1));
            Assert.That(p.Diagnostics[1].Line, Is.EqualTo(3));
            Assert.That(p.Diagnostics[2].Line, Is.EqualTo(4));
        }

        [Test]
        public void SolutionFileSplitsRobots()
        {
            var s = Solution.Parse("@1\nMOVE N\n@2\nMOVE S\nGRAB\n");
            Assert.That(s.Sources.Count, Is.EqualTo(2));
            Assert.That(s.Sources[1], Is.EqualTo("MOVE S\nGRAB"));
            Assert.That(Solution.Parse(s.ToText()).Sources, Is.EqualTo(s.Sources));
        }

        [Test]
        public void SolutionWithTooManyRobotsIsAnError()
        {
            var level = TestUtil.Level(TestUtil.Room);
            var compiled = CompiledSolution.Compile(level, new Solution("", "", "", "MOVE N"));
            Assert.That(compiled.HasErrors, Is.True);
        }
    }
}
