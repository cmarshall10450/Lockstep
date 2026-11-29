using System.Collections.Generic;

namespace Lockstep.Sim
{
    public struct MoveConflict
    {
        /// <summary>First robot involved.</summary>
        public int A;
        /// <summary>Second robot involved, or -1 for a wall.</summary>
        public int B;
        public Int2 Position;
        public string Reason;
    }

    /// <summary>
    /// Resolves every robot's move for one tick at once, so robot order never matters.
    /// <list type="bullet">
    /// <item>Two robots ending on the same tile: collision.</item>
    /// <item>Moving into a robot that stays put: collision (the stayer claims its own tile).</item>
    /// <item>Two robots swapping tiles: collision.</item>
    /// <item>Moving into a wall: collision.</item>
    /// <item>Following a robot that moves away, and rotating loops of 3+ robots: allowed.</item>
    /// </list>
    /// </summary>
    public static class MoveResolver
    {
        /// <summary>Applies the moves and returns true, or leaves positions untouched and returns false.</summary>
        /// <param name="closed">Doors that are shut this tick (solid like walls), or null.</param>
        public static bool Resolve(LevelDef level, RobotState[] robots, bool[] moving, Dir[] dirs, out MoveConflict conflict, System.Func<Int2, bool> closed = null)
        {
            int n = robots.Length;
            var dest = new Int2[n];
            for (int i = 0; i < n; i++)
                dest[i] = moving[i] ? robots[i].Pos + dirs[i].ToOffset() : robots[i].Pos;

            for (int i = 0; i < n; i++)
            {
                if (!moving[i]) continue;
                string hit = null;
                switch (level.TileAt(dest[i]))
                {
                    case TileKind.Wall: hit = "drove into a wall"; break;
                    case TileKind.Shelf: hit = "drove into a shelf"; break;
                    case TileKind.Machine: hit = "drove into an assembler"; break;
                    case TileKind.Rack: hit = "drove into a tool rack"; break;
                    case TileKind.Door: if (closed != null && closed(dest[i])) hit = "drove into a closed door"; break;
                }
                if (hit != null)
                {
                    conflict = new MoveConflict { A = i, B = -1, Position = dest[i], Reason = hit };
                    return false;
                }
            }

            var claims = new Dictionary<Int2, int>(n);
            for (int i = 0; i < n; i++)
            {
                if (claims.TryGetValue(dest[i], out int j))
                {
                    string reason = moving[i] && moving[j] ? "moved onto the same tile"
                        : "drove into a robot that wasn't moving";
                    conflict = new MoveConflict { A = j, B = i, Position = dest[i], Reason = reason };
                    return false;
                }
                claims[dest[i]] = i;
            }

            for (int i = 0; i < n; i++)
            {
                if (!moving[i]) continue;
                for (int j = i + 1; j < n; j++)
                {
                    if (moving[j] && dest[i] == robots[j].Pos && dest[j] == robots[i].Pos)
                    {
                        conflict = new MoveConflict { A = i, B = j, Position = robots[i].Pos, Reason = "tried to swap places" };
                        return false;
                    }
                }
            }

            for (int i = 0; i < n; i++) robots[i].Pos = dest[i];
            conflict = default;
            return true;
        }
    }
}
