using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Lockstep.Playback;
using NUnit.Framework;

namespace Lockstep.Sim.Tests
{
    /// <summary>The real campaign is complete and fair; the unlock rules, progress saving and manual work.</summary>
    public class CampaignTests
    {
        static Campaign Real() => Campaign.Parse(File.ReadAllText(Path.Combine(TestUtil.LevelsDir, Campaign.FileName)));

        const string Small = "chapter One\n  a\n  b\n  c\nchapter Two: after One\n  d\n  e\nchapter Three: after One\n  f\nchapter Four: after Two, Three\n  g";

        static Func<string, bool> Solved(params string[] ids) => id => ids.Contains(id);

        /// <summary>Keeps solving any open level except the skipped ones until nothing changes.</summary>
        static HashSet<string> PlayThrough(Campaign campaign, params string[] skip)
        {
            var solved = new HashSet<string>();
            bool progress = true;
            while (progress)
            {
                progress = false;
                foreach (string id in campaign.Order)
                {
                    // Gold is assumed plentiful here: these tests are about solving, not targets.
                    if (solved.Contains(id) || skip.Contains(id) || !campaign.IsOpen(id, solved.Contains, int.MaxValue)) continue;
                    solved.Add(id);
                    progress = true;
                }
            }
            return solved;
        }

        // ---- the real campaign ----

        [Test]
        public void EveryLevelIsInTheCampaignExactlyOnce()
        {
            var campaign = Real();
            Assert.That(campaign.Order, Is.EquivalentTo(TestUtil.LevelIds));
        }

        [Test]
        public void EveryLevelCanBeReached()
        {
            var campaign = Real();
            Assert.That(PlayThrough(campaign), Is.EquivalentTo(campaign.Order));
        }

        [Test]
        public void BeingStuckOnAnyOneLevelNeverBlocksTheOthers()
        {
            var campaign = Real();
            foreach (string stuck in campaign.Order)
            {
                // Only a level's own Overtime follow-up may wait for it.
                var expected = campaign.Order.Where(id => id != stuck && !(campaign.GateOf(id)?.After.Contains(stuck) ?? false));
                Assert.That(PlayThrough(campaign, stuck), Is.EquivalentTo(expected), "stuck on " + stuck);
            }
        }

        [Test]
        public void ANewPlayerHasTheFirstTwoLevelsOpen()
        {
            var campaign = Real();
            Assert.That(campaign.OpenLevels(Solved()), Is.EqualTo(new[] { "01-delivery", "02-shift-work" }));
        }

        [Test]
        public void EveryManualTopicIsIntroducedSomewhere()
        {
            var campaign = Real();
            var levels = TestUtil.LevelIds.ToDictionary(id => id, TestUtil.LoadLevel);
            var introduced = campaign.Order.SelectMany(id => Manual.Introduced(campaign, x => levels[x], id)).ToList();
            Assert.That(introduced, Is.Unique);
            foreach (string topic in levels.Values.SelectMany(Manual.TopicsOf).Distinct())
                Assert.That(Manual.Find(topic), Is.Not.Null, "no manual page for " + topic);
            Assert.That(Manual.Introduced(campaign, x => levels[x], "01-delivery"), Is.EqualTo(new[] { "MOVE", "GRAB", "DROP" }));
            Assert.That(Manual.Introduced(campaign, x => levels[x], "10-stockroom"), Is.EqualTo(new[] { "SHELF" }));
        }

        [Test]
        public void OvertimeNeedsGold()
        {
            var campaign = Real();
            Func<string, bool> all = id => campaign.GateOf(id) == null;
            Assert.That(campaign.IsOpen("15-last-in", all, 7), Is.False);
            Assert.That(campaign.IsOpen("15-last-in", all, 8), Is.True);
            Assert.That(campaign.LockReason("15-last-in", all, 3), Does.Contain("8 gold marks (you have 3)"));
            Assert.That(campaign.IsOpen("15-last-in", id => all(id) && id != "10-stockroom", 99), Is.False, "needs Stockroom solved too");
        }

        // ---- the rules ----

        [Test]
        public void GatesParse()
        {
            var c = Campaign.Parse("chapter A\n  a\n  b  needs 5 gold, after a");
            Assert.That(c.GateOf("b").Gold, Is.EqualTo(5));
            Assert.That(c.GateOf("b").After, Is.EqualTo(new[] { "a" }));
            Assert.That(c.GateOf("a"), Is.Null);
            Assert.Throws<CampaignFormatException>(() => Campaign.Parse("chapter A\n  a  needs lots"));
            Assert.Throws<CampaignFormatException>(() => Campaign.Parse("chapter A\n  a  after nowhere"));
        }

        [Test]
        public void LevelsOpenWithOneSkipAllowed()
        {
            var c = Campaign.Parse(Small);
            Assert.That(c.IsOpen("a", Solved()), Is.True);
            Assert.That(c.IsOpen("b", Solved()), Is.True);
            Assert.That(c.IsOpen("c", Solved()), Is.False);
            Assert.That(c.IsOpen("c", Solved("b")), Is.True, "skipping a is fine");
            Assert.That(c.LockReason("c", Solved()), Does.Contain("earlier in One"));
        }

        [Test]
        public void ChaptersOpenWhenThoseBeforeHaveOneLeft()
        {
            var c = Campaign.Parse(Small);
            Assert.That(c.IsOpen("d", Solved("a")), Is.False);
            Assert.That(c.LockReason("d", Solved("a")), Does.Contain("One (1 more)"));
            Assert.That(c.IsOpen("d", Solved("a", "b")), Is.True);
            Assert.That(c.IsOpen("f", Solved("a", "b")), Is.True);
            Assert.That(c.IsOpen("g", Solved("a", "b")), Is.False, "Two still has both levels left");
            Assert.That(c.IsOpen("g", Solved("a", "b", "d")), Is.True, "Two and Three each have one left");
        }

        [Test]
        public void SolvedLevelsStayOpen()
        {
            var c = Campaign.Parse(Small);
            Assert.That(c.IsOpen("g", Solved("g")), Is.True);
        }

        [TestCase("  a", "after a 'chapter' line")]
        [TestCase("chapter One\n  a\n  a", "listed twice")]
        [TestCase("chapter One: after Two\n  a", "No earlier chapter")]
        [TestCase("chapter One\nchapter Two\n  a", "has no levels")]
        [TestCase("chapter One: before Two\n  a", "Expected")]
        public void RejectsBadCampaigns(string text, string message)
        {
            var ex = Assert.Throws<CampaignFormatException>(() => Campaign.Parse(text));
            Assert.That(ex.Message, Does.Contain(message));
        }

        // ---- progress ----

        [Test]
        public void RecordingASolveReportsWhatOpened()
        {
            var c = Campaign.Parse(Small);
            var p = new Progress();
            Unlocks first = p.RecordSolved("a", new Score(10, 5, 1), DateTime.UtcNow, c);
            Assert.That(first.Levels, Is.EqualTo(new[] { "c" }));
            Assert.That(first.Chapters, Is.Empty);
            Unlocks second = p.RecordSolved("b", new Score(12, 6, 1), DateTime.UtcNow, c);
            Assert.That(second.Chapters.Select(ch => ch.Name), Is.EqualTo(new[] { "Two", "Three" }));
            Assert.That(second.Levels, Is.EqualTo(new[] { "d", "e", "f" }));
        }

        [Test]
        public void GoldMarksAndWorkshopToolsAreReported()
        {
            var pars = new System.Collections.Generic.Dictionary<string, ParSpec>
            {
                ["a"] = new ParSpec { Cycles = 10, Size = 5, Crew = 1 },
                ["b"] = new ParSpec { Cycles = 20, Size = 8, Crew = 2 },
            };
            var p = new Progress();
            Unlocks first = p.RecordSolved("a", new Score(10, 6, 1), DateTime.UtcNow, null, id => pars[id]);
            Assert.That(first.NewGold, Is.EqualTo(new[] { "cycles", "crew" }));
            Assert.That((first.GoldBefore, first.GoldAfter), Is.EqualTo((0, 2)));
            Assert.That(first.Workshop, Is.Empty);
            Unlocks second = p.RecordSolved("a", new Score(12, 5, 1), DateTime.UtcNow, null, id => pars[id]);
            Assert.That(second.NewGold, Is.EqualTo(new[] { "size" }), "the older, faster solve still counts for cycles");
            Assert.That(second.Workshop.Select(w => w.Key), Is.EqualTo(new[] { Workshop.RandomCases }));
            Assert.That(Rewards.TotalGold(p, id => pars[id]), Is.EqualTo(3));
        }

        [Test]
        public void WorkshopItemsAreInGoldOrder()
        {
            var golds = Workshop.Items.Select(i => i.Gold).ToList();
            Assert.That(golds, Is.Ordered);
            Assert.That(golds.Last(), Is.LessThanOrEqualTo(Rewards.PossibleGold(TestUtil.LevelIds.Select(TestUtil.LoadLevel))));
        }

        [Test]
        public void BestScoresAreKeptSeparately()
        {
            var p = new Progress();
            p.RecordSolved("a", new Score(10, 9, 2), DateTime.UtcNow, null);
            p.RecordSolved("a", new Score(20, 4, 3), DateTime.UtcNow, null);
            LevelRecord r = p.Record("a");
            Assert.That((r.BestCycles, r.BestSize, r.BestCrew), Is.EqualTo((10, 4, 2)));
        }

        [Test]
        public void ProgressSurvivesASaveAndLoad()
        {
            var p = new Progress { LastLevel = "b" };
            var when = new DateTime(2026, 11, 29, 22, 0, 0, DateTimeKind.Utc);
            p.RecordSolved("a", new Score(7, 4, 1), when, null);
            p.MarkSeen("MOVE");
            string path = Path.Combine(Path.GetTempPath(), "lockstep-progress-test-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                p.Save(path);
                p.Save(path); // replacing an existing file works too
                Progress q = Progress.Load(path);
                Assert.That(q.LastLevel, Is.EqualTo("b"));
                Assert.That(q.IsSolved("a"), Is.True);
                Assert.That(q.Record("a").FirstSolvedUtc, Is.EqualTo(when));
                Assert.That(q.Record("a").BestSize, Is.EqualTo(4));
                Assert.That(q.HasSeen("move"), Is.True);
                Assert.That(q.ToText(), Is.EqualTo(p.ToText()));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void UnknownLinesInASaveAreSkipped()
        {
            Progress p = Progress.Parse("lockstep-progress 2\ngold a cycles\nsolved a 2026-01-01T00:00:00Z cycles=3 future=9\nnonsense");
            Assert.That(p.IsSolved("a"), Is.True);
            Assert.That(p.Record("a").BestCycles, Is.EqualTo(3));
        }

        [Test]
        public void LevelsAreOrderedByTheCampaign()
        {
            var entries = new[] { "02-b", "01-a", "99-extra" }
                .Select(id => new LevelLibrary.Entry { Level = LevelParser.Parse("id: " + id + "\nmap:\n#1AZ#\n\ninput A: values 1\noutput Z: accept all") })
                .ToList();
            var campaign = Campaign.Parse("chapter X\n  02-b\n  01-a");
            var ordered = LevelLibrary.InCampaignOrder(entries, campaign).Select(e => e.Level.Id);
            Assert.That(ordered, Is.EqualTo(new[] { "02-b", "01-a", "99-extra" }));
        }
    }
}
