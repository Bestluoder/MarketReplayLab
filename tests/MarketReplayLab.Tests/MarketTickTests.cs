using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class MarketTickTests
    {
        private static readonly DateTimeOffset UtcTimestamp =
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

        [TestMethod]
        public void GivenValidInputs_WhenConstructed_ThenAllValuesAreStored()
        {
            var tick = new MarketTick("AAPL", UtcTimestamp, 123.45m, 900L);

            Assert.AreEqual("AAPL", tick.Symbol);
            Assert.AreEqual(UtcTimestamp, tick.TimestampUtc);
            Assert.AreEqual(123.45m, tick.Price);
            Assert.AreEqual(900L, tick.Volume);
        }

        [TestMethod]
        public void GivenPaddedLowercaseSymbol_WhenConstructed_ThenSymbolIsTrimmedAndUppercaseInvariant()
        {
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                var tick = CreateTick("  aapli  ");

                Assert.AreEqual("AAPLI", tick.Symbol);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void GivenSupportedSymbolShapes_WhenConstructed_ThenNoExtraFormatRestrictionIsApplied()
        {
            string[] symbols = { "2330", "AAPL", "BRK.B", "BTC-USD" };

            foreach (string symbol in symbols)
            {
                Assert.AreEqual(symbol, CreateTick(symbol).Symbol);
            }
        }

        [TestMethod]
        public void GivenNullSymbol_WhenConstructed_ThenArgumentNullExceptionNamesSymbol()
        {
            ArgumentNullException exception = CaptureException<ArgumentNullException>(
                () => CreateTick(null));

            Assert.AreEqual("symbol", exception.ParamName);
        }

        [TestMethod]
        public void GivenEmptyOrWhitespaceSymbol_WhenConstructed_ThenArgumentExceptionNamesSymbol()
        {
            string[] invalidSymbols = { string.Empty, " ", "\t\r\n" };

            foreach (string symbol in invalidSymbols)
            {
                ArgumentException exception = CaptureException<ArgumentException>(
                    () => CreateTick(symbol));

                Assert.AreEqual("symbol", exception.ParamName);
            }
        }

        [TestMethod]
        public void GivenUtcTimestamp_WhenConstructed_ThenZeroOffsetIsRetained()
        {
            MarketTick tick = CreateTick(timestamp: UtcTimestamp);

            Assert.AreEqual(UtcTimestamp, tick.TimestampUtc);
            Assert.AreEqual(TimeSpan.Zero, tick.TimestampUtc.Offset);
        }

        [TestMethod]
        public void GivenNonZeroOffsetTimestamp_WhenConstructed_ThenItIsConvertedToUtc()
        {
            var source = new DateTimeOffset(2026, 1, 2, 11, 4, 5, TimeSpan.FromHours(8));

            MarketTick tick = CreateTick(timestamp: source);

            Assert.AreEqual(UtcTimestamp, tick.TimestampUtc);
            Assert.AreEqual(TimeSpan.Zero, tick.TimestampUtc.Offset);
        }

        [TestMethod]
        public void GivenSameInstantWithDifferentOffsets_WhenConstructed_ThenUtcTimestampsMatch()
        {
            var plusEight = new DateTimeOffset(2026, 1, 2, 11, 4, 5, TimeSpan.FromHours(8));
            var minusFive = new DateTimeOffset(2026, 1, 1, 22, 4, 5, TimeSpan.FromHours(-5));

            Assert.AreEqual(
                CreateTick(timestamp: plusEight).TimestampUtc,
                CreateTick(timestamp: minusFive).TimestampUtc);
        }

        [TestMethod]
        public void GivenZeroOrNegativePrice_WhenConstructed_ThenArgumentOutOfRangeExceptionNamesPrice()
        {
            decimal[] invalidPrices = { 0m, -0.01m, decimal.MinValue };

            foreach (decimal price in invalidPrices)
            {
                ArgumentOutOfRangeException exception =
                    CaptureException<ArgumentOutOfRangeException>(() => CreateTick(price: price));

                Assert.AreEqual("price", exception.ParamName);
            }
        }

        [TestMethod]
        public void GivenPositivePriceAndVolume_WhenConstructed_ThenExactDecimalAndLongValuesAreStored()
        {
            var tick = new MarketTick("AAPL", UtcTimestamp, decimal.MaxValue, long.MaxValue);

            Assert.AreEqual(decimal.MaxValue, tick.Price);
            Assert.AreEqual(long.MaxValue, tick.Volume);
        }

        [TestMethod]
        public void GivenZeroVolume_WhenConstructed_ThenItIsAccepted()
        {
            Assert.AreEqual(0L, CreateTick(volume: 0L).Volume);
        }

        [TestMethod]
        public void GivenNegativeVolume_WhenConstructed_ThenArgumentOutOfRangeExceptionNamesVolume()
        {
            ArgumentOutOfRangeException exception =
                CaptureException<ArgumentOutOfRangeException>(() => CreateTick(volume: -1L));

            Assert.AreEqual("volume", exception.ParamName);
        }

        [TestMethod]
        public void GivenMarketTickType_WhenInspected_ThenContractIsSealedImmutableAndUsesRequiredTypes()
        {
            Type type = typeof(MarketTick);
            string[] propertyNames = { "Symbol", "TimestampUtc", "Price", "Volume" };

            Assert.IsTrue(type.IsSealed);
            Assert.AreEqual(0, type.GetFields(BindingFlags.Instance | BindingFlags.Public).Length);

            foreach (string propertyName in propertyNames)
            {
                PropertyInfo property = type.GetProperty(propertyName);
                Assert.IsNotNull(property, propertyName);
                Assert.IsTrue(property.CanRead, propertyName);
                Assert.IsFalse(property.CanWrite, propertyName);
                Assert.IsNull(property.GetSetMethod(), propertyName);
            }

            Assert.AreEqual(typeof(string), type.GetProperty("Symbol").PropertyType);
            Assert.AreEqual(typeof(DateTimeOffset), type.GetProperty("TimestampUtc").PropertyType);
            Assert.AreEqual(typeof(decimal), type.GetProperty("Price").PropertyType);
            Assert.AreEqual(typeof(long), type.GetProperty("Volume").PropertyType);
            Assert.IsTrue(typeof(IEquatable<MarketTick>).IsAssignableFrom(type));
        }

        [TestMethod]
        public void GivenEqualNormalizedValues_WhenCompared_ThenAllEqualityMembersAgreeAndHashesMatch()
        {
            var plusEight = new DateTimeOffset(2026, 1, 2, 11, 4, 5, TimeSpan.FromHours(8));
            var left = new MarketTick("  aapl ", plusEight, 10.25m, 42L);
            var right = new MarketTick("AAPL", UtcTimestamp, 10.25m, 42L);

            Assert.IsTrue(left.Equals(right));
            Assert.IsTrue(left.Equals((object)right));
            Assert.IsTrue(left == right);
            Assert.IsFalse(left != right);
            Assert.AreEqual(left.GetHashCode(), right.GetHashCode());
        }

        [TestMethod]
        public void GivenAnyDifferentField_WhenCompared_ThenTicksAreNotEqual()
        {
            MarketTick baseline = CreateTick();
            MarketTick[] differentTicks =
            {
                CreateTick(symbol: "MSFT"),
                CreateTick(timestamp: UtcTimestamp.AddTicks(1)),
                CreateTick(price: 10.01m),
                CreateTick(volume: 101L)
            };

            foreach (MarketTick different in differentTicks)
            {
                Assert.IsFalse(baseline.Equals(different));
                Assert.IsFalse(baseline == different);
                Assert.IsTrue(baseline != different);
            }
        }

        [TestMethod]
        public void GivenNullOperands_WhenCompared_ThenEqualityOperatorsAndEqualsAreNullSafe()
        {
            MarketTick tick = CreateTick();
            MarketTick leftNull = null;
            MarketTick rightNull = null;

            Assert.IsFalse(tick.Equals((MarketTick)null));
            Assert.IsFalse(tick.Equals((object)null));
            Assert.IsFalse(tick == null);
            Assert.IsTrue(tick != null);
            Assert.IsTrue(leftNull == rightNull);
            Assert.IsFalse(leftNull != rightNull);
        }

        private static MarketTick CreateTick(
            string symbol = "AAPL",
            DateTimeOffset? timestamp = null,
            decimal price = 10m,
            long volume = 100L)
        {
            return new MarketTick(symbol, timestamp ?? UtcTimestamp, price, volume);
        }

        private static TException CaptureException<TException>(Action action)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Assert.AreEqual(typeof(TException), exception.GetType());
                return (TException)exception;
            }

            Assert.Fail("Expected exception of type {0}.", typeof(TException).FullName);
            return null;
        }
    }
}
