using System.Collections.Generic;

namespace Lockstep.Sim
{
    public readonly struct CrateSpawn
    {
        /// <summary>Global spawn order: ids sort by (arrival tick, input index, sequence).</summary>
        public readonly int Id;
        public readonly int Value;
        public readonly int Tick;
        public readonly int Input;

        public CrateSpawn(int id, int value, int tick, int input)
        {
            Id = id;
            Value = value;
            Tick = tick;
            Input = input;
        }
    }

    /// <summary>One concrete run of a level: which crates arrive where, and when.</summary>
    public sealed class TestCase
    {
        public int Index { get; private set; }
        public ulong Seed { get; private set; }
        public bool Hidden { get; private set; }
        /// <summary>Per input, crates in arrival order.</summary>
        public CrateSpawn[][] Spawns { get; private set; }
        /// <summary>Crate value by crate id.</summary>
        public int[] CrateValues { get; private set; }
        public int TotalCrates => CrateValues.Length;
        /// <summary>Per press, where it starts in its cycle (0 in test case 0).</summary>
        public int[] PressPhases { get; private set; } = new int[0];

        public static TestCase Build(LevelDef level, int index, ulong seed, bool hidden)
        {
            var rng = new XorShift(seed);
            var all = new List<(int input, int seq, int tick, int value)>();
            bool jitter = index != 0;

            for (int i = 0; i < level.Inputs.Length; i++)
            {
                var spec = level.Inputs[i];
                int tick = spec.Start + (jitter ? rng.Range(0, spec.GapMax - spec.GapMin) : 0);
                for (int k = 0; k < spec.CrateCount; k++)
                {
                    if (k > 0 && k % spec.Batch == 0) tick += jitter ? rng.Range(spec.GapMin, spec.GapMax) : spec.GapMin;
                    int value = spec.Values != null ? spec.Values[k] : rng.Range(spec.RandomMin, spec.RandomMax);
                    all.Add((i, k, tick, value));
                }
            }

            all.Sort((a, b) =>
                a.tick != b.tick ? a.tick.CompareTo(b.tick)
                : a.input != b.input ? a.input.CompareTo(b.input)
                : a.seq.CompareTo(b.seq));

            var perInput = new List<CrateSpawn>[level.Inputs.Length];
            for (int i = 0; i < perInput.Length; i++) perInput[i] = new List<CrateSpawn>();
            var values = new int[all.Count];
            for (int id = 0; id < all.Count; id++)
            {
                var c = all[id];
                perInput[c.input].Add(new CrateSpawn(id, c.value, c.tick, c.input));
                values[id] = c.value;
            }

            var spawns = new CrateSpawn[perInput.Length][];
            for (int i = 0; i < spawns.Length; i++) spawns[i] = perInput[i].ToArray();

            // Drawn after the crates, so adding a press never changes a level's crates.
            var phases = new int[level.Presses.Length];
            for (int i = 0; i < phases.Length; i++)
                phases[i] = jitter ? rng.Range(0, level.Presses[i].Period - 1) : 0;

            return new TestCase { Index = index, Seed = seed, Hidden = hidden, Spawns = spawns, CrateValues = values, PressPhases = phases };
        }
    }
}
