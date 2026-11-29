using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lockstep.Sim
{
    public sealed class LevelFormatException : Exception
    {
        public readonly int Line;

        public LevelFormatException(int line, string message)
            : base(line > 0 ? "Line " + line + ": " + message : message)
        {
            Line = line;
        }
    }

    /// <summary>
    /// Parses the plain-text level format (see docs/RULES.md). Example:
    /// <code>
    /// id: 06-rush-hour
    /// title: Rush Hour
    /// allow: MOVE GRAB DROP JMP WAIT SIGNAL AWAIT
    ///
    /// map:
    /// #########
    /// #A1...2Z#
    /// #########
    ///
    /// input A: random 5 1..9; gap 3..14
    /// output Z: ordered
    /// </code>
    /// Map glyphs: '#' (or space) wall, '.' floor, '1'-'9' robot start (on floor),
    /// 'A'-'Z' an input or output declared below the map. Lines starting with ';' are comments.
    /// </summary>
    public static class LevelParser
    {
        public static LevelDef Parse(string text)
        {
            var level = new LevelDef();
            var briefLines = new List<string>();
            var rows = new List<string>();
            var rowLines = new List<int>();
            var d = new Declarations();
            var declaredAt = d.DeclaredAt;

            string[] lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            bool inMap = false;

            for (int li = 0; li < lines.Length; li++)
            {
                int lineNo = li + 1;
                string raw = lines[li].TrimEnd();

                if (inMap)
                {
                    bool endsMap = raw.Length == 0;
                    foreach (string kind in DeclarationKinds) endsMap |= StartsWithWord(raw, kind);
                    if (!endsMap)
                    {
                        rows.Add(raw);
                        rowLines.Add(lineNo);
                        continue;
                    }
                    inMap = false;
                }

                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";", StringComparison.Ordinal)) continue;

                int colon = line.IndexOf(':');
                if (colon < 0) throw new LevelFormatException(lineNo, "Expected 'key: value'");
                string key = line.Substring(0, colon).Trim();
                string value = line.Substring(colon + 1).Trim();
                string keyLower = key.ToLowerInvariant();

                if (keyLower == "map")
                {
                    if (rows.Count > 0) throw new LevelFormatException(lineNo, "Only one map is allowed");
                    inMap = true;
                }
                else if (keyLower == "id") level.Id = value;
                else if (keyLower == "title") level.Title = value;
                else if (keyLower == "brief") briefLines.Add(value);
                else if (keyLower == "tick-limit") level.TickLimit = ParseInt(value, lineNo, 1);
                else if (keyLower == "tests") level.TestCount = ParseInt(value, lineNo, 1);
                else if (keyLower == "allow") level.Allowed = ParseAllow(value, lineNo);
                else if (keyLower == "par") level.Par = ParsePar(value, lineNo);
                else if (TryDeclaration(keyLower, out string kind))
                {
                    string idText = key.Substring(kind.Length).Trim();
                    if (idText.Length != 1 || idText[0] < 'A' || idText[0] > 'Z')
                        throw new LevelFormatException(lineNo, "Ids must be a single letter A-Z");
                    char id = idText[0];
                    if (declaredAt.ContainsKey(id))
                        throw new LevelFormatException(lineNo, "'" + id + "' is already declared on line " + declaredAt[id]);
                    declaredAt[id] = lineNo;
                    switch (kind)
                    {
                        case "input": d.Inputs.Add(ParseInput(id, value, lineNo)); break;
                        case "output": d.Outputs.Add(ParseOutput(id, value, lineNo)); break;
                        case "shelf": d.Shelves.Add(ParseShelf(id, value, lineNo)); break;
                        case "door":
                            if (value.Length > 0) throw new LevelFormatException(lineNo, "A door has no options; put its plates on the map as '" + char.ToLowerInvariant(id) + "'");
                            d.Doors.Add(new DoorSpec { Id = id });
                            break;
                        case "assembler": d.Machines.Add(ParseMachine(id, value, lineNo)); break;
                        case "rack": d.Racks.Add(ParseRack(id, value, lineNo)); break;
                        default: d.Presses.Add(ParsePress(id, value, lineNo)); break;
                    }
                }
                else throw new LevelFormatException(lineNo, "Unknown key '" + key + "'");
            }

            if (string.IsNullOrEmpty(level.Id)) throw new LevelFormatException(0, "Missing 'id'");
            if (string.IsNullOrEmpty(level.Title)) level.Title = level.Id;
            if (rows.Count == 0) throw new LevelFormatException(0, "Missing 'map:'");
            level.Brief = string.Join("\n", briefLines);

            BuildGrid(level, rows, rowLines, d);
            level.Inputs = d.Inputs.ToArray();
            level.Outputs = d.Outputs.ToArray();
            level.Shelves = d.Shelves.ToArray();
            level.Doors = d.Doors.ToArray();
            level.Machines = d.Machines.ToArray();
            level.Racks = d.Racks.ToArray();
            level.Presses = d.Presses.ToArray();
            CheckTools(level, declaredAt);
            return level;
        }

        static readonly string[] DeclarationKinds = { "input", "output", "shelf", "door", "assembler", "rack", "press" };

        static bool TryDeclaration(string keyLower, out string kind)
        {
            foreach (string k in DeclarationKinds)
            {
                if (keyLower.StartsWith(k + " ", StringComparison.Ordinal))
                {
                    kind = k;
                    return true;
                }
            }
            kind = null;
            return false;
        }

        /// <summary>Everything declared below the map, by kind.</summary>
        sealed class Declarations
        {
            public readonly Dictionary<char, int> DeclaredAt = new Dictionary<char, int>();
            public readonly List<InputSpec> Inputs = new List<InputSpec>();
            public readonly List<OutputSpec> Outputs = new List<OutputSpec>();
            public readonly List<ShelfSpec> Shelves = new List<ShelfSpec>();
            public readonly List<DoorSpec> Doors = new List<DoorSpec>();
            public readonly List<MachineSpec> Machines = new List<MachineSpec>();
            public readonly List<RackSpec> Racks = new List<RackSpec>();
            public readonly List<PressSpec> Presses = new List<PressSpec>();

            /// <summary>Gives a declared letter its position and returns its tile kind.</summary>
            public TileKind Place(char id, Int2 pos)
            {
                InputSpec input = Inputs.Find(s => s.Id == id);
                if (input != null) { input.Pos = pos; return TileKind.Input; }
                OutputSpec output = Outputs.Find(s => s.Id == id);
                if (output != null) { output.Pos = pos; return TileKind.Output; }
                ShelfSpec shelf = Shelves.Find(s => s.Id == id);
                if (shelf != null) { shelf.Pos = pos; return TileKind.Shelf; }
                DoorSpec door = Doors.Find(s => s.Id == id);
                if (door != null) { door.Pos = pos; return TileKind.Door; }
                MachineSpec machine = Machines.Find(s => s.Id == id);
                if (machine != null) { machine.Pos = pos; return TileKind.Machine; }
                RackSpec rack = Racks.Find(s => s.Id == id);
                if (rack != null) { rack.Pos = pos; return TileKind.Rack; }
                Presses.Find(s => s.Id == id).Pos = pos;
                return TileKind.Press;
            }
        }

        static void CheckTools(LevelDef level, Dictionary<char, int> declaredAt)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RackSpec rack in level.Racks)
                if (!seen.Add(rack.Tool))
                    throw new LevelFormatException(declaredAt[rack.Id], "Two racks hold a tool called '" + rack.Tool + "'");
            foreach (OutputSpec o in level.Outputs)
                foreach (string tool in o.Tools)
                    if (level.RackOfTool(tool) < 0) throw new LevelFormatException(declaredAt[o.Id], "No rack holds a tool called '" + tool + "'");
            foreach (MachineSpec m in level.Machines)
                foreach (string tool in m.Tools)
                    if (level.RackOfTool(tool) < 0) throw new LevelFormatException(declaredAt[m.Id], "No rack holds a tool called '" + tool + "'");
        }

        static void BuildGrid(LevelDef level, List<string> rows, List<int> rowLines, Declarations d)
        {
            Dictionary<char, int> declaredAt = d.DeclaredAt;
            var plates = new Dictionary<char, List<Int2>>();
            int width = 0;
            foreach (var row in rows) width = Math.Max(width, row.Length);
            level.Width = width;
            level.Height = rows.Count;
            level.Tiles = new TileKind[width * rows.Count];
            level.Glyphs = new char[width * rows.Count];

            var robots = new SortedDictionary<int, Int2>();
            var placed = new HashSet<char>();

            for (int y = 0; y < rows.Count; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    char c = x < rows[y].Length ? rows[y][x] : '#';
                    var pos = new Int2(x, y);
                    TileKind kind;
                    char glyph = c;

                    if (c == '#' || c == ' ') { kind = TileKind.Wall; glyph = '#'; }
                    else if (c == '.') kind = TileKind.Floor;
                    else if (c >= '1' && c <= '9')
                    {
                        int index = c - '1';
                        if (robots.ContainsKey(index))
                            throw new LevelFormatException(rowLines[y], "Robot " + c + " appears twice");
                        robots[index] = pos;
                        kind = TileKind.Floor;
                        glyph = '.';
                    }
                    else if (c >= 'A' && c <= 'Z')
                    {
                        if (!declaredAt.ContainsKey(c))
                            throw new LevelFormatException(rowLines[y], "'" + c + "' is on the map but not declared below it");
                        if (!placed.Add(c))
                            throw new LevelFormatException(rowLines[y], "'" + c + "' appears twice on the map");
                        kind = d.Place(c, pos);
                    }
                    else if (c >= 'a' && c <= 'z')
                    {
                        char door = char.ToUpperInvariant(c);
                        if (d.Doors.Find(s => s.Id == door) == null)
                            throw new LevelFormatException(rowLines[y], "'" + c + "' is a plate, but there's no 'door " + door + "' declared");
                        if (!plates.TryGetValue(door, out var list)) plates[door] = list = new List<Int2>();
                        list.Add(pos);
                        kind = TileKind.Plate;
                    }
                    else throw new LevelFormatException(rowLines[y], "Unknown map character '" + c + "'");

                    level.Tiles[y * width + x] = kind;
                    level.Glyphs[y * width + x] = glyph;
                }
            }

            foreach (var id in declaredAt.Keys)
                if (!placed.Contains(id))
                    throw new LevelFormatException(declaredAt[id], "'" + id + "' is declared but not on the map");
            foreach (DoorSpec door in d.Doors)
            {
                if (!plates.TryGetValue(door.Id, out var list))
                    throw new LevelFormatException(declaredAt[door.Id], "Door " + door.Id + " has no plates: put '" + char.ToLowerInvariant(door.Id) + "' on the map");
                door.Plates = list.ToArray();
            }

            if (robots.Count == 0) throw new LevelFormatException(0, "The map has no robots (digits 1-9)");
            var starts = new Int2[robots.Count];
            for (int i = 0; i < robots.Count; i++)
            {
                if (!robots.ContainsKey(i))
                    throw new LevelFormatException(0, "Robots must be numbered 1.." + robots.Count + " with no gaps");
                starts[i] = robots[i];
            }
            level.RobotStarts = starts;
        }

        static InputSpec ParseInput(char id, string value, int lineNo)
        {
            var spec = new InputSpec { Id = id };
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToLowerInvariant())
                {
                    case "values":
                        if (words.Length < 2) throw new LevelFormatException(lineNo, "'values' needs at least one number");
                        spec.Values = new int[words.Length - 1];
                        for (int i = 1; i < words.Length; i++) spec.Values[i - 1] = ParseInt(words[i], lineNo, int.MinValue);
                        break;
                    case "random":
                        if (words.Length != 3) throw new LevelFormatException(lineNo, "Usage: random <count> <min>..<max>");
                        spec.RandomCount = ParseInt(words[1], lineNo, 1);
                        ParseRange(words[2], lineNo, out spec.RandomMin, out spec.RandomMax);
                        break;
                    case "gap":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: gap <n> or gap <min>..<max>");
                        ParseRange(words[1], lineNo, out spec.GapMin, out spec.GapMax);
                        if (spec.GapMin < 1) throw new LevelFormatException(lineNo, "Gaps must be at least 1");
                        break;
                    case "start":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: start <tick>");
                        spec.Start = ParseInt(words[1], lineNo, 0);
                        break;
                    case "batch":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: batch <crates>");
                        spec.Batch = ParseInt(words[1], lineNo, 1);
                        break;
                    default:
                        throw new LevelFormatException(lineNo, "Unknown input option '" + words[0] + "'");
                }
            }
            if (spec.CrateCount == 0) throw new LevelFormatException(lineNo, "Input " + id + " needs 'values' or 'random'");
            return spec;
        }

        static OutputSpec ParseOutput(char id, string value, int lineNo)
        {
            var spec = new OutputSpec { Id = id, Accept = new ValueFilter(FilterKind.All, 0) };
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToLowerInvariant())
                {
                    case "ordered":
                        spec.Ordered = true;
                        break;
                    case "accept":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: accept all|>n|<n|=n");
                        spec.Accept = ParseFilter(words[1], lineNo);
                        break;
                    case "tools":
                        spec.Tools = ParseTools(words, lineNo);
                        break;
                    default:
                        throw new LevelFormatException(lineNo, "Unknown output option '" + words[0] + "'");
                }
            }
            return spec;
        }

        static string[] ParseTools(string[] words, int lineNo)
        {
            if (words.Length < 2) throw new LevelFormatException(lineNo, "Usage: tools <name> [<name>...]");
            var tools = new string[words.Length - 1];
            for (int i = 1; i < words.Length; i++)
            {
                if (!Compiler.IsIdentifier(words[i])) throw new LevelFormatException(lineNo, "'" + words[i] + "' isn't a valid tool name");
                tools[i - 1] = words[i];
            }
            return tools;
        }

        static ParSpec ParsePar(string value, int lineNo)
        {
            var par = new ParSpec();
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: par: cycles <n>; size <n>; crew <n>");
                int n = ParseInt(words[1], lineNo, 1);
                switch (words[0].ToLowerInvariant())
                {
                    case "cycles": par.Cycles = n; break;
                    case "size": par.Size = n; break;
                    case "crew": par.Crew = n; break;
                    default: throw new LevelFormatException(lineNo, "Unknown par '" + words[0] + "': use cycles, size or crew");
                }
            }
            return par;
        }

        static ShelfSpec ParseShelf(char id, string value, int lineNo)
        {
            var spec = new ShelfSpec { Id = id };
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToLowerInvariant())
                {
                    case "capacity":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: capacity <crates>");
                        spec.Capacity = ParseInt(words[1], lineNo, 1);
                        if (spec.Capacity > 4) throw new LevelFormatException(lineNo, "A shelf holds at most 4 crates");
                        break;
                    case "fifo": spec.Stack = false; break;
                    case "stack": spec.Stack = true; break;
                    default: throw new LevelFormatException(lineNo, "Unknown shelf option '" + words[0] + "'");
                }
            }
            return spec;
        }

        static MachineSpec ParseMachine(char id, string value, int lineNo)
        {
            var spec = new MachineSpec { Id = id };
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                switch (words[0].ToLowerInvariant())
                {
                    case "from":
                        if (words.Length < 2) throw new LevelFormatException(lineNo, "Usage: from <sides>, e.g. from W E");
                        var bays = new List<Dir>();
                        for (int i = 1; i < words.Length; i++)
                        {
                            Dir side;
                            switch (words[i].ToUpperInvariant())
                            {
                                case "N": side = Dir.N; break;
                                case "E": side = Dir.E; break;
                                case "S": side = Dir.S; break;
                                case "W": side = Dir.W; break;
                                default: throw new LevelFormatException(lineNo, "'" + words[i] + "' isn't a side: use N, E, S or W");
                            }
                            if (bays.Contains(side)) throw new LevelFormatException(lineNo, "Side " + side + " is listed twice");
                            bays.Add(side);
                        }
                        spec.Bays = bays.ToArray();
                        break;
                    case "time":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: time <ticks>");
                        spec.Time = ParseInt(words[1], lineNo, 1);
                        break;
                    case "add":
                        if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: add <n>");
                        spec.Add = ParseInt(words[1], lineNo, int.MinValue);
                        break;
                    case "tools":
                        spec.Tools = ParseTools(words, lineNo);
                        break;
                    default: throw new LevelFormatException(lineNo, "Unknown assembler option '" + words[0] + "'");
                }
            }
            if (spec.Bays.Length == 0) throw new LevelFormatException(lineNo, "Assembler " + id + " needs 'from <sides>'");
            return spec;
        }

        static RackSpec ParseRack(char id, string value, int lineNo)
        {
            string[] words = value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 2 || !words[0].Equals("tool", StringComparison.OrdinalIgnoreCase))
                throw new LevelFormatException(lineNo, "Usage: rack " + id + ": tool <name>");
            if (!Compiler.IsIdentifier(words[1])) throw new LevelFormatException(lineNo, "'" + words[1] + "' isn't a valid tool name");
            return new RackSpec { Id = id, Tool = words[1] };
        }

        static PressSpec ParsePress(char id, string value, int lineNo)
        {
            var spec = new PressSpec { Id = id };
            foreach (var part in SplitParts(value))
            {
                string[] words = part.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length != 2) throw new LevelFormatException(lineNo, "Usage: press " + id + ": period <ticks>; down <ticks>");
                switch (words[0].ToLowerInvariant())
                {
                    case "period": spec.Period = ParseInt(words[1], lineNo, 2); break;
                    case "down": spec.Down = ParseInt(words[1], lineNo, 1); break;
                    default: throw new LevelFormatException(lineNo, "Unknown press option '" + words[0] + "'");
                }
            }
            if (spec.Down >= spec.Period) throw new LevelFormatException(lineNo, "The press must be up for at least one tick per period");
            return spec;
        }

        static ValueFilter ParseFilter(string text, int lineNo)
        {
            if (text.Equals("all", StringComparison.OrdinalIgnoreCase)) return new ValueFilter(FilterKind.All, 0);
            if (text.Length >= 2)
            {
                FilterKind kind;
                switch (text[0])
                {
                    case '>': kind = FilterKind.Greater; break;
                    case '<': kind = FilterKind.Less; break;
                    case '=': kind = FilterKind.Equal; break;
                    default: throw new LevelFormatException(lineNo, "Expected all, >n, <n or =n");
                }
                return new ValueFilter(kind, ParseInt(text.Substring(1), lineNo, int.MinValue));
            }
            throw new LevelFormatException(lineNo, "Expected all, >n, <n or =n");
        }

        static HashSet<Op> ParseAllow(string value, int lineNo)
        {
            if (value.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            var set = new HashSet<Op>();
            foreach (var word in value.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!OpNames.TryParse(word, out Op op)) throw new LevelFormatException(lineNo, "Unknown instruction '" + word + "'");
                set.Add(op == Op.End ? Op.Repeat : op);
            }
            return set;
        }

        static IEnumerable<string> SplitParts(string value)
        {
            foreach (var part in value.Split(';'))
            {
                string p = part.Trim();
                if (p.Length > 0) yield return p;
            }
        }

        static void ParseRange(string text, int lineNo, out int min, out int max)
        {
            int dots = text.IndexOf("..", StringComparison.Ordinal);
            if (dots < 0)
            {
                min = max = ParseInt(text, lineNo, int.MinValue);
                return;
            }
            min = ParseInt(text.Substring(0, dots), lineNo, int.MinValue);
            max = ParseInt(text.Substring(dots + 2), lineNo, int.MinValue);
            if (max < min) throw new LevelFormatException(lineNo, "Range " + text + " is backwards");
        }

        static int ParseInt(string text, int lineNo, int min)
        {
            if (!int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v))
                throw new LevelFormatException(lineNo, "'" + text + "' isn't a whole number");
            if (v < min) throw new LevelFormatException(lineNo, text + " is below the minimum of " + min);
            return v;
        }

        static bool StartsWithWord(string line, string word) =>
            line.StartsWith(word + " ", StringComparison.OrdinalIgnoreCase);
    }
}
