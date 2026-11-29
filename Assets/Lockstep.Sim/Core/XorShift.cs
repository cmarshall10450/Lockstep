namespace Lockstep.Sim
{
    /// <summary>
    /// Deterministic PRNG (xorshift64). Never use System.Random or UnityEngine.Random in the sim:
    /// their sequences aren't guaranteed to be identical across runtimes, and leaderboard
    /// verification depends on every machine producing the same test cases.
    /// </summary>
    public sealed class XorShift
    {
        ulong state;

        public XorShift(ulong seed)
        {
            state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public ulong NextULong()
        {
            ulong x = state;
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            state = x;
            return x;
        }

        /// <summary>Uniform integer in [minInclusive, maxInclusive].</summary>
        public int Range(int minInclusive, int maxInclusive)
        {
            if (maxInclusive <= minInclusive) return minInclusive;
            ulong span = (ulong)((long)maxInclusive - minInclusive + 1);
            return minInclusive + (int)(NextULong() % span);
        }

        /// <summary>
        /// Stable FNV-1a hash. string.GetHashCode is randomised per process on .NET Core,
        /// so it must never be used to derive seeds.
        /// </summary>
        public static ulong Hash(string text, int salt)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                foreach (char c in text ?? string.Empty)
                {
                    h ^= c;
                    h *= 1099511628211UL;
                }
                for (int i = 0; i < 4; i++)
                {
                    h ^= (byte)(salt >> (8 * i));
                    h *= 1099511628211UL;
                }
                return h;
            }
        }
    }
}
