using System;
using System.Collections.Generic;
using Lockstep.Sim;

namespace Lockstep.Playback
{
    /// <summary>One page of the in-game manual: an instruction or a factory component.</summary>
    public sealed class ManualPage
    {
        /// <summary>The instruction name (MOVE) or component keyword (SHELF).</summary>
        public string Key;
        public string Title;
        public string Syntax;
        /// <summary>How long it takes, e.g. "1 tick" or "waits".</summary>
        public string Ticks;
        public string Body;
        public string Example;
    }

    /// <summary>
    /// The manual's pages, and which levels bring them in. A page is introduced by the first
    /// level in campaign order that allows the instruction or contains the component, and it is
    /// readable once that level is open. Keep this in step with docs/RULES.md.
    /// </summary>
    public static class Manual
    {
        public static readonly IReadOnlyList<ManualPage> Pages = new[]
        {
            Page("MOVE", "Move", "MOVE N|E|S|W [n]", "n ticks",
                "Drive n tiles (default 1) in a direction, one tile per tick. Every step is checked for collisions: two robots on one tile, swapping places, or driving into a wall, machine or closed door all fail the run.",
                "MOVE E 4   ; four tiles east"),
            Page("GRAB", "Grab", "GRAB [N|E|S|W]", "1 tick, or waits",
                "Pick up a crate. With no direction, from the tile you're on: a crate on the floor, or the next crate at an input (waiting until it arrives). With a direction, reach into the next tile: an input, a shelf or an assembler. You can carry one crate.",
                "MOVE W\nGRAB       ; waits at the input until a crate is there"),
            Page("DROP", "Drop", "DROP [N|E|S|W]", "1 tick, or waits",
                "Put your crate down here, or with a direction, into the next tile: an output (delivered and checked), a shelf or an assembler bay. Not onto an input, another crate, a press or a doorway.",
                "MOVE E 4\nDROP       ; on the output: delivered"),
            Page("WAIT", "Wait", "WAIT n", "n ticks",
                "Do nothing for n ticks. Good for letting another robot pass, but crate arrival times and press cycles change between tests, so counting ticks breaks on the hidden case.",
                "WAIT 3"),
            Page("JMP", "Jump", "JMP label", "1 tick",
                "Carry on from a label. A label is a name followed by a colon, alone or before an instruction. Costs a tick, unlike REPEAT.",
                "top: GRAB\n  ...\n  JMP top"),
            Page("REPEAT", "Repeat", "REPEAT [n] ... END", "no ticks",
                "Run the lines between REPEAT and END n times, or forever with no count. Blocks nest, and passing REPEAT or END costs nothing. You may jump out of a block, but not into one.",
                "REPEAT 6\n  GRAB\n  MOVE E 4\n  DROP\n  MOVE W 4\nEND"),
            Page("HALT", "Halt", "HALT", "1 tick",
                "Stop this robot for good. Running off the end of the program also halts. The run fails as stalled if every robot halts with crates left.",
                "HALT"),
            Page("SIGNAL", "Signal", "SIGNAL name", "1 tick",
                "Add one to a named channel shared by all robots. Another robot's AWAIT takes it. Signals count up, and take effect from the next tick.",
                "DROP\nSIGNAL ready   ; tell robot 2 the crate is down"),
            Page("AWAIT", "Await", "AWAIT name", "waits",
                "Wait until a channel is above zero, then take one from it. If everyone is waiting and nobody can signal, the run fails as a deadlock and shows who waits for what.",
                "AWAIT ready\nGRAB"),
            Page("LOCK", "Lock", "LOCK name", "waits",
                "Wait until nobody holds the named lock, then take it. Use one to keep robots out of each other's way. Tools on racks are locks too, taken next to their rack.",
                "LOCK bridge\nMOVE S\n  ...\nUNLOCK bridge"),
            Page("UNLOCK", "Unlock", "UNLOCK name", "1 tick",
                "Give back a lock (or put a tool back on its rack) so a waiting robot can take it from the next tick.",
                "UNLOCK bridge"),
            Page("JIF", "Jump if", "JIF condition label", "1 tick",
                "Jump if the condition is true, as things stood at the start of the tick. Conditions: HELD (carrying), CRATE (crate here or ready at this input), >n <n =n (carried value), BLOCKED d (wall, machine, closed door or robot that way), SAFE d (driving that way next won't put you under a press), ON p (on pad or plate p). Put ! in front to negate.",
                "JIF >5 big\nwait: JIF !SAFE E wait"),
            Page("SHELF", "Shelf", "shelf S: capacity 2; fifo|stack", "",
                "A rack that stores up to its capacity of crates, worked from any side with GRAB d and DROP d. DROP waits while it's full and GRAB waits while it's empty, so two robots can keep pace with no signals. A fifo shelf gives back the oldest crate, a stack the newest.",
                "DROP E   ; onto the shelf to the east\nGRAB W   ; from the shelf to the west"),
            Page("DOOR", "Door and plates", "door D, plates d", "",
                "A door is open while a robot stands on one of its plates (its letter in lower case), and it never closes on a robot in the doorway. Shut, it's a wall: BLOCKED sees it, and driving into it is a collision. It opens from the tick after someone steps on the plate.",
                "AWAIT open   ; a partner is on the plate\nMOVE E       ; into the doorway"),
            Page("ASSEMBLER", "Assembler", "assembler M: from W E; time 3", "",
                "A machine with one bay per side listed. DROP d loads the bay on the side you're standing. When every bay is full it works for a few ticks, then holds one crate worth the sum of the parts, which GRAB d takes from any side. If a part never comes, the robot waiting for it shows up in the deadlock report.",
                "DROP E   ; load the west bay\nGRAB N   ; take the finished crate"),
            Page("RACK", "Tool rack", "rack H: tool hammer", "",
                "A tool is a lock you can only take and return next to its rack: LOCK hammer, UNLOCK hammer. Some outputs and machines need you to hold certain tools. When robots share tools, take them in one agreed order, or you can end up each holding what the next one needs.",
                "LOCK hammer\nLOCK wrench\nDROP N\nUNLOCK wrench\nUNLOCK hammer"),
            Page("PRESS", "Press", "press P: period 5; down 2", "",
                "A stamping press you can drive across, which slams down for part of every cycle and crushes whatever is under it. Where it is in its cycle changes between tests, so check with JIF SAFE d instead of counting ticks.",
                "wait: JIF !SAFE E wait\nMOVE E 2   ; across"),
        };

        static ManualPage Page(string key, string title, string syntax, string ticks, string body, string example) =>
            new ManualPage { Key = key, Title = title, Syntax = syntax, Ticks = ticks, Body = body, Example = example };

        public static ManualPage Find(string key)
        {
            foreach (ManualPage p in Pages)
                if (string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        /// <summary>Every manual topic a level uses: its allowed instructions, then its components.</summary>
        public static List<string> TopicsOf(LevelDef level)
        {
            var topics = new List<string>();
            if (level == null) return topics;
            foreach (Op op in OpNames.All)
                if (level.IsAllowed(op) && Find(OpNames.Name(op)) != null) topics.Add(OpNames.Name(op));
            if (level.Shelves.Length > 0) topics.Add("SHELF");
            if (level.Doors.Length > 0) topics.Add("DOOR");
            if (level.Machines.Length > 0) topics.Add("ASSEMBLER");
            if (level.Racks.Length > 0) topics.Add("RACK");
            if (level.Presses.Length > 0) topics.Add("PRESS");
            return topics;
        }

        /// <summary>Topics this level is the first to use, in campaign order.</summary>
        public static List<string> Introduced(Campaign campaign, Func<string, LevelDef> levelById, string levelId)
        {
            var earlier = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in campaign.Order)
            {
                if (id == levelId) break;
                foreach (string t in TopicsOf(levelById(id))) earlier.Add(t);
            }
            var introduced = new List<string>();
            foreach (string t in TopicsOf(levelById(levelId)))
                if (!earlier.Contains(t)) introduced.Add(t);
            return introduced;
        }

        /// <summary>Pages readable now: the topics of every open level.</summary>
        public static HashSet<string> Unlocked(IEnumerable<LevelDef> openLevels)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LevelDef level in openLevels)
                foreach (string t in TopicsOf(level)) keys.Add(t);
            return keys;
        }
    }
}
