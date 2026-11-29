using System;
using System.Collections.Generic;

namespace Lockstep.Sim
{
    /// <summary>
    /// Signal channel and lock names, shared by every robot in a solution so that
    /// "red" in robot 1 and "RED" in robot 2 are the same channel. Names are case-insensitive.
    /// </summary>
    public sealed class SymbolTable
    {
        readonly Dictionary<string, int> channels = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, int> locks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> channelNames = new List<string>();
        readonly List<string> lockNames = new List<string>();

        public int ChannelCount => channelNames.Count;
        public int LockCount => lockNames.Count;
        public IReadOnlyList<string> ChannelNames => channelNames;
        public IReadOnlyList<string> LockNames => lockNames;

        public int Channel(string name) => Intern(channels, channelNames, name);
        public int Lock(string name) => Intern(locks, lockNames, name);

        static int Intern(Dictionary<string, int> map, List<string> names, string name)
        {
            if (map.TryGetValue(name, out int id)) return id;
            id = names.Count;
            map[name] = id;
            names.Add(name);
            return id;
        }
    }
}
