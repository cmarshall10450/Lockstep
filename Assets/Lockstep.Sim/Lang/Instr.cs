using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    public enum Op { Move, Grab, Drop, Wait, Jmp, Jif, Signal, Await, Lock, Unlock, Halt }

    public enum ConditionKind { Held, Crate, Greater, Less, Equal }

    /// <summary>The test in <c>JIF cond label</c>. Value comparisons are false when not holding a crate.</summary>
    public readonly struct Condition
    {
        public readonly ConditionKind Kind;
        public readonly int Value;
        public readonly bool Negated;

        public Condition(ConditionKind kind, int value, bool negated)
        {
            Kind = kind;
            Value = value;
            Negated = negated;
        }

        public override string ToString()
        {
            string core;
            switch (Kind)
            {
                case ConditionKind.Held: core = "HELD"; break;
                case ConditionKind.Crate: core = "CRATE"; break;
                case ConditionKind.Greater: core = ">" + Value; break;
                case ConditionKind.Less: core = "<" + Value; break;
                default: core = "=" + Value; break;
            }
            return Negated ? "!" + core : core;
        }
    }

    /// <summary>One compiled instruction. Every instruction takes exactly one tick (WAIT n takes n).</summary>
    public readonly struct Instr
    {
        public readonly Op Op;
        /// <summary>MOVE direction.</summary>
        public readonly Dir Dir;
        /// <summary>WAIT: tick count. JMP/JIF: target instruction index. SIGNAL/AWAIT: channel id. LOCK/UNLOCK: lock id.</summary>
        public readonly int Arg;
        /// <summary>JIF condition.</summary>
        public readonly Condition Cond;
        /// <summary>1-based source line, for highlighting the running line.</summary>
        public readonly int Line;

        public Instr(Op op, Dir dir, int arg, Condition cond, int line)
        {
            Op = op;
            Dir = dir;
            Arg = arg;
            Cond = cond;
            Line = line;
        }

        public Instr WithArg(int arg) => new Instr(Op, Dir, arg, Cond, Line);
    }

    public static class OpNames
    {
        static readonly Dictionary<string, Op> byName = new Dictionary<string, Op>(StringComparer.OrdinalIgnoreCase)
        {
            { "MOVE", Op.Move }, { "GRAB", Op.Grab }, { "DROP", Op.Drop }, { "WAIT", Op.Wait },
            { "JMP", Op.Jmp }, { "JIF", Op.Jif }, { "SIGNAL", Op.Signal }, { "AWAIT", Op.Await },
            { "LOCK", Op.Lock }, { "UNLOCK", Op.Unlock }, { "HALT", Op.Halt },
        };

        public static bool TryParse(string text, out Op op) => byName.TryGetValue(text, out op);

        public static string Name(Op op) => op.ToString().ToUpperInvariant();

        public static IEnumerable<Op> All => (Op[])Enum.GetValues(typeof(Op));
    }
}
