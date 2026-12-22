using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Core.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class EmaIndicatorTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        [TestMethod]
        public void EmaSeedsWithSmaThenUsesSpecifiedDecimalRecurrenceAndOwnedImmutableValues()
        {
            var bars = Bars(10m, 9m, 8m, 11m, 7m, 6m);
            var result = ExponentialMovingAverage.CalculateSeries(bars, 3);
            Assert.AreEqual(IndicatorKind.EMA, result.Kind); Assert.AreEqual(3, result.Period);
            CollectionAssert.AreEqual(new decimal?[] { null, null, 9m, 10m, 8.5m, 7.25m }, result.Values.ToArray());
            bars[0] = Bars(100m)[0]; Assert.AreEqual(10m, result.Bars[0].Close);
            Reject<NotSupportedException>(() => ((IList<decimal?>)result.Values).Clear());
            Reject<NotSupportedException>(() => ((IList<Bar>)result.Bars).Clear());
            Assert.IsTrue(result.GetType().GetProperties().All(p => !p.CanWrite));
        }
        [TestMethod]
        public void EmaPeriodOneExactMaximumAndHugeWarmupAreSafe()
        {
            CollectionAssert.AreEqual(new decimal?[] { decimal.MaxValue, 0.0000000000000000000000000001m, 3m },
                ExponentialMovingAverage.CalculateSeries(Bars(decimal.MaxValue, 0.0000000000000000000000000001m, 3m), 1).Values.ToArray());
            Assert.IsTrue(ExponentialMovingAverage.CalculateSeries(Bars(1m, 2m), int.MaxValue).Values.All(v => !v.HasValue));
            Assert.AreEqual(0, ExponentialMovingAverage.CalculateSeries(new Bar[0], 3).Values.Count);
            Assert.AreEqual(10m, ExponentialMovingAverage.CalculateSeries(Bars(10m, 10m, 10m, 10m), 3).Values[3]);
        }
        [TestMethod]
        public void EmaRejectsInvalidInputAndOverflowWithoutPublishingPartialResultOrState()
        {
            Reject<ArgumentOutOfRangeException>(() => ExponentialMovingAverage.CalculateSeries(Bars(1m), 0));
            Reject<ArgumentOutOfRangeException>(() => ExponentialMovingAverage.CalculateSeries(Bars(1m), -1));
            Reject<ArgumentNullException>(() => ExponentialMovingAverage.CalculateSeries(null, 3));
            Reject<ArgumentException>(() => ExponentialMovingAverage.CalculateSeries(new Bar[] { null }, 3));
            var bars = Bars(1m, 2m, 3m);
            Reject<ArgumentException>(() => ExponentialMovingAverage.CalculateSeries(new[] { bars[0], bars[0] }, 3));
            Reject<ArgumentException>(() => ExponentialMovingAverage.CalculateSeries(new[] { bars[1], bars[0] }, 3));
            Reject<ArgumentException>(() => ExponentialMovingAverage.CalculateSeries(new[] { bars[0], new Bar("other", T.AddMinutes(1), T.AddMinutes(2), 2m, 2m, 2m, 2m, 0m) }, 3));
            IIndicatorSeries published = null;
            Reject<OverflowException>(() => published = ExponentialMovingAverage.CalculateSeries(Bars(decimal.MaxValue, decimal.MaxValue), 2));
            Assert.IsNull(published);
            Assert.AreEqual(9m, ExponentialMovingAverage.CalculateSeries(Bars(10m, 9m, 8m), 3).Values[2]);
            var sma = new IndicatorSettings(IndicatorKind.SMA, 20); var ema = new IndicatorSettings(IndicatorKind.EMA, 20);
            Assert.AreEqual("sma-20", sma.Id); Assert.AreEqual("ema-20", ema.Id);
            Reject<ArgumentOutOfRangeException>(() => new IndicatorSettings((IndicatorKind)99, 3));
            Reject<ArgumentOutOfRangeException>(() => new IndicatorSettings(IndicatorKind.EMA, 0));
            Assert.IsTrue(typeof(IndicatorSettings).GetProperties().All(p => !p.CanWrite));
        }
        private static Bar[] Bars(params decimal[] closes) => closes.Select((c, i) => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), c, c, c, c, 0.1m)).ToArray();
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
    }
}
