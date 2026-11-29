using System;
using System.Collections.Generic;
using System.Text;

namespace Lockstep.Sim
{
    /// <summary>
    /// Player source for every robot. On disk (.lks) each robot's code follows a header line
    /// "@1", "@2", ... Text before the first header belongs to robot 1.
    /// </summary>
    public sealed class Solution
    {
        public readonly List<string> Sources;

        public Solution(params string[] sources)
        {
            Sources = new List<string>(sources);
        }

        public static Solution Parse(string text)
        {
            var sections = new SortedDictionary<int, StringBuilder>();
            int current = 1;
            foreach (var raw in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("@", StringComparison.Ordinal) && int.TryParse(line.Substring(1), out int robot) && robot >= 1)
                {
                    current = robot;
                    if (!sections.ContainsKey(current)) sections[current] = new StringBuilder();
                    continue;
                }
                if (!sections.TryGetValue(current, out var sb)) sections[current] = sb = new StringBuilder();
                sb.Append(raw).Append('\n');
            }

            int count = 0;
            foreach (var key in sections.Keys) count = Math.Max(count, key);
            var sources = new string[count];
            for (int i = 0; i < count; i++)
                sources[i] = sections.TryGetValue(i + 1, out var sb) ? sb.ToString().TrimEnd('\n') : string.Empty;
            return new Solution(sources);
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < Sources.Count; i++)
            {
                sb.Append('@').Append(i + 1).Append('\n');
                sb.Append(Sources[i].TrimEnd('\n')).Append('\n');
            }
            return sb.ToString();
        }
    }

    /// <summary>A solution compiled against a specific level.</summary>
    public sealed class CompiledSolution
    {
        public RobotProgram[] Programs { get; private set; }
        public SymbolTable Symbols { get; private set; }
        /// <summary>Errors that don't belong to a single robot's source.</summary>
        public List<string> SolutionErrors { get; } = new List<string>();

        public bool HasErrors
        {
            get
            {
                if (SolutionErrors.Count > 0) return true;
                foreach (var p in Programs)
                    if (p.HasErrors) return true;
                return false;
            }
        }

        /// <summary>Total instructions across all robots.</summary>
        public int Size
        {
            get
            {
                int size = 0;
                foreach (var p in Programs) size += p.Size;
                return size;
            }
        }

        /// <summary>Robots with at least one instruction.</summary>
        public int Crew
        {
            get
            {
                int crew = 0;
                foreach (var p in Programs)
                    if (p.Size > 0) crew++;
                return crew;
            }
        }

        public IEnumerable<string> Errors
        {
            get
            {
                foreach (var e in SolutionErrors) yield return e;
                for (int i = 0; i < Programs.Length; i++)
                    foreach (var d in Programs[i].Diagnostics)
                        yield return "Robot " + (i + 1) + ", line " + d.Line + ", col " + d.Column + ": " + d.Message;
            }
        }

        public static CompiledSolution Compile(LevelDef level, Solution solution)
        {
            var compiled = new CompiledSolution { Symbols = new SymbolTable(), Programs = new RobotProgram[level.RobotCount] };
            // Tools are locks that exist whether or not the code names them (outputs can need them).
            foreach (RackSpec rack in level.Racks) compiled.Symbols.Lock(rack.Tool);
            if (solution.Sources.Count > level.RobotCount)
            {
                for (int i = level.RobotCount; i < solution.Sources.Count; i++)
                    if (!string.IsNullOrWhiteSpace(solution.Sources[i]))
                        compiled.SolutionErrors.Add("This level only has " + level.RobotCount + " robot(s), but there's code for robot " + (i + 1));
            }
            for (int i = 0; i < level.RobotCount; i++)
            {
                string source = i < solution.Sources.Count ? solution.Sources[i] : string.Empty;
                compiled.Programs[i] = Compiler.Compile(source, compiled.Symbols, level.Allowed);
            }
            return compiled;
        }
    }
}
