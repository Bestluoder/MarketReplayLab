using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.Charts;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class RsiIndicatorTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        [TestMethod]
        public void RsiFirstValueNeedsNChangesThenUsesWilderSmoothingAndImmutableOwnedValues()
        {
            var bars = Bars(10m, 12m, 10m, 14m, 12m, 12m);
            var result = RelativeStrengthIndex.CalculateSeries(bars, 2);
            Assert.AreEqual(IndicatorKind.RSI, result.Kind); Assert.AreEqual(2, result.Period);
            CollectionAssert.AreEqual(new decimal?[] { null, null, 50m, 83.33333333333333333333333333m, 50m, 50m }, result.Values.ToArray());
            bars[0] = Bars(100m)[0]; Assert.AreEqual(10m, result.Bars[0].Close);
            Reject<NotSupportedException>(() => ((IList<decimal?>)result.Values).Clear());
            Reject<NotSupportedException>(() => ((IList<Bar>)result.Bars).Clear());
            Assert.IsTrue(result.GetType().GetProperties().All(p => !p.CanWrite));
        }
        [TestMethod]
        public void RsiFlatRisingFallingPeriodOneAndHugeWarmupHaveExplicitValues()
        {
            CollectionAssert.AreEqual(new decimal?[] { null, null, 50m, 50m }, RelativeStrengthIndex.CalculateSeries(Bars(10m, 10m, 10m, 10m), 2).Values.ToArray());
            CollectionAssert.AreEqual(new decimal?[] { null, null, 100m, 100m }, RelativeStrengthIndex.CalculateSeries(Bars(10m, 11m, 12m, 13m), 2).Values.ToArray());
            CollectionAssert.AreEqual(new decimal?[] { null, null, 0m, 0m }, RelativeStrengthIndex.CalculateSeries(Bars(13m, 12m, 11m, 10m), 2).Values.ToArray());
            CollectionAssert.AreEqual(new decimal?[] { null, 100m, 0m, 50m }, RelativeStrengthIndex.CalculateSeries(Bars(10m, 12m, 11m, 11m), 1).Values.ToArray());
            Assert.IsTrue(RelativeStrengthIndex.CalculateSeries(Bars(1m, 2m), int.MaxValue).Values.All(v => !v.HasValue));
            Assert.AreEqual(0, RelativeStrengthIndex.CalculateSeries(new Bar[0], 14).Values.Count);
            Assert.AreEqual(100m, RelativeStrengthIndex.CalculateSeries(Bars(1m, decimal.MaxValue), 1).Values[1]);
        }
        [TestMethod]
        public void RsiInvalidInputSeedAndWilderOverflowCannotPublishPartialSeriesOrRetainState()
        {
            Reject<ArgumentOutOfRangeException>(() => RelativeStrengthIndex.CalculateSeries(Bars(1m), 0));
            Reject<ArgumentOutOfRangeException>(() => RelativeStrengthIndex.CalculateSeries(Bars(1m), -1));
            Reject<ArgumentNullException>(() => RelativeStrengthIndex.CalculateSeries(null, 3));
            Reject<ArgumentException>(() => RelativeStrengthIndex.CalculateSeries(new Bar[] { null }, 3));
            var bars = Bars(1m, 2m);
            Reject<ArgumentException>(() => RelativeStrengthIndex.CalculateSeries(new[] { bars[0], bars[0] }, 1));
            Reject<ArgumentException>(() => RelativeStrengthIndex.CalculateSeries(new[] { bars[1], bars[0] }, 1));
            Reject<ArgumentException>(() => RelativeStrengthIndex.CalculateSeries(new[] { bars[0], new Bar("other", T.AddMinutes(1), T.AddMinutes(2), 2m, 2m, 2m, 2m, 0m) }, 1));
            IIndicatorSeries published = null;
            Reject<OverflowException>(() => published = RelativeStrengthIndex.CalculateSeries(Bars(1m, decimal.MaxValue, 1m, decimal.MaxValue), 3));
            Assert.IsNull(published);
            Reject<OverflowException>(() => published = RelativeStrengthIndex.CalculateSeries(Bars(1m, decimal.MaxValue, decimal.MaxValue, decimal.MaxValue, 1m, decimal.MaxValue), 3));
            Assert.IsNull(published);
            Assert.AreEqual(50m, RelativeStrengthIndex.CalculateSeries(Bars(10m, 12m, 10m), 2).Values[2]);
        }
        [TestMethod]
        public void RsiPanelFixedScaleReferencesAndCoordinatesNeverPollutePriceScale()
        {
            var bars = Bars(1000m, 1002m, 1000m, 1004m, 1002m, 1002m);
            var series = new IIndicatorSeries[] { SimpleMovingAverage.CalculateSeries(bars, 2), ExponentialMovingAverage.CalculateSeries(bars, 3), RelativeStrengthIndex.CalculateSeries(bars, 2), RelativeStrengthIndex.CalculateSeries(bars, 5) };
            var layout = CandleLayoutCalculator.Calculate(bars, 900, 400, indicatorSeries: series);
            Assert.IsNotNull(layout.RsiPanel); Assert.AreEqual(2, layout.SmaPlots.Count); Assert.AreEqual(2, layout.RsiPanel.Plots.Count);
            Assert.AreEqual(1000m, layout.MinimumPrice); Assert.AreEqual(1004m, layout.MaximumPrice);
            Assert.IsTrue(layout.PriceBottom < layout.VolumeBottom); Assert.IsTrue(layout.VolumeBottom < layout.RsiPanel.Top);
            Assert.AreEqual(layout.RsiPanel.Top, layout.RsiPanel.ValueToY(100m)); Assert.AreEqual(layout.RsiPanel.Bottom, layout.RsiPanel.ValueToY(0m));
            Assert.AreEqual((layout.RsiPanel.Top + layout.RsiPanel.Bottom) / 2, layout.RsiPanel.ValueToY(50m));
            CollectionAssert.AreEqual(new[] { 30m, 70m }, layout.RsiPanel.ReferenceLevels.ToArray());
            Assert.AreEqual(3, layout.RsiPanel.Plots[0].Segments.Count); Assert.AreEqual(0, layout.RsiPanel.Plots[1].Segments.Count);
            Assert.AreEqual(layout.Candles[2].X, layout.RsiPanel.Plots[0].Segments[0].X1);
            Assert.AreEqual(layout.RsiPanel.ValueToY(50m), layout.RsiPanel.Plots[0].Segments[0].Y1);
            Assert.AreEqual(layout.RsiPanel.Bottom, layout.PlotBottom);
            Assert.IsNull(CandleLayoutCalculator.Calculate(bars, 900, 400, indicatorSeries: series.Take(2).ToArray()).RsiPanel);
            Assert.IsNull(CandleLayoutCalculator.Calculate(bars.Take(1).ToArray(), 900, 400, indicatorSeries: series).RsiPanel);
            Reject<NotSupportedException>(() => ((IList<decimal>)layout.RsiPanel.ReferenceLevels).Clear());
            Reject<ArgumentOutOfRangeException>(() => layout.RsiPanel.ValueToY(101m));
            Reject<ArgumentOutOfRangeException>(() => layout.RsiPanel.ValueToY(-1m));
        }
        private static Bar[] Bars(params decimal[] closes) => closes.Select((c, i) => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), c, c, c, c, 0.1m)).ToArray();
        [TestMethod]
        public void RsiSharesPanZoomRangeAndResizeButRemainsFixedWhenPriceScaleChanges()
        {
            var bars = Bars(Enumerable.Repeat(1000m, 420).ToArray());
            var series = new IIndicatorSeries[] { SimpleMovingAverage.CalculateSeries(bars, 20), ExponentialMovingAverage.CalculateSeries(bars, 20), RelativeStrengthIndex.CalculateSeries(bars, 14), RelativeStrengthIndex.CalculateSeries(bars, 5) };
            var viewport = new CandleViewport(); viewport.Update(bars);
            Assert.IsTrue(viewport.FocusRange(bars, new ChartDataRange(T, T.AddMinutes(320))));
            var layout = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(20, layout.FirstIndex); Assert.AreEqual(300, layout.Candles.Count); Assert.AreEqual(299, layout.RsiPanel.Plots[0].Segments.Count);
            Assert.AreEqual(layout.Candles[0].X, layout.RsiPanel.Plots[0].Segments[0].X1);
            viewport.ZoomX(0.5, 0.5); viewport.PanX(-10000);
            layout = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(0, layout.FirstIndex); Assert.AreEqual(150, layout.Candles.Count);
            Assert.AreEqual(layout.Candles[14].X, layout.RsiPanel.Plots[0].Segments[0].X1);
            Assert.AreEqual(layout.RsiPanel.ValueToY(50m), layout.RsiPanel.Plots[0].Segments[0].Y1);
            double rsiTop = layout.RsiPanel.Top, rsiBottom = layout.RsiPanel.Bottom;
            viewport.ZoomY(0.5m, 0.5m); viewport.PanY(0.1m);
            layout = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(rsiTop, layout.RsiPanel.Top); Assert.AreEqual(rsiBottom, layout.RsiPanel.Bottom);
            foreach (double height in new[] { 120d, 220d, 600d })
            {
                layout = CandleLayoutCalculator.Calculate(bars, 500, height, viewport: viewport, indicatorSeries: series);
                Assert.IsTrue(layout.RsiPanel.Bottom > layout.RsiPanel.Top); Assert.IsTrue(layout.PriceBottom > layout.PriceTop);
                Assert.AreEqual(layout.Candles[14].X, layout.RsiPanel.Plots[0].Segments[0].X1);
                Assert.AreEqual(layout.RsiPanel.ValueToY(50m), layout.RsiPanel.Plots[0].Segments[0].Y1);
            }
            Assert.AreEqual(420, series[2].Values.Count); Assert.AreEqual(50m, series[2].Values[419]);
        }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
    }
}
