using System;

namespace Lockstep.Sim
{
    /// <summary>
    /// Integer grid coordinate. Y grows downward so it matches the row order of level map text.
    /// The sim has no UnityEngine reference, so it can't use Vector2Int.
    /// </summary>
    public readonly struct Int2 : IEquatable<Int2>
    {
        public readonly int X;
        public readonly int Y;

        public Int2(int x, int y)
        {
            X = x;
            Y = y;
        }

        public static Int2 operator +(Int2 a, Int2 b) => new Int2(a.X + b.X, a.Y + b.Y);
        public static Int2 operator -(Int2 a, Int2 b) => new Int2(a.X - b.X, a.Y - b.Y);
        public static bool operator ==(Int2 a, Int2 b) => a.X == b.X && a.Y == b.Y;
        public static bool operator !=(Int2 a, Int2 b) => !(a == b);

        public bool Equals(Int2 other) => this == other;
        public override bool Equals(object obj) => obj is Int2 other && this == other;
        public override int GetHashCode() => unchecked((X * 397) ^ Y);
        public override string ToString() => "(" + X + "," + Y + ")";
    }

    public enum Dir { N, E, S, W }

    public static class DirExtensions
    {
        public static Int2 ToOffset(this Dir dir)
        {
            switch (dir)
            {
                case Dir.N: return new Int2(0, -1);
                case Dir.E: return new Int2(1, 0);
                case Dir.S: return new Int2(0, 1);
                default: return new Int2(-1, 0);
            }
        }
    }
}
