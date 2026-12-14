using System;
using System.Security.Cryptography;

namespace Dzmac.Core
{
    /// <summary>Uniform random numbers from the operating system's cryptographic generator.</summary>
    internal static class SecureRandom
    {
        private static readonly RandomNumberGenerator Generator = RandomNumberGenerator.Create();

        /// <summary>A uniformly distributed integer in [0, <paramref name="maxExclusive"/>).</summary>
        public static int Next(int maxExclusive)
        {
            if (maxExclusive <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            }

            // Rejection sampling avoids the modulo bias of a plain remainder.
            var limit = uint.MaxValue - (uint.MaxValue % (uint)maxExclusive);
            var buffer = new byte[4];
            uint value;
            do
            {
                lock (Generator)
                {
                    Generator.GetBytes(buffer);
                }

                value = BitConverter.ToUInt32(buffer, 0);
            }
            while (value >= limit);

            return (int)(value % (uint)maxExclusive);
        }

        public static void Fill(byte[] bytes)
        {
            lock (Generator)
            {
                Generator.GetBytes(bytes);
            }
        }
    }
}
