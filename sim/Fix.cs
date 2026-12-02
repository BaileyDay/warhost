using System;
using System.Globalization;
using System.Numerics;

namespace Warhost.Sim
{
    /// <summary>
    /// Deterministic Q16.16 fixed-point number stored in an <see cref="int"/>.
    ///
    /// Rules every operation follows, so the sim behaves identically on every machine:
    ///  - Total: every input has a defined result. Nothing here throws.
    ///  - Saturating: results outside the representable range clamp to
    ///    <see cref="MinValue"/> / <see cref="MaxValue"/> instead of wrapping.
    ///  - Symmetric: multiply and divide truncate toward zero, so f(-a, b) == -f(a, b)
    ///    and mirrored armies get mirrored arithmetic.
    ///  - Division by zero saturates by the sign of the numerator (0 / 0 == 0).
    ///  - Sqrt of a negative number is 0.
    ///
    /// Range is roughly -32768 .. 32767.99998 with a resolution of 1/65536.
    /// Squared lengths overflow that range quickly (181 * 181 > 32767), so length and
    /// normalize work on 64-bit intermediates and never square a Fix into a Fix.
    /// </summary>
    public readonly struct Fix : IEquatable<Fix>, IComparable<Fix>
    {
        public const int FractionalBits = 16;
        public const int OneRaw = 1 << FractionalBits;

        public readonly int Raw;

        private Fix(int raw)
        {
            Raw = raw;
        }

        public static readonly Fix Zero = new Fix(0);
        public static readonly Fix One = new Fix(OneRaw);
        public static readonly Fix Half = new Fix(OneRaw >> 1);
        public static readonly Fix Epsilon = new Fix(1);
        public static readonly Fix MaxValue = new Fix(int.MaxValue);
        public static readonly Fix MinValue = new Fix(int.MinValue);

        // ---- construction ---------------------------------------------------------

        public static Fix FromRaw(int raw)
        {
            return new Fix(raw);
        }

        /// <summary>Whole number to Fix. Saturates outside -32768 .. 32767.</summary>
        public static Fix FromInt(int value)
        {
            return new Fix(Saturate((long)value * OneRaw));
        }

        /// <summary>
        /// numerator / denominator as a Fix, truncated toward zero. This is how decimal
        /// tunables such as 0.4 enter the sim: FromRatio(4, 10).
        /// </summary>
        public static Fix FromRatio(int numerator, int denominator)
        {
            return new Fix(DivRaw((long)numerator * OneRaw, denominator));
        }

        /// <summary>
        /// Parses plain decimal text such as "0.4", "-12" or "3.25" without ever going
        /// through a floating-point type, so every machine gets the same bits. The value
        /// is truncated toward zero to the nearest 1/65536 and saturates at the limits.
        /// Accepts an optional leading '-', digits, and up to 9 digits after the point.
        /// No exponents, no whitespace, no thousands separators.
        /// </summary>
        public static bool TryParse(string? text, out Fix result)
        {
            result = Zero;
            if (string.IsNullOrEmpty(text)) return false;

            int pos = 0;
            bool negative = text[0] == '-';
            if (negative) pos = 1;

            long whole = 0;
            int wholeDigits = 0;
            while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9')
            {
                if (whole < 100000) whole = whole * 10 + (text[pos] - '0');   // beyond this it saturates anyway
                wholeDigits++;
                pos++;
            }

            long fraction = 0;
            long scale = 1;
            int fractionDigits = 0;
            if (pos < text.Length && text[pos] == '.')
            {
                pos++;
                while (pos < text.Length && text[pos] >= '0' && text[pos] <= '9')
                {
                    if (fractionDigits >= 9) return false;
                    fraction = fraction * 10 + (text[pos] - '0');
                    scale *= 10;
                    fractionDigits++;
                    pos++;
                }
                if (fractionDigits == 0) return false;
            }

            if (pos != text.Length || wholeDigits == 0) return false;

            long raw = whole * OneRaw + fraction * OneRaw / scale;
            result = new Fix(Saturate(negative ? -raw : raw));
            return true;
        }

        // ---- conversion -----------------------------------------------------------

        /// <summary>Largest whole number less than or equal to this value.</summary>
        public int FloorToInt()
        {
            return Raw >> FractionalBits;
        }

        /// <summary>Smallest whole number greater than or equal to this value.</summary>
        public int CeilToInt()
        {
            return (int)(((long)Raw + (OneRaw - 1)) >> FractionalBits);
        }

        /// <summary>Whole part with the fraction dropped (rounds toward zero).</summary>
        public int TruncateToInt()
        {
            return Raw / OneRaw;
        }

        /// <summary>Nearest whole number. Halves round away from zero.</summary>
        public int RoundToInt()
        {
            long half = OneRaw >> 1;
            long biased = Raw >= 0 ? Raw + half : Raw - half;
            return (int)(biased / OneRaw);
        }

        // ---- arithmetic -----------------------------------------------------------

        public static Fix operator +(Fix a, Fix b)
        {
            return new Fix(Saturate((long)a.Raw + b.Raw));
        }

        public static Fix operator -(Fix a, Fix b)
        {
            return new Fix(Saturate((long)a.Raw - b.Raw));
        }

        public static Fix operator -(Fix a)
        {
            return new Fix(Saturate(-(long)a.Raw));
        }

        public static Fix operator *(Fix a, Fix b)
        {
            // |a.Raw * b.Raw| <= 2^62, so the product always fits in a long.
            return new Fix(Saturate((long)a.Raw * b.Raw / OneRaw));
        }

        public static Fix operator /(Fix a, Fix b)
        {
            return new Fix(DivRaw((long)a.Raw * OneRaw, b.Raw));
        }

        /// <summary>Multiply by a whole number without converting it to Fix first.</summary>
        public static Fix operator *(Fix a, int b)
        {
            return new Fix(Saturate((long)a.Raw * b));
        }

        /// <summary>Divide by a whole number without converting it to Fix first.</summary>
        public static Fix operator /(Fix a, int b)
        {
            return new Fix(DivRaw(a.Raw, b));
        }

        public static Fix Abs(Fix a)
        {
            return a.Raw < 0 ? -a : a;
        }

        /// <summary>-1, 0 or 1 as a plain int.</summary>
        public static int Sign(Fix a)
        {
            return a.Raw > 0 ? 1 : (a.Raw < 0 ? -1 : 0);
        }

        public static Fix Min(Fix a, Fix b)
        {
            return a.Raw < b.Raw ? a : b;
        }

        public static Fix Max(Fix a, Fix b)
        {
            return a.Raw > b.Raw ? a : b;
        }

        /// <summary>Clamps value into [min, max]. If min > max, min wins.</summary>
        public static Fix Clamp(Fix value, Fix min, Fix max)
        {
            if (value.Raw > max.Raw) value = max;
            if (value.Raw < min.Raw) value = min;
            return value;
        }

        /// <summary>Square root, rounded down to the nearest 1/65536. Negative input gives 0.</summary>
        public static Fix Sqrt(Fix a)
        {
            if (a.Raw <= 0) return Zero;
            // sqrt(raw / 2^16) * 2^16 == sqrt(raw * 2^16). Result is below 2^24, so it fits.
            return new Fix((int)SqrtFloor((ulong)a.Raw << FractionalBits));
        }

        /// <summary>
        /// Length of the vector (x, y), rounded down. Computed in 64 bits, so it is exact
        /// for any input and only saturates if the true length exceeds <see cref="MaxValue"/>.
        /// </summary>
        public static Fix Length(Fix x, Fix y)
        {
            ulong length = SqrtFloor(SumOfSquares(x.Raw, y.Raw));
            return new Fix(length > int.MaxValue ? int.MaxValue : (int)length);
        }

        /// <summary>
        /// Scales (x, y) to unit length. A zero vector stays zero.
        ///
        /// The input is scaled up before the square root, so even a vector one
        /// <see cref="Epsilon"/> long normalizes accurately. Components are truncated
        /// toward zero: Length of the result is between One - 2 * Epsilon and One.
        /// </summary>
        public static void Normalize(Fix x, Fix y, out Fix outX, out Fix outY)
        {
            long lx = x.Raw;
            long ly = y.Raw;
            long ax = lx < 0 ? -lx : lx;
            long ay = ly < 0 ? -ly : ly;
            long largest = ax > ay ? ax : ay;
            if (largest == 0)
            {
                outX = Zero;
                outY = Zero;
                return;
            }

            // Shift so the larger component sits in [2^30, 2^31]. That keeps 30+ bits of
            // precision in the length while the sum of squares still fits in a ulong.
            int shift = BitOperations.LeadingZeroCount((ulong)largest) - 33;
            if (shift > 0)
            {
                lx <<= shift;
                ly <<= shift;
            }

            // length >= largest component, so each quotient is within [-OneRaw, OneRaw].
            long length = (long)SqrtFloor(SumOfSquares(lx, ly));
            outX = new Fix((int)(lx * OneRaw / length));
            outY = new Fix((int)(ly * OneRaw / length));
        }

        // ---- integer helpers ------------------------------------------------------

        /// <summary>Largest r with r * r &lt;= value. Pure integer, bit by bit.</summary>
        public static ulong SqrtFloor(ulong value)
        {
            if (value == 0) return 0;

            // Start at the largest power of four that is <= value.
            ulong result = 0;
            ulong bit = 1UL << ((63 - BitOperations.LeadingZeroCount(value)) & ~1);

            while (bit != 0)
            {
                ulong trial = result + bit;
                result >>= 1;
                if (value >= trial)
                {
                    value -= trial;
                    result += bit;
                }
                bit >>= 2;
            }

            return result;
        }

        /// <summary>
        /// x*x + y*y for |x|, |y| <= 2^31. Each square is at most 2^62, so the sum is at
        /// most 2^63: too big for a long, but it fits in a ulong.
        /// </summary>
        private static ulong SumOfSquares(long x, long y)
        {
            return (ulong)(x * x) + (ulong)(y * y);
        }

        private static int Saturate(long raw)
        {
            if (raw > int.MaxValue) return int.MaxValue;
            if (raw < int.MinValue) return int.MinValue;
            return (int)raw;
        }

        /// <summary>numerator / denominator, saturated, with division by zero defined.</summary>
        private static int DivRaw(long numerator, int denominator)
        {
            if (denominator == 0)
            {
                if (numerator > 0) return int.MaxValue;
                if (numerator < 0) return int.MinValue;
                return 0;
            }

            // |numerator| <= 2^47 for every caller, so long.MinValue / -1 cannot occur.
            return Saturate(numerator / denominator);
        }

        // ---- comparison -----------------------------------------------------------

        public static bool operator ==(Fix a, Fix b) { return a.Raw == b.Raw; }
        public static bool operator !=(Fix a, Fix b) { return a.Raw != b.Raw; }
        public static bool operator <(Fix a, Fix b) { return a.Raw < b.Raw; }
        public static bool operator >(Fix a, Fix b) { return a.Raw > b.Raw; }
        public static bool operator <=(Fix a, Fix b) { return a.Raw <= b.Raw; }
        public static bool operator >=(Fix a, Fix b) { return a.Raw >= b.Raw; }

        public bool Equals(Fix other) { return Raw == other.Raw; }
        public override bool Equals(object? obj) { return obj is Fix other && Raw == other.Raw; }
        public override int GetHashCode() { return Raw; }
        public int CompareTo(Fix other) { return Raw.CompareTo(other.Raw); }

        /// <summary>
        /// Decimal text with 5 fractional digits (truncated), for logs and the debug
        /// overlay. Built from integers only and culture-independent.
        /// </summary>
        public override string ToString()
        {
            long magnitude = Raw < 0 ? -(long)Raw : Raw;
            long whole = magnitude >> FractionalBits;
            long fraction = (magnitude & (OneRaw - 1)) * 100000 >> FractionalBits;
            string sign = Raw < 0 ? "-" : "";
            return sign
                + whole.ToString(CultureInfo.InvariantCulture)
                + "."
                + fraction.ToString("D5", CultureInfo.InvariantCulture);
        }
    }
}
