using System.Text;
using Lockstep.Sim;

namespace Lockstep.View
{
    /// <summary>
    /// Turns robot source into UI Toolkit rich text with one colour per token kind. It follows the
    /// compiler's grammar loosely (labels, then an op, then that op's arguments) but never reports
    /// errors: that's the compiler's job, shown as squiggles.
    /// </summary>
    public static class SyntaxHighlighter
    {
        public const string Plain = "#D6DCE5";
        const string Keyword = "#C792EA";
        const string Unavailable = "#FF6B6B";
        const string Direction = "#82AAFF";
        const string Number = "#F78C6C";
        const string Label = "#FFCB6B";
        const string Condition = "#89DDFF";
        const string Channel = "#C3E88D";
        const string LockName = "#FFB86C";
        const string Comment = "#5F6B7D";

        public static string ToRichText(string source, LevelDef level)
        {
            var sb = new StringBuilder(source.Length * 2);
            string[] lines = source.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append('\n');
                HighlightLine(sb, lines[i], level);
            }
            return sb.ToString();
        }

        static void HighlightLine(StringBuilder sb, string line, LevelDef level)
        {
            int comment = line.IndexOf(';');
            string code = comment >= 0 ? line.Substring(0, comment) : line;

            bool opSeen = false;
            Op op = default;
            bool knownOp = false;
            int arg = 0;
            bool sensor = false; // JIF BLOCKED dir / JIF ON pad: one more argument before the label
            int i = 0;
            while (i < code.Length)
            {
                if (char.IsWhiteSpace(code[i]))
                {
                    sb.Append(code[i]);
                    i++;
                    continue;
                }
                int start = i;
                while (i < code.Length && !char.IsWhiteSpace(code[i])) i++;
                string token = code.Substring(start, i - start);

                string color;
                if (!opSeen && token.EndsWith(":"))
                {
                    color = Label;
                }
                else if (!opSeen)
                {
                    opSeen = true;
                    knownOp = OpNames.TryParse(token, out op);
                    color = !knownOp ? Plain : level == null || level.IsAllowed(op) ? Keyword : Unavailable;
                }
                else
                {
                    if (knownOp && op == Op.Jif && arg == 0)
                    {
                        string body = token.TrimStart('!').ToUpperInvariant();
                        sensor = body == "BLOCKED" || body == "ON" || body == "SAFE";
                    }
                    color = knownOp ? ArgumentColor(op, arg, sensor) : Plain;
                    arg++;
                }
                Append(sb, token, color);
            }

            if (comment >= 0) Append(sb, line.Substring(comment), Comment);
        }

        static string ArgumentColor(Op op, int index, bool sensor)
        {
            switch (op)
            {
                case Op.Move: return index == 0 ? Direction : Number;
                case Op.Grab:
                case Op.Drop: return Direction;
                case Op.Wait:
                case Op.Repeat: return Number;
                case Op.Jmp: return Label;
                case Op.Jif: return index == 0 || (sensor && index == 1) ? Condition : Label;
                case Op.Signal:
                case Op.Await: return Channel;
                case Op.Lock:
                case Op.Unlock: return LockName;
                default: return Plain;
            }
        }

        static void Append(StringBuilder sb, string text, string color)
        {
            sb.Append("<color=").Append(color).Append('>');
            // '<' would start a rich-text tag (JIF <5 loop), so it goes through literally.
            if (text.IndexOf('<') >= 0) sb.Append("<noparse>").Append(text).Append("</noparse>");
            else sb.Append(text);
            sb.Append("</color>");
        }
    }
}
