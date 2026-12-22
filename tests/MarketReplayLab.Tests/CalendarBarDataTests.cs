using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CalendarBarDataTests
    {
        private static DateTimeOffset T(int y, int m, int d) => new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset Loaded = T(2026, 1, 1);

        [TestMethod]
        public void IntervalValueSeparatesFixedWeekAndMonthWithoutFakeDuration()
        {
            var fixedDay = BarInterval.Fixed(TimeSpan.FromDays(1));
            Assert.AreEqual(BarIntervalKind.Fixed, fixedDay.Kind);
            Assert.AreEqual(TimeSpan.FromDays(1), fixedDay.FixedDuration.Value);
            Assert.IsTrue(fixedDay.Equals(BarInterval.Fixed(TimeSpan.FromHours(24))));
            Assert.AreEqual(fixedDay.GetHashCode(), BarInterval.Fixed(TimeSpan.FromDays(1)).GetHashCode());
            Assert.IsFalse(BarInterval.UtcWeek.Equals(BarInterval.Fixed(TimeSpan.FromDays(7))));
            Assert.IsFalse(BarInterval.UtcWeek.Equals(BarInterval.UtcMonth));
            Assert.IsFalse(fixedDay.Equals(null));
            Assert.IsNull(BarInterval.UtcWeek.FixedDuration); Assert.IsNull(BarInterval.UtcMonth.FixedDuration);
            Assert.AreEqual(BarIntervalKind.UtcWeek, BarInterval.UtcWeek.Kind);
            Assert.AreEqual(BarIntervalKind.UtcMonth, BarInterval.UtcMonth.Kind);
            Reject<ArgumentOutOfRangeException>(() => BarInterval.Fixed(TimeSpan.Zero));
            Reject<ArgumentOutOfRangeException>(() => BarInterval.Fixed(TimeSpan.FromTicks(-1)));
            Assert.AreEqual(9, FixedBarIntervalCatalog.All.Count); // No implicit WPF/provider expansion.
        }

        [TestMethod]
        public void UtcMondayBoundaryAndSundayCrossYearAreHalfOpen()
        {
            var week = BarInterval.UtcWeek;
            Assert.AreEqual(T(2023, 12, 25), week.GetBucketStart(T(2023, 12, 31).AddHours(23)));
            Assert.AreEqual(T(2024, 1, 1), week.GetBucketEnd(T(2023, 12, 31)));
            Assert.AreEqual(T(2024, 1, 1), week.GetBucketStart(T(2024, 1, 1)));
            Assert.AreEqual(T(2024, 1, 8), week.GetBucketEnd(T(2024, 1, 1)));
            Assert.IsTrue(week.IsAligned(T(2024, 1, 1).ToOffset(TimeSpan.FromHours(8))));
            Assert.IsFalse(week.IsAligned(T(2024, 1, 2)));
            Assert.AreEqual(TimeSpan.Zero, week.GetBucketStart(T(2024, 1, 1).ToOffset(TimeSpan.FromHours(-5))).Offset);
        }

        [TestMethod]
        public void MonthBoundariesRespectLeapCenturyAndYearTransitions()
        {
            var month = BarInterval.UtcMonth;
            Assert.AreEqual(T(2024, 2, 1), month.GetBucketStart(T(2024, 2, 29).AddHours(23)));
            Assert.AreEqual(T(2024, 3, 1), month.GetBucketEnd(T(2024, 2, 29)));
            Assert.AreEqual(TimeSpan.FromDays(29), month.GetBucketEnd(T(2024, 2, 1)) - T(2024, 2, 1));
            Assert.AreEqual(TimeSpan.FromDays(28), month.GetBucketEnd(T(2100, 2, 1)) - T(2100, 2, 1));
            Assert.AreEqual(TimeSpan.FromDays(29), month.GetBucketEnd(T(2000, 2, 1)) - T(2000, 2, 1));
            Assert.AreEqual(T(2025, 1, 1), month.GetBucketEnd(T(2024, 12, 31)));
            Assert.IsTrue(month.IsAligned(T(2024, 3, 1)));
            Assert.IsFalse(month.IsAligned(T(2024, 2, 29)));
        }

        [TestMethod]
        public void ExactCountsExcludeClippedBucketsAndHandleRepresentableDateLimits()
        {
            Assert.AreEqual(12L, BarInterval.UtcMonth.CountCompleteBuckets(T(2024, 1, 1), T(2025, 1, 1)));
            Assert.AreEqual(10L, BarInterval.UtcMonth.CountCompleteBuckets(T(2024, 1, 2), T(2024, 12, 31)));
            Assert.AreEqual(52L, BarInterval.UtcWeek.CountCompleteBuckets(T(2024, 1, 1), T(2025, 1, 1)));
            Assert.AreEqual(0L, BarInterval.UtcMonth.CountCompleteBuckets(T(2024, 2, 2), T(2024, 2, 29)));
            Assert.AreEqual(119987L, BarInterval.UtcMonth.CountCompleteBuckets(DateTimeOffset.MinValue, DateTimeOffset.MaxValue));
            Assert.AreEqual(2L, BarInterval.Fixed(TimeSpan.FromMinutes(3)).CountCompleteBuckets(T(2024, 1, 1).AddMinutes(1), T(2024, 1, 1).AddMinutes(10)));
            foreach (var interval in new[] { BarInterval.UtcMonth, BarInterval.UtcWeek, BarInterval.Fixed(TimeSpan.MaxValue) })
            {
                DateTimeOffset end;
                Assert.IsFalse(interval.TryGetBucketEnd(DateTimeOffset.MaxValue, out end));
                Reject<ArgumentOutOfRangeException>(() => interval.GetBucketEnd(DateTimeOffset.MaxValue));
                Assert.AreEqual(0L, interval.CountCompleteBuckets(DateTimeOffset.MaxValue.AddTicks(-1), DateTimeOffset.MaxValue));
            }
            Assert.AreEqual(DateTimeOffset.MinValue, BarInterval.UtcWeek.GetBucketStart(DateTimeOffset.MinValue));
            Assert.AreEqual(T(1, 1, 8), BarInterval.UtcWeek.GetBucketEnd(DateTimeOffset.MinValue));
            Reject<ArgumentException>(() => BarInterval.UtcMonth.CountCompleteBuckets(Loaded, Loaded));
            Reject<ArgumentException>(() => BarInterval.UtcWeek.CountCompleteBuckets(Loaded, Loaded.AddTicks(-1)));
        }

        [TestMethod]
        public void CompleteWeekAndLeapMonthHaveFixedOhlcvAndExactDecimalVolume()
        {
            var week = Sample(T(2024, 1, 1), 7);
            var weekly = Resample(week, T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek);
            Assert.AreEqual(1, weekly.Bars.Count);
            AssertBar(weekly.Bars[0], T(2024, 1, 1), T(2024, 1, 8), 100m, 108m, 99m, 107m, 0.875m);
            var monthly = Resample(Sample(T(2024, 2, 1), 29), T(2024, 2, 1), T(2024, 3, 1), BarInterval.UtcMonth);
            Assert.AreEqual(1, monthly.Bars.Count);
            AssertBar(monthly.Bars[0], T(2024, 2, 1), T(2024, 3, 1), 100m, 130m, 99m, 129m, 3.625m);
            Assert.AreEqual("fixture", monthly.SourceId); Assert.AreEqual("BTCUSDT", monthly.Symbol);
            Assert.AreEqual(TimeSpan.FromDays(1), monthly.BaseInterval);
            Assert.AreEqual(BarInterval.UtcMonth, monthly.TargetInterval);
            Assert.AreEqual(T(2024, 2, 1), monthly.RequestedStartTimeUtc);
            Assert.AreEqual(T(2024, 3, 1), monthly.RequestedEndTimeUtc); Assert.AreEqual(Loaded, monthly.LoadedAtUtc);
            Assert.IsFalse(monthly.SkippedLeadingPartialBucket); Assert.IsFalse(monthly.SkippedTrailingPartialBucket);
        }

        [TestMethod]
        public void ConsecutiveMonthsAcrossYearResetOhlcvAndPreserveZeroVolume()
        {
            var bars = Sample(T(2023, 12, 1), 62);
            for (int i = 31; i < 62; i++) bars[i] = Flat(T(2023, 12, 1).AddDays(i), 0m);
            var data = Resample(bars, T(2023, 12, 1), T(2024, 2, 1), BarInterval.UtcMonth);
            Assert.AreEqual(2, data.Bars.Count);
            AssertBar(data.Bars[0], T(2023, 12, 1), T(2024, 1, 1), 100m, 132m, 99m, 131m, 3.875m);
            AssertBar(data.Bars[1], T(2024, 1, 1), T(2024, 2, 1), 100m, 100m, 100m, 100m, 0m);
            var again = Resample(bars, T(2023, 12, 1), T(2024, 2, 1), BarInterval.UtcMonth);
            AssertBar(again.Bars[0], T(2023, 12, 1), T(2024, 1, 1), 100m, 132m, 99m, 131m, 3.875m);
        }

        [TestMethod]
        public void FinerFixedBarsAggregateByUtcNotInputOffsetAndExcludeOutsideRows()
        {
            var bars = new List<Bar>();
            for (int i = -1; i < 29; i++)
            {
                var start = T(2024, 1, 1).AddHours(i * 6);
                decimal price = i < 0 || i == 28 ? 999m : 100m + i;
                bars.Add(new Bar("BTCUSDT", start.ToOffset(TimeSpan.FromHours(8)), start.AddHours(6).ToOffset(TimeSpan.FromHours(-5)),
                    price, price, price, price, 0.125m));
            }
            var data = new CalendarBarResampler().Resample("fixture", Request(T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek),
                TimeSpan.FromHours(6), bars, Loaded);
            Assert.AreEqual(1, data.Bars.Count);
            AssertBar(data.Bars[0], T(2024, 1, 1), T(2024, 1, 8), 100m, 127m, 100m, 127m, 3.5m);
            Assert.AreEqual(TimeSpan.Zero, data.Bars[0].StartTimeUtc.Offset);
            Assert.AreEqual(TimeSpan.Zero, data.Bars[0].EndTimeUtc.Offset);
        }

        [TestMethod]
        public void LastRepresentableFullMonthAndFirstWeekNeedNoOutOfRangeDateArithmetic()
        {
            var last = Resample(Sample(T(9999, 11, 1), 30), T(9999, 11, 1), DateTimeOffset.MaxValue, BarInterval.UtcMonth);
            Assert.AreEqual(1, last.Bars.Count); Assert.IsTrue(last.SkippedTrailingPartialBucket);
            AssertBar(last.Bars[0], T(9999, 11, 1), T(9999, 12, 1), 100m, 131m, 99m, 130m, 3.75m);
            var first = Resample(Sample(T(1, 1, 1), 7), DateTimeOffset.MinValue, T(1, 1, 8), BarInterval.UtcWeek);
            AssertBar(first.Bars[0], T(1, 1, 1), T(1, 1, 8), 100m, 108m, 99m, 107m, 0.875m);
            var subTick = Resample(new Bar[0], T(2024, 2, 1).AddTicks(1), T(2024, 3, 1).AddTicks(-1), BarInterval.UtcMonth);
            Assert.AreEqual(0, subTick.Bars.Count);
            Assert.IsTrue(subTick.SkippedLeadingPartialBucket); Assert.IsTrue(subTick.SkippedTrailingPartialBucket);
        }

        [TestMethod]
        public void PartialEdgesAreOmittedWithoutInventingBarsIncludingMaxDate()
        {
            var data = Resample(Sample(T(2024, 2, 1), 29), T(2024, 1, 2), T(2024, 3, 15), BarInterval.UtcMonth);
            Assert.AreEqual(1, data.Bars.Count);
            Assert.IsTrue(data.SkippedLeadingPartialBucket); Assert.IsTrue(data.SkippedTrailingPartialBucket);
            var weekly = Resample(Sample(T(2024, 1, 8), 7), T(2024, 1, 2), T(2024, 1, 17), BarInterval.UtcWeek);
            Assert.AreEqual(1, weekly.Bars.Count);
            Assert.AreEqual(T(2024, 1, 8), weekly.Bars[0].StartTimeUtc);
            Assert.IsTrue(weekly.SkippedLeadingPartialBucket); Assert.IsTrue(weekly.SkippedTrailingPartialBucket);
            var empty = Resample(new Bar[0], T(2024, 2, 2), T(2024, 2, 29), BarInterval.UtcMonth);
            Assert.AreEqual(0, empty.Bars.Count);
            Assert.IsTrue(empty.SkippedLeadingPartialBucket); Assert.IsTrue(empty.SkippedTrailingPartialBucket);
            var max = Resample(new Bar[0], T(9999, 12, 1), DateTimeOffset.MaxValue, BarInterval.UtcMonth);
            Assert.AreEqual(0, max.Bars.Count); Assert.IsFalse(max.SkippedLeadingPartialBucket); Assert.IsTrue(max.SkippedTrailingPartialBucket);
        }

        [TestMethod]
        public void MissingBarsOrEntireBucketRejectAtomicallyAfterAnEarlierCompleteBucket()
        {
            var input = Sample(T(2024, 1, 1), 14);
            foreach (int remove in new[] { 0, 7, 10, 13 })
            {
                CalendarHistoricalBarDataSet result = null;
                var incomplete = input.Where((b, i) => i != remove).ToArray();
                Reject<ArgumentException>(() => result = Resample(incomplete, T(2024, 1, 1), T(2024, 1, 15), BarInterval.UtcWeek));
                Assert.IsNull(result);
            }
            Reject<ArgumentException>(() => Resample(input.Take(7).ToArray(), T(2024, 1, 1), T(2024, 1, 15), BarInterval.UtcWeek));
            Reject<ArgumentException>(() => Resample(new Bar[0], T(2024, 2, 1), T(2024, 3, 1), BarInterval.UtcMonth));
            Assert.AreEqual(2, Resample(input, T(2024, 1, 1), T(2024, 1, 15), BarInterval.UtcWeek).Bars.Count);
        }

        [TestMethod]
        public void AllInputIsValidatedBeforeFilteringNotJustRequestedBuckets()
        {
            var b = Sample(T(2024, 1, 1), 2);
            foreach (var invalid in new[] { new[] { b[0], b[0] }, new[] { b[1], b[0] }, new Bar[] { null },
                new[] { new Bar("ETHUSDT", T(2024, 1, 1), T(2024, 1, 2), 1m, 1m, 1m, 1m, 0m) },
                new[] { new Bar("BTCUSDT", T(2024, 1, 1), T(2024, 1, 3), 1m, 1m, 1m, 1m, 0m) },
                new[] { new Bar("BTCUSDT", T(2024, 1, 1).AddHours(1), T(2024, 1, 2).AddHours(1), 1m, 1m, 1m, 1m, 0m) } })
                Reject<ArgumentException>(() => Resample(invalid, T(2024, 3, 2), T(2024, 3, 3), BarInterval.UtcMonth));
            // Fixed bases that straddle a calendar edge cannot be split or approximated.
            var request = Request(T(2024, 2, 1), T(2024, 3, 1), BarInterval.UtcMonth);
            Reject<ArgumentException>(() => new CalendarBarResampler().Resample("fixture", request, TimeSpan.FromDays(7), new Bar[0], Loaded));
        }

        [TestMethod]
        public void OverflowAndPrecisionLossNeverPublishPartialOutputOrMutateInput()
        {
            foreach (decimal extra in new[] { 1m, 0.1m })
            {
                var input = Sample(T(2024, 1, 1), 14);
                input[7] = Flat(T(2024, 1, 8), decimal.MaxValue);
                input[8] = Flat(T(2024, 1, 9), extra);
                CalendarHistoricalBarDataSet result = null;
                Reject<OverflowException>(() => result = Resample(input, T(2024, 1, 1), T(2024, 1, 15), BarInterval.UtcWeek));
                Assert.IsNull(result); Assert.AreEqual(14, input.Count); Assert.AreEqual(decimal.MaxValue, input[7].Volume);
            }
            Assert.AreEqual(0.875m, Resample(Sample(T(2024, 1, 1), 7), T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek).Bars[0].Volume);
        }

        [TestMethod]
        public void RequestAndResultAreImmutableUtcOwnedAndRejectInvalidArguments()
        {
            var input = Sample(T(2024, 1, 1), 7);
            var data = Resample(input, T(2024, 1, 1).ToOffset(TimeSpan.FromHours(8)), T(2024, 1, 8).ToOffset(TimeSpan.FromHours(-5)), BarInterval.UtcWeek);
            input.Clear(); Assert.AreEqual(1, data.Bars.Count); Assert.AreEqual(TimeSpan.Zero, data.RequestedStartTimeUtc.Offset);
            Assert.AreEqual(TimeSpan.Zero, data.RequestedEndTimeUtc.Offset); Assert.AreEqual(TimeSpan.Zero, data.LoadedAtUtc.Offset);
            Reject<NotSupportedException>(() => ((IList<Bar>)data.Bars).Clear());
            foreach (var type in new[] { typeof(BarInterval), typeof(CalendarHistoricalBarRequest), typeof(CalendarHistoricalBarDataSet) })
                foreach (var property in type.GetProperties()) Assert.IsNull(property.GetSetMethod(true));
            Reject<ArgumentException>(() => new CalendarHistoricalBarRequest(" ", T(2024, 1, 1), T(2024, 2, 1), BarInterval.UtcMonth));
            Reject<ArgumentException>(() => Request(Loaded, Loaded, BarInterval.UtcMonth));
            Reject<ArgumentException>(() => Request(Loaded, Loaded.AddDays(1), BarInterval.Fixed(TimeSpan.FromDays(1))));
            Reject<ArgumentNullException>(() => Request(Loaded, Loaded.AddDays(1), null));
            var resampler = new CalendarBarResampler();
            var request = Request(T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek);
            Reject<ArgumentNullException>(() => resampler.Resample("fixture", null, TimeSpan.FromDays(1), new Bar[0], Loaded));
            Reject<ArgumentNullException>(() => resampler.Resample("fixture", request, TimeSpan.FromDays(1), null, Loaded));
            Reject<ArgumentException>(() => resampler.Resample(" ", request, TimeSpan.FromDays(1), new Bar[0], Loaded));
            Reject<ArgumentOutOfRangeException>(() => resampler.Resample("fixture", request, TimeSpan.Zero, new Bar[0], Loaded));
        }

        private static CalendarHistoricalBarRequest Request(DateTimeOffset start, DateTimeOffset end, BarInterval interval)
            => new CalendarHistoricalBarRequest(" btcusdt ", start, end, interval);
        private static CalendarHistoricalBarDataSet Resample(IReadOnlyList<Bar> bars, DateTimeOffset start, DateTimeOffset end, BarInterval interval)
            => new CalendarBarResampler().Resample("fixture", Request(start, end, interval), TimeSpan.FromDays(1), bars, Loaded.ToOffset(TimeSpan.FromHours(8)));
        private static List<Bar> Sample(DateTimeOffset start, int count)
        {
            var bars = new List<Bar>();
            for (int i = 0; i < count; i++) bars.Add(new Bar("BTCUSDT", start.AddDays(i), start.AddDays(i + 1), 100m + i, 102m + i, 99m + i, 101m + i, 0.125m));
            return bars;
        }
        private static Bar Flat(DateTimeOffset start, decimal volume) => new Bar("BTCUSDT", start, start.AddDays(1), 100m, 100m, 100m, 100m, volume);
        private static void AssertBar(Bar bar, DateTimeOffset start, DateTimeOffset end, decimal open, decimal high, decimal low, decimal close, decimal volume)
        {
            Assert.AreEqual(start, bar.StartTimeUtc); Assert.AreEqual(end, bar.EndTimeUtc);
            Assert.AreEqual(open, bar.Open); Assert.AreEqual(high, bar.High); Assert.AreEqual(low, bar.Low);
            Assert.AreEqual(close, bar.Close); Assert.AreEqual(volume, bar.Volume);
        }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); } catch (T) { return; } Assert.Fail("Expected " + typeof(T).Name); }
    }
}
