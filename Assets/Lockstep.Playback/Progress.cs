using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Lockstep.Sim;

namespace Lockstep.Playback
{
    /// <summary>A solved level: when it was first solved, and the best of each score so far.</summary>
    public sealed class LevelRecord
    {
        public string Id;
        public DateTime FirstSolvedUtc;
        public int BestCycles = int.MaxValue;
        public int BestSize = int.MaxValue;
        public int BestCrew = int.MaxValue;
    }

    /// <summary>What a submit opened up.</summary>
    public sealed class Unlocks
    {
        public readonly List<string> Levels = new List<string>();
        public readonly List<Chapter> Chapters = new List<Chapter>();
        /// <summary>The scores that earned a gold mark for the first time ("cycles", "size", "crew").</summary>
        public readonly List<string> NewGold = new List<string>();
        public readonly List<WorkshopItem> Workshop = new List<WorkshopItem>();
        public int GoldBefore, GoldAfter;
        public bool Any => Levels.Count > 0 || Chapters.Count > 0 || NewGold.Count > 0 || Workshop.Count > 0;
    }

    /// <summary>
    /// The player's progress: solved levels with their best scores, manual pages they've read,
    /// and the level they were last on. Only a passing Submit (visible cases and a hidden one)
    /// counts as solving. Saved as a small versioned text file; lines it doesn't understand are
    /// skipped, so an older game can read a newer save.
    /// <code>
    /// lockstep-progress 1
    /// last 05-handoff
    /// solved 01-delivery 2026-11-29T22:00:00Z cycles=7 size=4 crew=1
    /// seen MOVE
    /// </code>
    /// </summary>
    public sealed class Progress
    {
        const string Header = "lockstep-progress 1";

        readonly Dictionary<string, LevelRecord> solved = new Dictionary<string, LevelRecord>(StringComparer.Ordinal);
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public string LastLevel;

        public bool IsSolved(string levelId) => solved.ContainsKey(levelId);

        public LevelRecord Record(string levelId) => solved.TryGetValue(levelId, out LevelRecord r) ? r : null;

        public int SolvedCount => solved.Count;

        public IEnumerable<LevelRecord> Records => solved.Values;

        public bool HasSeen(string topic) => seen.Contains(topic);

        public void MarkSeen(string topic) => seen.Add(topic);

        /// <summary>
        /// Records a passing submit and returns what it opened: levels and chapters in the
        /// campaign, gold marks against the level's targets, and workshop tools.
        /// </summary>
        public Unlocks RecordSolved(string levelId, Score score, DateTime utc, Campaign campaign, Func<string, ParSpec> parOf = null)
        {
            var unlocks = new Unlocks();
            parOf = parOf ?? (_ => null);
            int goldBefore = Rewards.TotalGold(this, parOf);
            GoldMarks marksBefore = GoldMarks.Of(Record(levelId), parOf(levelId));
            var openBefore = campaign != null ? new HashSet<string>(campaign.OpenLevels(IsSolved, goldBefore)) : new HashSet<string>();
            var chaptersBefore = new HashSet<Chapter>();
            if (campaign != null)
                foreach (Chapter c in campaign.Chapters)
                    if (campaign.IsChapterOpen(c, IsSolved)) chaptersBefore.Add(c);

            if (!solved.TryGetValue(levelId, out LevelRecord record))
            {
                record = new LevelRecord { Id = levelId, FirstSolvedUtc = utc };
                solved[levelId] = record;
            }
            record.BestCycles = Math.Min(record.BestCycles, score.Cycles);
            record.BestSize = Math.Min(record.BestSize, score.Size);
            record.BestCrew = Math.Min(record.BestCrew, score.Crew);

            int goldAfter = Rewards.TotalGold(this, parOf);
            GoldMarks marksAfter = GoldMarks.Of(record, parOf(levelId));
            if (marksAfter.Cycles && !marksBefore.Cycles) unlocks.NewGold.Add("cycles");
            if (marksAfter.Size && !marksBefore.Size) unlocks.NewGold.Add("size");
            if (marksAfter.Crew && !marksBefore.Crew) unlocks.NewGold.Add("crew");
            unlocks.GoldBefore = goldBefore;
            unlocks.GoldAfter = goldAfter;
            foreach (WorkshopItem item in Workshop.Items)
                if (goldBefore < item.Gold && goldAfter >= item.Gold) unlocks.Workshop.Add(item);

            if (campaign != null)
            {
                foreach (string id in campaign.OpenLevels(IsSolved, goldAfter))
                    if (!openBefore.Contains(id)) unlocks.Levels.Add(id);
                foreach (Chapter c in campaign.Chapters)
                    if (!chaptersBefore.Contains(c) && campaign.IsChapterOpen(c, IsSolved)) unlocks.Chapters.Add(c);
            }
            return unlocks;
        }

        // ---- saving ----

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append(Header).Append('\n');
            if (!string.IsNullOrEmpty(LastLevel)) sb.Append("last ").Append(LastLevel).Append('\n');
            var ids = new List<string>(solved.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                LevelRecord r = solved[id];
                sb.Append("solved ").Append(id).Append(' ')
                    .Append(r.FirstSolvedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                    .Append(" cycles=").Append(r.BestCycles)
                    .Append(" size=").Append(r.BestSize)
                    .Append(" crew=").Append(r.BestCrew).Append('\n');
            }
            var topics = new List<string>(seen);
            topics.Sort(StringComparer.Ordinal);
            foreach (string t in topics) sb.Append("seen ").Append(t).Append('\n');
            return sb.ToString();
        }

        public static Progress Parse(string text)
        {
            var progress = new Progress();
            foreach (string raw in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                string[] words = raw.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 2) continue;
                switch (words[0])
                {
                    case "last":
                        progress.LastLevel = words[1];
                        break;
                    case "seen":
                        progress.seen.Add(words[1]);
                        break;
                    case "solved":
                    {
                        var record = new LevelRecord { Id = words[1] };
                        if (words.Length > 2 && DateTime.TryParse(words[2], CultureInfo.InvariantCulture,
                                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime when))
                            record.FirstSolvedUtc = when;
                        for (int i = 3; i < words.Length; i++)
                        {
                            int eq = words[i].IndexOf('=');
                            if (eq < 0 || !int.TryParse(words[i].Substring(eq + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
                            switch (words[i].Substring(0, eq))
                            {
                                case "cycles": record.BestCycles = v; break;
                                case "size": record.BestSize = v; break;
                                case "crew": record.BestCrew = v; break;
                            }
                        }
                        progress.solved[record.Id] = record;
                        break;
                    }
                }
            }
            return progress;
        }

        /// <summary>The saved progress, or a fresh start if there's no file or it can't be read.</summary>
        public static Progress Load(string path)
        {
            try
            {
                return File.Exists(path) ? Parse(File.ReadAllText(path)) : new Progress();
            }
            catch (IOException)
            {
                return new Progress();
            }
        }

        /// <summary>Writes beside the old file, then swaps it in, so a crash mid-save can't lose progress.</summary>
        public void Save(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = path + ".tmp";
            File.WriteAllText(temp, ToText());
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}
