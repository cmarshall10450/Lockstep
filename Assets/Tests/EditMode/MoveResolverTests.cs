using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    public class MoveResolverTests
    {
        LevelDef level;

        [SetUp]
        public void SetUp() => level = TestUtil.Level(TestUtil.Room);

        static RobotState At(int x, int y) => new RobotState { Pos = new Int2(x, y), Held = -1 };

        bool Resolve(RobotState[] robots, bool[] moving, Dir[] dirs, out MoveConflict c) =>
            MoveResolver.Resolve(level, robots, moving, dirs, out c);

        [Test]
        public void TwoRobotsOntoSameTileCollide()
        {
            var robots = new[] { At(1, 1), At(3, 1) };
            bool ok = Resolve(robots, new[] { true, true }, new[] { Dir.E, Dir.W }, out var c);
            Assert.That(ok, Is.False);
            Assert.That(c.Position, Is.EqualTo(new Int2(2, 1)));
            Assert.That(robots[0].Pos, Is.EqualTo(new Int2(1, 1)), "positions untouched on failure");
        }

        [Test]
        public void SwappingCollides()
        {
            var robots = new[] { At(1, 1), At(2, 1) };
            bool ok = Resolve(robots, new[] { true, true }, new[] { Dir.E, Dir.W }, out var c);
            Assert.That(ok, Is.False);
            Assert.That(c.Reason, Does.Contain("swap"));
        }

        [Test]
        public void MovingIntoStationaryRobotCollides()
        {
            var robots = new[] { At(1, 1), At(2, 1) };
            Assert.That(Resolve(robots, new[] { true, false }, new[] { Dir.E, Dir.N }, out _), Is.False);
        }

        [Test]
        public void FollowingARobotThatMovesAwayIsAllowed()
        {
            var robots = new[] { At(1, 1), At(2, 1) };
            Assert.That(Resolve(robots, new[] { true, true }, new[] { Dir.E, Dir.E }, out _), Is.True);
            Assert.That(robots[0].Pos, Is.EqualTo(new Int2(2, 1)));
            Assert.That(robots[1].Pos, Is.EqualTo(new Int2(3, 1)));
        }

        [Test]
        public void FollowingIsAllowedRegardlessOfRobotOrder()
        {
            var robots = new[] { At(2, 1), At(1, 1) };
            Assert.That(Resolve(robots, new[] { true, true }, new[] { Dir.E, Dir.E }, out _), Is.True);
        }

        [Test]
        public void RotatingLoopOfFourIsAllowed()
        {
            var robots = new[] { At(1, 1), At(2, 1), At(2, 2), At(1, 2) };
            Assert.That(Resolve(robots, new[] { true, true, true, true }, new[] { Dir.E, Dir.S, Dir.W, Dir.N }, out _), Is.True);
            Assert.That(robots[0].Pos, Is.EqualTo(new Int2(2, 1)));
            Assert.That(robots[3].Pos, Is.EqualTo(new Int2(1, 1)));
        }

        [Test]
        public void WallsCollide()
        {
            var robots = new[] { At(1, 1) };
            bool ok = Resolve(robots, new[] { true }, new[] { Dir.N }, out var c);
            Assert.That(ok, Is.False);
            Assert.That(c.B, Is.EqualTo(-1));
        }

        [Test]
        public void OutOfBoundsIsAWall()
        {
            var tiny = TestUtil.Level("1A Z", "input A: values 1\noutput Z: accept all");
            var robots = new[] { At(0, 0) };
            Assert.That(MoveResolver.Resolve(tiny, robots, new[] { true }, new[] { Dir.W }, out _), Is.False);
        }
    }
}
