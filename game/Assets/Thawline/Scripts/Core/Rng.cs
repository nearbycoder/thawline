using System;

namespace Thawline
{
    /// <summary>Small deterministic RNG (xorshift64*), used by the simulation and world generation.</summary>
    public sealed class Rng
    {
        ulong s;

        public Rng(ulong seed) { s = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; Next(); Next(); }

        public ulong State { get => s; set => s = value == 0 ? 1 : value; }

        public ulong Next()
        {
            s ^= s >> 12; s ^= s << 25; s ^= s >> 27;
            return s * 2685821657736338717UL;
        }

        public uint NextU() => (uint)(Next() >> 32);
        public double NextD() => (Next() >> 11) * (1.0 / 9007199254740992.0);
        public float NextF() => (float)NextD();
        public int Range(int minInclusive, int maxExclusive) => minInclusive + (int)(NextD() * (maxExclusive - minInclusive));
        public float Range(float a, float b) => a + (b - a) * NextF();
        public bool Chance(double p) => NextD() < p;
    }

    public static class Hash
    {
        public static uint U(uint x)
        {
            x ^= x >> 16; x *= 0x7feb352dU; x ^= x >> 15; x *= 0x846ca68bU; x ^= x >> 16;
            return x;
        }

        public static uint U(int x, int y, uint seed) => U((uint)x * 0x8da6b343U ^ (uint)y * 0xd8163841U ^ seed * 0xcb1ab31fU);

        /// <summary>Hash to [0,1).</summary>
        public static float F(int x, int y, uint seed) => (U(x, y, seed) >> 8) * (1f / 16777216f);

        static float Smooth(float t) => t * t * (3f - 2f * t);

        /// <summary>Value noise in [0,1) on a lattice with the given cell size.</summary>
        public static float Value(float x, float y, float cell, uint seed)
        {
            x /= cell; y /= cell;
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            float fx = Smooth(x - xi), fy = Smooth(y - yi);
            float a = F(xi, yi, seed), b = F(xi + 1, yi, seed);
            float c = F(xi, yi + 1, seed), d = F(xi + 1, yi + 1, seed);
            float ab = a + (b - a) * fx, cd = c + (d - c) * fx;
            return ab + (cd - ab) * fy;
        }

        /// <summary>Fractal value noise in roughly [0,1).</summary>
        public static float Fbm(float x, float y, float cell, int octaves, uint seed)
        {
            float sum = 0, amp = 0.5f, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * Value(x, y, cell, seed + (uint)i * 1013u);
                norm += amp; amp *= 0.5f; cell *= 0.5f;
            }
            return sum / norm;
        }
    }
}
