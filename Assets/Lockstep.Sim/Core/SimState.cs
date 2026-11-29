using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    public enum BlockReason { None, Signal, Lock, Input, Shelf, Machine }

    /// <summary>An assembler during a run.</summary>
    public sealed class MachineState
    {
        /// <summary>Crate id in each bay (parallel to MachineSpec.Bays), or -1.</summary>
        public int[] Bays;
        /// <summary>Ticks of work left, or 0 when idle.</summary>
        public int Timer;
        /// <summary>The finished crate waiting to be taken, or -1.</summary>
        public int Product = -1;

        public bool Idle => Timer == 0 && Product < 0;

        public MachineState Clone() => new MachineState { Bays = (int[])Bays.Clone(), Timer = Timer, Product = Product };
    }

    public struct RobotState
    {
        public Int2 Pos;
        /// <summary>Index of the instruction that runs next tick.</summary>
        public int Pc;
        /// <summary>Crate id being carried, or -1.</summary>
        public int Held;
        /// <summary>Ticks left on the current WAIT n or MOVE d n (0 = not started).</summary>
        public int WaitLeft;
        /// <summary>Iterations left in each counted REPEAT block, by nesting depth. Null if none.</summary>
        public int[] Loops;
        public bool Halted;
        /// <summary>Why the robot didn't act on the last tick.</summary>
        public BlockReason Blocked;
        /// <summary>Tick the current instruction became current; earlier waiters win ties for signals and locks.</summary>
        public int PcSince;

        public bool IsHolding => Held >= 0;
    }

    /// <summary>
    /// Everything that changes during a run. Small enough to clone every tick, which is
    /// how the timeline scrubber works: no re-simulation, just index into history.
    /// </summary>
    public sealed class SimState
    {
        public int Tick;
        public RobotState[] Robots;
        /// <summary>Crate ids lying on floor tiles.</summary>
        public Dictionary<Int2, int> FloorCrates;
        /// <summary>Per input, index of the next crate to hand out.</summary>
        public int[] InputNext;
        /// <summary>Per signal channel, pending count (counting semaphore).</summary>
        public int[] Semaphores;
        /// <summary>Per lock, the holding robot or -1.</summary>
        public int[] LockHolders;
        /// <summary>Per output, id of the last crate delivered or -1.</summary>
        public int[] LastDelivered;
        public int Delivered;
        /// <summary>Per shelf, crate ids from the front (oldest) to the back (newest).</summary>
        public List<int>[] Shelves;
        public MachineState[] Machines;
        /// <summary>Values of crates made by assemblers; their ids follow the test case's crates.</summary>
        public List<int> MadeValues;
        /// <summary>Crates used up as parts.</summary>
        public int Consumed;

        public SimState Clone()
        {
            var robots = (RobotState[])Robots.Clone();
            for (int i = 0; i < robots.Length; i++)
                if (robots[i].Loops != null) robots[i].Loops = (int[])robots[i].Loops.Clone();
            return new SimState
            {
                Tick = Tick,
                Robots = robots,
                FloorCrates = new Dictionary<Int2, int>(FloorCrates),
                InputNext = (int[])InputNext.Clone(),
                Semaphores = (int[])Semaphores.Clone(),
                LockHolders = (int[])LockHolders.Clone(),
                LastDelivered = (int[])LastDelivered.Clone(),
                Delivered = Delivered,
                Shelves = Array.ConvertAll(Shelves, s => new List<int>(s)),
                Machines = Array.ConvertAll(Machines, m => m.Clone()),
                MadeValues = new List<int>(MadeValues),
                Consumed = Consumed,
            };
        }

        internal static SimState Initial(LevelDef level, SymbolTable symbols)
        {
            var robots = new RobotState[level.RobotCount];
            for (int i = 0; i < robots.Length; i++)
                robots[i] = new RobotState { Pos = level.RobotStarts[i], Held = -1 };

            var locks = new int[symbols.LockCount];
            var last = new int[level.Outputs.Length];
            for (int i = 0; i < locks.Length; i++) locks[i] = -1;
            for (int i = 0; i < last.Length; i++) last[i] = -1;

            return new SimState
            {
                Robots = robots,
                FloorCrates = new Dictionary<Int2, int>(),
                InputNext = new int[level.Inputs.Length],
                Semaphores = new int[symbols.ChannelCount],
                LockHolders = locks,
                LastDelivered = last,
                Shelves = Array.ConvertAll(level.Shelves, _ => new List<int>()),
                Machines = Array.ConvertAll(level.Machines, m => new MachineState { Bays = Fill(m.Bays.Length, -1) }),
                MadeValues = new List<int>(),
            };
        }

        static int[] Fill(int n, int value)
        {
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = value;
            return a;
        }
    }

    public enum FailureKind
    {
        /// <summary>Robots hit each other or a wall.</summary>
        Collision,
        /// <summary>Every active robot is waiting on something that can never happen.</summary>
        Deadlock,
        /// <summary>An instruction couldn't run, e.g. GRAB with nothing there.</summary>
        RuntimeError,
        /// <summary>An output rejected a crate, or it arrived out of order.</summary>
        WrongOutput,
        /// <summary>The tick limit was reached (often a livelock).</summary>
        Timeout,
        /// <summary>Every robot halted before all crates were delivered.</summary>
        Stalled,
        /// <summary>A robot was under a press when it came down.</summary>
        Crushed,
    }

    /// <summary>One edge in the deadlock picture: a robot and what it's waiting on.</summary>
    public readonly struct WaitEdge
    {
        public readonly int Robot;
        public readonly string Resource;
        /// <summary>The robot holding the resource (locks only), or -1.</summary>
        public readonly int Holder;

        public WaitEdge(int robot, string resource, int holder)
        {
            Robot = robot;
            Resource = resource;
            Holder = holder;
        }

        public override string ToString() =>
            "Robot " + (Robot + 1) + " waits for " + Resource + (Holder >= 0 ? " (held by robot " + (Holder + 1) + ")" : "");
    }

    public sealed class Failure
    {
        public FailureKind Kind;
        /// <summary>The tick that failed (0-based).</summary>
        public int Tick;
        /// <summary>Robots involved (0-based).</summary>
        public int[] Robots = Array.Empty<int>();
        /// <summary>Source line each involved robot was on, parallel to Robots (0 if none).</summary>
        public int[] Lines = Array.Empty<int>();
        public bool HasPosition;
        public Int2 Position;
        public string Message;
        public WaitEdge[] WaitGraph = Array.Empty<WaitEdge>();

        public override string ToString() => Kind + " at tick " + Tick + ": " + Message;
    }
}
