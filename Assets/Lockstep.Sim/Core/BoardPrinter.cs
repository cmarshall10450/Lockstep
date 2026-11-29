using System.Text;

namespace Lockstep.Sim
{
    /// <summary>ASCII view of a simulation, for the console runner and test failure messages.</summary>
    public static class BoardPrinter
    {
        public static string Render(Simulation sim)
        {
            LevelDef level = sim.Level;
            SimState s = sim.State;
            var sb = new StringBuilder();
            sb.Append("tick ").Append(s.Tick).Append("  delivered ").Append(s.Delivered).Append("  left ").Append(sim.CratesLeft(s)).Append('\n');

            for (int y = 0; y < level.Height; y++)
            {
                for (int x = 0; x < level.Width; x++)
                {
                    var p = new Int2(x, y);
                    char c = level.GlyphAt(p);
                    if (s.FloorCrates.ContainsKey(p)) c = 'o';
                    for (int i = 0; i < s.Robots.Length; i++)
                        if (s.Robots[i].Pos == p) c = (char)('1' + i);
                    sb.Append(c);
                }
                sb.Append('\n');
            }

            for (int i = 0; i < s.Robots.Length; i++)
            {
                RobotState r = s.Robots[i];
                sb.Append("  ").Append(i + 1).Append(": ");
                Instr? ins = sim.CurrentInstr(i);
                if (r.Halted) sb.Append("halted");
                else if (ins.HasValue) sb.Append("line ").Append(ins.Value.Line).Append(' ').Append(OpNames.Name(ins.Value.Op));
                else sb.Append("end");
                if (r.IsHolding) sb.Append("  carrying #").Append(r.Held + 1).Append('=').Append(sim.CrateValue(r.Held));
                if (r.Blocked != BlockReason.None) sb.Append("  [waiting: ").Append(r.Blocked.ToString().ToLowerInvariant()).Append(']');
                sb.Append('\n');
            }

            for (int i = 0; i < level.Shelves.Length; i++)
            {
                sb.Append("  shelf ").Append(level.Shelves[i].Id).Append(':');
                foreach (int c in s.Shelves[i]) sb.Append(' ').Append(sim.CrateValue(c));
                sb.Append('\n');
            }
            for (int i = 0; i < level.Machines.Length; i++)
            {
                MachineState m = s.Machines[i];
                sb.Append("  assembler ").Append(level.Machines[i].Id).Append(": bays");
                foreach (int c in m.Bays) sb.Append(' ').Append(c < 0 ? "-" : sim.CrateValue(c).ToString());
                if (m.Timer > 0) sb.Append("  working ").Append(m.Timer);
                if (m.Product >= 0) sb.Append("  done ").Append(sim.CrateValue(m.Product));
                sb.Append('\n');
            }
            for (int i = 0; i < level.Doors.Length; i++)
                sb.Append("  door ").Append(level.Doors[i].Id).Append(sim.DoorOpen(s, i) ? " open\n" : " closed\n");
            for (int i = 0; i < level.Presses.Length; i++)
                sb.Append("  press ").Append(level.Presses[i].Id).Append(sim.PressDown(i, s.Tick) ? " down\n" : " up\n");

            SymbolTable sym = sim.Symbols;
            if (sym.ChannelCount > 0)
            {
                sb.Append("  signals:");
                for (int c = 0; c < sym.ChannelCount; c++) sb.Append(' ').Append(sym.ChannelNames[c]).Append('=').Append(s.Semaphores[c]);
                sb.Append('\n');
            }
            if (sym.LockCount > 0)
            {
                sb.Append("  locks:");
                for (int l = 0; l < sym.LockCount; l++)
                    sb.Append(' ').Append(sym.LockNames[l]).Append('=').Append(s.LockHolders[l] < 0 ? "free" : "robot " + (s.LockHolders[l] + 1));
                sb.Append('\n');
            }
            return sb.ToString();
        }
    }
}
