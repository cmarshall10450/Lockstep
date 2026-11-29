using System;
using System.Collections.Generic;
using System.IO;
using Lockstep.Sim;

namespace Lockstep.Playback
{
    /// <summary>Loads every level file in a folder, in file-name order. Broken files are kept with their error.</summary>
    public static class LevelLibrary
    {
        public sealed class Entry
        {
            public string Path;
            public LevelDef Level;
            public string Error;
        }

        public static List<Entry> LoadAll(string directory)
        {
            var entries = new List<Entry>();
            if (!Directory.Exists(directory)) return entries;

            var files = Directory.GetFiles(directory, "*.txt");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (var file in files)
            {
                var entry = new Entry { Path = file };
                try
                {
                    entry.Level = LevelParser.Parse(File.ReadAllText(file));
                }
                catch (LevelFormatException e)
                {
                    entry.Error = System.IO.Path.GetFileName(file) + ": " + e.Message;
                }
                entries.Add(entry);
            }
            return entries;
        }

        /// <summary>
        /// The campaign beside the level files, or null if there isn't one (or it's broken; the
        /// error says why). Without a campaign every level is open, in file order.
        /// </summary>
        public static Campaign LoadCampaign(string directory, out string error)
        {
            error = null;
            string path = System.IO.Path.Combine(directory, Campaign.FileName);
            if (!File.Exists(path)) return null;
            try
            {
                return Campaign.Parse(File.ReadAllText(path));
            }
            catch (CampaignFormatException e)
            {
                error = e.Message;
                return null;
            }
        }

        /// <summary>Puts entries in campaign order; levels the campaign doesn't list go last, in file order.</summary>
        public static List<Entry> InCampaignOrder(List<Entry> entries, Campaign campaign)
        {
            if (campaign == null) return entries;
            var byId = new Dictionary<string, Entry>(StringComparer.Ordinal);
            var rest = new List<Entry>();
            foreach (Entry e in entries)
            {
                if (e.Level != null && campaign.Contains(e.Level.Id) && !byId.ContainsKey(e.Level.Id)) byId[e.Level.Id] = e;
                else rest.Add(e);
            }
            var ordered = new List<Entry>();
            foreach (string id in campaign.Order)
                if (byId.TryGetValue(id, out Entry e)) ordered.Add(e);
            ordered.AddRange(rest);
            return ordered;
        }
    }

    /// <summary>The player's code for each level, saved as &lt;level id&gt;.lks.</summary>
    public sealed class SolutionStore
    {
        readonly string directory;

        public SolutionStore(string directory)
        {
            this.directory = directory;
        }

        public string PathFor(string levelId) => Path.Combine(directory, levelId + ".lks");

        /// <summary>The saved solution, or a starter with one comment per robot. Always has one source per robot.</summary>
        public Solution Load(LevelDef level)
        {
            string path = PathFor(level.Id);
            Solution solution = File.Exists(path) ? Solution.Parse(File.ReadAllText(path)) : new Solution();
            while (solution.Sources.Count < level.RobotCount)
                solution.Sources.Add("; robot " + (solution.Sources.Count + 1) + "\n");
            return solution;
        }

        public void Save(string levelId, Solution solution)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(PathFor(levelId), solution.ToText());
        }
    }
}
