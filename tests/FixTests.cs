using System.Numerics;
using Warhost.Sim;
using Xunit;

namespace Warhost.Tests
{
    public class FixTests
    {
        private const int One = Fix.OneRaw;

        private static Fix F(int whole)
        {
            return Fix.FromInt(whole);
        }

        // ---- constants and construction ----------------------------------------------

        [Fact]
        public void Constants_HaveExpectedRawValues()
        {
            Assert.Equal(0, Fix.Zero.Raw);
            Assert.Equal(65536, Fix.One.Raw);
            Assert.Equal(32768, Fix.Half.Raw);
            Assert.Equal(1, Fix.Epsilon.Raw);
            Assert.Equal(int.MaxValue, Fix.MaxValue.Raw);
            Assert.Equal(int.MinValue, Fix.MinValue.Raw);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(-1)]
        [InlineData(512)]
        [InlineData(32767)]
        [InlineData(-32768)]
        public void FromInt_RoundTrips(int value)
        {
            Fix f = Fix.FromInt(value);
            Assert.Equal(value, f.FloorToInt());
            Assert.Equal(value, f.CeilToInt());
            Assert.Equal(value, f.TruncateToInt());
            Assert.Equal(value, f.RoundToInt());
        }

        [Fact]
        public void FromInt_SaturatesOutsideRange()
        {
            Assert.Equal(Fix.MaxValue, Fix.FromInt(32768));
            Assert.Equal(Fix.MaxValue, Fix.FromInt(int.MaxValue));
            Assert.Equal(Fix.MinValue, Fix.FromInt(-32769));
            Assert.Equal(Fix.MinValue, Fix.FromInt(int.MinValue));
            Assert.Equal(Fix.MinValue, Fix.FromInt(-32768));
        }

        [Fact]
        public void FromRatio_TruncatesTowardZero()
        {
            Assert.Equal(Fix.Half, Fix.FromRatio(1, 2));
            Assert.Equal(26214, Fix.FromRatio(4, 10).Raw);   // 0.4 * 65536 = 26214.4
            Assert.Equal(-26214, Fix.FromRatio(-4, 10).Raw);
            Assert.Equal(-26214, Fix.FromRatio(4, -10).Raw);
            Assert.Equal(58982, Fix.FromRatio(9, 10).Raw);   // 0.9 * 65536 = 58982.4
            Assert.Equal(F(7), Fix.FromRatio(21, 3));
        }

        [Fact]
        public void FromRatio_HandlesZeroDenominatorAndOverflow()
        {
            Assert.Equal(Fix.MaxValue, Fix.FromRatio(1, 0));
            Assert.Equal(Fix.MinValue, Fix.FromRatio(-1, 0));
            Assert.Equal(Fix.Zero, Fix.FromRatio(0, 0));
            Assert.Equal(Fix.MaxValue, Fix.FromRatio(int.MaxValue, 1));
            Assert.Equal(Fix.MinValue, Fix.FromRatio(int.MinValue, 1));
            Assert.Equal(Fix.MaxValue, Fix.FromRatio(int.MinValue, -1));
        }

        // ---- conversion ---------------------------------------------------------------

        [Fact]
        public void Rounding_BehavesOnBothSidesOfZero()
        {
            Fix twoAndHalf = Fix.FromRatio(5, 2);
            Fix minusTwoAndHalf = Fix.FromRatio(-5, 2);
            Fix twoPointTwo = Fix.FromRatio(22, 10);
            Fix minusTwoPointTwo = Fix.FromRatio(-22, 10);

            Assert.Equal(2, twoAndHalf.FloorToInt());
            Assert.Equal(3, twoAndHalf.CeilToInt());
            Assert.Equal(2, twoAndHalf.TruncateToInt());
            Assert.Equal(3, twoAndHalf.RoundToInt());

            Assert.Equal(-3, minusTwoAndHalf.FloorToInt());
            Assert.Equal(-2, minusTwoAndHalf.CeilToInt());
            Assert.Equal(-2, minusTwoAndHalf.TruncateToInt());
            Assert.Equal(-3, minusTwoAndHalf.RoundToInt());

            Assert.Equal(2, twoPointTwo.RoundToInt());
            Assert.Equal(-2, minusTwoPointTwo.RoundToInt());
            Assert.Equal(-3, minusTwoPointTwo.FloorToInt());
        }

        [Fact]
        public void Conversion_AtExtremes_DoesNotOverflow()
        {
            Assert.Equal(32767, Fix.MaxValue.FloorToInt());
            Assert.Equal(32768, Fix.MaxValue.CeilToInt());
            Assert.Equal(32768, Fix.MaxValue.RoundToInt());
            Assert.Equal(32767, Fix.MaxValue.TruncateToInt());
            Assert.Equal(-32768, Fix.MinValue.FloorToInt());
            Assert.Equal(-32768, Fix.MinValue.CeilToInt());
            Assert.Equal(-32768, Fix.MinValue.RoundToInt());
            Assert.Equal(-32768, Fix.MinValue.TruncateToInt());
        }

        // ---- add / subtract -----------------------------------------------------------

        [Fact]
        public void AddSubtract_Basics()
        {
            Assert.Equal(F(5), F(2) + F(3));
            Assert.Equal(F(-1), F(2) - F(3));
            Assert.Equal(Fix.One + Fix.Half, Fix.FromRatio(3, 2));
            Assert.Equal(F(-4), -F(4));
            Assert.Equal(Fix.Zero, -Fix.Zero);
        }

        [Fact]
        public void AddSubtract_SaturateInsteadOfWrapping()
        {
            Assert.Equal(Fix.MaxValue, Fix.MaxValue + Fix.Epsilon);
            Assert.Equal(Fix.MaxValue, Fix.MaxValue + Fix.MaxValue);
            Assert.Equal(Fix.MaxValue, F(30000) + F(30000));
            Assert.Equal(Fix.MinValue, Fix.MinValue - Fix.Epsilon);
            Assert.Equal(Fix.MinValue, Fix.MinValue + Fix.MinValue);
            Assert.Equal(Fix.MinValue, F(-30000) - F(30000));
            Assert.Equal(Fix.MaxValue, Fix.MaxValue - Fix.MinValue);
            Assert.Equal(Fix.MinValue, Fix.MinValue - Fix.MaxValue);
        }

        [Fact]
        public void AddSubtract_JustInsideTheLimits_AreExact()
        {
            Assert.Equal(int.MaxValue - 1, (Fix.MaxValue - Fix.Epsilon).Raw);
            Assert.Equal(int.MinValue + 1, (Fix.MinValue + Fix.Epsilon).Raw);
            Assert.Equal(-1, (Fix.MaxValue + Fix.MinValue).Raw);
        }

        [Fact]
        public void Negate_MinValue_SaturatesToMaxValue()
        {
            Assert.Equal(Fix.MaxValue, -Fix.MinValue);
            Assert.Equal(Fix.MaxValue, Fix.Abs(Fix.MinValue));
            Assert.Equal(int.MinValue + 1, (-Fix.MaxValue).Raw);
        }

        // ---- multiply -----------------------------------------------------------------

        [Fact]
        public void Multiply_Basics()
        {
            Assert.Equal(F(6), F(2) * F(3));
            Assert.Equal(F(-6), F(-2) * F(3));
            Assert.Equal(F(6), F(-2) * F(-3));
            Assert.Equal(Fix.FromRatio(1, 4), Fix.Half * Fix.Half);
            Assert.Equal(F(123), F(123) * Fix.One);
            Assert.Equal(Fix.Zero, F(123) * Fix.Zero);
            Assert.Equal(F(100), F(200) * Fix.Half);
        }

        [Fact]
        public void Multiply_TruncatesTowardZero_Symmetrically()
        {
            // 1/65536 * 0.5 is below the resolution: it must become 0 from both sides,
            // not 0 for positive and -1/65536 for negative.
            Assert.Equal(Fix.Zero, Fix.Epsilon * Fix.Half);
            Assert.Equal(Fix.Zero, -Fix.Epsilon * Fix.Half);

            Fix a = Fix.FromRaw(100001);
            Fix b = Fix.FromRaw(77777);
            Assert.Equal((a * b).Raw, -((-a) * b).Raw);
            Assert.Equal((a * b).Raw, -(a * (-b)).Raw);
            Assert.Equal((a * b).Raw, ((-a) * (-b)).Raw);
        }

        [Fact]
        public void Multiply_SaturatesOnOverflow()
        {
            Assert.Equal(Fix.MaxValue, F(200) * F(200));          // 40000 > 32767
            Assert.Equal(Fix.MinValue, F(-200) * F(200));
            Assert.Equal(Fix.MaxValue, F(-200) * F(-200));
            Assert.Equal(Fix.MaxValue, Fix.MaxValue * Fix.MaxValue);
            Assert.Equal(Fix.MaxValue, Fix.MinValue * Fix.MinValue);
            Assert.Equal(Fix.MinValue, Fix.MinValue * Fix.MaxValue);
            Assert.Equal(Fix.MaxValue, Fix.MinValue * -Fix.One);
            Assert.Equal(Fix.MinValue, Fix.MinValue * Fix.One);
        }

        [Fact]
        public void Multiply_JustBelowOverflow_IsExact()
        {
            Assert.Equal(F(32761), F(181) * F(181));
            Assert.Equal(Fix.MaxValue, F(182) * F(182));          // 33124 > 32767
            Assert.Equal(int.MaxValue, (Fix.MaxValue * Fix.One).Raw);
        }

        [Fact]
        public void MultiplyAndDivideByInt()
        {
            Assert.Equal(F(12), F(4) * 3);
            Assert.Equal(F(-12), F(4) * -3);
            Assert.Equal(Fix.MaxValue, F(20000) * 2);
            Assert.Equal(Fix.MinValue, F(20000) * -2);
            Assert.Equal(Fix.MaxValue, Fix.MinValue * -1);

            Assert.Equal(F(4), F(12) / 3);
            Assert.Equal(Fix.Zero, Fix.Epsilon / 2);
            Assert.Equal(Fix.Zero, -Fix.Epsilon / 2);
            Assert.Equal(Fix.MaxValue, F(1) / 0);
            Assert.Equal(Fix.MinValue, F(-1) / 0);
            Assert.Equal(Fix.MaxValue, Fix.MinValue / -1);
        }

        // ---- divide -------------------------------------------------------------------

        [Fact]
        public void Divide_Basics()
        {
            Assert.Equal(F(2), F(6) / F(3));
            Assert.Equal(F(-2), F(-6) / F(3));
            Assert.Equal(F(2), F(-6) / F(-3));
            Assert.Equal(Fix.Half, F(1) / F(2));
            Assert.Equal(F(246), F(123) / Fix.Half);
            Assert.Equal(F(123), F(123) / Fix.One);
        }

        [Fact]
        public void Divide_TruncatesTowardZero_Symmetrically()
        {
            Assert.Equal(21845, (F(1) / F(3)).Raw);     // 0.33333 * 65536 = 21845.33
            Assert.Equal(-21845, (F(-1) / F(3)).Raw);
            Assert.Equal(-21845, (F(1) / F(-3)).Raw);
            Assert.Equal(43690, (F(2) / F(3)).Raw);     // 43690.67 truncates down
            Assert.Equal(-43690, (F(-2) / F(3)).Raw);
        }

        [Fact]
        public void Divide_ByZero_SaturatesBySignOfNumerator()
        {
            Assert.Equal(Fix.MaxValue, F(5) / Fix.Zero);
            Assert.Equal(Fix.MinValue, F(-5) / Fix.Zero);
            Assert.Equal(Fix.Zero, Fix.Zero / Fix.Zero);
            Assert.Equal(Fix.MaxValue, Fix.Epsilon / Fix.Zero);
        }

        [Fact]
        public void Divide_SaturatesOnOverflow()
        {
            Assert.Equal(Fix.MaxValue, Fix.MaxValue / Fix.Epsilon);
            Assert.Equal(Fix.MinValue, Fix.MinValue / Fix.Epsilon);
            Assert.Equal(Fix.MaxValue, Fix.MinValue / -Fix.Epsilon);
            Assert.Equal(Fix.MaxValue, F(1000) / Fix.FromRatio(1, 1000));
            Assert.Equal(Fix.MaxValue, Fix.MinValue / -Fix.One);
            Assert.Equal(Fix.MaxValue, Fix.One / Fix.Epsilon);         // 65536 > 32767
            Assert.Equal(F(16384), Fix.One / Fix.FromRaw(4));
        }

        [Fact]
        public void Divide_SmallestResults()
        {
            Assert.Equal(Fix.Epsilon, Fix.Epsilon / Fix.One);
            Assert.Equal(Fix.Zero, Fix.Epsilon / F(2));
            Assert.Equal(2, (Fix.One / Fix.MaxValue).Raw);             // 1 / 32768 = 2 / 65536
            Assert.Equal(1, (Fix.Half / Fix.MaxValue).Raw);
            Assert.Equal(0, (Fix.FromRatio(1, 4) / Fix.MaxValue).Raw);
        }

        // ---- multiply / divide against an independent reference ------------------------

        [Fact]
        public void MultiplyAndDivide_MatchBigIntegerReference()
        {
            Lcg rng = new Lcg(0x5EED1234u);
            for (int i = 0; i < 200000; i++)
            {
                int a = rng.NextInteresting();
                int b = rng.NextInteresting();

                BigInteger product = BigInteger.Divide((BigInteger)a * b, One);
                Assert.Equal(Clamp(product), (Fix.FromRaw(a) * Fix.FromRaw(b)).Raw);

                if (b != 0)
                {
                    BigInteger quotient = BigInteger.Divide((BigInteger)a * One, b);
                    Assert.Equal(Clamp(quotient), (Fix.FromRaw(a) / Fix.FromRaw(b)).Raw);
                }

                Assert.Equal(Clamp((BigInteger)a + b), (Fix.FromRaw(a) + Fix.FromRaw(b)).Raw);
                Assert.Equal(Clamp((BigInteger)a - b), (Fix.FromRaw(a) - Fix.FromRaw(b)).Raw);
            }
        }

        // ---- sqrt ---------------------------------------------------------------------

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(4, 2)]
        [InlineData(9, 3)]
        [InlineData(144, 12)]
        [InlineData(10000, 100)]
        [InlineData(32761, 181)]
        public void Sqrt_PerfectSquares_AreExact(int value, int root)
        {
            Assert.Equal(F(root), Fix.Sqrt(F(value)));
        }

        [Fact]
        public void Sqrt_KnownValues()
        {
            Assert.Equal(92681, Fix.Sqrt(F(2)).Raw);                   // 1.41421356 * 65536 = 92681.9
            Assert.Equal(Fix.Half, Fix.Sqrt(Fix.FromRatio(1, 4)));
            Assert.Equal(256, Fix.Sqrt(Fix.Epsilon).Raw);              // sqrt(2^-16) = 2^-8
            Assert.Equal(11863283, Fix.Sqrt(Fix.MaxValue).Raw);        // 181.0193 * 65536
        }

        [Fact]
        public void Sqrt_OfNegative_IsZero()
        {
            Assert.Equal(Fix.Zero, Fix.Sqrt(F(-4)));
            Assert.Equal(Fix.Zero, Fix.Sqrt(-Fix.Epsilon));
            Assert.Equal(Fix.Zero, Fix.Sqrt(Fix.MinValue));
        }

        [Fact]
        public void Sqrt_IsTheFloorOfTheTrueRoot()
        {
            Lcg rng = new Lcg(0xC0FFEEu);
            for (int i = 0; i < 100000; i++)
            {
                int raw = rng.NextInteresting();
                if (raw < 0) raw = raw == int.MinValue ? int.MaxValue : -raw;

                ulong r = (ulong)Fix.Sqrt(Fix.FromRaw(raw)).Raw;
                ulong target = (ulong)raw << Fix.FractionalBits;
                Assert.True(r * r <= target, "sqrt too large for raw " + raw);
                Assert.True((r + 1) * (r + 1) > target, "sqrt too small for raw " + raw);
            }
        }

        [Fact]
        public void SqrtFloor_EdgeValues()
        {
            Assert.Equal(0UL, Fix.SqrtFloor(0));
            Assert.Equal(1UL, Fix.SqrtFloor(1));
            Assert.Equal(1UL, Fix.SqrtFloor(3));
            Assert.Equal(2UL, Fix.SqrtFloor(4));
            Assert.Equal(2UL, Fix.SqrtFloor(8));
            Assert.Equal(3UL, Fix.SqrtFloor(9));
            Assert.Equal(65535UL, Fix.SqrtFloor(4294967295UL));
            Assert.Equal(65536UL, Fix.SqrtFloor(4294967296UL));
            Assert.Equal(3037000499UL, Fix.SqrtFloor(1UL << 63));
            Assert.Equal(4294967295UL, Fix.SqrtFloor(ulong.MaxValue));
            Assert.Equal(4294967295UL, Fix.SqrtFloor(4294967295UL * 4294967295UL));
            Assert.Equal(4294967294UL, Fix.SqrtFloor(4294967295UL * 4294967295UL - 1));
        }

        [Fact]
        public void SqrtFloor_IsTheFloorOfTheTrueRoot()
        {
            Lcg rng = new Lcg(0xBADC0DEu);
            for (int i = 0; i < 100000; i++)
            {
                ulong value = ((ulong)rng.Next() << 32) | rng.Next();
                value >>= (int)(rng.Next() % 64);   // cover every magnitude, not just huge values

                BigInteger r = Fix.SqrtFloor(value);
                Assert.True(r * r <= value, "SqrtFloor too large for " + value);
                Assert.True((r + 1) * (r + 1) > value, "SqrtFloor too small for " + value);
            }
        }

        // ---- length -------------------------------------------------------------------

        [Fact]
        public void Length_Basics()
        {
            Assert.Equal(F(5), Fix.Length(F(3), F(4)));
            Assert.Equal(F(5), Fix.Length(F(-3), F(-4)));
            Assert.Equal(F(5), Fix.Length(F(4), F(-3)));
            Assert.Equal(Fix.Zero, Fix.Length(Fix.Zero, Fix.Zero));
            Assert.Equal(F(7), Fix.Length(F(7), Fix.Zero));
            Assert.Equal(F(7), Fix.Length(Fix.Zero, F(-7)));
            Assert.Equal(Fix.Epsilon, Fix.Length(Fix.Epsilon, Fix.Zero));
        }

        [Fact]
        public void Length_IsExactWhereSquaringWouldOverflow()
        {
            // 300^2 + 400^2 = 250000, far outside the Fix range, but the length is 500.
            Assert.Equal(F(500), Fix.Length(F(300), F(400)));
            // Opposite corners of the 512 x 512 map: 512 * sqrt(2) = 724.077.
            Assert.Equal(47453132, Fix.Length(F(512), F(512)).Raw);
            Assert.Equal(F(13000), Fix.Length(F(5000), F(12000)));
            Assert.Equal(F(32500), Fix.Length(F(12500), F(30000)));
        }

        [Fact]
        public void Length_SaturatesWhenTheTrueLengthIsOutOfRange()
        {
            Assert.Equal(Fix.MaxValue, Fix.Length(Fix.MaxValue, Fix.MaxValue));
            Assert.Equal(Fix.MaxValue, Fix.Length(Fix.MinValue, Fix.MinValue));
            Assert.Equal(Fix.MaxValue, Fix.Length(Fix.MinValue, Fix.Zero));
            Assert.Equal(Fix.MaxValue, Fix.Length(F(30000), F(30000)));
            Assert.Equal(Fix.MaxValue, Fix.Length(Fix.MaxValue, Fix.Zero));
        }

        // ---- normalize ----------------------------------------------------------------

        [Fact]
        public void Normalize_KnownVector()
        {
            Fix.Normalize(F(3), F(4), out Fix x, out Fix y);
            Assert.Equal(39321, x.Raw);   // 0.6 * 65536 = 39321.6
            Assert.Equal(52428, y.Raw);   // 0.8 * 65536 = 52428.8

            Fix.Normalize(F(-3), F(4), out x, out y);
            Assert.Equal(-39321, x.Raw);
            Assert.Equal(52428, y.Raw);
        }

        [Fact]
        public void Normalize_ZeroVector_StaysZero()
        {
            Fix.Normalize(Fix.Zero, Fix.Zero, out Fix x, out Fix y);
            Assert.Equal(Fix.Zero, x);
            Assert.Equal(Fix.Zero, y);
        }

        [Fact]
        public void Normalize_AxisAligned_IsExactlyUnit()
        {
            Fix.Normalize(F(5), Fix.Zero, out Fix x, out Fix y);
            Assert.Equal(Fix.One, x);
            Assert.Equal(Fix.Zero, y);

            Fix.Normalize(Fix.Zero, F(-7), out x, out y);
            Assert.Equal(Fix.Zero, x);
            Assert.Equal(-Fix.One, y);

            Fix.Normalize(Fix.Epsilon, Fix.Zero, out x, out y);
            Assert.Equal(Fix.One, x);

            Fix.Normalize(Fix.MinValue, Fix.Zero, out x, out y);
            Assert.Equal(-Fix.One, x);

            Fix.Normalize(Fix.Zero, Fix.MaxValue, out x, out y);
            Assert.Equal(Fix.One, y);
        }

        [Fact]
        public void Normalize_Diagonal_IsTheSameAtEveryScale()
        {
            // 0.70710678 * 65536 = 46340.95, truncated to 46340, whether the input is
            // one epsilon long or as large as the type allows.
            Fix[] sizes =
            {
                Fix.Epsilon, Fix.FromRaw(2), Fix.FromRaw(10), Fix.FromRaw(1000),
                Fix.One, F(512), F(30000), Fix.MaxValue,
            };

            foreach (Fix size in sizes)
            {
                Fix.Normalize(size, size, out Fix x, out Fix y);
                Assert.Equal(46340, x.Raw);
                Assert.Equal(46340, y.Raw);

                Fix.Normalize(-size, size, out x, out y);
                Assert.Equal(-46340, x.Raw);
                Assert.Equal(46340, y.Raw);
            }

            Fix.Normalize(Fix.MinValue, Fix.MinValue, out Fix mx, out Fix my);
            Assert.Equal(-46340, mx.Raw);
            Assert.Equal(-46340, my.Raw);
        }

        [Fact]
        public void Normalize_IsMirrorSymmetric()
        {
            Lcg rng = new Lcg(0xFACADEu);
            for (int i = 0; i < 50000; i++)
            {
                int a = rng.NextInteresting();
                int b = rng.NextInteresting();
                if (a == int.MinValue || b == int.MinValue) continue;

                Fix.Normalize(Fix.FromRaw(a), Fix.FromRaw(b), out Fix x, out Fix y);
                Fix.Normalize(Fix.FromRaw(-a), Fix.FromRaw(-b), out Fix nx, out Fix ny);
                Assert.Equal(x.Raw, -nx.Raw);
                Assert.Equal(y.Raw, -ny.Raw);

                Fix.Normalize(Fix.FromRaw(b), Fix.FromRaw(a), out Fix sx, out Fix sy);
                Assert.Equal(x.Raw, sy.Raw);
                Assert.Equal(y.Raw, sx.Raw);
            }
        }

        [Fact]
        public void Normalize_ResultHasUnitLength_ForAnyInput()
        {
            Lcg rng = new Lcg(0xD15EA5Eu);
            for (int i = 0; i < 100000; i++)
            {
                int a = rng.NextInteresting();
                int b = rng.NextInteresting();
                if (a == 0 && b == 0) continue;

                Fix.Normalize(Fix.FromRaw(a), Fix.FromRaw(b), out Fix x, out Fix y);
                int length = Fix.Length(x, y).Raw;
                Assert.InRange(length, One - 2, One);

                // Direction is preserved: no component flips sign, and the result is
                // parallel to the input to within the truncation error.
                Assert.True((long)a * x.Raw >= 0);
                Assert.True((long)b * y.Raw >= 0);
                BigInteger cross = (BigInteger)a * y.Raw - (BigInteger)b * x.Raw;
                BigInteger bound = BigInteger.Abs(a) + BigInteger.Abs(b);
                Assert.True(BigInteger.Abs(cross) <= bound, "direction drifted for (" + a + ", " + b + ")");
            }
        }

        // ---- helpers ------------------------------------------------------------------

        [Fact]
        public void MinMaxClampAbsSign()
        {
            Assert.Equal(F(2), Fix.Min(F(2), F(3)));
            Assert.Equal(F(3), Fix.Max(F(2), F(3)));
            Assert.Equal(F(-3), Fix.Min(F(-3), F(2)));
            Assert.Equal(F(5), Fix.Clamp(F(9), F(0), F(5)));
            Assert.Equal(F(0), Fix.Clamp(F(-9), F(0), F(5)));
            Assert.Equal(F(3), Fix.Clamp(F(3), F(0), F(5)));
            Assert.Equal(F(4), Fix.Abs(F(-4)));
            Assert.Equal(F(4), Fix.Abs(F(4)));
            Assert.Equal(1, Fix.Sign(Fix.Epsilon));
            Assert.Equal(-1, Fix.Sign(-Fix.Epsilon));
            Assert.Equal(0, Fix.Sign(Fix.Zero));
        }

        [Fact]
        public void Comparison_And_Equality()
        {
            Assert.True(F(2) < F(3));
            Assert.True(F(3) > F(2));
            Assert.True(F(2) <= F(2));
            Assert.True(F(2) >= F(2));
            Assert.True(F(2) == Fix.FromRatio(4, 2));
            Assert.True(F(2) != F(3));
            Assert.True(Fix.MinValue < Fix.MaxValue);
            Assert.Equal(0, F(2).CompareTo(F(2)));
            Assert.True(F(2).CompareTo(F(3)) < 0);
            Assert.True(F(2).Equals((object)F(2)));
            Assert.False(F(2).Equals((object)2));
            Assert.Equal(F(2).GetHashCode(), Fix.FromRatio(4, 2).GetHashCode());
        }

        [Fact]
        public void ToString_IsDecimalAndCultureIndependent()
        {
            System.Globalization.CultureInfo previous = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                // A culture that writes decimals with a comma must not change the output.
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("0.00000", Fix.Zero.ToString());
                Assert.Equal("1.50000", (Fix.One + Fix.Half).ToString());
                Assert.Equal("-1.50000", (-(Fix.One + Fix.Half)).ToString());
                Assert.Equal("0.39999", Fix.FromRatio(4, 10).ToString());
                Assert.Equal("-0.00001", (-Fix.Epsilon).ToString());
                Assert.Equal("32767.99998", Fix.MaxValue.ToString());
                Assert.Equal("-32768.00000", Fix.MinValue.ToString());
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = previous;
            }
        }

        // ---- golden checksum ----------------------------------------------------------

        /// <summary>
        /// Pins the exact output of every operation. Lockstep and replays depend on these
        /// bits never changing, so if this fails after an edit to Fix, the edit changed
        /// sim behaviour: old replays and mixed-version matches will desync.
        /// </summary>
        [Fact]
        public void GoldenChecksum_PinsExactArithmetic()
        {
            Assert.Equal(GoldenChecksumExpected, ComputeGoldenChecksum());
        }

        private const uint GoldenChecksumExpected = 1712169873u;

        internal static uint ComputeGoldenChecksum()
        {
            Lcg rng = new Lcg(20261202u);
            uint hash = 2166136261u;
            for (int i = 0; i < 50000; i++)
            {
                Fix a = Fix.FromRaw(rng.NextInteresting());
                Fix b = Fix.FromRaw(rng.NextInteresting());

                hash = Fnv(hash, (a + b).Raw);
                hash = Fnv(hash, (a - b).Raw);
                hash = Fnv(hash, (a * b).Raw);
                hash = Fnv(hash, (a / b).Raw);
                hash = Fnv(hash, (-a).Raw);
                hash = Fnv(hash, Fix.Sqrt(a).Raw);
                hash = Fnv(hash, Fix.Length(a, b).Raw);
                Fix.Normalize(a, b, out Fix nx, out Fix ny);
                hash = Fnv(hash, nx.Raw);
                hash = Fnv(hash, ny.Raw);
                hash = Fnv(hash, a.RoundToInt());
                hash = Fnv(hash, b.FloorToInt());
            }

            return hash;
        }

        private static uint Fnv(uint hash, int value)
        {
            unchecked
            {
                uint v = (uint)value;
                hash = (hash ^ (v & 0xFF)) * 16777619u;
                hash = (hash ^ ((v >> 8) & 0xFF)) * 16777619u;
                hash = (hash ^ ((v >> 16) & 0xFF)) * 16777619u;
                hash = (hash ^ (v >> 24)) * 16777619u;
                return hash;
            }
        }

        private static int Clamp(BigInteger value)
        {
            if (value > int.MaxValue) return int.MaxValue;
            if (value < int.MinValue) return int.MinValue;
            return (int)value;
        }

        /// <summary>
        /// Test-only generator. Mixes full-range values with small ones and exact edge
        /// values, because uniform 32-bit noise almost never lands near zero or a limit.
        /// </summary>
        private struct Lcg
        {
            private uint _state;

            public Lcg(uint seed)
            {
                _state = seed;
            }

            public uint Next()
            {
                unchecked
                {
                    _state = _state * 1664525u + 1013904223u;
                    uint x = _state;
                    x ^= x >> 16;
                    x *= 0x7FEB352Du;
                    x ^= x >> 15;
                    return x;
                }
            }

            public int NextInteresting()
            {
                uint kind = Next() % 16;
                int value = unchecked((int)Next());
                switch (kind)
                {
                    case 0: return 0;
                    case 1: return int.MaxValue;
                    case 2: return int.MinValue;
                    case 3: return value >> 30;                 // -2 .. 1 raw
                    case 4: return value >> 24;                 // tiny
                    case 5:
                    case 6: return value >> 16;                 // below 1.0
                    case 7:
                    case 8:
                    case 9: return value >> 6;                  // map-sized, up to +-512
                    case 10: return int.MaxValue - (value & 0xFF);
                    case 11: return int.MinValue + (value & 0xFF);
                    default: return value;                      // anything
                }
            }
        }
    }
}
