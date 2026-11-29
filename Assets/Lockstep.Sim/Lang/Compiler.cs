using System;
using System.Collections.Generic;
using System.Globalization;

namespace Lockstep.Sim
{
    /// <summary>A compile error, positioned so the editor can draw a squiggle under it.</summary>
    public readonly struct Diagnostic
    {
        /// <summary>1-based.</summary>
        public readonly int Line;
        /// <summary>1-based.</summary>
        public readonly int Column;
        public readonly int Length;
        public readonly string Message;

        public Diagnostic(int line, int column, int length, string message)
        {
            Line = line;
            Column = column;
            Length = length;
            Message = message;
        }

        public override string ToString() => Line + ":" + Column + ": " + Message;
    }

    public sealed class RobotProgram
    {
        public static readonly RobotProgram Empty =
            new RobotProgram(new Instr[0], new Diagnostic[0], new Dictionary<string, int>());

        public readonly Instr[] Instructions;
        public readonly Diagnostic[] Diagnostics;
        public readonly IReadOnlyDictionary<string, int> Labels;

        public RobotProgram(Instr[] instructions, Diagnostic[] diagnostics, IReadOnlyDictionary<string, int> labels)
        {
            Instructions = instructions;
            Diagnostics = diagnostics;
            Labels = labels;
        }

        public bool HasErrors => Diagnostics.Length > 0;

        /// <summary>Instruction count, used for the "size" score. Labels and comments are free.</summary>
        public int Size => Instructions.Length;
    }

    /// <summary>
    /// Compiles robot source. Grammar, one statement per line:
    /// <code>
    ///   [label:]... [OP args...] [; comment]
    /// </code>
    /// Ops and directions are case-insensitive. A label may share a line with an instruction.
    /// </summary>
    public static class Compiler
    {
        struct Token
        {
            public string Text;
            public int Column;
        }

        struct PendingJump
        {
            public int Index;
            public Token Label;
            public int Line;
        }

        public static RobotProgram Compile(string source, SymbolTable symbols, ICollection<Op> allowed = null)
        {
            var instrs = new List<Instr>();
            var diags = new List<Diagnostic>();
            var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var jumps = new List<PendingJump>();

            string[] lines = (source ?? string.Empty).Replace("\r\n", "\n").Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                int line = li + 1;
                List<Token> tokens = Tokenize(lines[li]);
                int t = 0;

                while (t < tokens.Count && tokens[t].Text.EndsWith(":", StringComparison.Ordinal))
                {
                    Token tok = tokens[t++];
                    string name = tok.Text.Substring(0, tok.Text.Length - 1);
                    if (!IsIdentifier(name))
                        diags.Add(At(line, tok, "'" + name + "' isn't a valid label name"));
                    else if (labels.ContainsKey(name))
                        diags.Add(At(line, tok, "Label '" + name + "' is already defined"));
                    else
                        labels[name] = instrs.Count;
                }
                if (t >= tokens.Count) continue;

                Token opTok = tokens[t];
                var args = tokens.GetRange(t + 1, tokens.Count - t - 1);

                if (!OpNames.TryParse(opTok.Text, out Op op))
                {
                    diags.Add(At(line, opTok, "Unknown instruction '" + opTok.Text + "'"));
                    continue;
                }
                if (allowed != null && !allowed.Contains(op))
                {
                    diags.Add(At(line, opTok, OpNames.Name(op) + " isn't available in this level"));
                    continue;
                }
                if (args.Count != ArgCount(op))
                {
                    diags.Add(At(line, opTok, "Usage: " + Usage(op)));
                    continue;
                }

                switch (op)
                {
                    case Op.Move:
                        if (TryParseDir(args[0].Text, out Dir dir))
                            instrs.Add(new Instr(op, dir, 0, default, line));
                        else
                            diags.Add(At(line, args[0], "Expected a direction: N, E, S or W"));
                        break;

                    case Op.Wait:
                        if (int.TryParse(args[0].Text, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks)
                            && ticks >= 1 && ticks <= 9999)
                            instrs.Add(new Instr(op, default, ticks, default, line));
                        else
                            diags.Add(At(line, args[0], "WAIT needs a whole number of ticks from 1 to 9999"));
                        break;

                    case Op.Jmp:
                        if (CheckIdentifier(args[0], line, "label", diags))
                        {
                            jumps.Add(new PendingJump { Index = instrs.Count, Label = args[0], Line = line });
                            instrs.Add(new Instr(op, default, -1, default, line));
                        }
                        break;

                    case Op.Jif:
                        if (!TryParseCondition(args[0].Text, out Condition cond))
                        {
                            diags.Add(At(line, args[0], "Expected a condition: HELD, CRATE, >n, <n or =n (prefix ! to negate)"));
                            break;
                        }
                        if (CheckIdentifier(args[1], line, "label", diags))
                        {
                            jumps.Add(new PendingJump { Index = instrs.Count, Label = args[1], Line = line });
                            instrs.Add(new Instr(op, default, -1, cond, line));
                        }
                        break;

                    case Op.Signal:
                    case Op.Await:
                        if (CheckIdentifier(args[0], line, "channel", diags))
                            instrs.Add(new Instr(op, default, symbols.Channel(args[0].Text), default, line));
                        break;

                    case Op.Lock:
                    case Op.Unlock:
                        if (CheckIdentifier(args[0], line, "lock", diags))
                            instrs.Add(new Instr(op, default, symbols.Lock(args[0].Text), default, line));
                        break;

                    default: // GRAB, DROP, HALT
                        instrs.Add(new Instr(op, default, 0, default, line));
                        break;
                }
            }

            foreach (var jump in jumps)
            {
                string name = jump.Label.Text;
                if (labels.TryGetValue(name, out int target))
                    instrs[jump.Index] = instrs[jump.Index].WithArg(target);
                else
                    diags.Add(At(jump.Line, jump.Label, "No label named '" + name + "'"));
            }

            diags.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
            return new RobotProgram(instrs.ToArray(), diags.ToArray(), labels);
        }

        public static int ArgCount(Op op)
        {
            switch (op)
            {
                case Op.Grab:
                case Op.Drop:
                case Op.Halt:
                    return 0;
                case Op.Jif:
                    return 2;
                default:
                    return 1;
            }
        }

        public static string Usage(Op op)
        {
            switch (op)
            {
                case Op.Move: return "MOVE N|E|S|W";
                case Op.Wait: return "WAIT ticks";
                case Op.Jmp: return "JMP label";
                case Op.Jif: return "JIF condition label";
                case Op.Signal: return "SIGNAL channel";
                case Op.Await: return "AWAIT channel";
                case Op.Lock: return "LOCK name";
                case Op.Unlock: return "UNLOCK name";
                default: return OpNames.Name(op);
            }
        }

        static List<Token> Tokenize(string line)
        {
            var tokens = new List<Token>();
            int i = 0;
            while (i < line.Length)
            {
                char c = line[i];
                if (c == ';') break;
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                int start = i;
                while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] != ';')
                {
                    // A colon ends a label token, so "loop:MOVE E" works without a space.
                    if (line[i++] == ':') break;
                }
                tokens.Add(new Token { Text = line.Substring(start, i - start), Column = start + 1 });
            }
            return tokens;
        }

        static bool TryParseDir(string text, out Dir dir)
        {
            switch (text.ToUpperInvariant())
            {
                case "N": case "NORTH": case "UP": dir = Dir.N; return true;
                case "E": case "EAST": case "RIGHT": dir = Dir.E; return true;
                case "S": case "SOUTH": case "DOWN": dir = Dir.S; return true;
                case "W": case "WEST": case "LEFT": dir = Dir.W; return true;
                default: dir = Dir.N; return false;
            }
        }

        static bool TryParseCondition(string text, out Condition cond)
        {
            cond = default;
            bool negated = text.StartsWith("!", StringComparison.Ordinal);
            string body = (negated ? text.Substring(1) : text).ToUpperInvariant();

            if (body == "HELD") { cond = new Condition(ConditionKind.Held, 0, negated); return true; }
            if (body == "CRATE") { cond = new Condition(ConditionKind.Crate, 0, negated); return true; }
            if (body.Length < 2) return false;

            ConditionKind kind;
            switch (body[0])
            {
                case '>': kind = ConditionKind.Greater; break;
                case '<': kind = ConditionKind.Less; break;
                case '=': kind = ConditionKind.Equal; break;
                default: return false;
            }
            if (!int.TryParse(body.Substring(1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
                return false;
            cond = new Condition(kind, value, negated);
            return true;
        }

        static bool CheckIdentifier(Token tok, int line, string what, List<Diagnostic> diags)
        {
            if (IsIdentifier(tok.Text)) return true;
            diags.Add(At(line, tok, "'" + tok.Text + "' isn't a valid " + what + " name"));
            return false;
        }

        public static bool IsIdentifier(string s)
        {
            if (string.IsNullOrEmpty(s) || !(char.IsLetter(s[0]) || s[0] == '_')) return false;
            foreach (char c in s)
                if (!(char.IsLetterOrDigit(c) || c == '_')) return false;
            return true;
        }

        static Diagnostic At(int line, Token tok, string message) =>
            new Diagnostic(line, tok.Column, tok.Text.Length, message);
    }
}
