using System.Linq;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class LevelParserTests
    {
        const string Valid =
            "id: x\ntitle: X\nbrief: one\nbrief: two\nallow: MOVE GRAB\ntests: 4\ntick-limit: 99\n\n" +
            "map:\n#####\n#A12Z\n#####\n\n" +
            "input A: random 3 2..5; gap 2..6; start 4\noutput Z: accept >3; ordered\n";

        [Test]
        public void ParsesEveryField()
        {
            var level = LevelParser.Parse(Valid);
            Assert.That(level.Title, Is.EqualTo("X"));
            Assert.That(level.Brief, Is.EqualTo("one\ntwo"));
            Assert.That(level.Allowed, Is.EquivalentTo(new[] { Op.Move, Op.Grab }));
            Assert.That(level.TestCount, Is.EqualTo(4));
            Assert.That(level.TickLimit, Is.EqualTo(99));
            Assert.That(level.Width, Is.EqualTo(5));
            Assert.That(level.RobotStarts, Is.EqualTo(new[] { new Int2(2, 1), new Int2(3, 1) }));
            Assert.That(level.TileAt(new Int2(2, 1)), Is.EqualTo(TileKind.Floor));
            Assert.That(level.TileAt(new Int2(1, 1)), Is.EqualTo(TileKind.Input));

            var input = level.Inputs.Single();
            Assert.That(input.RandomCount, Is.EqualTo(3));
            Assert.That((input.RandomMin, input.RandomMax, input.GapMin, input.GapMax, input.Start), Is.EqualTo((2, 5, 2, 6, 4)));

            var output = level.Outputs.Single();
            Assert.That(output.Pos, Is.EqualTo(new Int2(4, 1)));
            Assert.That(output.Ordered, Is.True);
            Assert.That(output.Accept.Accepts(4), Is.True);
            Assert.That(output.Accept.Accepts(3), Is.False);
        }

        [Test]
        public void ShortRowsArePaddedWithWall()
        {
            var level = TestUtil.Level("#A1Z##\n#");
            Assert.That(level.TileAt(new Int2(4, 1)), Is.EqualTo(TileKind.Wall));
        }

        [TestCase("map:\n#A1#\n\ninput A: values 1", "Missing 'id'")]
        [TestCase("id: x\nmap:\n#A1Q#\n\ninput A: values 1", "not declared")]
        [TestCase("id: x\nmap:\n#A1#\n\ninput A: values 1\noutput Z: ordered", "not on the map")]
        [TestCase("id: x\nmap:\n#A..#\n\ninput A: values 1", "no robots")]
        [TestCase("id: x\nmap:\n#A2#\n\ninput A: values 1", "no gaps")]
        [TestCase("id: x\nmap:\n#A1?#\n\ninput A: values 1", "Unknown map character")]
        [TestCase("id: x\nmap:\n#A1#\n\ninput A: gap 2", "needs 'values' or 'random'")]
        [TestCase("id: x\nmap:\n#A1#\n\ninput A: values 1; gap 0", "at least 1")]
        [TestCase("id: x\nmap:\n#A1#\n\ninput A: random 3 9..1", "backwards")]
        [TestCase("id: x\nallow: MOVE FLY\nmap:\n#A1#\n\ninput A: values 1", "Unknown instruction")]
        [TestCase("id: x\ncolour: red\nmap:\n#A1#\n\ninput A: values 1", "Unknown key")]
        public void RejectsBadLevels(string text, string expected)
        {
            var ex = Assert.Throws<LevelFormatException>(() => LevelParser.Parse(text));
            Assert.That(ex.Message, Does.Contain(expected));
        }

        [Test]
        public void ErrorsCarryTheLineNumber()
        {
            var ex = Assert.Throws<LevelFormatException>(() => LevelParser.Parse("id: x\nmap:\n#A1#\n#A1#\n\ninput A: values 1"));
            Assert.That(ex.Line, Is.EqualTo(4));
        }
    }

    public class TestCaseTests
    {
        [Test]
        public void CaseZeroUsesTheMinimumGapAndOthersJitter()
        {
            var level = TestUtil.LoadLevel("06-rush-hour");
            var case0 = Evaluator.VisibleCase(level, 0).Spawns[0];
            Assert.That(case0.Select(c => c.Tick), Is.EqualTo(new[] { 0, 3, 6, 9, 12 }));

            bool anyDifferent = false;
            for (int i = 1; i < level.TestCount; i++)
            {
                var spawns = Evaluator.VisibleCase(level, i).Spawns[0];
                for (int k = 1; k < spawns.Length; k++)
                {
                    int gap = spawns[k].Tick - spawns[k - 1].Tick;
                    Assert.That(gap, Is.InRange(3, 14));
                    if (gap != 3) anyDifferent = true;
                }
            }
            Assert.That(anyDifferent, Is.True);
        }

        [Test]
        public void CrateIdsFollowArrivalOrderThenInputOrder()
        {
            var level = TestUtil.Level("#A1B2Z#", "input A: values 1 2; gap 5\ninput B: values 3; start 2\noutput Z: accept all");
            var tc = Evaluator.VisibleCase(level, 0);
            // A: t0, t5. B: t2. Order: A0, B0, A1.
            Assert.That(tc.Spawns[0].Select(c => c.Id), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(tc.Spawns[1].Single().Id, Is.EqualTo(1));
            Assert.That(tc.CrateValues, Is.EqualTo(new[] { 1, 3, 2 }));
        }

        /// <summary>
        /// Pinned against an independent implementation. If this changes, every published test
        /// case and leaderboard score changes with it.
        /// </summary>
        [Test]
        public void SeedHashAndRngAreStable()
        {
            ulong seed = XorShift.Hash("06-rush-hour", 1);
            Assert.That(seed, Is.EqualTo(12632791964638892548UL));
            Assert.That(new XorShift(seed).NextULong(), Is.EqualTo(2827024218234468512UL));
        }

        [Test]
        public void SameSeedBuildsTheSameCase()
        {
            var level = TestUtil.LoadLevel("08-one-lane-bridge");
            var a = Evaluator.HiddenCase(level, 1234);
            var b = Evaluator.HiddenCase(level, 1234);
            Assert.That(a.CrateValues, Is.EqualTo(b.CrateValues));
            Assert.That(a.Spawns[1].Select(c => c.Tick), Is.EqualTo(b.Spawns[1].Select(c => c.Tick)));
        }
    }
}
