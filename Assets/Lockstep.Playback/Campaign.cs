using System;
using System.Collections.Generic;

namespace Lockstep.Playback
{
    public sealed class CampaignFormatException : Exception
    {
        public CampaignFormatException(int line, string message) : base("campaign line " + line + ": " + message) { }
    }

    /// <summary>
    /// Extra conditions on one level (<c>needs 8 gold, after 10-stockroom</c>). A level with
    /// conditions opens when its chapter is open and they hold, instead of by its place in the chapter.
    /// </summary>
    public sealed class LevelGate
    {
        public int Gold;
        public readonly List<string> After = new List<string>();
    }

    /// <summary>A group of levels built around one idea, played in order.</summary>
    public sealed class Chapter
    {
        /// <summary>1-based, in campaign order.</summary>
        public int Number;
        public string Name;
        public readonly List<string> Levels = new List<string>();
        /// <summary>Chapters that must be finished (all but one level) before this one opens.</summary>
        public readonly List<Chapter> After = new List<Chapter>();
    }

    /// <summary>
    /// The order levels are played in, and what opens them (Assets/Levels/campaign.cfg):
    /// <code>
    /// chapter First Shift
    ///   01-delivery
    ///   02-shift-work
    /// chapter Timing: after First Shift
    ///   04-crossroads
    /// </code>
    /// The rules leave room to be stuck on one level without being blocked:
    /// <list type="bullet">
    /// <item>A chapter opens when every chapter it comes after is open and has at most one level unsolved.</item>
    /// <item>In an open chapter, a level opens when at most one of the levels before it in that chapter is unsolved.
    /// So the first two are open together, and each solve opens the next.</item>
    /// <item>A solved level stays open, whatever happens to the campaign.</item>
    /// </list>
    /// </summary>
    public sealed class Campaign
    {
        public const string FileName = "campaign.cfg";

        readonly List<Chapter> chapters = new List<Chapter>();
        readonly List<string> order = new List<string>();
        readonly Dictionary<string, Chapter> chapterOf = new Dictionary<string, Chapter>(StringComparer.Ordinal);
        readonly Dictionary<string, LevelGate> gates = new Dictionary<string, LevelGate>(StringComparer.Ordinal);

        /// <summary>A level's extra conditions, or null.</summary>
        public LevelGate GateOf(string levelId) => gates.TryGetValue(levelId, out LevelGate g) ? g : null;

        public IReadOnlyList<Chapter> Chapters => chapters;
        /// <summary>Every level id, chapter by chapter.</summary>
        public IReadOnlyList<string> Order => order;

        public bool Contains(string levelId) => chapterOf.ContainsKey(levelId);

        public Chapter ChapterOf(string levelId) => chapterOf.TryGetValue(levelId, out Chapter c) ? c : null;

        public static Campaign Parse(string text)
        {
            var campaign = new Campaign();
            Chapter current = null;
            string[] lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                int lineNo = i + 1;
                string line = lines[i];
                int comment = line.IndexOf(';');
                if (comment >= 0) line = line.Substring(0, comment);
                line = line.Trim();
                if (line.Length == 0) continue;

                if (line.StartsWith("chapter ", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = line.Substring(8).Trim();
                    string after = null;
                    int colon = rest.IndexOf(':');
                    if (colon >= 0)
                    {
                        after = rest.Substring(colon + 1).Trim();
                        rest = rest.Substring(0, colon).Trim();
                        if (!after.StartsWith("after ", StringComparison.OrdinalIgnoreCase))
                            throw new CampaignFormatException(lineNo, "Expected 'chapter Name: after Other, Another'");
                        after = after.Substring(6);
                    }
                    if (rest.Length == 0) throw new CampaignFormatException(lineNo, "A chapter needs a name");
                    if (campaign.FindChapter(rest) != null) throw new CampaignFormatException(lineNo, "Chapter '" + rest + "' is listed twice");
                    current = new Chapter { Number = campaign.chapters.Count + 1, Name = rest };
                    if (after != null)
                    {
                        foreach (string name in after.Split(','))
                        {
                            Chapter before = campaign.FindChapter(name.Trim());
                            if (before == null) throw new CampaignFormatException(lineNo, "No earlier chapter called '" + name.Trim() + "'");
                            current.After.Add(before);
                        }
                    }
                    campaign.chapters.Add(current);
                    continue;
                }

                if (current == null) throw new CampaignFormatException(lineNo, "Levels must come after a 'chapter' line");
                string id = line, conditions = null;
                int space = line.IndexOfAny(new[] { ' ', '\t' });
                if (space >= 0)
                {
                    id = line.Substring(0, space);
                    conditions = line.Substring(space).Trim();
                }
                if (campaign.chapterOf.ContainsKey(id)) throw new CampaignFormatException(lineNo, "Level '" + id + "' is listed twice");
                if (conditions != null) campaign.gates[id] = ParseGate(conditions, lineNo);
                current.Levels.Add(id);
                campaign.order.Add(id);
                campaign.chapterOf[id] = current;
            }
            foreach (Chapter c in campaign.chapters)
                if (c.Levels.Count == 0) throw new CampaignFormatException(0, "Chapter '" + c.Name + "' has no levels");
            foreach (var kv in campaign.gates)
                foreach (string after in kv.Value.After)
                    if (!campaign.chapterOf.ContainsKey(after)) throw new CampaignFormatException(0, kv.Key + " comes after '" + after + "', which isn't in the campaign");
            return campaign;
        }

        static LevelGate ParseGate(string text, int lineNo)
        {
            var gate = new LevelGate();
            foreach (string part in text.Split(','))
            {
                string[] words = part.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 3 && words[0] == "needs" && words[2] == "gold" && int.TryParse(words[1], out int gold) && gold >= 0)
                    gate.Gold = gold;
                else if (words.Length >= 2 && words[0] == "after")
                    for (int i = 1; i < words.Length; i++) gate.After.Add(words[i]);
                else
                    throw new CampaignFormatException(lineNo, "Expected 'needs <n> gold' or 'after <level>'");
            }
            return gate;
        }

        Chapter FindChapter(string name)
        {
            foreach (Chapter c in chapters)
                if (string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            return null;
        }

        // ---- the unlock rules ----

        public int Unsolved(Chapter chapter, Func<string, bool> solved)
        {
            int n = 0;
            foreach (string id in chapter.Levels) if (!solved(id)) n++;
            return n;
        }

        public bool IsChapterOpen(Chapter chapter, Func<string, bool> solved)
        {
            foreach (Chapter before in chapter.After)
                if (!IsChapterOpen(before, solved) || Unsolved(before, solved) > 1) return false;
            return true;
        }

        /// <summary>Whether a level can be played. Levels the campaign doesn't list are always open.</summary>
        /// <param name="gold">Gold marks the player has earned (for levels that need them).</param>
        public bool IsOpen(string levelId, Func<string, bool> solved, int gold = 0)
        {
            if (solved(levelId)) return true;
            Chapter chapter = ChapterOf(levelId);
            if (chapter == null) return true;
            if (!IsChapterOpen(chapter, solved)) return false;
            if (gates.TryGetValue(levelId, out LevelGate gate))
            {
                if (gold < gate.Gold) return false;
                foreach (string after in gate.After) if (!solved(after)) return false;
                return true;
            }
            int unsolvedBefore = 0;
            foreach (string id in chapter.Levels)
            {
                if (id == levelId) break;
                if (!solved(id)) unsolvedBefore++;
            }
            return unsolvedBefore <= 1;
        }

        /// <summary>Why a level is locked, in a sentence; empty if it's open.</summary>
        public string LockReason(string levelId, Func<string, bool> solved, int gold = 0, Func<string, string> titleOf = null)
        {
            if (IsOpen(levelId, solved, gold)) return "";
            Chapter chapter = ChapterOf(levelId);
            if (IsChapterOpen(chapter, solved) && gates.TryGetValue(levelId, out LevelGate gate))
            {
                var needs = new List<string>();
                if (gold < gate.Gold) needs.Add(gate.Gold + " gold marks (you have " + gold + ")");
                foreach (string after in gate.After)
                    if (!solved(after)) needs.Add(titleOf != null ? titleOf(after) : after);
                return "Needs " + string.Join(" and ", needs) + ".";
            }
            if (!IsChapterOpen(chapter, solved))
            {
                var needs = new List<string>();
                foreach (Chapter before in chapter.After)
                {
                    int left = Unsolved(before, solved);
                    if (!IsChapterOpen(before, solved) || left > 1) needs.Add(before.Name + (left > 1 ? " (" + (left - 1) + " more)" : ""));
                }
                return "Opens when you've solved all but one level of " + string.Join(" and ", needs) + ".";
            }
            return "Solve another level earlier in " + chapter.Name + " to open this one.";
        }

        /// <summary>Every open level in campaign order.</summary>
        public List<string> OpenLevels(Func<string, bool> solved, int gold = 0)
        {
            var open = new List<string>();
            foreach (string id in order) if (IsOpen(id, solved, gold)) open.Add(id);
            return open;
        }
    }
}
