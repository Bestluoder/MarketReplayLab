using System;
using System.Reflection;
using MarketReplayLab.Core.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class BarAggregationTests
    {
        private static readonly DateTimeOffset Origin =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void DecimalVolume_PreservesFractionsAndRejectsNegativeValues()
        {
            Assert.AreEqual(typeof(decimal), typeof(Bar).GetProperty("Volume").PropertyType);
            Assert.AreEqual(0.125m, MakeBar(volume: 0.125m).Volume);
            Assert.AreEqual(0m, MakeBar(volume: 0m).Volume);
            Reject<ArgumentOutOfRangeException>(() => MakeBar(volume: -0.125m));
        }

        [TestMethod]
        public void IntegerTickVolumes_AreWidenedBeforeAddingBeyondLongRange()
        {
            var aggregator = Create();
            aggregator.Add(Tick(1, 100m, long.MaxValue));
            aggregator.Add(Tick(2, 101m, long.MaxValue));
            Assert.AreEqual(18446744073709551614m, aggregator.Flush().Volume);
            Assert.AreEqual(typeof(long), typeof(MarketTick).GetProperty("Volume").PropertyType);
        }

        [TestMethod]
        public void GivenValidBar_WhenConstructed_ThenNormalizedValuesAreImmutable()
        {
            var bar = new Bar(" aapl ", Origin.ToOffset(TimeSpan.FromHours(8)),
                Origin.AddMinutes(1).ToOffset(TimeSpan.FromHours(-5)), 100m, 105m, 98m, 102m, 10m);
            AssertBar(bar, Origin, Origin.AddMinutes(1), 100m, 105m, 98m, 102m, 10m);
            Assert.AreEqual(TimeSpan.Zero, bar.StartTimeUtc.Offset);
            Assert.AreEqual(TimeSpan.Zero, bar.EndTimeUtc.Offset);
            Assert.IsTrue(typeof(Bar).IsSealed);
            Assert.AreEqual(0, typeof(Bar).GetFields(BindingFlags.Public | BindingFlags.Instance).Length);
            foreach (PropertyInfo property in typeof(Bar).GetProperties())
                Assert.IsFalse(property.CanWrite, property.Name);
        }

        [TestMethod]
        public void GivenInvalidBarIdentityOrTimes_WhenConstructed_ThenRejected()
        {
            Reject<ArgumentNullException>(() => MakeBar(symbol: null));
            Reject<ArgumentException>(() => MakeBar(symbol: " \t"));
            Reject<ArgumentException>(() => MakeBar(end: Origin));
            Reject<ArgumentException>(() => MakeBar(end: Origin.AddTicks(-1)));
        }

        [TestMethod]
        public void GivenInvalidOhlcv_WhenConstructed_ThenRejected()
        {
            Reject<ArgumentOutOfRangeException>(() => MakeBar(open: 0m));
            Reject<ArgumentOutOfRangeException>(() => MakeBar(high: -1m));
            Reject<ArgumentOutOfRangeException>(() => MakeBar(low: 0m));
            Reject<ArgumentOutOfRangeException>(() => MakeBar(close: -1m));
            Reject<ArgumentOutOfRangeException>(() => MakeBar(volume: -1m));
            Reject<ArgumentException>(() => MakeBar(open: 106m));
            Reject<ArgumentException>(() => MakeBar(close: 106m));
            Reject<ArgumentException>(() => MakeBar(open: 97m));
            Reject<ArgumentException>(() => MakeBar(close: 97m));
            Reject<ArgumentException>(() => MakeBar(high: 97m, low: 106m));
            Assert.AreEqual(0m, MakeBar(volume: 0m).Volume);
        }

        [TestMethod]
        public void GivenTicksBeforeBoundary_WhenAdded_ThenNoIncompleteBarIsPublished()
        {
            var aggregator = Create();
            Assert.IsNull(aggregator.Add(Tick(10, 100m, 1)));
            Assert.IsNull(aggregator.Add(new MarketTick("AAPL", Origin.AddMinutes(1).AddTicks(-1), 102m, 2)));
        }

        [TestMethod]
        public void GivenFixedTicks_WhenBoundaryArrives_ThenExactOhlcvAndNextOpenAreReturned()
        {
            var aggregator = Create();
            Assert.IsNull(aggregator.Add(Tick(5, 100m, 2)));
            Assert.IsNull(aggregator.Add(Tick(15, 105m, 3)));
            Assert.IsNull(aggregator.Add(Tick(25, 98m, 4)));
            Assert.IsNull(aggregator.Add(Tick(59, 102m, 1)));
            Bar first = aggregator.Add(Tick(60, 99m, 6));
            AssertBar(first, Origin, Origin.AddMinutes(1), 100m, 105m, 98m, 102m, 10m);
            AssertBar(aggregator.Flush(), Origin.AddMinutes(1), Origin.AddMinutes(2),
                99m, 99m, 99m, 99m, 6m);
            AssertBar(first, Origin, Origin.AddMinutes(1), 100m, 105m, 98m, 102m, 10m);
        }

        [TestMethod]
        public void GivenEqualTimestamps_WhenAdded_ThenInputOrderControlsOpenAndClose()
        {
            var aggregator = Create();
            aggregator.Add(Tick(10, 100m, 2));
            aggregator.Add(Tick(10, 105m, 3));
            aggregator.Add(Tick(10, 98m, 4));
            AssertBar(aggregator.Flush(), Origin, Origin.AddMinutes(1), 100m, 105m, 98m, 98m, 9m);
        }

        [TestMethod]
        public void GivenMissingIntervals_WhenLaterTickArrives_ThenOnlyObservedBarsExist()
        {
            var aggregator = Create();
            aggregator.Add(Tick(1, 100m, 0));
            AssertBar(aggregator.Add(Tick(300, 110m, 5)), Origin, Origin.AddMinutes(1),
                100m, 100m, 100m, 100m, 0m);
            AssertBar(aggregator.Flush(), Origin.AddMinutes(5), Origin.AddMinutes(6),
                110m, 110m, 110m, 110m, 5m);
            Assert.IsNull(aggregator.Flush());
        }

        [TestMethod]
        public void GivenEndOfStream_WhenFlushed_ThenLastBarIsPublishedOnlyOnceAndInputCloses()
        {
            var aggregator = Create();
            aggregator.Add(Tick(5, 100m, 4));
            AssertBar(aggregator.Flush(), Origin, Origin.AddMinutes(1), 100m, 100m, 100m, 100m, 4m);
            Assert.IsNull(aggregator.Flush());
            Reject<InvalidOperationException>(() => aggregator.Add(Tick(10, 101m, 1)));
            var empty = Create();
            Assert.IsNull(empty.Flush());
            Assert.IsNull(empty.Flush());
            Reject<InvalidOperationException>(() => empty.Add(Tick(0, 100m, 1)));
        }

        [TestMethod]
        public void GivenInvalidTick_WhenAdded_ThenStateAndOrderingRemainUnchanged()
        {
            var aggregator = Create();
            aggregator.Add(Tick(10, 100m, 2));
            Reject<ArgumentNullException>(() => aggregator.Add(null));
            Reject<ArgumentException>(() => aggregator.Add(Tick(9, 500m, 99)));
            Reject<ArgumentException>(() => aggregator.Add(new MarketTick("MSFT", Origin.AddHours(1), 500m, 99)));
            aggregator.Add(Tick(11, 101m, 3));
            AssertBar(aggregator.Add(Tick(60, 102m, 1)), Origin, Origin.AddMinutes(1),
                100m, 101m, 100m, 101m, 5m);
            Reject<ArgumentException>(() => aggregator.Add(Tick(59, 500m, 99)));
            AssertBar(aggregator.Flush(), Origin.AddMinutes(1), Origin.AddMinutes(2),
                102m, 102m, 102m, 102m, 1m);
        }

        [TestMethod]
        public void GivenInvalidSymbolOrPeriod_WhenConstructed_ThenRejected()
        {
            Reject<ArgumentNullException>(() => new FixedTimeBarAggregator(null, TimeSpan.FromMinutes(1)));
            Reject<ArgumentException>(() => new FixedTimeBarAggregator(" ", TimeSpan.FromMinutes(1)));
            Reject<ArgumentOutOfRangeException>(() => new FixedTimeBarAggregator("AAPL", TimeSpan.Zero));
            Reject<ArgumentOutOfRangeException>(() => new FixedTimeBarAggregator("AAPL", TimeSpan.FromTicks(-1)));
        }

        [TestMethod]
        public void GivenVolumeOverflow_WhenAdded_ThenEntireTickIsRejectedWithoutStateChange()
        {
            var aggregator = Create();
            aggregator.Add(Tick(1, 100m, 1L));
            // Reaching decimal.MaxValue from long ticks would require billions of calls.
            // Seed only the immutable volume boundary, then exercise the actual Add/Flush path.
            typeof(FixedTimeBarAggregator).GetField("current", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(aggregator, new Bar("AAPL", Origin, Origin.AddMinutes(1),
                    100m, 100m, 100m, 100m, decimal.MaxValue));
            Reject<OverflowException>(() => aggregator.Add(Tick(20, 500m, 1)));
            Assert.IsNull(aggregator.Add(Tick(10, 99m, 0)));
            AssertBar(aggregator.Add(Tick(60, 102m, 1)), Origin, Origin.AddMinutes(1),
                100m, 100m, 99m, 99m, decimal.MaxValue);
            AssertBar(aggregator.Flush(), Origin.AddMinutes(1), Origin.AddMinutes(2),
                102m, 102m, 102m, 102m, 1m);
        }

        [TestMethod]
        public void GivenOffsetAndHourBoundary_WhenAdded_ThenUtcMinuteAlignmentIsUsed()
        {
            var aggregator = new FixedTimeBarAggregator(" aapl ", TimeSpan.FromMinutes(1));
            aggregator.Add(new MarketTick("AAPL", new DateTimeOffset(2026, 9, 14, 9, 59, 59,
                TimeSpan.FromHours(8)), 100m, 1));
            AssertBar(aggregator.Add(new MarketTick("AAPL", new DateTimeOffset(2026, 9, 14,
                2, 0, 0, TimeSpan.Zero), 101m, 2)),
                new DateTimeOffset(2026, 9, 14, 1, 59, 0, TimeSpan.Zero),
                new DateTimeOffset(2026, 9, 14, 2, 0, 0, TimeSpan.Zero), 100m, 100m, 100m, 100m, 1m);
        }

        [TestMethod]
        public void GivenOtherPositivePeriods_WhenAdded_ThenFixedUtcGridIsUsed()
        {
            var aggregator = new FixedTimeBarAggregator("AAPL", TimeSpan.FromSeconds(30));
            aggregator.Add(Tick(29, 100m, 2));
            AssertBar(aggregator.Add(Tick(30, 101m, 3)), Origin, Origin.AddSeconds(30),
                100m, 100m, 100m, 100m, 2m);
            var smallest = new FixedTimeBarAggregator("AAPL", TimeSpan.FromTicks(1));
            smallest.Add(new MarketTick("AAPL", DateTimeOffset.MinValue, 100m, 1));
            AssertBar(smallest.Flush(), DateTimeOffset.MinValue, DateTimeOffset.MinValue.AddTicks(1),
                100m, 100m, 100m, 100m, 1m);
        }

        [TestMethod]
        public void GivenUnrepresentableEndTime_WhenAdded_ThenCurrentBarIsNotLost()
        {
            var aggregator = Create();
            aggregator.Add(Tick(1, 100m, 2));
            Reject<ArgumentOutOfRangeException>(() => aggregator.Add(
                new MarketTick("AAPL", DateTimeOffset.MaxValue, 500m, 99)));
            AssertBar(aggregator.Flush(), Origin, Origin.AddMinutes(1), 100m, 100m, 100m, 100m, 2m);
            var huge = new FixedTimeBarAggregator("AAPL", TimeSpan.MaxValue);
            Reject<ArgumentOutOfRangeException>(() => huge.Add(Tick(0, 100m, 1)));
            Assert.IsNull(huge.Flush());
        }

        private static Bar MakeBar(string symbol = "AAPL", DateTimeOffset? end = null,
            decimal open = 100m, decimal high = 105m, decimal low = 98m, decimal close = 102m, decimal volume = 10m)
        {
            return new Bar(symbol, Origin, end ?? Origin.AddMinutes(1), open, high, low, close, volume);
        }

        private static FixedTimeBarAggregator Create()
        {
            return new FixedTimeBarAggregator("AAPL", TimeSpan.FromMinutes(1));
        }

        private static MarketTick Tick(int seconds, decimal price, long volume)
        {
            return new MarketTick("AAPL", Origin.AddSeconds(seconds), price, volume);
        }

        private static void AssertBar(Bar bar, DateTimeOffset start, DateTimeOffset end,
            decimal open, decimal high, decimal low, decimal close, decimal volume)
        {
            Assert.IsNotNull(bar);
            Assert.AreEqual("AAPL", bar.Symbol);
            Assert.AreEqual(start, bar.StartTimeUtc);
            Assert.AreEqual(end, bar.EndTimeUtc);
            Assert.AreEqual(open, bar.Open);
            Assert.AreEqual(high, bar.High);
            Assert.AreEqual(low, bar.Low);
            Assert.AreEqual(close, bar.Close);
            Assert.AreEqual(volume, bar.Volume);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception exception)
            {
                Assert.AreEqual(typeof(T), exception.GetType());
                return;
            }
            Assert.Fail("Expected {0}.", typeof(T).Name);
        }
    }
}
