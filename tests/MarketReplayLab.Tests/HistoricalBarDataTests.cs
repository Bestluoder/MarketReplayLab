using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalBarDataTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset Loaded = T.AddDays(1);

        [TestMethod]
        public void PublishedReplayPrefixResamplesWithoutFutureBarsOrReplayMutation()
        {
            var source = new[] { B(0, 100m, 102m, 99m, 101m, 0.125m),
                B(1, 101m, 103m, 100m, 102m, 0.375m),
                B(2, 102m, 104m, 101m, 103m, 1.5m), B(3, 999m) };
            var replay = new HistoricalBarReplay(source);
            Bar published;
            Assert.IsTrue(replay.TryStep(out published));
            var firstPrefix = replay.PublishedBars;
            var incomplete = Resample(firstPrefix, Request(0, 1));
            Assert.AreEqual(0, incomplete.Bars.Count);
            Assert.IsTrue(incomplete.SkippedTrailingPartialBucket);
            Assert.IsTrue(replay.TryStep(out published));
            Assert.AreEqual(0, Resample(replay.PublishedBars, Request(0, 2)).Bars.Count);
            Assert.IsTrue(replay.TryStep(out published));
            var prefix = replay.PublishedBars;
            var chart = Resample(prefix, Request(0, 3));
            Assert.AreEqual(1, chart.Bars.Count);
            AssertBar(chart.Bars[0], T, T.AddMinutes(3), 100m, 104m, 99m, 103m, 2.0m);
            Assert.AreEqual(ReplayState.Paused, replay.State);
            Assert.AreEqual(T.AddMinutes(3), replay.VirtualTimeUtc);
            Assert.AreSame(prefix, replay.PublishedBars);
            Assert.AreEqual(3, prefix.Count);
            Assert.AreEqual(1, firstPrefix.Count);
            Assert.AreEqual(4, replay.Bars.Count);
            Assert.AreSame(source[3], replay.Bars[3]);
            Reject<NotSupportedException>(() => ((IList<Bar>)chart.Bars).Clear());
            // Reviewing another interval must not restart playback or consume its next Bar.
            Assert.AreEqual(3, Resample(prefix, Request(0, 3, 1)).Bars.Count);
            Assert.AreSame(prefix, replay.PublishedBars);
            Assert.IsTrue(replay.TryStep(out published));
            Assert.AreSame(source[3], published);
            Assert.AreEqual(ReplayState.Completed, replay.State);
            AssertBar(chart.Bars[0], T, T.AddMinutes(3), 100m, 104m, 99m, 103m, 2.0m);
        }

        [TestMethod]
        public void CoarseReplayBarsCannotInventFinerChartHistory()
        {
            var coarse = new Bar("BTCUSDT", T, T.AddMinutes(3), 100m, 104m, 99m, 103m, 2.0m);
            var replay = new HistoricalBarReplay(new[] { coarse });
            Bar published;
            Assert.IsTrue(replay.TryStep(out published));
            var prefix = replay.PublishedBars;
            HistoricalBarDataSet chart = null;
            Reject<ArgumentException>(() => chart = new BarResampler().Resample("fixture",
                Request(0, 3, 1), TimeSpan.FromMinutes(3), prefix, Loaded));
            Assert.IsNull(chart);
            Assert.AreSame(prefix, replay.PublishedBars);
            Assert.AreSame(coarse, prefix[0]);
            Assert.AreEqual(ReplayState.Completed, replay.State);
            Assert.AreEqual(T.AddMinutes(3), replay.VirtualTimeUtc);
        }

        [TestMethod]
        public void FractionalVolumes_ResampleExactlyWithoutTruncation()
        {
            var data = Resample(new[] { B(0, 100m, 100m, 100m, 100m, 0.125m),
                B(1, 100m, 100m, 100m, 100m, 0.375m), B(2, 100m, 100m, 100m, 100m, 1.5m) }, Request(0, 3));
            Assert.AreEqual(2.0m, data.Bars[0].Volume);
        }

        [TestMethod]
        public void DecimalPrecisionLoss_IsRejectedInsteadOfRoundingVolume()
        {
            HistoricalBarDataSet data = null;
            var bars = new[] { B(0, 100m, 100m, 100m, 100m, decimal.MaxValue),
                B(1, 100m, 100m, 100m, 100m, 0.1m), B(2, 100m, 100m, 100m, 100m, 0m) };
            Reject<OverflowException>(() => data = Resample(bars, Request(0, 3)));
            Assert.IsNull(data);
            Assert.AreEqual(decimal.MaxValue, bars[0].Volume);
        }

        [TestMethod]
        public void ThreeMinutes_HasFixedOhlcvAndSourceMetadata()
        {
            var bars = new[] { B(0, 100m, 102m, 99m, 101m, 10m),
                B(1, 101m, 103m, 100m, 102m, 20m), B(2, 102m, 104m, 101m, 103m, 30m) };
            var data = Resample(bars, Request(0, 3));
            Assert.AreEqual("fixture", data.SourceId);
            Assert.AreEqual("BTCUSDT", data.Symbol);
            Assert.AreEqual(TimeSpan.FromMinutes(1), data.BaseInterval);
            Assert.AreEqual(TimeSpan.FromMinutes(3), data.TargetInterval);
            Assert.AreEqual(T, data.RequestedStartTimeUtc);
            Assert.AreEqual(T.AddMinutes(3), data.RequestedEndTimeUtc);
            Assert.AreEqual(Loaded, data.LoadedAtUtc);
            Assert.AreEqual(1, data.Bars.Count);
            AssertBar(data.Bars[0], T, T.AddMinutes(3), 100m, 104m, 99m, 103m, 60m);
            Assert.IsFalse(data.SkippedLeadingPartialBucket);
            Assert.IsFalse(data.SkippedTrailingPartialBucket);
            AssertBar(Resample(bars, Request(0, 3)).Bars[0], T, T.AddMinutes(3), 100m, 104m, 99m, 103m, 60m);
        }

        [TestMethod]
        public void RangeIsHalfOpen_OutsideBarsDoNotAffectResult()
        {
            var data = Resample(new[] { B(-1, 999m), B(0, 100m), B(1, 101m), B(2, 102m), B(3, 999m) },
                Request(0, 3));
            AssertBar(data.Bars[0], T, T.AddMinutes(3), 100m, 102m, 100m, 102m, 3m);
            var equal = Resample(new[] { B(0, 100m), B(1, 101m), B(2, 102m) }, Request(1, 2, 1));
            Assert.AreEqual(1, equal.Bars.Count);
            Assert.AreEqual(T.AddMinutes(1), equal.Bars[0].StartTimeUtc);
            Assert.AreEqual(101m, equal.Bars[0].Close);
        }

        [TestMethod]
        public void QueryCutsBothEdges_DropsOnlyPartialBucketsWithExplicitFlags()
        {
            var bars = new List<Bar>();
            for (int i = 0; i < 9; i++) bars.Add(B(i, 100m));
            var data = Resample(bars, Request(1, 8));
            Assert.IsTrue(data.SkippedLeadingPartialBucket);
            Assert.IsTrue(data.SkippedTrailingPartialBucket);
            Assert.AreEqual(1, data.Bars.Count);
            AssertBar(data.Bars[0], T.AddMinutes(3), T.AddMinutes(6), 100m, 100m, 100m, 100m, 3m);
            Assert.AreEqual(0, Resample(bars, Request(1, 2)).Bars.Count);
            var subMinute = Resample(bars, new HistoricalBarRequest("BTCUSDT", T.AddSeconds(30),
                T.AddMinutes(3), TimeSpan.FromMinutes(1)));
            Assert.AreEqual(2, subMinute.Bars.Count);
            Assert.IsTrue(subMinute.SkippedLeadingPartialBucket);
            Assert.IsFalse(subMinute.SkippedTrailingPartialBucket);
        }

        [TestMethod]
        public void MissingBarsInFullBucketsOrEntireBuckets_AreRejectedIncludingAtCoverageEdges()
        {
            Reject<ArgumentException>(() => Resample(new[] { B(0, 100m), B(2, 100m) }, Request(0, 3)));
            Reject<ArgumentException>(() => Resample(new[] { B(0, 100m), B(1, 100m), B(2, 100m),
                B(6, 100m), B(7, 100m), B(8, 100m) }, Request(0, 9)));
            Reject<ArgumentException>(() => Resample(new[] { B(1, 100m), B(2, 100m) }, Request(0, 3)));
            Reject<ArgumentException>(() => Resample(new[] { B(0, 100m), B(1, 100m) }, Request(0, 3)));
            Reject<ArgumentException>(() => Resample(new Bar[0], Request(0, 3)));
        }

        [TestMethod]
        public void MissingDataOnlyInQueryClippedBuckets_IsNotFabricated()
        {
            var data = Resample(new[] { B(3, 100m), B(4, 101m), B(5, 102m) }, Request(1, 8));
            Assert.AreEqual(1, data.Bars.Count);
            Assert.IsTrue(data.SkippedLeadingPartialBucket);
            Assert.IsTrue(data.SkippedTrailingPartialBucket);
            Assert.AreEqual(102m, data.Bars[0].Close);
        }

        [TestMethod]
        public void SixHourBarsToUtcDay_UseMidnightNotRequestOrLocalOffset()
        {
            var bars = new[] { Wide(T, 6, 100m, 1m), Wide(T.AddHours(6), 6, 105m, 2m),
                Wide(T.AddHours(12), 6, 98m, 3m), Wide(T.AddHours(18), 6, 102m, 4m),
                Wide(T.AddDays(1), 6, 999m, 1m) };
            var request = new HistoricalBarRequest(" btcusdt ", T.ToOffset(TimeSpan.FromHours(8)),
                T.AddDays(1).ToOffset(TimeSpan.FromHours(8)), TimeSpan.FromDays(1));
            var data = new BarResampler().Resample("fixture", request, TimeSpan.FromHours(6), bars,
                Loaded.ToOffset(TimeSpan.FromHours(8)));
            AssertBar(data.Bars[0], T, T.AddDays(1), 100m, 105m, 98m, 102m, 10m);
            Assert.AreEqual(TimeSpan.Zero, data.LoadedAtUtc.Offset);
            Assert.AreEqual(TimeSpan.Zero, data.RequestedStartTimeUtc.Offset);
        }

        [TestMethod]
        public void ArbitraryFixedPeriods_UseUtcGridAndAcceptThirtySecondsToNinetySeconds()
        {
            var bars = new[] { Flat(T, T.AddSeconds(30), 10m),
                Flat(T.AddSeconds(30), T.AddSeconds(60), 11m), Flat(T.AddSeconds(60), T.AddSeconds(90), 12m) };
            var data = new BarResampler().Resample("fixture", new HistoricalBarRequest("BTCUSDT", T,
                T.AddSeconds(90), TimeSpan.FromSeconds(90)), TimeSpan.FromSeconds(30), bars, Loaded);
            AssertBar(data.Bars[0], T, T.AddSeconds(90), 10m, 12m, 10m, 12m, 3m);
        }

        [TestMethod]
        public void InvalidRowsAreRejectedBeforeFiltering_EvenOutsideRequest()
        {
            Reject<ArgumentException>(() => Resample(new[] { B(0, 100m), B(0, 100m) }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new[] { B(1, 100m), B(0, 100m) }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new[] { B(0, 100m),
                Flat(T.AddSeconds(30), T.AddSeconds(90), 100m) }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new[] { new Bar("ETHUSDT", T, T.AddMinutes(1),
                1m, 1m, 1m, 1m, 1m) }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new[] { Flat(T, T.AddMinutes(2), 100m) }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new Bar[] { null }, Request(3, 6)));
            Reject<ArgumentException>(() => Resample(new[] { Flat(T.AddSeconds(30), T.AddSeconds(90), 100m) }, Request(0, 3)));
        }

        [TestMethod]
        public void VolumeOverflow_ReturnsNoPartialDatasetAndDoesNotMutateInput()
        {
            var bars = new[] { B(0, 100m, 100m, 100m, 100m, decimal.MaxValue), B(1, 100m), B(2, 100m) };
            Reject<OverflowException>(() => Resample(bars, Request(0, 3)));
            Assert.AreEqual(decimal.MaxValue, bars[0].Volume);
            Assert.AreEqual(3, bars.Length);
            Assert.AreEqual(3m, Resample(new[] { B(0, 100m), B(1, 100m), B(2, 100m) }, Request(0, 3)).Bars[0].Volume);
        }

        [TestMethod]
        public void MultipleBuckets_ResetOhlcvAndRetainLegitimateZeroVolumeBars()
        {
            var bars = new[] { B(0, 100m), B(1, 101m), B(2, 102m),
                B(3, 50m, 52m, 49m, 51m, 0m), B(4, 51m, 53m, 50m, 52m, 0m),
                B(5, 52m, 54m, 51m, 53m, 0m) };
            var data = Resample(bars, Request(0, 6));
            Assert.AreEqual(2, data.Bars.Count);
            AssertBar(data.Bars[0], T, T.AddMinutes(3), 100m, 102m, 100m, 102m, 3m);
            AssertBar(data.Bars[1], T.AddMinutes(3), T.AddMinutes(6), 50m, 54m, 49m, 53m, 0m);
        }

        [TestMethod]
        public void OverflowAfterCompletedBucket_DoesNotReturnPartialDataset()
        {
            HistoricalBarDataSet result = null;
            var bars = new[] { B(0, 100m), B(1, 100m), B(2, 100m),
                B(3, 100m, 100m, 100m, 100m, decimal.MaxValue), B(4, 100m), B(5, 100m) };
            Reject<OverflowException>(() => result = Resample(bars, Request(0, 6)));
            Assert.IsNull(result);
            Assert.AreEqual(6, bars.Length);
            Assert.AreEqual(decimal.MaxValue, bars[3].Volume);
        }

        [TestMethod]
        public void RequestAndResampler_ValidateIntervalsAndIdentity()
        {
            Reject<ArgumentNullException>(() => new HistoricalBarRequest(null, T, T.AddMinutes(1), TimeSpan.FromMinutes(1)));
            Reject<ArgumentException>(() => new HistoricalBarRequest(" ", T, T.AddMinutes(1), TimeSpan.FromMinutes(1)));
            Reject<ArgumentException>(() => new HistoricalBarRequest("BTCUSDT", T, T, TimeSpan.FromMinutes(1)));
            Reject<ArgumentException>(() => new HistoricalBarRequest("BTCUSDT", T.AddMinutes(1), T, TimeSpan.FromMinutes(1)));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1), TimeSpan.Zero));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1), TimeSpan.FromTicks(-1)));
            var resampler = new BarResampler();
            Reject<ArgumentNullException>(() => resampler.Resample("fixture", null, TimeSpan.FromMinutes(1), new Bar[0], Loaded));
            Reject<ArgumentNullException>(() => resampler.Resample("fixture", Request(0, 3), TimeSpan.FromMinutes(1), null, Loaded));
            Reject<ArgumentException>(() => resampler.Resample(" ", Request(0, 3), TimeSpan.FromMinutes(1), new Bar[0], Loaded));
            Reject<ArgumentOutOfRangeException>(() => resampler.Resample("fixture", Request(0, 3), TimeSpan.Zero, new Bar[0], Loaded));
            Reject<ArgumentException>(() => resampler.Resample("fixture", Request(0, 3), TimeSpan.FromMinutes(2), new Bar[0], Loaded));
            Reject<ArgumentException>(() => resampler.Resample("fixture", Request(0, 3), TimeSpan.FromMinutes(6), new Bar[0], Loaded));
        }

        [TestMethod]
        public void DatasetIsImmutableAndDetachedFromCallerCollection()
        {
            var bars = new List<Bar> { B(0, 100m), B(1, 100m), B(2, 100m) };
            var data = Resample(bars, Request(0, 3));
            bars.Clear();
            Assert.AreEqual(1, data.Bars.Count);
            Reject<NotSupportedException>(() => ((IList<Bar>)data.Bars).Clear());
            foreach (var type in new[] { typeof(HistoricalBarRequest), typeof(HistoricalBarDataSet) })
                foreach (var property in type.GetProperties()) Assert.IsNull(property.GetSetMethod(true));
        }

        [TestMethod]
        public void RangeNearDateTimeLimitAndHugeInterval_DoesNotOverflowAlignment()
        {
            var request = new HistoricalBarRequest("BTCUSDT", DateTimeOffset.MaxValue.AddTicks(-1),
                DateTimeOffset.MaxValue, TimeSpan.MaxValue);
            var data = new BarResampler().Resample("fixture", request, TimeSpan.FromTicks(1), new Bar[0], Loaded);
            Assert.AreEqual(0, data.Bars.Count);
            Assert.IsTrue(data.SkippedLeadingPartialBucket);
            Assert.IsTrue(data.SkippedTrailingPartialBucket);
        }

        private static HistoricalBarRequest Request(int start, int end, int minutes = 3)
        { return new HistoricalBarRequest("BTCUSDT", T.AddMinutes(start), T.AddMinutes(end), TimeSpan.FromMinutes(minutes)); }
        private static HistoricalBarDataSet Resample(IReadOnlyList<Bar> bars, HistoricalBarRequest request)
        { return new BarResampler().Resample("fixture", request, TimeSpan.FromMinutes(1), bars, Loaded); }
        private static Bar B(int minute, decimal price)
        { return B(minute, price, price, price, price, 1m); }
        private static Bar B(int minute, decimal open, decimal high, decimal low, decimal close, decimal volume)
        { return new Bar("BTCUSDT", T.AddMinutes(minute), T.AddMinutes(minute + 1), open, high, low, close, volume); }
        private static Bar Wide(DateTimeOffset time, int hours, decimal price, decimal volume)
        { return new Bar("BTCUSDT", time, time.AddHours(hours), price, price, price, price, volume); }
        private static Bar Flat(DateTimeOffset start, DateTimeOffset end, decimal price)
        { return new Bar("BTCUSDT", start, end, price, price, price, price, 1m); }
        private static void AssertBar(Bar bar, DateTimeOffset start, DateTimeOffset end,
            decimal open, decimal high, decimal low, decimal close, decimal volume)
        {
            Assert.AreEqual(start, bar.StartTimeUtc); Assert.AreEqual(end, bar.EndTimeUtc);
            Assert.AreEqual(open, bar.Open); Assert.AreEqual(high, bar.High); Assert.AreEqual(low, bar.Low);
            Assert.AreEqual(close, bar.Close); Assert.AreEqual(volume, bar.Volume);
        }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); } catch (T) { return; } Assert.Fail("Expected " + typeof(T).Name); }
    }
}
