using System;
using System.Collections.Generic;
using System.Text;
using Lockstep.Sim;

namespace Lockstep.Playback
{
    /// <summary>A float position on the grid, for drawing only. Rules never use floats.</summary>
    public readonly struct Vec2
    {
        public readonly float X;
        public readonly float Y;

        public Vec2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public static Vec2 Lerp(Int2 a, Int2 b, float t) =>
            new Vec2(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);

        public override string ToString() => "(" + X + "," + Y + ")";
    }

    public enum CratePlace { Floor, Carried, Input }

    public readonly struct CrateView
    {
        public readonly int Id;
        public readonly int Value;
        public readonly Vec2 Pos;
        public readonly CratePlace Place;
        /// <summary>The carrying robot, or -1.</summary>
        public readonly int Carrier;

        public CrateView(int id, int value, Vec2 pos, CratePlace place, int carrier)
        {
            Id = id;
            Value = value;
            Pos = pos;
            Place = place;
            Carrier = carrier;
        }
    }

    /// <summary>
    /// Runs a whole test case up front, then plays it back as a timeline. The sim is cheap
    /// (a few thousand ticks at most), so playback, stepping and scrubbing are just a cursor
    /// over recorded snapshots and never re-simulate.
    /// <para>
    /// <see cref="Time"/> is measured in ticks. Frame k is the state after k ticks, and robots
    /// move smoothly from frame k to k+1 as Time goes from k to k+1. Discrete things (who
    /// carries what, signal counts) switch at the half-way point.
    /// </para>
    /// </summary>
    public sealed class PlaybackController
    {
        public PlaybackController(LevelDef level)
        {
            Level = level;
        }

        public LevelDef Level { get; }
        public CompiledSolution Compiled { get; private set; }
        public Simulation Sim { get; private set; }
        public int CaseIndex { get; private set; }
        public double Time { get; private set; }
        public bool Playing { get; set; }
        public double TicksPerSecond { get; set; } = 4;

        public bool HasRun => Sim != null;
        public int LastTick => Sim == null ? 0 : Sim.History.Count - 1;
        public bool AtEnd => HasRun && Time >= LastTick;
        public int Frame => Math.Min((int)Math.Floor(Time), LastTick);
        public float Fraction => (float)(Time - Frame);

        /// <summary>Compiles and simulates one visible test case. False if the code has errors (see Compiled).</summary>
        public bool Run(Solution solution, int caseIndex)
        {
            Compiled = CompiledSolution.Compile(Level, solution);
            Sim = null;
            Time = 0;
            Playing = false;
            if (Compiled.HasErrors) return false;

            CaseIndex = caseIndex;
            Sim = new Simulation(Level, Evaluator.VisibleCase(Level, caseIndex), Compiled, recordHistory: true);
            Sim.Run();
            Playing = true;
            return true;
        }

        public void Clear()
        {
            Sim = null;
            Time = 0;
            Playing = false;
        }

        /// <summary>Advance by real time (seconds). Stops at the end.</summary>
        public void Update(double deltaSeconds)
        {
            if (!Playing || Sim == null) return;
            Seek(Time + deltaSeconds * TicksPerSecond);
            if (AtEnd) Playing = false;
        }

        public void Seek(double time) => Time = Math.Max(0, Math.Min(time, LastTick));

        public void StepForward()
        {
            Playing = false;
            Seek(Math.Floor(Time) + 1);
        }

        public void StepBack()
        {
            Playing = false;
            Seek(Math.Ceiling(Time) - 1);
        }

        public void TogglePlay()
        {
            if (!HasRun) return;
            if (AtEnd) Seek(0);
            Playing = !Playing;
        }

        public SimState FrameState(int frame) => Sim.History[Math.Max(0, Math.Min(frame, LastTick))];

        /// <summary>The snapshot whose discrete state is on screen now.</summary>
        public SimState Shown => FrameState(Fraction >= 0.5f ? Frame + 1 : Frame);

        public Vec2 RobotPosition(int robot)
        {
            if (Sim == null) return Vec2.Lerp(Level.RobotStarts[robot], Level.RobotStarts[robot], 0);
            Int2 a = FrameState(Frame).Robots[robot].Pos;
            Int2 b = FrameState(Frame + 1).Robots[robot].Pos;
            return Vec2.Lerp(a, b, Fraction);
        }

        /// <summary>Every crate to draw: on the floor, being carried, or next in line at an input.</summary>
        public List<CrateView> Crates()
        {
            var list = new List<CrateView>();
            if (Sim == null) return list;
            SimState s = Shown;
            int[] values = Sim.Case.CrateValues;

            foreach (var kv in s.FloorCrates)
                list.Add(new CrateView(kv.Value, values[kv.Value], Vec2.Lerp(kv.Key, kv.Key, 0), CratePlace.Floor, -1));

            for (int r = 0; r < s.Robots.Length; r++)
            {
                int held = s.Robots[r].Held;
                if (held >= 0) list.Add(new CrateView(held, values[held], RobotPosition(r), CratePlace.Carried, r));
            }

            for (int i = 0; i < Level.Inputs.Length; i++)
            {
                if (WaitingAt(i) == 0) continue;
                CrateSpawn next = Sim.Case.Spawns[i][s.InputNext[i]];
                Int2 at = Level.Inputs[i].Pos;
                list.Add(new CrateView(next.Id, next.Value, Vec2.Lerp(at, at, 0), CratePlace.Input, -1));
            }

            list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return list;
        }

        /// <summary>How many crates have arrived at an input and not been taken yet.</summary>
        public int WaitingAt(int input)
        {
            if (Sim == null) return 0;
            SimState s = Shown;
            CrateSpawn[] spawns = Sim.Case.Spawns[input];
            int count = 0;
            for (int k = s.InputNext[input]; k < spawns.Length && spawns[k].Tick <= s.Tick; k++) count++;
            return count;
        }

        /// <summary>The source line a robot is on, or 0.</summary>
        public int RobotLine(int robot)
        {
            if (Sim == null) return 0;
            RobotState r = Shown.Robots[robot];
            Instr[] prog = Sim.Programs[robot].Instructions;
            return r.Halted || r.Pc >= prog.Length ? 0 : prog[r.Pc].Line;
        }

        /// <summary>One-line status for a robot, e.g. "line 4 GRAB  carrying 7  waiting for signal".</summary>
        public string DescribeRobot(int robot)
        {
            if (Sim == null) return "not running";
            RobotState r = Shown.Robots[robot];
            Instr[] prog = Sim.Programs[robot].Instructions;
            var sb = new StringBuilder();
            if (r.Halted || r.Pc >= prog.Length) sb.Append("halted");
            else sb.Append("line ").Append(prog[r.Pc].Line).Append(' ').Append(OpNames.Name(prog[r.Pc].Op));
            if (r.IsHolding) sb.Append("  carrying ").Append(Sim.Case.CrateValues[r.Held]);
            switch (r.Blocked)
            {
                case BlockReason.Signal: sb.Append("  waiting for signal"); break;
                case BlockReason.Lock: sb.Append("  waiting for lock"); break;
                case BlockReason.Input: sb.Append("  waiting for a crate"); break;
            }
            return sb.ToString();
        }

        /// <summary>Signal counts and lock holders at the shown frame, e.g. "ready=1  bridge: robot 2".</summary>
        public string DescribeSync()
        {
            if (Sim == null) return "";
            SimState s = Shown;
            SymbolTable sym = Sim.Symbols;
            var sb = new StringBuilder();
            for (int c = 0; c < sym.ChannelCount; c++)
                sb.Append(sym.ChannelNames[c]).Append('=').Append(s.Semaphores[c]).Append("  ");
            for (int l = 0; l < sym.LockCount; l++)
                sb.Append(sym.LockNames[l]).Append(": ").Append(s.LockHolders[l] < 0 ? "free" : "robot " + (s.LockHolders[l] + 1)).Append("  ");
            return sb.ToString().TrimEnd();
        }

        /// <summary>True when the playhead has reached a failed run's last frame.</summary>
        public bool ShowingFailure => AtEnd && Sim.Status == SimStatus.Failed;

        public string OutcomeText()
        {
            if (Sim == null) return "";
            if (!AtEnd) return "";
            if (Sim.Status == SimStatus.Won) return "Solved in " + Sim.State.Tick + " ticks";
            Failure f = Sim.Failure;
            var sb = new StringBuilder();
            sb.Append(Name(f.Kind)).Append(" at tick ").Append(f.Tick).Append(": ").Append(f.Message);
            foreach (var e in f.WaitGraph) sb.Append('\n').Append(e);
            return sb.ToString();
        }

        static string Name(FailureKind kind)
        {
            switch (kind)
            {
                case FailureKind.RuntimeError: return "Error";
                case FailureKind.WrongOutput: return "Wrong output";
                default: return kind.ToString();
            }
        }
    }
}
