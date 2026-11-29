using System.Collections.Generic;

namespace Lockstep.Sim
{
    public enum TileKind { Floor, Wall, Input, Output }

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

        public int CrateCount => Values != null ? Values.Length : RandomCount;
    }

    public sealed class OutputSpec
    {
        public char Id;
        public Int2 Pos;
        public ValueFilter Accept;
        /// <summary>Crates must arrive in the order they were spawned.</summary>
        public bool Ordered;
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
        /// <summary>Instructions the player may use, or null for all of them.</summary>
        public HashSet<Op> Allowed { get; internal set; }
        public Int2[] RobotStarts { get; internal set; }
        public InputSpec[] Inputs { get; internal set; }
        public OutputSpec[] Outputs { get; internal set; }

        internal TileKind[] Tiles;
        internal char[] Glyphs;

        public int RobotCount => RobotStarts.Length;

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
