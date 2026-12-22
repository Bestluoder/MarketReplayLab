using System;
using System.Numerics;

namespace MarketReplayLab.Core.MarketData
{
    internal static class DecimalVolumeMath
    {
        // checked decimal addition can still round when it reduces scale to fit 96 bits.
        // Volumes are nonnegative; reject any inexact sum rather than silently dropping a fraction.
        internal static decimal Add(decimal left, decimal right)
        {
            decimal result = checked(left + right);
            int[] a = decimal.GetBits(left), b = decimal.GetBits(right), c = decimal.GetBits(result);
            int scale = Math.Max(Scale(a), Math.Max(Scale(b), Scale(c)));
            if (Coefficient(a, scale) + Coefficient(b, scale) != Coefficient(c, scale))
                throw new OverflowException("Volume sum cannot be represented exactly as decimal.");
            return result;
        }

        private static int Scale(int[] bits) { return (bits[3] >> 16) & 0xFF; }

        private static BigInteger Coefficient(int[] bits, int scale)
        {
            BigInteger value = new BigInteger(unchecked((uint)bits[0]))
                + (new BigInteger(unchecked((uint)bits[1])) << 32)
                + (new BigInteger(unchecked((uint)bits[2])) << 64);
            return value * BigInteger.Pow(10, scale - Scale(bits));
        }
    }
}
