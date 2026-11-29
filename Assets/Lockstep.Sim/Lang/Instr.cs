using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    /// <summary>
    /// Instruction opcodes. <see cref="Op.Repeat"/> and <see cref="Op.End"/> are control markers:
    /// they take no ticks, because the robot passes through them as soon as it reaches them.
    /// </summary>
    public enum Op { Move, Grab, Drop, Wait, Jmp, Jif, Signal, Await, Lock, Unlock, Halt, Repeat, End }

    public enum ConditionKind { Held, Crate, Greater, Less, Equal, Blocked, On, Safe }

    /// <summary>
    /// The test in <c>JIF cond label</c>. Value comparisons are false when not holding a crate.
    /// For <see cref="ConditionKind.Blocked"/> and <see cref="ConditionKind.Safe"/>, Value is the <see cref="Dir"/>. For
    /// <see cref="ConditionKind.On"/>, it is the pad letter.
    /// </summary>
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
                case ConditionKind.Blocked: core = "BLOCKED " + (Dir)Value; break;
                case ConditionKind.Safe: core = "SAFE " + (Dir)Value; break;
                case ConditionKind.On: core = "ON " + (char)Value; break;
                default: core = "=" + Value; break;
            }
            return Negated ? "!" + core : core;
        }
    }

    /// <summary>
    /// One compiled instruction. Most take one tick. <c>MOVE d n</c> and <c>WAIT n</c> take n
    /// ticks, and REPEAT and END take none.
    /// </summary>
    public readonly struct Instr
    {
        public readonly Op Op;
        /// <summary>MOVE direction, and the direction GRAB d / DROP d reach in.</summary>
        public readonly Dir Dir;
        /// <summary>
        /// MOVE and WAIT: tick count. JMP and JIF: target instruction index. SIGNAL and AWAIT:
        /// channel id. LOCK and UNLOCK: lock id. REPEAT: iteration count, 0 for forever.
        /// END: index of its REPEAT.
        /// </summary>
        public readonly int Arg;
        /// <summary>JIF condition.</summary>
        public readonly Condition Cond;
        /// <summary>1-based source line, for highlighting the running line.</summary>
        public readonly int Line;
        /// <summary>REPEAT and END: the robot's loop counter used by this block.</summary>
        public readonly int Slot;

        public Instr(Op op, Dir dir, int arg, Condition cond, int line, int slot = 0)
        {
            Op = op;
            Dir = dir;
            Arg = arg;
            Cond = cond;
            Line = line;
            Slot = slot;
        }

        public Instr WithArg(int arg) => new Instr(Op, Dir, arg, Cond, Line, Slot);

        /// <summary>Control markers take no ticks. REPEAT still counts towards Size; END doesn't.</summary>
        public bool IsControl => Op == Op.Repeat || Op == Op.End;
    }

    public static class OpNames
    {
        static readonly Dictionary<string, Op> byName = new Dictionary<string, Op>(StringComparer.OrdinalIgnoreCase)
        {
            { "MOVE", Op.Move }, { "GRAB", Op.Grab }, { "DROP", Op.Drop }, { "WAIT", Op.Wait },
            { "JMP", Op.Jmp }, { "JIF", Op.Jif }, { "SIGNAL", Op.Signal }, { "AWAIT", Op.Await },
            { "LOCK", Op.Lock }, { "UNLOCK", Op.Unlock }, { "HALT", Op.Halt },
            { "REPEAT", Op.Repeat }, { "END", Op.End },
        };

        public static bool TryParse(string text, out Op op) => byName.TryGetValue(text, out op);

        public static string Name(Op op) => op.ToString().ToUpperInvariant();

        /// <summary>Every op a level can allow. END comes with REPEAT, so it isn't listed.</summary>
        public static IEnumerable<Op> All
        {
            get
            {
                foreach (Op op in (Op[])Enum.GetValues(typeof(Op)))
                    if (op != Op.End) yield return op;
            }
        }
    }
}
