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
        /// <summary>Loop counters a robot needs: the deepest nesting of counted REPEAT blocks.</summary>
        public readonly int LoopSlots;
        readonly int size;

        public RobotProgram(Instr[] instructions, Diagnostic[] diagnostics, IReadOnlyDictionary<string, int> labels, int loopSlots = 0)
        {
            Instructions = instructions;
            Diagnostics = diagnostics;
            Labels = labels;
            LoopSlots = loopSlots;
            foreach (var ins in instructions)
                if (ins.Op != Op.End) size++;
        }

        public bool HasErrors => Diagnostics.Length > 0;

        /// <summary>
        /// Instruction count, used for the "size" score. Labels, comments and END are free, and
        /// <c>MOVE E 5</c> counts once.
        /// </summary>
        public int Size => size;
    }

    /// <summary>
    /// Compiles robot source. Grammar, one statement per line:
    /// <code>
    ///   [label:]... [OP args...] [; comment]
    /// </code>
    /// Ops and directions are case-insensitive. A label may share a line with an instruction.
    /// <c>REPEAT [n]</c> ... <c>END</c> blocks nest. They compile to zero-tick markers that the
    /// simulation passes through (see <see cref="Simulation"/>).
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
            /// <summary>The REPEAT block the jump is in.</summary>
            public int Block;
        }

        /// <summary>A REPEAT block being compiled (or the top level, which has no REPEAT).</summary>
        sealed class Block
        {
            public int Id;
            public Block Parent;
            public int RepeatIndex = -1;
            public int Line;
            public Token Token;
            public int Slot;
            public bool Counted;
            /// <summary>Whether the block contains an instruction that takes a tick.</summary>
            public bool HasWork;

            public bool IsInside(int blockId)
            {
                for (Block b = this; b != null; b = b.Parent)
                    if (b.Id == blockId) return true;
                return false;
            }
        }

        public const int MaxCount = 9999;

        public static RobotProgram Compile(string source, SymbolTable symbols, ICollection<Op> allowed = null)
        {
            var instrs = new List<Instr>();
            var diags = new List<Diagnostic>();
            var labels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var labelBlocks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var jumps = new List<PendingJump>();
            var blocks = new List<Block>();
            var block = new Block { Id = 0 };
            blocks.Add(block);
            int countedDepth = 0, loopSlots = 0;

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
                    {
                        labels[name] = instrs.Count;
                        labelBlocks[name] = block.Id;
                    }
                }
                if (t >= tokens.Count) continue;

                Token opTok = tokens[t];
                var args = tokens.GetRange(t + 1, tokens.Count - t - 1);

                // Any line other than REPEAT/END means its blocks aren't empty, even if the line
                // has an error, so the error isn't buried under "empty REPEAT" ones.
                if (!OpNames.TryParse(opTok.Text, out Op parsed) || (parsed != Op.Repeat && parsed != Op.End))
                {
                    for (Block b = block; b != null; b = b.Parent) b.HasWork = true;
                }

                if (!OpNames.TryParse(opTok.Text, out Op op))
                {
                    diags.Add(At(line, opTok, "Unknown instruction '" + opTok.Text + "'"));
                    continue;
                }
                if (allowed != null && !allowed.Contains(op == Op.End ? Op.Repeat : op))
                {
                    diags.Add(At(line, opTok, OpNames.Name(op) + " isn't available in this level"));
                    continue;
                }
                if (args.Count < MinArgs(op) || args.Count > MaxArgs(op))
                {
                    diags.Add(At(line, opTok, "Usage: " + Usage(op)));
                    if (op == Op.Repeat) OpenBlock(ref block, blocks, instrs, line, opTok, false, ref countedDepth, ref loopSlots, 0);
                    else if (op == Op.End) CloseBlock(ref block, instrs, line, opTok, diags, ref countedDepth);
                    continue;
                }

                switch (op)
                {
                    case Op.Move:
                    {
                        if (!TryParseDir(args[0].Text, out Dir dir))
                        {
                            diags.Add(At(line, args[0], "Expected a direction: N, E, S or W"));
                            break;
                        }
                        int count = 1;
                        if (args.Count == 2 && !TryParseCount(args[1], line, "MOVE", "tiles", diags, out count)) break;
                        instrs.Add(new Instr(op, dir, count, default, line));
                        break;
                    }

                    case Op.Grab:
                    case Op.Drop:
                        if (args.Count == 0) instrs.Add(new Instr(op, default, 0, default, line));
                        else if (TryParseDir(args[0].Text, out Dir reach)) instrs.Add(new Instr(op, reach, 1, default, line));
                        else diags.Add(At(line, args[0], "Expected a direction to reach in: N, E, S or W"));
                        break;

                    case Op.Wait:
                        if (TryParseCount(args[0], line, "WAIT", "ticks", diags, out int ticks))
                            instrs.Add(new Instr(op, default, ticks, default, line));
                        break;

                    case Op.Repeat:
                    {
                        int times = 0;
                        if (args.Count == 1 && !TryParseCount(args[0], line, "REPEAT", "times", diags, out times)) times = 1;
                        OpenBlock(ref block, blocks, instrs, line, opTok, args.Count == 1, ref countedDepth, ref loopSlots, times);
                        break;
                    }

                    case Op.End:
                        CloseBlock(ref block, instrs, line, opTok, diags, ref countedDepth);
                        break;

                    case Op.Jmp:
                        if (CheckIdentifier(args[0], line, "label", diags))
                        {
                            jumps.Add(new PendingJump { Index = instrs.Count, Label = args[0], Line = line, Block = block.Id });
                            instrs.Add(new Instr(op, default, -1, default, line));
                        }
                        break;

                    case Op.Jif:
                    {
                        if (!TryParseCondition(args[0].Text, out Condition cond, out bool needsOperand))
                        {
                            diags.Add(At(line, args[0], "Expected a condition: HELD, CRATE, BLOCKED dir, SAFE dir, ON pad, >n, <n or =n (prefix ! to negate)"));
                            break;
                        }
                        if (args.Count != (needsOperand ? 3 : 2))
                        {
                            diags.Add(At(line, opTok, needsOperand
                                ? "Usage: JIF " + args[0].Text.ToUpperInvariant() + (cond.Kind == ConditionKind.On ? " pad" : " N|E|S|W") + " label"
                                : "Usage: JIF condition label"));
                            break;
                        }
                        if (needsOperand)
                        {
                            Token operand = args[1];
                            if (cond.Kind != ConditionKind.On)
                            {
                                if (!TryParseDir(operand.Text, out Dir d))
                                {
                                    diags.Add(At(line, operand, "Expected a direction: N, E, S or W"));
                                    break;
                                }
                                cond = new Condition(cond.Kind, (int)d, cond.Negated);
                            }
                            else
                            {
                                string pad = operand.Text.ToUpperInvariant();
                                if (pad.Length != 1 || pad[0] < 'A' || pad[0] > 'Z')
                                {
                                    diags.Add(At(line, operand, "Expected a pad letter, A to Z"));
                                    break;
                                }
                                cond = new Condition(cond.Kind, pad[0], cond.Negated);
                            }
                        }
                        Token target = args[args.Count - 1];
                        if (CheckIdentifier(target, line, "label", diags))
                        {
                            jumps.Add(new PendingJump { Index = instrs.Count, Label = target, Line = line, Block = block.Id });
                            instrs.Add(new Instr(op, default, -1, cond, line));
                        }
                        break;
                    }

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

                    default: // HALT
                        instrs.Add(new Instr(op, default, 0, default, line));
                        break;
                }
            }

            for (Block open = block; open.Parent != null; open = open.Parent)
                diags.Add(At(open.Line, open.Token, "This REPEAT has no END"));

            foreach (var jump in jumps)
            {
                string name = jump.Label.Text;
                if (!labels.TryGetValue(name, out int target))
                {
                    diags.Add(At(jump.Line, jump.Label, "No label named '" + name + "'"));
                    continue;
                }
                // A loop counter is set by its REPEAT, so jumping into a block from outside would
                // skip that. Jumping out of a block, or within one, is fine.
                if (!blocks[jump.Block].IsInside(labelBlocks[name]))
                {
                    diags.Add(At(jump.Line, jump.Label, "Can't jump into a REPEAT block from outside it"));
                    continue;
                }
                instrs[jump.Index] = instrs[jump.Index].WithArg(target);
            }

            diags.Sort((a, b) => a.Line != b.Line ? a.Line.CompareTo(b.Line) : a.Column.CompareTo(b.Column));
            return new RobotProgram(instrs.ToArray(), diags.ToArray(), labels, loopSlots);
        }

        static void OpenBlock(ref Block block, List<Block> blocks, List<Instr> instrs, int line, Token tok,
            bool counted, ref int countedDepth, ref int loopSlots, int times)
        {
            int slot = 0;
            if (counted)
            {
                slot = countedDepth++;
                loopSlots = Math.Max(loopSlots, countedDepth);
            }
            block = new Block
            {
                Id = blocks.Count,
                Parent = block,
                RepeatIndex = instrs.Count,
                Line = line,
                Token = tok,
                Slot = slot,
                Counted = counted,
            };
            blocks.Add(block);
            instrs.Add(new Instr(Op.Repeat, default, counted ? times : 0, default, line, slot));
        }

        static void CloseBlock(ref Block block, List<Instr> instrs, int line, Token tok, List<Diagnostic> diags, ref int countedDepth)
        {
            if (block.Parent == null)
            {
                diags.Add(At(line, tok, "END without a REPEAT"));
                return;
            }
            // An empty forever loop would spin without ever taking a tick.
            if (!block.HasWork) diags.Add(At(block.Line, block.Token, "This REPEAT block has nothing to repeat"));
            if (block.Counted) countedDepth--;
            instrs.Add(new Instr(Op.End, default, block.RepeatIndex, default, line, block.Slot));
            block = block.Parent;
        }

        static bool TryParseCount(Token tok, int line, string op, string unit, List<Diagnostic> diags, out int count)
        {
            if (int.TryParse(tok.Text, NumberStyles.None, CultureInfo.InvariantCulture, out count)
                && count >= 1 && count <= MaxCount)
                return true;
            diags.Add(At(line, tok, op + " needs a whole number of " + unit + " from 1 to " + MaxCount));
            return false;
        }

        public static int MinArgs(Op op)
        {
            switch (op)
            {
                case Op.Grab:
                case Op.Drop:
                case Op.Halt:
                case Op.Repeat:
                case Op.End:
                    return 0;
                case Op.Jif:
                    return 2;
                default:
                    return 1;
            }
        }

        public static int MaxArgs(Op op)
        {
            switch (op)
            {
                case Op.Halt:
                case Op.End:
                    return 0;
                case Op.Move:
                    return 2;
                case Op.Jif:
                    return 3;
                default:
                    return 1;
            }
        }

        public static string Usage(Op op)
        {
            switch (op)
            {
                case Op.Move: return "MOVE N|E|S|W [tiles]";
                case Op.Wait: return "WAIT ticks";
                case Op.Grab: return "GRAB [N|E|S|W]";
                case Op.Drop: return "DROP [N|E|S|W]";
                case Op.Repeat: return "REPEAT [times] ... END";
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

        /// <summary>Parses a JIF condition. BLOCKED and ON take an operand, the next token.</summary>
        static bool TryParseCondition(string text, out Condition cond, out bool needsOperand)
        {
            cond = default;
            needsOperand = false;
            bool negated = text.StartsWith("!", StringComparison.Ordinal);
            string body = (negated ? text.Substring(1) : text).ToUpperInvariant();

            if (body == "HELD") { cond = new Condition(ConditionKind.Held, 0, negated); return true; }
            if (body == "CRATE") { cond = new Condition(ConditionKind.Crate, 0, negated); return true; }
            if (body == "BLOCKED" || body == "ON" || body == "SAFE")
            {
                cond = new Condition(body == "ON" ? ConditionKind.On : body == "SAFE" ? ConditionKind.Safe : ConditionKind.Blocked, 0, negated);
                needsOperand = true;
                return true;
            }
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
