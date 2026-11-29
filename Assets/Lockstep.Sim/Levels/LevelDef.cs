using System.Collections.Generic;

namespace Lockstep.Sim
{
    /// <summary>
    /// What a map tile is. Shelf, Machine and Rack are solid: robots can't drive onto them and
    /// work them from a neighbouring tile with GRAB d / DROP d (or LOCK, for racks). A Door is
    /// solid while closed. Plates and presses are floor robots can stand on.
    /// </summary>
    public enum TileKind { Floor, Wall, Input, Output, Shelf, Door, Plate, Machine, Rack, Press }

    public enum FilterKind { All, Greater, Less, Equal }

    /// <summary>Which crate values an output accepts.</summary>
    public readonly struct ValueFilter
    {
        public readonly FilterKind Kind;
        public readonly int Value;

        public ValueFilter(FilterKind kind, int value)
        {
            Kind = kind;
            Value = value;
        }

        public bool Accepts(int v)
        {
            switch (Kind)
            {
                case FilterKind.Greater: return v > Value;
                case FilterKind.Less: return v < Value;
                case FilterKind.Equal: return v == Value;
                default: return true;
            }
        }

        public override string ToString()
        {
            switch (Kind)
            {
                case FilterKind.Greater: return ">" + Value;
                case FilterKind.Less: return "<" + Value;
                case FilterKind.Equal: return "=" + Value;
                default: return "all";
            }
        }
    }

    /// <summary>
    /// A crate source. Crates queue up at the input; a robot standing on it takes the next
    /// one with GRAB (blocking until it has arrived).
    /// </summary>
    public sealed class InputSpec
    {
        public char Id;
        public Int2 Pos;
        /// <summary>Fixed crate values, or null to use RandomCount/RandomMin/RandomMax.</summary>
        public int[] Values;
        public int RandomCount;
        public int RandomMin = 1;
        public int RandomMax = 9;
        /// <summary>
        /// Ticks between arrivals. Test case 0 always uses GapMin; the others draw each gap from
        /// [GapMin, GapMax]. A wide range is what breaks solutions that count ticks with WAIT.
        /// </summary>
        public int GapMin = 1;
        public int GapMax = 1;
        /// <summary>Arrival tick of the first crate in test case 0.</summary>
        public int Start;
        /// <summary>Crates arrive this many at a time; the gap is between batches.</summary>
        public int Batch = 1;

        public int CrateCount => Values != null ? Values.Length : RandomCount;
    }

    public sealed class OutputSpec
    {
        public char Id;
        public Int2 Pos;
        public ValueFilter Accept;
        /// <summary>Crates must arrive in the order they were spawned.</summary>
        public bool Ordered;
        /// <summary>Tools (rack locks) a robot must hold to deliver here. Empty if none.</summary>
        public string[] Tools = new string[0];
    }

    /// <summary>A storage rack holding up to Capacity crates, worked from any side.</summary>
    public sealed class ShelfSpec
    {
        public char Id;
        public Int2 Pos;
        public int Capacity = 2;
        /// <summary>Last in, first out. Otherwise first in, first out.</summary>
        public bool Stack;
    }

    /// <summary>A door, open while a robot stands on one of its plates (or in the doorway).</summary>
    public sealed class DoorSpec
    {
        public char Id;
        public Int2 Pos;
        /// <summary>The plates' positions: the door's letter in lower case on the map.</summary>
        public Int2[] Plates = new Int2[0];
    }

    /// <summary>
    /// An assembler: one input bay per side in <see cref="Bays"/>. When every bay holds a crate it
    /// works for <see cref="Time"/> ticks, then holds one new crate whose value is the sum of the
    /// parts plus <see cref="Add"/>, to be taken from any side.
    /// </summary>
    public sealed class MachineSpec
    {
        public char Id;
        public Int2 Pos;
        /// <summary>The sides robots feed parts from, e.g. W and E.</summary>
        public Dir[] Bays = new Dir[0];
        public int Time = 3;
        public int Add;
        /// <summary>Tools (rack locks) a robot must hold to load or unload it. Empty if none.</summary>
        public string[] Tools = new string[0];

        public int BayIndex(Dir side) => System.Array.IndexOf(Bays, side);
    }

    /// <summary>A tool rack: the tool is a lock that can only be taken and returned next to the rack.</summary>
    public sealed class RackSpec
    {
        public char Id;
        public Int2 Pos;
        public string Tool;
    }

    /// <summary>
    /// A stamping press robots can drive across. It is down for <see cref="Down"/> frames out of
    /// every <see cref="Period"/>; where in the cycle it starts depends on the test case.
    /// </summary>
    public sealed class PressSpec
    {
        public char Id;
        public Int2 Pos;
        public int Period = 6;
        public int Down = 2;
    }

    /// <summary>
    /// A level's score targets: beating or matching one earns a gold mark. 0 means no target.
    /// Every target must be met by a known solution (LevelTests checks).
    /// </summary>
    public sealed class ParSpec
    {
        public int Cycles;
        public int Size;
        public int Crew;

        public bool Any => Cycles > 0 || Size > 0 || Crew > 0;
    }

    public sealed class LevelDef
    {
        public string Id { get; internal set; }
        public string Title { get; internal set; }
        public string Brief { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public int TickLimit { get; internal set; } = 2000;
        /// <summary>Number of visible test cases. A hidden, randomly seeded case runs on submit.</summary>
        public int TestCount { get; internal set; } = 3;
        /// <summary>Score targets for gold marks.</summary>
        public ParSpec Par { get; internal set; } = new ParSpec();
        /// <summary>Instructions the player may use, or null for all of them.</summary>
        public HashSet<Op> Allowed { get; internal set; }
        public Int2[] RobotStarts { get; internal set; }
        public InputSpec[] Inputs { get; internal set; }
        public OutputSpec[] Outputs { get; internal set; }
        public ShelfSpec[] Shelves { get; internal set; } = new ShelfSpec[0];
        public DoorSpec[] Doors { get; internal set; } = new DoorSpec[0];
        public MachineSpec[] Machines { get; internal set; } = new MachineSpec[0];
        public RackSpec[] Racks { get; internal set; } = new RackSpec[0];
        public PressSpec[] Presses { get; internal set; } = new PressSpec[0];

        internal TileKind[] Tiles;
        internal char[] Glyphs;

        public int RobotCount => RobotStarts.Length;

        /// <summary>Walls, shelves, machines and racks. Doors depend on the moment (see Simulation).</summary>
        public bool IsSolid(Int2 p)
        {
            TileKind k = TileAt(p);
            return k == TileKind.Wall || k == TileKind.Shelf || k == TileKind.Machine || k == TileKind.Rack;
        }

        public int ShelfIndexAt(Int2 p) => IndexAt(Shelves, s => s.Pos, p);
        public int DoorIndexAt(Int2 p) => IndexAt(Doors, s => s.Pos, p);
        public int MachineIndexAt(Int2 p) => IndexAt(Machines, s => s.Pos, p);
        public int RackIndexAt(Int2 p) => IndexAt(Racks, s => s.Pos, p);
        public int PressIndexAt(Int2 p) => IndexAt(Presses, s => s.Pos, p);

        /// <summary>The door a plate opens, or -1 if the tile isn't a plate.</summary>
        public int DoorOfPlate(Int2 p)
        {
            for (int i = 0; i < Doors.Length; i++)
                if (System.Array.IndexOf(Doors[i].Plates, p) >= 0) return i;
            return -1;
        }

        /// <summary>The rack holding a tool (case-insensitive), or -1.</summary>
        public int RackOfTool(string tool)
        {
            for (int i = 0; i < Racks.Length; i++)
                if (string.Equals(Racks[i].Tool, tool, System.StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        static int IndexAt<T>(T[] specs, System.Func<T, Int2> pos, Int2 p)
        {
            for (int i = 0; i < specs.Length; i++)
                if (pos(specs[i]) == p) return i;
            return -1;
        }

        public bool InBounds(Int2 p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

        public TileKind TileAt(Int2 p) => InBounds(p) ? Tiles[p.Y * Width + p.X] : TileKind.Wall;

        /// <summary>The map character for a tile, with robot start digits replaced by floor.</summary>
        public char GlyphAt(Int2 p) => InBounds(p) ? Glyphs[p.Y * Width + p.X] : '#';

        public int InputIndexAt(Int2 p)
        {
            for (int i = 0; i < Inputs.Length; i++)
                if (Inputs[i].Pos == p) return i;
            return -1;
        }

        public int OutputIndexAt(Int2 p)
        {
            for (int i = 0; i < Outputs.Length; i++)
                if (Outputs[i].Pos == p) return i;
            return -1;
        }

        /// <summary>END is allowed wherever REPEAT is.</summary>
        public bool IsAllowed(Op op) => Allowed == null || Allowed.Contains(op == Op.End ? Op.Repeat : op);
    }
}
