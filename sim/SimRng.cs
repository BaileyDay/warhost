namespace Warhost.Sim
{
    /// <summary>
    /// PCG32. The sim's only source of randomness: seeded from the match seed, owned by
    /// the <see cref="Simulation"/>, and part of the state hash.
    /// </summary>
    public struct SimRng
    {
        private ulong _state;
        private ulong _increment;

        public SimRng(ulong seed)
        {
            _state = 0;
            _increment = (seed << 1) | 1UL;
            NextUInt();
            _state += seed;
            NextUInt();
        }

        public ulong State { get { return _state; } }

        public uint NextUInt()
        {
            ulong old = _state;
            _state = old * 6364136223846793005UL + _increment;
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rotation = (int)(old >> 59);
            return (xorShifted >> rotation) | (xorShifted << ((-rotation) & 31));
        }

        /// <summary>A value in [0, bound). Returns 0 when bound is 0 or negative.</summary>
        public int NextInt(int bound)
        {
            if (bound <= 0) return 0;
            return (int)(((ulong)NextUInt() * (ulong)bound) >> 32);
        }
    }
}
