using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    public enum SimStatus { Running, Won, Failed }

    public enum SimEventKind { Moved, Grabbed, Dropped, Delivered, Signalled, Acquired, Released, Halted }

    /// <summary>Something that happened on a tick, for the view layer to animate.</summary>
    public readonly struct SimEvent
    {
        public readonly SimEventKind Kind;
        public readonly int Robot;
        public readonly Int2 From;
        public readonly Int2 To;
        /// <summary>Crate id, channel id or lock id depending on Kind; -1 if unused.</summary>
        public readonly int Arg;

        public SimEvent(SimEventKind kind, int robot, Int2 from, Int2 to, int arg)
        {
            Kind = kind;
            Robot = robot;
            From = from;
            To = to;
            Arg = arg;
        }
    }

    /// <summary>
    /// Runs one test case. Each <see cref="Step"/> is one tick, in three phases:
    /// <list type="number">
    /// <item>Decide: every robot reads start-of-tick state and picks an action. Signal and lock
    /// requests are then granted fairly (longest waiter first, then lowest robot number).</item>
    /// <item>Move: all moves resolve at once (<see cref="MoveResolver"/>).</item>
    /// <item>Apply: grabs, drops and the rest. SIGNAL and UNLOCK take effect from the next tick,
    /// so no robot ever sees another robot's same-tick side effects.</item>
    /// </list>
    /// </summary>
    public sealed class Simulation
    {
        enum Intent { Stay, Move, Act, Block }

        readonly RobotProgram[] programs;
        readonly SymbolTable symbols;
        readonly List<SimEvent> events = new List<SimEvent>();
        readonly List<SimState> history;

        public LevelDef Level { get; }
        public TestCase Case { get; }
        public SimState State { get; }
        public SimStatus Status { get; private set; }
        public Failure Failure { get; private set; }
        public IReadOnlyList<SimEvent> LastEvents => events;
        /// <summary>State before tick 0, then after every tick. Null unless recording.</summary>
        public IReadOnlyList<SimState> History => history;
        public SymbolTable Symbols => symbols;
        public RobotProgram[] Programs => programs;

        public Simulation(LevelDef level, TestCase testCase, CompiledSolution solution, bool recordHistory = false)
        {
            if (solution.HasErrors) throw new ArgumentException("The solution has compile errors.", nameof(solution));
            if (solution.Programs.Length != level.RobotCount)
                throw new ArgumentException("The solution was compiled for a different level.", nameof(solution));

            Level = level;
            Case = testCase;
            programs = solution.Programs;
            symbols = solution.Symbols;
            State = SimState.Initial(level, symbols);
            for (int i = 0; i < State.Robots.Length; i++)
            {
                ref RobotState r = ref State.Robots[i];
                if (programs[i].LoopSlots > 0) r.Loops = new int[programs[i].LoopSlots];
                Settle(ref r, programs[i].Instructions);
            }
            if (recordHistory) history = new List<SimState> { State.Clone() };
        }

        /// <summary>
        /// Passes through REPEAT and END, which take no ticks, so Pc always rests on an instruction
        /// that does something (or past the end). The compiler rejects empty blocks, so every pass
        /// round a loop meets real work and this always stops.
        /// </summary>
        static void Settle(ref RobotState r, Instr[] prog)
        {
            while (r.Pc < prog.Length)
            {
                Instr ins = prog[r.Pc];
                if (ins.Op == Op.Repeat)
                {
                    if (ins.Arg > 0) r.Loops[ins.Slot] = ins.Arg;
                    r.Pc++;
                }
                else if (ins.Op == Op.End)
                {
                    bool counted = prog[ins.Arg].Arg > 0;
                    if (!counted || --r.Loops[ins.Slot] > 0) r.Pc = ins.Arg + 1;
                    else r.Pc++;
                }
                else return;
            }
        }

        public SimStatus Run()
        {
            while (Status == SimStatus.Running) Step();
            return Status;
        }

        /// <summary>The instruction a robot will run next, or null if it has none.</summary>
        public Instr? CurrentInstr(int robot)
        {
            var prog = programs[robot].Instructions;
            int pc = State.Robots[robot].Pc;
            return pc < prog.Length ? prog[pc] : (Instr?)null;
        }

        public SimStatus Step()
        {
            if (Status != SimStatus.Running) return Status;
            events.Clear();

            SimState s = State;
            int tick = s.Tick;
            RobotState[] robots = s.Robots;
            int n = robots.Length;
            var intents = new Intent[n];
            var dirs = new Dir[n];
            // JIF conditions are read here, from start-of-tick state, like every other decision.
            var taken = new bool[n];

            // Phase 1: decide.
            for (int i = 0; i < n; i++)
            {
                ref RobotState r = ref robots[i];
                r.Blocked = BlockReason.None;
                if (r.Halted) continue;

                Instr[] prog = programs[i].Instructions;
                if (r.Pc >= prog.Length)
                {
                    r.Halted = true;
                    events.Add(new SimEvent(SimEventKind.Halted, i, r.Pos, r.Pos, -1));
                    continue;
                }

                Instr ins = prog[r.Pc];
                switch (ins.Op)
                {
                    case Op.Move:
                        intents[i] = Intent.Move;
                        dirs[i] = ins.Dir;
                        break;

                    case Op.Grab:
                    {
                        if (r.IsHolding) return FailRobot(FailureKind.RuntimeError, i, "tried to GRAB while already carrying a crate");
                        int input = Level.InputIndexAt(r.Pos);
                        if (input >= 0)
                        {
                            if (InputReady(input, tick)) intents[i] = Intent.Act;
                            else
                            {
                                intents[i] = Intent.Block;
                                r.Blocked = BlockReason.Input;
                            }
                        }
                        else if (s.FloorCrates.ContainsKey(r.Pos)) intents[i] = Intent.Act;
                        else return FailRobot(FailureKind.RuntimeError, i, "tried to GRAB but there's no crate here");
                        break;
                    }

                    case Op.Drop:
                        if (!r.IsHolding) return FailRobot(FailureKind.RuntimeError, i, "tried to DROP without carrying a crate");
                        if (Level.InputIndexAt(r.Pos) >= 0) return FailRobot(FailureKind.RuntimeError, i, "can't DROP onto an input");
                        if (Level.OutputIndexAt(r.Pos) < 0 && s.FloorCrates.ContainsKey(r.Pos))
                            return FailRobot(FailureKind.RuntimeError, i, "tried to DROP onto another crate");
                        intents[i] = Intent.Act;
                        break;

                    case Op.Await:
                        intents[i] = Intent.Block;
                        r.Blocked = BlockReason.Signal;
                        break;

                    case Op.Lock:
                        if (s.LockHolders[ins.Arg] == i)
                            return FailRobot(FailureKind.RuntimeError, i, "already holds lock '" + symbols.LockNames[ins.Arg] + "'");
                        intents[i] = Intent.Block;
                        r.Blocked = BlockReason.Lock;
                        break;

                    case Op.Unlock:
                        if (s.LockHolders[ins.Arg] != i)
                            return FailRobot(FailureKind.RuntimeError, i, "tried to UNLOCK '" + symbols.LockNames[ins.Arg] + "' without holding it");
                        intents[i] = Intent.Act;
                        break;

                    case Op.Jif:
                        taken[i] = Evaluate(ins.Cond, i, tick);
                        intents[i] = Intent.Act;
                        break;

                    default: // WAIT, JMP, SIGNAL, HALT
                        intents[i] = Intent.Act;
                        break;
                }
            }

            Arbitrate(Op.Await, BlockReason.Signal, symbols.ChannelCount, sym => s.Semaphores[sym], intents);
            Arbitrate(Op.Lock, BlockReason.Lock, symbols.LockCount, sym => s.LockHolders[sym] < 0 ? 1 : 0, intents);

            // Phase 2: move.
            var from = new Int2[n];
            var moving = new bool[n];
            for (int i = 0; i < n; i++)
            {
                from[i] = robots[i].Pos;
                moving[i] = intents[i] == Intent.Move;
            }
            if (!MoveResolver.Resolve(Level, robots, moving, dirs, out MoveConflict mc))
            {
                var f = new Failure
                {
                    Kind = FailureKind.Collision,
                    Tick = tick,
                    HasPosition = true,
                    Position = mc.Position,
                };
                if (mc.B < 0)
                {
                    f.Robots = new[] { mc.A };
                    f.Message = "Robot " + (mc.A + 1) + " " + mc.Reason;
                }
                else
                {
                    f.Robots = new[] { mc.A, mc.B };
                    f.Message = "Robots " + (mc.A + 1) + " and " + (mc.B + 1) + " collided: " + mc.Reason;
                }
                f.Lines = LinesOf(f.Robots);
                return Fail(f);
            }

            // Phase 3: apply.
            var signalled = new int[symbols.ChannelCount];
            for (int i = 0; i < n; i++)
            {
                ref RobotState r = ref robots[i];
                if (r.Halted || intents[i] == Intent.Stay || intents[i] == Intent.Block) continue;

                Instr ins = programs[i].Instructions[r.Pc];
                int nextPc = r.Pc + 1;

                switch (ins.Op)
                {
                    case Op.Move:
                        events.Add(new SimEvent(SimEventKind.Moved, i, from[i], r.Pos, -1));
                        if (ins.Arg > 1 && CountDown(ref r, ins.Arg)) nextPc = r.Pc;
                        break;

                    case Op.Wait:
                        if (CountDown(ref r, ins.Arg)) nextPc = r.Pc;
                        break;

                    case Op.Grab:
                    {
                        int input = Level.InputIndexAt(r.Pos);
                        if (input >= 0)
                        {
                            r.Held = Case.Spawns[input][s.InputNext[input]].Id;
                            s.InputNext[input]++;
                        }
                        else
                        {
                            r.Held = s.FloorCrates[r.Pos];
                            s.FloorCrates.Remove(r.Pos);
                        }
                        events.Add(new SimEvent(SimEventKind.Grabbed, i, r.Pos, r.Pos, r.Held));
                        break;
                    }

                    case Op.Drop:
                    {
                        int crate = r.Held;
                        int output = Level.OutputIndexAt(r.Pos);
                        if (output >= 0)
                        {
                            OutputSpec spec = Level.Outputs[output];
                            int value = Case.CrateValues[crate];
                            if (!spec.Accept.Accepts(value))
                                return FailRobot(FailureKind.WrongOutput, i,
                                    "delivered a " + value + " to " + spec.Id + ", which only accepts " + spec.Accept);
                            if (spec.Ordered && crate < s.LastDelivered[output])
                                return FailRobot(FailureKind.WrongOutput, i,
                                    "delivered crate #" + (crate + 1) + " to " + spec.Id + " after crate #" + (s.LastDelivered[output] + 1) + ", but " + spec.Id + " needs crates in order");
                            s.LastDelivered[output] = crate;
                            s.Delivered++;
                            events.Add(new SimEvent(SimEventKind.Delivered, i, r.Pos, r.Pos, crate));
                        }
                        else
                        {
                            s.FloorCrates[r.Pos] = crate;
                            events.Add(new SimEvent(SimEventKind.Dropped, i, r.Pos, r.Pos, crate));
                        }
                        r.Held = -1;
                        break;
                    }

                    case Op.Jmp:
                        nextPc = ins.Arg;
                        break;

                    case Op.Jif:
                        if (taken[i]) nextPc = ins.Arg;
                        break;

                    case Op.Signal:
                        signalled[ins.Arg]++;
                        events.Add(new SimEvent(SimEventKind.Signalled, i, r.Pos, r.Pos, ins.Arg));
                        break;

                    case Op.Await:
                        s.Semaphores[ins.Arg]--;
                        break;

                    case Op.Lock:
                        s.LockHolders[ins.Arg] = i;
                        events.Add(new SimEvent(SimEventKind.Acquired, i, r.Pos, r.Pos, ins.Arg));
                        break;

                    case Op.Unlock:
                        s.LockHolders[ins.Arg] = -1;
                        events.Add(new SimEvent(SimEventKind.Released, i, r.Pos, r.Pos, ins.Arg));
                        break;

                    case Op.Halt:
                        r.Halted = true;
                        nextPc = r.Pc;
                        events.Add(new SimEvent(SimEventKind.Halted, i, r.Pos, r.Pos, -1));
                        break;
                }

                if (nextPc != r.Pc)
                {
                    r.Pc = nextPc;
                    Settle(ref r, programs[i].Instructions);
                    r.PcSince = tick + 1;
                }
            }
            for (int c = 0; c < signalled.Length; c++) s.Semaphores[c] += signalled[c];

            s.Tick++;
            history?.Add(s.Clone());

            if (s.Delivered == Case.TotalCrates)
            {
                Status = SimStatus.Won;
                return Status;
            }
            if (CheckDeadlock(tick)) return Status;
            if (AllHalted())
            {
                return Fail(new Failure
                {
                    Kind = FailureKind.Stalled,
                    Tick = tick,
                    Message = "Every robot has stopped, but " + (Case.TotalCrates - s.Delivered) + " crate(s) haven't been delivered",
                });
            }
            if (s.Tick >= Level.TickLimit)
            {
                return Fail(new Failure
                {
                    Kind = FailureKind.Timeout,
                    Tick = tick,
                    Message = "Ran out of time after " + Level.TickLimit + " ticks",
                });
            }
            return Status;
        }

        bool InputReady(int input, int tick)
        {
            int next = State.InputNext[input];
            var spawns = Case.Spawns[input];
            return next < spawns.Length && spawns[next].Tick <= tick;
        }

        /// <summary>One tick of a multi-tick instruction. True while it has ticks left.</summary>
        static bool CountDown(ref RobotState r, int ticks)
        {
            if (r.WaitLeft == 0) r.WaitLeft = ticks;
            r.WaitLeft--;
            return r.WaitLeft > 0;
        }

        /// <summary>Called in the decide phase, so it sees every robot where it started the tick.</summary>
        bool Evaluate(Condition cond, int robot, int tick)
        {
            RobotState r = State.Robots[robot];
            bool result;
            switch (cond.Kind)
            {
                case ConditionKind.Held:
                    result = r.IsHolding;
                    break;
                case ConditionKind.Blocked:
                {
                    Int2 next = r.Pos + ((Dir)cond.Value).ToOffset();
                    result = Level.TileAt(next) == TileKind.Wall;
                    for (int j = 0; j < State.Robots.Length && !result; j++)
                        result = j != robot && State.Robots[j].Pos == next;
                    break;
                }
                case ConditionKind.On:
                    result = Level.GlyphAt(r.Pos) == (char)cond.Value;
                    break;
                case ConditionKind.Crate:
                {
                    int input = Level.InputIndexAt(r.Pos);
                    result = input >= 0 ? InputReady(input, tick) : State.FloorCrates.ContainsKey(r.Pos);
                    break;
                }
                default:
                {
                    if (!r.IsHolding)
                    {
                        result = false;
                        break;
                    }
                    int v = Case.CrateValues[r.Held];
                    result = cond.Kind == ConditionKind.Greater ? v > cond.Value
                        : cond.Kind == ConditionKind.Less ? v < cond.Value
                        : v == cond.Value;
                    break;
                }
            }
            return cond.Negated ? !result : result;
        }

        /// <summary>
        /// Grants waiting AWAIT/LOCK requests against start-of-tick availability.
        /// Longest waiter wins; ties go to the lowest robot number. Deterministic, and fair enough
        /// that two robots alternating on one lock both make progress.
        /// </summary>
        void Arbitrate(Op op, BlockReason reason, int symbolCount, Func<int, int> available, Intent[] intents)
        {
            RobotState[] robots = State.Robots;
            for (int sym = 0; sym < symbolCount; sym++)
            {
                int left = available(sym);
                while (left > 0)
                {
                    int best = -1;
                    for (int i = 0; i < robots.Length; i++)
                    {
                        if (intents[i] != Intent.Block || robots[i].Blocked != reason) continue;
                        Instr ins = programs[i].Instructions[robots[i].Pc];
                        if (ins.Op != op || ins.Arg != sym) continue;
                        if (best < 0 || robots[i].PcSince < robots[best].PcSince) best = i;
                    }
                    if (best < 0) break;
                    intents[best] = Intent.Act;
                    robots[best].Blocked = BlockReason.None;
                    left--;
                }
            }
        }

        bool CheckDeadlock(int tick)
        {
            RobotState[] robots = State.Robots;
            bool anyActive = false;
            for (int i = 0; i < robots.Length; i++)
            {
                RobotState r = robots[i];
                if (r.Halted) continue;
                anyActive = true;
                if (r.Blocked == BlockReason.None) return false;
                if (r.Blocked == BlockReason.Input)
                {
                    int input = Level.InputIndexAt(r.Pos);
                    if (State.InputNext[input] < Case.Spawns[input].Length) return false; // more crates are coming
                }
            }
            if (!anyActive) return false;

            var edges = new List<WaitEdge>();
            var involved = new List<int>();
            for (int i = 0; i < robots.Length; i++)
            {
                RobotState r = robots[i];
                if (r.Halted) continue;
                involved.Add(i);
                Instr ins = programs[i].Instructions[r.Pc];
                switch (r.Blocked)
                {
                    case BlockReason.Signal:
                        edges.Add(new WaitEdge(i, "signal '" + symbols.ChannelNames[ins.Arg] + "'", -1));
                        break;
                    case BlockReason.Lock:
                        edges.Add(new WaitEdge(i, "lock '" + symbols.LockNames[ins.Arg] + "'", State.LockHolders[ins.Arg]));
                        break;
                    default:
                        edges.Add(new WaitEdge(i, "a crate at input " + Level.Inputs[Level.InputIndexAt(r.Pos)].Id + ", which has run out", -1));
                        break;
                }
            }

            var robotsInvolved = involved.ToArray();
            Fail(new Failure
            {
                Kind = FailureKind.Deadlock,
                Tick = tick,
                Robots = robotsInvolved,
                Lines = LinesOf(robotsInvolved),
                WaitGraph = edges.ToArray(),
                Message = "every robot is waiting and nothing can wake them up",
            });
            return true;
        }

        bool AllHalted()
        {
            foreach (var r in State.Robots)
                if (!r.Halted) return false;
            return true;
        }

        int[] LinesOf(int[] robotIds)
        {
            var lines = new int[robotIds.Length];
            for (int k = 0; k < robotIds.Length; k++)
            {
                Instr? ins = CurrentInstr(robotIds[k]);
                lines[k] = ins.HasValue ? ins.Value.Line : 0;
            }
            return lines;
        }

        SimStatus FailRobot(FailureKind kind, int robot, string what)
        {
            int[] ids = { robot };
            int[] lines = LinesOf(ids);
            return Fail(new Failure
            {
                Kind = kind,
                Tick = State.Tick,
                Robots = ids,
                Lines = lines,
                HasPosition = true,
                Position = State.Robots[robot].Pos,
                Message = "Robot " + (robot + 1) + (lines[0] > 0 ? " (line " + lines[0] + ")" : "") + " " + what,
            });
        }

        SimStatus Fail(Failure failure)
        {
            Failure = failure;
            Status = SimStatus.Failed;
            return Status;
        }
    }
}
