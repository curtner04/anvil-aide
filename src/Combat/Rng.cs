using System;

namespace AnvilAide.Combat
{
    /// <summary>
    /// The game's random generator (Metaplay RandomPCG, PCG-XSH-RR 64/32) as reproduced by 1vcian/fm. One instance drives a whole
    /// fight; every combat roll consumes exactly one value. The game compares rolls as integer micro-units
    /// (<c>floor(roll * 1e6) &lt;= chance</c>), so chance 0 still "procs" once in a million, exactly as in the engine.
    /// </summary>
    public sealed class RandomPcg
    {
        const ulong Mult = 6364136223846793005UL;
        const ulong Inc = 1442695040888963407UL;
        ulong state;

        public RandomPcg(ulong seed)
        {
            unchecked { state = seed * Mult + (Inc * Mult + Inc); }
        }

        public uint NextUInt32()
        {
            unchecked
            {
                ulong old = state;
                state = old * Mult + Inc;
                uint xorshifted = (uint)(((old >> 18) ^ old) >> 27);
                int rot = (int)(old >> 59);
                // The game adds the two halves (not or): for rot == 0 the result is 2 * xorshifted.
                return (xorshifted >> rot) + (xorshifted << ((32 - rot) & 31));
            }
        }

        /// <summary>Uniform in [0, 1) with 32 bits of entropy.</summary>
        public double NextDouble() => NextUInt32() / 4294967296.0;

        /// <summary><c>floor(roll * 1e6) &lt;= chanceMicro</c>: dodge, block, reflect and double-attack rolls.</summary>
        public bool RollLE(long chanceMicro) => (long)(NextDouble() * 1e6) <= chanceMicro;

        /// <summary><c>floor(roll * 1e6) &lt; chanceMicro</c>: the critical-hit roll (strict).</summary>
        public bool RollLT(long chanceMicro) => (long)(NextDouble() * 1e6) < chanceMicro;

        public static long Micro(double chance) => (long)Math.Floor(chance * 1e6 + 0.5);

        /// <summary>
        /// Seed of the i-th run of a multi-run simulation (splitmix64 of i): consecutive small seeds put the game's generator in
        /// correlated states, so batches always use these well-spread values.
        /// </summary>
        public static ulong SeedFor(int i)
        {
            unchecked
            {
                ulong z = (ulong)i * 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
