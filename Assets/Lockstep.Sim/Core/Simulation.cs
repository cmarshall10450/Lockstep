using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    public enum SimStatus { Running, Won, Failed }

    public enum SimEventKind { Moved, Grabbed, Dropped, Delivered, Signalled, Acquired, Released, Halted, Stored, Loaded, Assembled }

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

    /// <summary>What a GRAB or DROP acts on.</summary>
    public enum ReachKind { None, Floor, Input, Output, Shelf, Machine }

    /// <summary>The tile a robot's GRAB or DROP acts on, and what is there.</summary>
    public readonly struct ReachTarget
    {
        public readonly ReachKind Kind;
        /// <summary>Index of the input, output, shelf or machine.</summary>
        public readonly int Index;
        /// <summary>For a machine: the bay the robot is next to, or -1.</summary>
        public readonly int Bay;
        public readonly Int2 Pos;

        public ReachTarget(ReachKind kind, int index, int bay, Int2 pos)
        {
            Kind = kind;
            Index = index;
            Bay = bay;
            Pos = pos;
        }
    }

    /// <summary>
    /// Runs one test case. Each <see cref="Step"/> is one tick, in three phases:
    /// <list type="number">
    /// <item>Decide: every robot reads start-of-tick state and picks an action. Requests that
    /// compete (signals, locks and tools, crates at an input, room on a shelf or in an assembler)
    /// are then granted fairly: longest waiter first, then lowest robot number.</item>
    /// <item>Move: all moves resolve at once (<see cref="MoveResolver"/>). A door is open for the
    /// whole tick if a robot started it on one of its plates or in the doorway. Then anyone under
    /// a press that comes down is crushed.</item>
    /// <item>Apply: assemblers work, then grabs, drops and the rest. SIGNAL, UNLOCK and anything
    /// put on a shelf or into an assembler take effect from the next tick, so no robot ever sees
    /// another robot's same-tick side effects.</item>
    /// </list>
    /// </summary>
    public sealed class Simulation
    {
        enum Intent { Stay, Move, Act, Block }

        readonly RobotProgram[] programs;
        readonly SymbolTable symbols;
        readonly List<SimEvent> events = new List<SimEvent>();
        readonly List<SimState> history;
        /// <summary>Lock id to the rack that holds it, or -1 for a plain lock.</summary>
        readonly int[] lockRack;
        readonly Dictionary<int, int> deliveries = new Dictionary<int, int>();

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
        /// <summary>Every crate delivered so far, and the output it went to.</summary>
        public IReadOnlyDictionary<int, int> Deliveries => deliveries;

        public Simulation(LevelDef level, TestCase testCase, CompiledSolution solution, bool recordHistory = false)
        {
            if (solution.HasErrors) throw new ArgumentException("The solution has compile errors.", nameof(solution));
            if (solution.Programs.Length != level.RobotCount)
                throw new ArgumentException("The solution was compiled for a different level.", nameof(solution));

            Level = level;
            Case = testCase;
            programs = solution.Programs;
            symbols = solution.Symbols;
            lockRack = new int[symbols.LockCount];
            for (int l = 0; l < lockRack.Length; l++) lockRack[l] = level.RackOfTool(symbols.LockNames[l]);
            State = SimState.Initial(level, symbols);
            for (int i = 0; i < State.Robots.Length; i++)
            {
                ref RobotState r = ref State.Robots[i];
                if (programs[i].LoopSlots > 0) r.Loops = new int[programs[i].LoopSlots];
                Settle(ref r, programs[i].Instructions);
            }
            if (recordHistory) history = new List<SimState> { State.Clone() };
        }

        // ---------------------------------------------------------------- queries

        /// <summary>A crate's value: from the test case, or for an assembled crate, from the run.</summary>
        public int CrateValue(int id) => id < Case.TotalCrates ? Case.CrateValues[id] : State.MadeValues[id - Case.TotalCrates];

        /// <summary>Crates still to be delivered: arrived or not, counting each assembly as one.</summary>
        public int CratesLeft(SimState s) => Case.TotalCrates + s.MadeValues.Count - s.Consumed - s.Delivered;

        /// <summary>Whether a press is down in a frame (the state after that many ticks).</summary>
        public bool PressDown(int press, int frame)
        {
            PressSpec p = Level.Presses[press];
            return (frame + Case.PressPhases[press]) % p.Period >= p.Period - p.Down;
        }

        /// <summary>
        /// Whether a door is open during the tick that starts from <paramref name="s"/>: a robot is
        /// standing on one of its plates, or in the doorway (doors never close on a robot).
        /// </summary>
        public bool DoorOpen(SimState s, int door)
        {
            DoorSpec d = Level.Doors[door];
            foreach (RobotState r in s.Robots)
                if (r.Pos == d.Pos || Array.IndexOf(d.Plates, r.Pos) >= 0) return true;
            return false;
        }

        /// <summary>The robot holding a lock or tool, or -1.</summary>
        public int ToolHolder(SimState s, int rack) => s.LockHolders[symbols.Lock(Level.Racks[rack].Tool)];

        /// <summary>The instruction a robot will run next, or null if it has none.</summary>
        public Instr? CurrentInstr(int robot)
        {
            var prog = programs[robot].Instructions;
            int pc = State.Robots[robot].Pc;
            return pc < prog.Length ? prog[pc] : (Instr?)null;
        }

        /// <summary>What a GRAB or DROP at <paramref name="pos"/> acts on.</summary>
        public ReachTarget TargetOf(Instr ins, Int2 pos)
        {
            bool reach = ins.Arg == 1;
            Int2 p = reach ? pos + ins.Dir.ToOffset() : pos;
            int k;
            if ((k = Level.InputIndexAt(p)) >= 0) return new ReachTarget(ReachKind.Input, k, -1, p);
            if ((k = Level.OutputIndexAt(p)) >= 0) return new ReachTarget(ReachKind.Output, k, -1, p);
            if ((k = Level.ShelfIndexAt(p)) >= 0) return new ReachTarget(ReachKind.Shelf, k, -1, p);
            if ((k = Level.MachineIndexAt(p)) >= 0)
            {
                // The bay on the side the robot is standing.
                Dir side = Opposite(ins.Dir);
                return new ReachTarget(ReachKind.Machine, k, reach ? Level.Machines[k].BayIndex(side) : -1, p);
            }
            return new ReachTarget(reach ? ReachKind.None : ReachKind.Floor, -1, -1, p);
        }

        static Dir Opposite(Dir d) => (Dir)(((int)d + 2) % 4);

        public SimStatus Run()
        {
            while (Status == SimStatus.Running) Step();
            return Status;
        }

        // ---------------------------------------------------------------- the tick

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
            var targets = new ReachTarget[n];
            var doorOpen = new bool[Level.Doors.Length];
            for (int d = 0; d < doorOpen.Length; d++) doorOpen[d] = DoorOpen(s, d);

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
                        ReachTarget t = targets[i] = TargetOf(ins, r.Pos);
                        switch (t.Kind)
                        {
                            case ReachKind.Input: Wait(ref r, ref intents[i], BlockReason.Input); break;
                            case ReachKind.Shelf: Wait(ref r, ref intents[i], BlockReason.Shelf); break;
                            case ReachKind.Machine:
                                if (!HasTools(i, Level.Machines[t.Index].Tools, out string missing))
                                    return FailRobot(FailureKind.RuntimeError, i, "needs the " + missing + " to work assembler " + Level.Machines[t.Index].Id);
                                Wait(ref r, ref intents[i], BlockReason.Machine);
                                break;
                            case ReachKind.Floor:
                                if (!s.FloorCrates.ContainsKey(r.Pos)) return FailRobot(FailureKind.RuntimeError, i, "tried to GRAB but there's no crate here");
                                intents[i] = Intent.Act;
                                break;
                            default:
                                return FailRobot(FailureKind.RuntimeError, i, "reached " + ins.Dir + " to GRAB, but there's no input, shelf or assembler there");
                        }
                        break;
                    }

                    case Op.Drop:
                    {
                        if (!r.IsHolding) return FailRobot(FailureKind.RuntimeError, i, "tried to DROP without carrying a crate");
                        ReachTarget t = targets[i] = TargetOf(ins, r.Pos);
                        switch (t.Kind)
                        {
                            case ReachKind.Input: return FailRobot(FailureKind.RuntimeError, i, "can't DROP onto an input");
                            case ReachKind.Output:
                                if (!HasTools(i, Level.Outputs[t.Index].Tools, out string missing))
                                    return FailRobot(FailureKind.RuntimeError, i, "needs the " + missing + " to deliver to " + Level.Outputs[t.Index].Id);
                                intents[i] = Intent.Act;
                                break;
                            case ReachKind.Shelf: Wait(ref r, ref intents[i], BlockReason.Shelf); break;
                            case ReachKind.Machine:
                            {
                                MachineSpec m = Level.Machines[t.Index];
                                if (t.Bay < 0)
                                    return FailRobot(FailureKind.RuntimeError, i, "tried to load assembler " + m.Id + " from the " + SideName(Opposite(ins.Dir)) + ", but it only takes parts from " + Sides(m.Bays));
                                if (!HasTools(i, m.Tools, out string lacking))
                                    return FailRobot(FailureKind.RuntimeError, i, "needs the " + lacking + " to work assembler " + m.Id);
                                Wait(ref r, ref intents[i], BlockReason.Machine);
                                break;
                            }
                            case ReachKind.Floor:
                                if (Level.TileAt(r.Pos) == TileKind.Press) return FailRobot(FailureKind.RuntimeError, i, "can't DROP on a press");
                                if (Level.TileAt(r.Pos) == TileKind.Door) return FailRobot(FailureKind.RuntimeError, i, "can't DROP in a doorway");
                                if (s.FloorCrates.ContainsKey(r.Pos)) return FailRobot(FailureKind.RuntimeError, i, "tried to DROP onto another crate");
                                intents[i] = Intent.Act;
                                break;
                            default:
                                return FailRobot(FailureKind.RuntimeError, i, "reached " + ins.Dir + " to DROP, but there's no output, shelf or assembler there");
                        }
                        break;
                    }

                    case Op.Await:
                        intents[i] = Intent.Block;
                        r.Blocked = BlockReason.Signal;
                        break;

                    case Op.Lock:
                        if (s.LockHolders[ins.Arg] == i)
                            return FailRobot(FailureKind.RuntimeError, i, "already holds " + LockName(ins.Arg));
                        if (!NextToRack(i, ins.Arg))
                            return FailRobot(FailureKind.RuntimeError, i, "has to be next to rack " + Level.Racks[lockRack[ins.Arg]].Id + " to take the " + symbols.LockNames[ins.Arg]);
                        intents[i] = Intent.Block;
                        r.Blocked = BlockReason.Lock;
                        break;

                    case Op.Unlock:
                        if (s.LockHolders[ins.Arg] != i)
                            return FailRobot(FailureKind.RuntimeError, i, "tried to UNLOCK " + LockName(ins.Arg) + " without holding it");
                        if (!NextToRack(i, ins.Arg))
                            return FailRobot(FailureKind.RuntimeError, i, "has to be next to rack " + Level.Racks[lockRack[ins.Arg]].Id + " to put the " + symbols.LockNames[ins.Arg] + " back");
                        intents[i] = Intent.Act;
                        break;

                    case Op.Jif:
                        taken[i] = Evaluate(ins.Cond, i, tick, doorOpen);
                        intents[i] = Intent.Act;
                        break;

                    default: // WAIT, JMP, SIGNAL, HALT
                        intents[i] = Intent.Act;
                        break;
                }
            }

            Arbitrate(Op.Await, BlockReason.Signal, symbols.ChannelCount, sym => s.Semaphores[sym], intents);
            Arbitrate(Op.Lock, BlockReason.Lock, symbols.LockCount, sym => s.LockHolders[sym] < 0 ? 1 : 0, intents);
            ArbitrateReach(intents, targets, tick);

            // Phase 2: move.
            var from = new Int2[n];
            var moving = new bool[n];
            for (int i = 0; i < n; i++)
            {
                from[i] = robots[i].Pos;
                moving[i] = intents[i] == Intent.Move;
            }
            Func<Int2, bool> closed = p =>
            {
                int d = Level.DoorIndexAt(p);
                return d >= 0 && !doorOpen[d];
            };
            if (!MoveResolver.Resolve(Level, robots, moving, dirs, out MoveConflict mc, closed))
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
            for (int i = 0; i < n; i++)
            {
                int press = Level.PressIndexAt(robots[i].Pos);
                if (press >= 0 && PressDown(press, tick + 1))
                {
                    var ids = new[] { i };
                    return Fail(new Failure
                    {
                        Kind = FailureKind.Crushed,
                        Tick = tick,
                        Robots = ids,
                        Lines = LinesOf(ids),
                        HasPosition = true,
                        Position = robots[i].Pos,
                        Message = "Robot " + (i + 1) + " was under press " + Level.Presses[press].Id + " when it came down",
                    });
                }
            }

            // Phase 3: apply. Assemblers first, so a crate finished this tick can't be taken until the next.
            for (int m = 0; m < Level.Machines.Length; m++)
            {
                MachineState ms = s.Machines[m];
                if (ms.Timer == 0 || --ms.Timer > 0) continue;
                int value = Level.Machines[m].Add;
                for (int b = 0; b < ms.Bays.Length; b++)
                {
                    value += CrateValue(ms.Bays[b]);
                    ms.Bays[b] = -1;
                }
                s.Consumed += ms.Bays.Length;
                s.MadeValues.Add(value);
                ms.Product = Case.TotalCrates + s.MadeValues.Count - 1;
                events.Add(new SimEvent(SimEventKind.Assembled, -1, Level.Machines[m].Pos, Level.Machines[m].Pos, ms.Product));
            }

            var signalled = new int[symbols.ChannelCount];
            // Crates put on shelves land after everyone has taken theirs, so a grab never sees a same-tick drop.
            var stored = new List<(int robot, int shelf, int crate)>();
            var delivered = new List<(int robot, int output, int crate)>();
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
                        ReachTarget t = targets[i];
                        switch (t.Kind)
                        {
                            case ReachKind.Input:
                                r.Held = Case.Spawns[t.Index][s.InputNext[t.Index]].Id;
                                s.InputNext[t.Index]++;
                                break;
                            case ReachKind.Shelf:
                            {
                                List<int> shelf = s.Shelves[t.Index];
                                int at = Level.Shelves[t.Index].Stack ? shelf.Count - 1 : 0;
                                r.Held = shelf[at];
                                shelf.RemoveAt(at);
                                break;
                            }
                            case ReachKind.Machine:
                                r.Held = s.Machines[t.Index].Product;
                                s.Machines[t.Index].Product = -1;
                                break;
                            default:
                                r.Held = s.FloorCrates[r.Pos];
                                s.FloorCrates.Remove(r.Pos);
                                break;
                        }
                        events.Add(new SimEvent(SimEventKind.Grabbed, i, t.Pos, r.Pos, r.Held));
                        break;
                    }

                    case Op.Drop:
                    {
                        ReachTarget t = targets[i];
                        int crate = r.Held;
                        switch (t.Kind)
                        {
                            case ReachKind.Output: delivered.Add((i, t.Index, crate)); break;
                            case ReachKind.Shelf:
                                stored.Add((i, t.Index, crate));
                                events.Add(new SimEvent(SimEventKind.Stored, i, r.Pos, t.Pos, crate));
                                break;
                            case ReachKind.Machine:
                                s.Machines[t.Index].Bays[t.Bay] = crate;
                                events.Add(new SimEvent(SimEventKind.Loaded, i, r.Pos, t.Pos, crate));
                                break;
                            default:
                                s.FloorCrates[r.Pos] = crate;
                                events.Add(new SimEvent(SimEventKind.Dropped, i, r.Pos, r.Pos, crate));
                                break;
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
            foreach (var (_, shelf, crate) in stored) s.Shelves[shelf].Add(crate);

            // A full assembler starts work.
            for (int m = 0; m < Level.Machines.Length; m++)
            {
                MachineState ms = s.Machines[m];
                if (ms.Timer > 0 || ms.Product >= 0 || Array.IndexOf(ms.Bays, -1) >= 0) continue;
                ms.Timer = Level.Machines[m].Time;
            }

            // Deliveries landing on one output in the same tick are checked oldest first, so robot
            // numbering never decides whether an ordered output passes.
            delivered.Sort((a, b) => a.crate.CompareTo(b.crate));
            foreach (var (robot, output, crate) in delivered)
            {
                OutputSpec spec = Level.Outputs[output];
                int value = CrateValue(crate);
                if (!spec.Accept.Accepts(value))
                    return FailRobot(FailureKind.WrongOutput, robot,
                        "delivered a " + value + " to " + spec.Id + ", which only accepts " + spec.Accept);
                if (spec.Ordered && crate < s.LastDelivered[output])
                    return FailRobot(FailureKind.WrongOutput, robot,
                        "delivered crate #" + (crate + 1) + " to " + spec.Id + " after crate #" + (s.LastDelivered[output] + 1) + ", but " + spec.Id + " needs crates in order");
                s.LastDelivered[output] = Math.Max(s.LastDelivered[output], crate);
                s.Delivered++;
                deliveries[crate] = output;
                events.Add(new SimEvent(SimEventKind.Delivered, robot, robots[robot].Pos, spec.Pos, crate));
            }

            s.Tick++;
            history?.Add(s.Clone());

            if (CratesLeft(s) == 0)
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
                    Message = "Every robot has stopped, but " + CratesLeft(s) + " crate(s) haven't been delivered",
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

        static void Wait(ref RobotState r, ref Intent intent, BlockReason reason)
        {
            intent = Intent.Block;
            r.Blocked = reason;
        }

        /// <summary>True if the lock isn't a tool, or the robot is next to the tool's rack.</summary>
        bool NextToRack(int robot, int lockId)
        {
            int rack = lockRack[lockId];
            if (rack < 0) return true;
            Int2 d = State.Robots[robot].Pos - Level.Racks[rack].Pos;
            return Math.Abs(d.X) + Math.Abs(d.Y) == 1;
        }

        bool HasTools(int robot, string[] tools, out string missing)
        {
            foreach (string tool in tools)
            {
                if (State.LockHolders[symbols.Lock(tool)] != robot)
                {
                    missing = tool;
                    return false;
                }
            }
            missing = null;
            return true;
        }

        string LockName(int id) => (lockRack[id] >= 0 ? "the " : "lock '") + symbols.LockNames[id] + (lockRack[id] >= 0 ? "" : "'");

        static string SideName(Dir d) => d == Dir.N ? "north" : d == Dir.E ? "east" : d == Dir.S ? "south" : "west";

        static string Sides(Dir[] sides)
        {
            var names = new string[sides.Length];
            for (int i = 0; i < sides.Length; i++) names[i] = SideName(sides[i]);
            return "the " + string.Join(" and ", names);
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

        /// <summary>One tick of a multi-tick instruction. True while it has ticks left.</summary>
        static bool CountDown(ref RobotState r, int ticks)
        {
            if (r.WaitLeft == 0) r.WaitLeft = ticks;
            r.WaitLeft--;
            return r.WaitLeft > 0;
        }

        /// <summary>Crates that have arrived at an input and not been taken.</summary>
        int Waiting(int input, int tick)
        {
            CrateSpawn[] spawns = Case.Spawns[input];
            int count = 0;
            for (int k = State.InputNext[input]; k < spawns.Length && spawns[k].Tick <= tick; k++) count++;
            return count;
        }

        bool InputReady(int input, int tick) => Waiting(input, tick) > 0;

        /// <summary>Called in the decide phase, so it sees every robot where it started the tick.</summary>
        bool Evaluate(Condition cond, int robot, int tick, bool[] doorOpen)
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
                    int door = Level.DoorIndexAt(next);
                    result = Level.IsSolid(next) || (door >= 0 && !doorOpen[door]);
                    for (int j = 0; j < State.Robots.Length && !result; j++)
                        result = j != robot && State.Robots[j].Pos == next;
                    break;
                }
                case ConditionKind.Safe:
                {
                    // Safe to drive onto with your next instruction: JIF takes this tick, the MOVE
                    // the next, so you'd be on the tile in frame tick + 2. (You leave it a tick later.)
                    int press = Level.PressIndexAt(r.Pos + ((Dir)cond.Value).ToOffset());
                    result = press < 0 || !PressDown(press, tick + 2);
                    break;
                }
                case ConditionKind.On:
                    result = char.ToUpperInvariant(Level.GlyphAt(r.Pos)) == (char)cond.Value;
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
                    int v = CrateValue(r.Held);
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

        /// <summary>
        /// Grants waiting GRABs and DROPs on inputs, shelves and assemblers, against start-of-tick
        /// contents, in the same order as signals and locks.
        /// </summary>
        void ArbitrateReach(Intent[] intents, ReachTarget[] targets, int tick)
        {
            RobotState[] robots = State.Robots;
            var groups = new SortedDictionary<long, List<int>>();
            for (int i = 0; i < robots.Length; i++)
            {
                BlockReason b = robots[i].Blocked;
                if (intents[i] != Intent.Block || (b != BlockReason.Input && b != BlockReason.Shelf && b != BlockReason.Machine)) continue;
                bool grab = programs[i].Instructions[robots[i].Pc].Op == Op.Grab;
                ReachTarget t = targets[i];
                long key = ((((long)t.Kind * 64 + t.Index) * 8 + (t.Bay + 1)) * 2) + (grab ? 1 : 0);
                if (!groups.TryGetValue(key, out var list)) groups[key] = list = new List<int>();
                list.Add(i);
            }

            foreach (List<int> group in groups.Values)
            {
                int first = group[0];
                ReachTarget t = targets[first];
                bool grab = programs[first].Instructions[robots[first].Pc].Op == Op.Grab;
                int available;
                switch (t.Kind)
                {
                    case ReachKind.Input: available = Waiting(t.Index, tick); break;
                    case ReachKind.Shelf:
                    {
                        int count = State.Shelves[t.Index].Count;
                        available = grab ? count : Level.Shelves[t.Index].Capacity - count;
                        break;
                    }
                    default:
                    {
                        MachineState ms = State.Machines[t.Index];
                        available = grab ? (ms.Product >= 0 ? 1 : 0) : (ms.Idle && ms.Bays[t.Bay] < 0 ? 1 : 0);
                        break;
                    }
                }
                group.Sort((a, b) => robots[a].PcSince != robots[b].PcSince ? robots[a].PcSince.CompareTo(robots[b].PcSince) : a.CompareTo(b));
                for (int k = 0; k < group.Count && k < available; k++)
                {
                    intents[group[k]] = Intent.Act;
                    robots[group[k]].Blocked = BlockReason.None;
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
                if (r.Blocked == BlockReason.None || CouldProceed(r, programs[i].Instructions[r.Pc])) return false;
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
                edges.Add(DescribeWait(i, r, ins));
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

        /// <summary>
        /// Whether a waiting robot can still get what it waits for: it's there now (this tick's
        /// changes land after its turn), or it is on its way without any robot's help.
        /// </summary>
        bool CouldProceed(RobotState r, Instr ins)
        {
            switch (r.Blocked)
            {
                case BlockReason.Signal: return State.Semaphores[ins.Arg] > 0;
                case BlockReason.Lock: return State.LockHolders[ins.Arg] < 0;
                case BlockReason.Input:
                {
                    int input = TargetOf(ins, r.Pos).Index;
                    return State.InputNext[input] < Case.Spawns[input].Length; // more crates are coming
                }
                case BlockReason.Shelf:
                {
                    ReachTarget t = TargetOf(ins, r.Pos);
                    int count = State.Shelves[t.Index].Count;
                    return ins.Op == Op.Grab ? count > 0 : count < Level.Shelves[t.Index].Capacity;
                }
                case BlockReason.Machine:
                {
                    ReachTarget t = TargetOf(ins, r.Pos);
                    MachineState ms = State.Machines[t.Index];
                    if (ms.Timer > 0) return true; // it's working
                    return ins.Op == Op.Grab ? ms.Product >= 0 : ms.Idle && ms.Bays[t.Bay] < 0;
                }
                default: return false;
            }
        }

        WaitEdge DescribeWait(int i, RobotState r, Instr ins)
        {
            switch (r.Blocked)
            {
                case BlockReason.Signal:
                    return new WaitEdge(i, "signal '" + symbols.ChannelNames[ins.Arg] + "'", -1);
                case BlockReason.Lock:
                    return new WaitEdge(i, LockName(ins.Arg), State.LockHolders[ins.Arg]);
                case BlockReason.Shelf:
                {
                    ShelfSpec shelf = Level.Shelves[TargetOf(ins, r.Pos).Index];
                    return new WaitEdge(i, ins.Op == Op.Grab ? "a crate from shelf " + shelf.Id + ", which is empty" : "room on shelf " + shelf.Id + ", which is full", -1);
                }
                case BlockReason.Machine:
                {
                    ReachTarget t = TargetOf(ins, r.Pos);
                    MachineSpec m = Level.Machines[t.Index];
                    MachineState ms = State.Machines[t.Index];
                    int parts = 0;
                    foreach (int c in ms.Bays) if (c >= 0) parts++;
                    if (ins.Op == Op.Grab)
                        return new WaitEdge(i, "assembler " + m.Id + " to finish, but it has " + parts + " of " + m.Bays.Length + " parts", -1);
                    return new WaitEdge(i, "assembler " + m.Id + "'s " + SideName(m.Bays[t.Bay]) + " bay, which is " + (ms.Product >= 0 ? "waiting for its crate to be taken" : "full"), -1);
                }
                default:
                {
                    int input = TargetOf(ins, r.Pos).Index;
                    return new WaitEdge(i, "a crate at input " + Level.Inputs[input].Id + ", which has run out", -1);
                }
            }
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
