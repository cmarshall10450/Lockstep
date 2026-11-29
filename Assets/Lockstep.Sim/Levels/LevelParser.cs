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
            var inputs = new List<InputSpec>();
            var outputs = new List<OutputSpec>();
            var declaredAt = new Dictionary<char, int>();

            string[] lines = (text ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            bool inMap = false;

            for (int li = 0; li < lines.Length; li++)
            {
                int lineNo = li + 1;
                string raw = lines[li].TrimEnd();

                if (inMap)
                {
                    bool endsMap = raw.Length == 0 || StartsWithWord(raw, "input") || StartsWithWord(raw, "output");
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
                else if (keyLower.StartsWith("input ", StringComparison.Ordinal) || keyLower.StartsWith("output ", StringComparison.Ordinal))
                {
                    bool isInput = keyLower.StartsWith("input ", StringComparison.Ordinal);
                    string idText = key.Substring(isInput ? 6 : 7).Trim();
                    if (idText.Length != 1 || idText[0] < 'A' || idText[0] > 'Z')
                        throw new LevelFormatException(lineNo, "Input/output ids must be a single letter A-Z");
                    char id = idText[0];
                    if (declaredAt.ContainsKey(id))
                        throw new LevelFormatException(lineNo, "'" + id + "' is already declared on line " + declaredAt[id]);
                    declaredAt[id] = lineNo;
                    if (isInput) inputs.Add(ParseInput(id, value, lineNo));
                    else outputs.Add(ParseOutput(id, value, lineNo));
                }
                else throw new LevelFormatException(lineNo, "Unknown key '" + key + "'");
            }

            if (string.IsNullOrEmpty(level.Id)) throw new LevelFormatException(0, "Missing 'id'");
            if (string.IsNullOrEmpty(level.Title)) level.Title = level.Id;
            if (rows.Count == 0) throw new LevelFormatException(0, "Missing 'map:'");
            level.Brief = string.Join("\n", briefLines);

            BuildGrid(level, rows, rowLines, inputs, outputs, declaredAt);
            level.Inputs = inputs.ToArray();
            level.Outputs = outputs.ToArray();
            return level;
        }

        static void BuildGrid(LevelDef level, List<string> rows, List<int> rowLines,
            List<InputSpec> inputs, List<OutputSpec> outputs, Dictionary<char, int> declaredAt)
        {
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
                            throw new LevelFormatException(rowLines[y], "'" + c + "' is on the map but not declared as an input or output");
                        if (!placed.Add(c))
                            throw new LevelFormatException(rowLines[y], "'" + c + "' appears twice on the map");
                        var input = inputs.Find(s => s.Id == c);
                        if (input != null) { input.Pos = pos; kind = TileKind.Input; }
                        else { outputs.Find(s => s.Id == c).Pos = pos; kind = TileKind.Output; }
                    }
                    else throw new LevelFormatException(rowLines[y], "Unknown map character '" + c + "'");

                    level.Tiles[y * width + x] = kind;
                    level.Glyphs[y * width + x] = glyph;
                }
            }

            foreach (var id in declaredAt.Keys)
                if (!placed.Contains(id))
                    throw new LevelFormatException(declaredAt[id], "'" + id + "' is declared but not on the map");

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
                    default:
                        throw new LevelFormatException(lineNo, "Unknown output option '" + words[0] + "'");
                }
            }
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
