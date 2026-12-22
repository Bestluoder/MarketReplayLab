using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class SmaOverlayTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        private static Bar[] Bars(params decimal[] closes) => closes.Select((p, i) => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), p, p, p, p, 0.125m)).ToArray();

        [TestMethod]
        public void SharedSeriesMatchesManualValuesAndFormalFourthSixthSignals()
        {
            var bars = Bars(10m, 9m, 8m, 11m, 7m, 6m);
            var strategy = (SmaCrossoverStrategy)new BuiltInStrategyRegistry().Create("sma-crossover", "BTCUSDT");
            var fast = SimpleMovingAverage.CalculateSeries(bars, strategy.FastPeriod);
            var slow = SimpleMovingAverage.CalculateSeries(bars, strategy.SlowPeriod);
            CollectionAssert.AreEqual(new decimal?[] { null, 9.5m, 8.5m, 9.5m, 9m, 6.5m }, fast.Values.ToArray());
            CollectionAssert.AreEqual(new decimal?[] { null, null, 9m, 9.333333333333333333333333333m,
                8.666666666666666666666666667m, 8m }, slow.Values.ToArray());
            var expected = new[] { StrategyDecisionKind.Hold, StrategyDecisionKind.Hold, StrategyDecisionKind.Hold,
                StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold, StrategyDecisionKind.ExitLong };
            for (int i = 0; i < 6; i++) Assert.AreEqual(expected[i], strategy.OnBarClosed(bars[i]).Kind);
            Assert.AreEqual(2, fast.Period); Assert.AreEqual(3, slow.Period);
            Assert.AreSame(bars[3], fast.Bars[3]); Assert.AreEqual(11m, bars[3].Close);
        }

        [TestMethod]
        public void SeriesIsImmutableAndWarmupDoesNotUseFutureOrZero()
        {
            var bars = Bars(10m, 9m, 8m, 11m);
            var shortSeries = SimpleMovingAverage.CalculateSeries(bars.Take(2).ToArray(), 3);
            CollectionAssert.AreEqual(new decimal?[] { null, null }, shortSeries.Values.ToArray());
            var full = SimpleMovingAverage.CalculateSeries(bars, 2);
            bars[0] = Bars(999m)[0];
            Assert.AreEqual(10m, full.Bars[0].Close); Assert.AreEqual(9.5m, full.Values[1]);
            Reject<NotSupportedException>(() => ((IList<decimal?>)full.Values)[0] = 0m);
            Reject<NotSupportedException>(() => ((IList<Bar>)full.Bars).Clear());
            Assert.AreEqual(0, SimpleMovingAverage.CalculateSeries(new Bar[0], 2).Values.Count);
        }

        [TestMethod]
        public void SeriesRejectsBadPeriodOrderSymbolAndOverflowWithoutPartialPublication()
        {
            Reject<ArgumentOutOfRangeException>(() => SimpleMovingAverage.CalculateSeries(Bars(1m), 0));
            Reject<ArgumentOutOfRangeException>(() => SimpleMovingAverage.CalculateSeries(Bars(1m), -1));
            var bars = Bars(1m, 2m, 3m);
            Reject<ArgumentException>(() => SimpleMovingAverage.CalculateSeries(new[] { bars[1], bars[0] }, 2));
            Reject<ArgumentException>(() => SimpleMovingAverage.CalculateSeries(new[] { bars[0], bars[0] }, 2));
            var foreign = new Bar("ETHUSDT", T.AddMinutes(1), T.AddMinutes(2), 2m, 2m, 2m, 2m, 1m);
            Reject<ArgumentException>(() => SimpleMovingAverage.CalculateSeries(new[] { bars[0], foreign }, 2));
            var prior = SimpleMovingAverage.CalculateSeries(bars, 2);
            Reject<OverflowException>(() => SimpleMovingAverage.CalculateSeries(Bars(decimal.MaxValue, 1m), 2));
            Assert.AreEqual(2.5m, prior.Values[2]); Assert.AreEqual(3, prior.Values.Count);
            Assert.AreEqual(1.5m, SimpleMovingAverage.CalculateSeries(Bars(1m, 2m), 2).Values[1]);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); Assert.Fail("Expected " + typeof(T).Name); }
            catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); }
        }

        [TestMethod]
        public void ViewModelPreviewStepResetAndTimeframeOnlyUseRevealedLoadedBars()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a()))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(6, vm.FastSma.Values.Count); Assert.AreEqual(9.5m, vm.FastSma.Values[1]);
                Assert.AreEqual(2, vm.FastSma.Period); Assert.AreEqual(3, vm.SlowSma.Period);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.FastSma.Values.Count); Assert.IsNull(vm.FastSma.Values[0]);
                Assert.AreEqual(1, vm.SlowSma.Values.Count); Assert.IsNull(vm.Portfolio);
                var replay = vm.ReplayProgress; var strategy = vm.SelectedStrategy; var fast = vm.FastSma;
                vm.ShowFastSma = false; vm.ShowSlowSma = false;
                Assert.AreSame(strategy, vm.SelectedStrategy); Assert.AreEqual(replay, vm.ReplayProgress); Assert.AreSame(fast, vm.FastSma);
                vm.StepReplayCommand.Execute(null); Assert.AreEqual(9.5m, vm.FastSma.Values[1]); Assert.IsNull(vm.SlowSma.Values[1]);
                vm.ResetReplayCommand.Execute(null); Assert.AreEqual(6, vm.FastSma.Values.Count);
                fast = vm.FastSma; vm.SelectedTimeframe = vm.TimeframeOptions[1];
                Assert.AreSame(fast, vm.FastSma); // edited query is not a different loaded dataset
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(2, vm.FastSma.Values.Count); Assert.AreEqual(7m, vm.FastSma.Values[1]);
                Assert.IsNull(vm.SlowSma.Values[1]); Assert.AreEqual(TimeSpan.FromMinutes(3), vm.FastSma.Bars[0].EndTimeUtc - vm.FastSma.Bars[0].StartTimeUtc);
            }
        }

        [TestMethod]
        public void OverlayAutoFitIncludesHistoryOutsideCandleRangeButManualYIsRetained()
        {
            var bars = Bars(new[] { 1000m, 1000m }.Concat(Enumerable.Repeat(100m, 418)).ToArray());
            var fast = SimpleMovingAverage.CalculateSeries(bars, 2); var slow = SimpleMovingAverage.CalculateSeries(bars, 3);
            var v = new CandleViewport(); v.Update(bars); v.PanX(-118);
            Assert.AreEqual(2, v.FirstIndex);
            var l = CandleLayoutCalculator.Calculate(bars, 900, 400, null, null, v, fast, slow);
            Assert.AreEqual(700m, l.MaximumPrice); Assert.AreEqual(100m, l.MinimumPrice);
            Assert.AreEqual(300, l.Candles.Count); Assert.AreEqual(299, l.FastSmaSegments.Count);
            Assert.AreEqual(l.Candles[0].X, l.FastSmaSegments[0].X1);
            Assert.AreEqual(l.PriceToY(550m), l.FastSmaSegments[0].Y1);
            v.ZoomY(0.5m, 0.5m);
            var manual = CandleLayoutCalculator.Calculate(bars, 900, 400, null, null, v, fast, slow);
            Assert.AreEqual(250m, manual.MinimumPrice); Assert.AreEqual(550m, manual.MaximumPrice);
            var hidden = CandleLayoutCalculator.Calculate(bars, 900, 400, null, null, v);
            Assert.AreEqual(250m, hidden.MinimumPrice); Assert.AreEqual(0, hidden.FastSmaSegments.Count);
            v.Reset(); v.PanX(-118);
            var autoHidden = CandleLayoutCalculator.Calculate(bars, 900, 400, null, null, v);
            Assert.IsTrue(autoHidden.MaximumPrice < 700m);
        }

        [TestMethod]
        public void OverlaySegmentsSkipWarmupStaleSeriesAndKeepMarkersAcrossResize()
        {
            var bars = Bars(10m, 9m, 8m, 11m, 7m, 6m);
            var fast = SimpleMovingAverage.CalculateSeries(bars, 2); var slow = SimpleMovingAverage.CalculateSeries(bars, 3);
            var markers = new[] { new ChartMarker(bars[3], ChartMarkerKind.EnterLong, 11m, 4), new ChartMarker(bars[5], ChartMarkerKind.ExitLong, 6m, 6) };
            foreach (int width in new[] { 300, 900, 1400 })
            {
                var l = CandleLayoutCalculator.Calculate(bars, width, 400, bars[3], markers, null, fast, slow);
                Assert.AreEqual(4, l.FastSmaSegments.Count); Assert.AreEqual(3, l.SlowSmaSegments.Count);
                Assert.AreEqual(l.Candles[1].X, l.FastSmaSegments[0].X1); Assert.AreEqual(l.Candles[2].X, l.SlowSmaSegments[0].X1);
                Assert.IsTrue(l.Candles[3].IsInspected); Assert.AreEqual(2, l.Markers.Count);
                Assert.AreEqual(l.PriceToY(9.5m), l.FastSmaSegments[0].Y1);
            }
            var other = SimpleMovingAverage.CalculateSeries(Bars(100m, 100m, 100m, 100m, 100m, 100m), 2);
            Assert.AreEqual(0, CandleLayoutCalculator.Calculate(bars, 900, 400, null, null, null, other).FastSmaSegments.Count);
            Assert.AreEqual(0, CandleLayoutCalculator.Calculate(bars.Take(1).ToArray(), 900, 400, null, null, null, fast, slow).FastSmaSegments.Count);
        }

        [TestMethod]
        public void OverlayOverflowDoesNotFaultNonePlaybackOrPublishOldSeries()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(true), a => a()))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.IsNull(vm.FastSma); Assert.IsNull(vm.SlowSma); Assert.IsNotNull(vm.SmaOverlayError);
                Assert.AreEqual(6, vm.Bars.Count); Assert.IsNull(vm.ErrorMessage); Assert.IsFalse(vm.IsStrategyFaulted);
                vm.StepReplayCommand.Execute(null); Assert.IsNotNull(vm.FastSma); Assert.IsNull(vm.SmaOverlayError);
                vm.StepReplayCommand.Execute(null); Assert.IsNull(vm.FastSma); Assert.IsNotNull(vm.SmaOverlayError);
                Assert.AreEqual("2 / 6", vm.ReplayProgress); Assert.IsFalse(vm.IsStrategyFaulted); Assert.IsNull(vm.Portfolio);
            }
        }

        [TestMethod]
        public void ActualChartBindingToggleCrosshairAndDpiUseSharedValues()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var vm = new HistoricalChartViewModel(p => new Source(), a => a()))
                    {
                        vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                        var chart = new CandlestickChart { DataContext = vm };
                        foreach (var pair in new[] {
                            Tuple.Create(CandlestickChart.BarsProperty, "ChartBars"),
                            Tuple.Create(CandlestickChart.FastSmaProperty, "FastSma"),
                            Tuple.Create(CandlestickChart.SlowSmaProperty, "SlowSma"),
                            Tuple.Create(CandlestickChart.ShowFastSmaProperty, "ShowFastSma"),
                            Tuple.Create(CandlestickChart.ShowSlowSmaProperty, "ShowSlowSma") })
                            System.Windows.Data.BindingOperations.SetBinding(chart, pair.Item1, new System.Windows.Data.Binding(pair.Item2));
                        foreach (double dpi in new[] { 96d, 144d, 192d })
                        {
                            Render(chart, 900, 400, dpi);
                            Assert.AreEqual(4, chart.CurrentLayout.FastSmaSegments.Count);
                            chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[1].X, 90)); Render(chart, 900, 400, dpi);
                            StringAssert.Contains(chart.CrosshairReadout, "Fast SMA (2): 9.5");
                            StringAssert.Contains(chart.CrosshairReadout, "Slow SMA (3): N/A");
                            vm.ShowFastSma = false; Render(chart, 900, 400, dpi);
                            Assert.AreEqual(0, chart.CurrentLayout.FastSmaSegments.Count);
                            Assert.AreEqual(3, chart.CurrentLayout.SlowSmaSegments.Count);
                            vm.ShowFastSma = true;
                        }
                        vm.StepReplayCommand.Execute(null); Render(chart, 300, 120, 96);
                        Assert.AreEqual(1, chart.CurrentLayout.Candles.Count);
                        Assert.AreEqual(0, chart.CurrentLayout.FastSmaSegments.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X, 35)); Render(chart, 300, 120, 96);
                        StringAssert.Contains(chart.CrosshairReadout, "Fast SMA (2): N/A");
                        Assert.AreEqual("Fast SMA (2)", vm.FastSmaLabel); Assert.AreEqual("Slow SMA (3)", vm.SlowSmaLabel);
                    }
                }
                catch (Exception e) { failure = e; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private static void Render(CandlestickChart chart, int width, int height, double dpi)
        {
            chart.Measure(new Size(width, height)); chart.Arrange(new Rect(0, 0, width, height)); chart.UpdateLayout();
            new RenderTargetBitmap((int)(width * dpi / 96), (int)(height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32).Render(chart);
        }
        [TestMethod]
        public void BuyHoldOverlayToggleDoesNotChangeTradesOrPortfolio()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a()))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "buy-and-hold");
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                var portfolio = vm.Portfolio; var orders = vm.StrategyOrders; var decisions = vm.Decisions;
                vm.ShowFastSma = false; vm.ShowSlowSma = false;
                Assert.AreSame(portfolio, vm.Portfolio); Assert.AreSame(orders, vm.StrategyOrders); Assert.AreSame(decisions, vm.Decisions);
                Assert.AreEqual(9908m, portfolio.Cash); Assert.AreEqual(10L, portfolio.PositionQuantity);
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.Executions.Count); Assert.AreEqual(9968m, vm.Portfolio.Equity);
                Assert.AreEqual(6.5m, vm.FastSma.Values[5]); Assert.AreEqual(8m, vm.SlowSma.Values[5]);
            }
        }

        private sealed class Source : IHistoricalBarSource
        {
            private readonly bool overflow;
            internal Source(bool overflow = false) { this.overflow = overflow; }
            public HistoricalBarDataSet Load(HistoricalBarRequest request) => new BarResampler().Resample("fixture", request, TimeSpan.FromMinutes(1),
                overflow ? Bars(decimal.MaxValue, 1m, 1m, 1m, 1m, 1m) : Bars(10m, 9m, 8m, 11m, 7m, 6m), T.AddDays(1));
        }
    }
}
