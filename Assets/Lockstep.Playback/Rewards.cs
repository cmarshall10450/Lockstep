using System;
using System.Collections.Generic;
using Lockstep.Sim;

namespace Lockstep.Playback
{
    /// <summary>The three gold marks a level can give: one per score target met.</summary>
    public readonly struct GoldMarks
    {
        public readonly bool Cycles, Size, Crew;

        public GoldMarks(bool cycles, bool size, bool crew)
        {
            Cycles = cycles;
            Size = size;
            Crew = crew;
        }

        public int Count => (Cycles ? 1 : 0) + (Size ? 1 : 0) + (Crew ? 1 : 0);

        /// <summary>The marks a solved level's best scores earn against its targets.</summary>
        public static GoldMarks Of(LevelRecord record, ParSpec par)
        {
            if (record == null || par == null) return default;
            return new GoldMarks(
                par.Cycles > 0 && record.BestCycles <= par.Cycles,
                par.Size > 0 && record.BestSize <= par.Size,
                par.Crew > 0 && record.BestCrew <= par.Crew);
        }
    }

    /// <summary>
    /// A workshop tool: something that helps the player study runs, opened by gold marks. None of
    /// them change the rules or a score; they only read the simulation, so scores stay comparable.
    /// </summary>
    public sealed class WorkshopItem
    {
        public string Key;
        public string Name;
        public string Description;
        /// <summary>Gold marks needed to open it.</summary>
        public int Gold;
    }

    public static class Workshop
    {
        public const string RandomCases = "random-cases";
        public const string WaitGraph = "wait-graph";
        public const string Breakpoints = "breakpoints";
        public const string RobotLanes = "robot-lanes";
        public const string PaintJobs = "paint-jobs";

        public static readonly IReadOnlyList<WorkshopItem> Items = new[]
        {
            new WorkshopItem { Key = RandomCases, Gold = 3, Name = "Random test cases",
                Description = "A fourth test button that runs a new random case each time, like the hidden one on Submit, so you can hunt for the case that breaks you." },
            new WorkshopItem { Key = WaitGraph, Gold = 6, Name = "Live wait graph",
                Description = "Over the board, who is waiting for what at every tick, and who holds it: the deadlock report, before the deadlock." },
            new WorkshopItem { Key = Breakpoints, Gold = 10, Name = "Breakpoints",
                Description = "Click a line number to set a breakpoint. Playback pauses whenever a robot reaches that line." },
            new WorkshopItem { Key = RobotLanes, Gold = 15, Name = "Robot lanes",
                Description = "One strip per robot under the timeline, coloured by what it was doing at each tick: moving, working, waiting or stopped. Contention shows up as colour." },
            new WorkshopItem { Key = PaintJobs, Gold = 20, Name = "Paint jobs",
                Description = "Repaint the crew: pick another set of robot colours here." },
        };

        public static WorkshopItem Find(string key)
        {
            foreach (WorkshopItem item in Items)
                if (item.Key == key) return item;
            return null;
        }

        public static bool IsOpen(string key, int gold)
        {
            WorkshopItem item = Find(key);
            return item != null && gold >= item.Gold;
        }
    }

    public static class Rewards
    {
        /// <summary>Gold marks across every solved level.</summary>
        public static int TotalGold(Progress progress, Func<string, ParSpec> parOf)
        {
            int total = 0;
            foreach (LevelRecord r in progress.Records)
                total += GoldMarks.Of(r, parOf(r.Id)).Count;
            return total;
        }

        /// <summary>Gold marks there are to earn across these levels.</summary>
        public static int PossibleGold(IEnumerable<LevelDef> levels)
        {
            int total = 0;
            foreach (LevelDef level in levels)
            {
                if (level?.Par == null) continue;
                if (level.Par.Cycles > 0) total++;
                if (level.Par.Size > 0) total++;
                if (level.Par.Crew > 0) total++;
            }
            return total;
        }
    }
}
