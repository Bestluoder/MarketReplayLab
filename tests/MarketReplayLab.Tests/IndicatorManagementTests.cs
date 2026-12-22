using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.ViewModels;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.Views;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class IndicatorManagementTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        [TestMethod]
        public void DisplayPeriodIndicatorsUseProjectedClosesAndPreserveStrategyEvidence()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.DisplayTimeframe = vm.TimeframeOptions.Single(o => o.Interval == TimeSpan.FromMinutes(3));
                Assert.AreEqual(2, vm.DisplayIndicatorSeries[0].Values.Count);
                Assert.AreEqual(7m, vm.DisplayIndicatorSeries.Single(s => s.Kind == IndicatorKind.SMA && s.Period == 2).Values[1]);
                vm.SelectedIndicatorKind = IndicatorKind.EMA; Add(vm, "2");
                vm.SelectedIndicatorKind = IndicatorKind.RSI; Add(vm, "1");
                Assert.AreEqual(7m, vm.DisplayIndicatorSeries.Single(s => s.Kind == IndicatorKind.EMA).Values[1]);
                Assert.AreEqual(0m, vm.DisplayIndicatorSeries.Single(s => s.Kind == IndicatorKind.RSI).Values[1]);
                Assert.IsNull(vm.DisplayIndicatorError);
                vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover");
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.IsTrue(vm.DisplayIndicatorSeries.All(s => s.Values.Count == 0));
                vm.StepReplayCommand.Execute(null);
                Assert.IsTrue(vm.DisplayIndicatorSeries.All(s => s.Values.Count == 1 && !s.Values[0].HasValue));
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                var originalIndicators = vm.IndicatorSeries; var account = vm.Portfolio;
                var performance = vm.Performance; var decisions = vm.Decisions;
                var evidence = vm.Decisions[3].Decision.Evidence;
                Assert.AreEqual(6.5m, vm.FastSma.Values[5]);
                Assert.AreEqual(7m, vm.DisplayIndicatorSeries.Single(s => s.Kind == IndicatorKind.SMA && s.Period == 2).Values[1]);
                Assert.AreEqual(2, vm.DisplayBars.Count);
                var projected = vm.DisplayIndicatorSeries;
                vm.DisplayTimeframe = null; // rejected selection retains the coherent projection
                Assert.AreSame(projected, vm.DisplayIndicatorSeries);
                vm.DisplayTimeframe = vm.TimeframeOptions.Single(o => o.Interval == TimeSpan.FromMinutes(1));
                Assert.AreEqual(6, vm.DisplayIndicatorSeries[0].Values.Count);
                Assert.AreEqual(6.5m, vm.DisplayIndicatorSeries[0].Values[5]);
                Assert.AreSame(originalIndicators, vm.IndicatorSeries);
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(performance, vm.Performance);
                Assert.AreSame(decisions, vm.Decisions); Assert.AreSame(evidence, vm.Decisions[3].Decision.Evidence);
                Assert.AreEqual("6 / 6", vm.ReplayProgress);
                Reject<NotSupportedException>(() => ((IList<IIndicatorSeries>)vm.DisplayIndicatorSeries).Clear());
                vm.ResetReplayCommand.Execute(null);
                vm.Indicators.Single(r => r.Settings.Kind == IndicatorKind.EMA).RemoveCommand.Execute(null);
                Assert.IsFalse(vm.DisplayIndicatorSeries.Any(s => s.Kind == IndicatorKind.EMA));
            }
        }
        [TestMethod]
        public void EmaAndSmaSamePeriodCoexistWithIndependentKeysColorsAndReplayWarmup()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                CollectionAssert.AreEqual(new[] { IndicatorKind.SMA, IndicatorKind.EMA, IndicatorKind.RSI }, vm.IndicatorKinds.ToArray());
                vm.SelectedIndicatorKind = IndicatorKind.EMA; Add(vm, "3"); Add(vm, "5");
                Assert.AreEqual(4, vm.Indicators.Count);
                var ema = vm.Indicators.Single(r => r.Settings.Id == "ema-3"); var color = ema.Color;
                Assert.AreEqual("EMA 3", ema.Label); Assert.AreNotEqual(color, vm.Indicators.Single(r => r.Settings.Id == "sma-3").Color);
                CollectionAssert.AreEqual(new decimal?[] { null, null, 9m, 10m, 8.5m, 7.25m },
                    vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.EMA && s.Period == 3).Values.ToArray());
                vm.IndicatorPeriodInput = "3"; Assert.IsFalse(vm.AddIndicatorCommand.CanExecute(null));
                vm.AddIndicatorCommand.Execute(null); Assert.AreEqual(4, vm.Indicators.Count);
                ema.RemoveCommand.Execute(null); Add(vm, "3"); Assert.AreEqual(color, vm.Indicators.Single(r => r.Settings.Id == "ema-3").Color);
                var full = vm.IndicatorSeries;
                vm.StepReplayCommand.Execute(null); Assert.IsFalse(vm.CanEditIndicators);
                vm.SelectedIndicatorKind = IndicatorKind.SMA; Assert.AreEqual(IndicatorKind.EMA, vm.SelectedIndicatorKind);
                Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values.Count == 1 && !s.Values[0].HasValue));
                Assert.AreEqual(0, CandleLayoutCalculator.Calculate(vm.ChartBars, 900, 400, indicatorSeries: full).SmaPlots.Count);
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(9m, vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.EMA && s.Period == 3).Values[2]);
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanEditIndicators); Assert.AreEqual(6, vm.IndicatorSeries[0].Values.Count);
                vm.Indicators.Single(r => r.Settings.Id == "ema-3").RemoveCommand.Execute(null);
                Assert.IsTrue(vm.Indicators.Any(r => r.Settings.Id == "sma-3")); Assert.AreEqual(3, vm.Indicators.Count);
            }
        }
        [TestMethod]
        public void DisplaySettingsAreImmutableAndPositiveIncludingLargeWarmupWithoutAllocationByPeriod()
        {
            var setting = new SmaIndicatorSettings(20);
            Assert.AreEqual("sma-20", setting.Id); Assert.AreEqual(20, setting.Period);
            Reject<ArgumentOutOfRangeException>(() => new SmaIndicatorSettings(0));
            Reject<ArgumentOutOfRangeException>(() => new SmaIndicatorSettings(-1));
            Assert.IsTrue(typeof(SmaIndicatorSettings).GetProperties().All(p => !p.CanWrite));
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult(); Add(vm, "2147483647");
                var series = vm.IndicatorSeries.Single(s => s.Period == int.MaxValue);
                Assert.AreEqual(6, series.Values.Count); Assert.IsTrue(series.Values.All(v => !v.HasValue));
            }
        }
        [TestMethod]
        public void AddRemoveDuplicatesAndInvalidPeriodsPreserveValuesAndStableLegend()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreEqual(2, vm.Indicators.Count);
                Add(vm, "4"); Add(vm, "5");
                Assert.AreEqual(4, vm.Indicators.Count); Assert.AreEqual(9.5m, vm.IndicatorSeries.Single(s => s.Period == 4).Values[3]);
                Assert.AreEqual(9m, vm.IndicatorSeries.Single(s => s.Period == 5).Values[4]);
                Assert.IsNull(vm.IndicatorSeries.Single(s => s.Period == 5).Values[3]);
                var values = vm.IndicatorSeries; var settings = vm.Indicators; var fourth = settings.Single(s => s.Settings.Period == 4);
                foreach (string input in new[] { "4", "0", "-1", "1.5", "", "2147483648", "abc" })
                {
                    vm.IndicatorPeriodInput = input; Assert.IsFalse(vm.AddIndicatorCommand.CanExecute(null)); vm.AddIndicatorCommand.Execute(null);
                    Assert.IsNotNull(vm.IndicatorError); Assert.AreSame(values, vm.IndicatorSeries); Assert.AreSame(settings, vm.Indicators);
                }
                var color = fourth.Color;
                fourth.RemoveCommand.Execute(null); Assert.AreEqual(3, vm.Indicators.Count); Add(vm, "4");
                Assert.AreEqual(color, vm.Indicators.Single(s => s.Settings.Period == 4).Color);
                Assert.AreEqual("SMA 4", vm.Indicators.Single(s => s.Settings.Period == 4).Label);
                Reject<NotSupportedException>(() => ((IList<IIndicatorSeries>)vm.IndicatorSeries).Clear());
            }
        }
        [TestMethod]
        public void ReplayPrefixLocksSettingsAndResetRestoresFullPreviewWithoutStrategyDependency()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult(); Add(vm, "4");
                vm.StartReplayCommand.Execute(null); Assert.IsFalse(vm.CanEditIndicators); Assert.AreEqual(0, vm.IndicatorSeries[0].Values.Count);
                vm.PauseReplayCommand.Execute(null); Assert.IsFalse(vm.CanEditIndicators);
                vm.IndicatorPeriodInput = "50"; Assert.AreEqual("4", vm.IndicatorPeriodInput);
                vm.Indicators[0].RemoveCommand.Execute(null); Assert.AreEqual(3, vm.Indicators.Count);
                for (int i = 0; i < 3; i++) vm.StepReplayCommand.Execute(null);
                Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values.Count == 3)); Assert.IsNull(vm.IndicatorSeries.Single(s => s.Period == 4).Values[2]);
                vm.StepReplayCommand.Execute(null); Assert.AreEqual(9.5m, vm.IndicatorSeries.Single(s => s.Period == 4).Values[3]);
                Assert.IsNull(vm.Portfolio); vm.ResetReplayCommand.Execute(null);
                Assert.IsTrue(vm.CanEditIndicators); Assert.AreEqual(6, vm.IndicatorSeries[0].Values.Count); Assert.AreEqual(3, vm.Indicators.Count);
            }
        }
        [TestMethod]
        public void DisplayPeriodsDoNotChangeFormalSmaDecisionsOrdersFillsOrPerformance()
        {
            using (var original = CreateReal()) using (var edited = CreateReal())
            {
                original.LoadAsync().GetAwaiter().GetResult(); edited.LoadAsync().GetAwaiter().GetResult();
                foreach (var row in edited.Indicators.ToArray()) row.RemoveCommand.Execute(null);
                Add(edited, "20"); Add(edited, "50");
                for (int i = 0; i < 7; i++) { original.StepReplayCommand.Execute(null); edited.StepReplayCommand.Execute(null); }
                CollectionAssert.AreEqual(original.Decisions.Select(s => s.Decision.Kind).ToArray(), edited.Decisions.Select(s => s.Decision.Kind).ToArray());
                CollectionAssert.AreEqual(original.StrategyOrders.Select(s => s.Order.OrderId).ToArray(), edited.StrategyOrders.Select(s => s.Order.OrderId).ToArray());
                CollectionAssert.AreEqual(original.Executions.Select(s => s.Execution.ExecutionPrice).ToArray(), edited.Executions.Select(s => s.Execution.ExecutionPrice).ToArray());
                CollectionAssert.AreEqual(original.Executions.Select(s => s.Execution.TimestampUtc).ToArray(), edited.Executions.Select(s => s.Execution.TimestampUtc).ToArray());
                Assert.AreEqual(2, edited.Executions.Count); Assert.AreEqual(101.1m, edited.Executions[0].Transaction.EffectivePrice);
                Assert.AreEqual(102.9m, edited.Executions[1].Transaction.EffectivePrice); Assert.AreEqual(10016m, edited.Portfolio.Equity);
                Assert.AreEqual(16m, edited.Performance.NetPnl); Assert.AreEqual(52m, edited.Performance.MaximumDrawdown);
                Assert.AreEqual(original.Performance.MaximumDrawdownPercent, edited.Performance.MaximumDrawdownPercent);
                Assert.AreEqual(original.PerformanceDescription, edited.PerformanceDescription);
                Assert.IsTrue(edited.IndicatorSeries.All(s => s.Values.All(v => !v.HasValue)));
                Assert.IsFalse(edited.CanEditIndicators); // Completed run still requires Reset.
            }
        }
        [TestMethod]
        public void ConfigurableLayoutUsesEachPeriodAndRejectsStaleOrFutureSeries()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult(); Add(vm, "4"); Add(vm, "5");
                var full = vm.IndicatorSeries;
                var layout = CandleLayoutCalculator.Calculate(vm.ChartBars, 900, 400, indicatorSeries: full);
                Assert.AreEqual(4, layout.SmaPlots.Count);
                Assert.AreEqual(2, layout.SmaPlots.Single(p => p.Period == 4).Segments.Count);
                Assert.AreEqual(1, layout.SmaPlots.Single(p => p.Period == 5).Segments.Count);
                Assert.AreEqual(layout.PriceToY(9.5m), layout.SmaPlots.Single(p => p.Period == 4).Segments[0].Y1);
                Assert.AreEqual(layout.Candles[3].X, layout.SmaPlots.Single(p => p.Period == 4).Segments[0].X1);
                vm.StepReplayCommand.Execute(null);
                var stale = CandleLayoutCalculator.Calculate(vm.ChartBars, 900, 400, indicatorSeries: full);
                Assert.AreEqual(0, stale.SmaPlots.Count);
                var prefix = CandleLayoutCalculator.Calculate(vm.ChartBars, 900, 400, indicatorSeries: vm.IndicatorSeries);
                Assert.AreEqual(4, prefix.SmaPlots.Count); Assert.IsTrue(prefix.SmaPlots.All(p => p.Segments.Count == 0));
            }
        }
        [TestMethod]
        public void FailedCancelledAndStaleLoadsRetainIndicatorEvidenceWhileSuccessRecomputesSameSettings()
        {
            var pending = new Pending();
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), interval => new Timer(), networkSourceFactory: () => pending))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult(); Add(vm, "4");
                var settings = vm.Indicators; var series = vm.IndicatorSeries; var bars = vm.Bars;
                vm.ApplyDataRange(DataRangePreset.All); Assert.AreSame(series, vm.IndicatorSeries);
                vm.SelectedSource = vm.SourceOptions[1];
                foreach (bool cancel in new[] { false, true })
                {
                    pending = new Pending(); var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                    Assert.IsFalse(vm.CanEditIndicators); vm.Indicators[0].RemoveCommand.Execute(null);
                    if (cancel) vm.CancelLoadCommand.Execute(null);
                    pending.Done.SetException(new InvalidOperationException("fixture")); task.GetAwaiter().GetResult();
                    Assert.AreSame(settings, vm.Indicators); Assert.AreSame(series, vm.IndicatorSeries); Assert.AreSame(bars, vm.Bars);
                }
                pending = new Pending(); var oldSource = pending; var old = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                vm.SelectedTimeframe = vm.TimeframeOptions.Single(o => o.ShortLabel == "3m"); Assert.AreSame(series, vm.IndicatorSeries);
                pending = new Pending(); var latest = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(new HistoricalBarDownload(new Source().Load(pending.Request), "fixture")); latest.GetAwaiter().GetResult();
                Assert.AreSame(settings, vm.Indicators); Assert.AreEqual(3, vm.IndicatorSeries.Count); Assert.AreEqual(2, vm.IndicatorSeries[0].Values.Count);
                Assert.AreEqual(7m, vm.IndicatorSeries.Single(s => s.Period == 2).Values[1]); Assert.IsNull(vm.IndicatorSeries.Single(s => s.Period == 4).Values[1]);
                var current = vm.IndicatorSeries; oldSource.Done.SetResult(new HistoricalBarDownload(new Source().Load(oldSource.Request), "fixture")); old.GetAwaiter().GetResult();
                Assert.AreSame(current, vm.IndicatorSeries); Assert.AreSame(settings, vm.Indicators);
            }
        }
        [TestMethod]
        public void DeferredDuplicateReentryAndDisposedIndicatorEditsCannotPartiallyPublish()
        {
            var queue = new Queue<Action>(); bool delayed = false; int changed = 0;
            var vm = new HistoricalChartViewModel(p => new Source(), a => { if (delayed) queue.Enqueue(a); else a(); }, interval => new Timer());
            try
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult(); vm.IndicatorPeriodInput = "4";
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != "IndicatorSeries") return;
                    changed++; Assert.AreEqual(3, vm.Indicators.Count); Assert.AreEqual(3, vm.IndicatorSeries.Count);
                    Assert.AreEqual(9.5m, vm.IndicatorSeries.Single(x => x.Period == 4).Values[3]);
                    vm.Indicators[0].RemoveCommand.Execute(null); vm.StartReplayCommand.Execute(null); vm.LoadAsync();
                };
                delayed = true; vm.AddIndicatorCommand.Execute(null); Assert.AreEqual(2, vm.Indicators.Count);
                var callback = queue.Dequeue(); delayed = false; callback(); callback();
                Assert.AreEqual(1, changed); Assert.AreEqual("0 / 6", vm.ReplayProgress);
                delayed = true; vm.IndicatorPeriodInput = "20"; delayed = false; vm.Dispose(); queue.Dequeue()();
                Assert.AreEqual("4", vm.IndicatorPeriodInput); Assert.IsFalse(vm.AddIndicatorCommand.CanExecute(null));
                Assert.AreEqual(3, vm.Indicators.Count);
            }
            finally { delayed = false; vm.Dispose(); }
        }
        [TestMethod]
        public void ConfigurableNativeChartCrosshairUsesEachPublishedPrefixAndRemovalUpdatesLegend()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var vm = Create())
                    {
                        vm.LoadAsync().GetAwaiter().GetResult(); Add(vm, "4"); Add(vm, "5");
                        var view = new HistoricalChartView { DataContext = vm };
                        view.Measure(new Size(1100, 900)); view.Arrange(new Rect(0, 0, 1100, 900)); view.UpdateLayout();
                        var chart = Descendants<CandlestickChart>(view).Single();
                        // Generic chart component coverage remains; free indicator management is no longer a workspace feature.
                        chart.SetBinding(CandlestickChart.IndicatorSeriesProperty, new System.Windows.Data.Binding("IndicatorSeries"));
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { }));
                        Render(chart); Assert.AreSame(vm.IndicatorSeries, chart.IndicatorSeries); Assert.AreEqual(4, chart.CurrentLayout.SmaPlots.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[3].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "SMA 4: 9.5"); StringAssert.Contains(chart.CrosshairReadout, "SMA 5: N/A");
                        vm.StepReplayCommand.Execute(null); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(1, chart.CurrentLayout.Candles.Count); Assert.IsTrue(chart.CurrentLayout.SmaPlots.All(p => p.Segments.Count == 0));
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "SMA 4: N/A"); StringAssert.Contains(chart.CrosshairReadout, "SMA 5: N/A");
                        vm.ResetReplayCommand.Execute(null); vm.Indicators.Single(r => r.Settings.Period == 4).RemoveCommand.Execute(null);
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(3, chart.CurrentLayout.SmaPlots.Count); Assert.IsFalse(chart.CurrentLayout.SmaPlots.Any(p => p.Period == 4));
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[4].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "SMA 5: 9"); Assert.IsFalse(chart.CrosshairReadout.Contains("SMA 4:"));
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(20000));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        [TestMethod]
        public void ConfigurableLinesFollowPanZoomRangeAndManualScaleWithoutChangingSeries()
        {
            var bars = Enumerable.Range(0, 420).Select(i => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1),
                i < 20 ? 1000m : 100m, i < 20 ? 1000m : 100m, i < 20 ? 1000m : 100m, i < 20 ? 1000m : 100m, 0.1m)).ToArray();
            var series = new[] { SimpleMovingAverage.CalculateSeries(bars, 20), SimpleMovingAverage.CalculateSeries(bars, 50) };
            var viewport = new CandleViewport(); viewport.Update(bars);
            Assert.IsTrue(viewport.FocusRange(bars, new ChartDataRange(T, T.AddMinutes(320))));
            var focused = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(20, focused.FirstIndex); Assert.AreEqual(300, focused.Candles.Count); Assert.AreEqual(955m, focused.MaximumPrice);
            Assert.AreEqual(299, focused.SmaPlots[0].Segments.Count); Assert.AreEqual(270, focused.SmaPlots[1].Segments.Count);
            viewport.ZoomX(0.5, 0.5); viewport.PanX(-10000);
            var panned = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(0, panned.FirstIndex); Assert.AreEqual(150, panned.Candles.Count);
            Assert.AreEqual(panned.Candles[19].X, panned.SmaPlots[0].Segments[0].X1);
            viewport.ZoomY(0.5m, 0.5m); decimal min = viewport.MinimumPrice, max = viewport.MaximumPrice;
            var manual = CandleLayoutCalculator.Calculate(bars, 500, 240, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(min, manual.MinimumPrice); Assert.AreEqual(max, manual.MaximumPrice);
            Assert.AreEqual(420, series[0].Values.Count); Assert.AreEqual(100m, series[0].Values[419]);
        }
        private static void Render(CandlestickChart chart)
        {
            chart.InvalidateVisual(); chart.UpdateLayout();
            new RenderTargetBitmap((int)Math.Ceiling(chart.ActualWidth), (int)Math.Ceiling(chart.ActualHeight), 96, 96, PixelFormats.Pbgra32).Render(chart);
        }
        [TestMethod]
        public void EmaDisplayEnableDisableAndPeriodChangesLeaveEveryStrategyAndAccountFieldUnchanged()
        {
            using (var baseline = CreateReal())
            {
                baseline.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 7; i++) baseline.StepReplayCommand.Execute(null);
                foreach (string period in new[] { "3", "20", "50" })
                    using (var edited = CreateReal())
                    {
                        edited.LoadAsync().GetAwaiter().GetResult(); edited.SelectedIndicatorKind = IndicatorKind.EMA;
                        Add(edited, "4"); edited.Indicators.Single(r => r.Settings.Id == "ema-4").RemoveCommand.Execute(null);
                        Add(edited, period);
                        for (int i = 0; i < 7; i++) edited.StepReplayCommand.Execute(null);
                        Assert.AreEqual(7, edited.Decisions.Count); Assert.AreEqual(2, edited.StrategyOrders.Count); Assert.AreEqual(2, edited.Executions.Count);
                        for (int i = 0; i < 7; i++)
                        {
                            Assert.AreEqual(baseline.Decisions[i].EventSequence, edited.Decisions[i].EventSequence);
                            EqualScalars(baseline.Decisions[i].Decision, edited.Decisions[i].Decision);
                            EqualScalars(baseline.Decisions[i].Portfolio, edited.Decisions[i].Portfolio);
                        }
                        for (int i = 0; i < 2; i++)
                        {
                            EqualScalars(baseline.StrategyOrders[i].Order, edited.StrategyOrders[i].Order);
                            Assert.AreEqual(baseline.StrategyOrders[i].ScheduledTimeUtc, edited.StrategyOrders[i].ScheduledTimeUtc);
                            Assert.AreEqual(baseline.StrategyOrders[i].Status, edited.StrategyOrders[i].Status);
                            EqualScalars(baseline.Executions[i].Execution, edited.Executions[i].Execution);
                            EqualScalars(baseline.Executions[i].Transaction, edited.Executions[i].Transaction);
                        }
                        EqualScalars(baseline.Portfolio, edited.Portfolio); EqualScalars(baseline.Performance, edited.Performance);
                        Assert.AreEqual(16m, edited.Portfolio.NetPnl); Assert.AreEqual(10016m, edited.Portfolio.Equity);
                        Assert.AreEqual(0L, edited.Portfolio.PositionQuantity); Assert.AreEqual(52m, edited.Performance.MaximumDrawdown);
                        Assert.IsFalse(edited.CanEditIndicators);
                        edited.ResetReplayCommand.Execute(null); Assert.IsTrue(edited.CanEditIndicators);
                    }
            }
        }
        [TestMethod]
        public void EmaReloadFailureCancellationAndStaleCompletionKeepEvidenceAndSuccessfulTimeframeRecalculates()
        {
            var pending = new Pending();
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), interval => new Timer(), networkSourceFactory: () => pending))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                vm.SelectedIndicatorKind = IndicatorKind.EMA; Add(vm, "2"); Add(vm, "3");
                var settings = vm.Indicators; var series = vm.IndicatorSeries; var bars = vm.Bars;
                vm.ApplyDataRange(DataRangePreset.All); Assert.AreSame(series, vm.IndicatorSeries);
                vm.SelectedSource = vm.SourceOptions[1];
                foreach (bool cancel in new[] { false, true })
                {
                    pending = new Pending(); var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                    Assert.IsFalse(vm.CanEditIndicators);
                    if (cancel) vm.CancelLoadCommand.Execute(null);
                    pending.Done.SetException(new InvalidOperationException("fixture")); task.GetAwaiter().GetResult();
                    Assert.AreSame(settings, vm.Indicators); Assert.AreSame(series, vm.IndicatorSeries); Assert.AreSame(bars, vm.Bars);
                }
                pending = new Pending(); var oldSource = pending; var old = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                vm.SelectedTimeframe = vm.TimeframeOptions.Single(o => o.ShortLabel == "3m"); Assert.AreSame(series, vm.IndicatorSeries);
                pending = new Pending(); var latest = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(new HistoricalBarDownload(new Source().Load(pending.Request), "fixture")); latest.GetAwaiter().GetResult();
                Assert.AreSame(settings, vm.Indicators); Assert.AreEqual(4, vm.IndicatorSeries.Count);
                Assert.AreEqual(7m, vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.EMA && s.Period == 2).Values[1]);
                Assert.IsNull(vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.EMA && s.Period == 3).Values[1]);
                var current = vm.IndicatorSeries;
                oldSource.Done.SetResult(new HistoricalBarDownload(new Source().Load(oldSource.Request), "fixture")); old.GetAwaiter().GetResult();
                Assert.AreSame(current, vm.IndicatorSeries);
            }
        }
        [TestMethod]
        public void EmaNativeChartLegendCrosshairPrefixAndResetStayAligned()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var vm = Create())
                    {
                        vm.LoadAsync().GetAwaiter().GetResult(); vm.SelectedIndicatorKind = IndicatorKind.EMA; Add(vm, "3"); Add(vm, "5");
                        var view = new HistoricalChartView { DataContext = vm };
                        view.Measure(new Size(1100, 900)); view.Arrange(new Rect(0, 0, 1100, 900)); view.UpdateLayout();
                        var chart = Descendants<CandlestickChart>(view).Single();
                        // Generic chart component coverage remains; free indicator management is no longer a workspace feature.
                        chart.SetBinding(CandlestickChart.IndicatorSeriesProperty, new System.Windows.Data.Binding("IndicatorSeries"));
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(4, chart.CurrentLayout.SmaPlots.Count);
                        Assert.AreEqual(3, chart.CurrentLayout.SmaPlots.Single(p => p.Kind == IndicatorKind.EMA && p.Period == 3).Segments.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[3].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "EMA 3: 10"); StringAssert.Contains(chart.CrosshairReadout, "EMA 5: N/A");
                        StringAssert.Contains(chart.CrosshairReadout, "SMA 3: 9.333333333333333333333333333");
                        vm.StepReplayCommand.Execute(null); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(1, chart.CurrentLayout.Candles.Count); Assert.IsTrue(chart.CurrentLayout.SmaPlots.All(p => p.Segments.Count == 0));
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "EMA 3: N/A"); StringAssert.Contains(chart.CrosshairReadout, "EMA 5: N/A");
                        vm.ResetReplayCommand.Execute(null); vm.Indicators.Single(r => r.Settings.Id == "ema-3").RemoveCommand.Execute(null);
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(3, chart.CurrentLayout.SmaPlots.Count);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[4].X, chart.CurrentLayout.PriceTop + 8)); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "EMA 5: 9"); Assert.IsFalse(chart.CrosshairReadout.Contains("EMA 3:"));
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(20000));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        [TestMethod]
        public void EmaAndSmaPanZoomManualScaleAndRangeUseOnlyAlignedVisibleCoordinates()
        {
            var bars = Enumerable.Range(0, 420).Select(i => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), 100m, 100m, 100m, 100m, 0.1m)).ToArray();
            var series = new IIndicatorSeries[] { SimpleMovingAverage.CalculateSeries(bars, 20), ExponentialMovingAverage.CalculateSeries(bars, 20), ExponentialMovingAverage.CalculateSeries(bars, 50) };
            var viewport = new CandleViewport(); viewport.Update(bars);
            Assert.IsTrue(viewport.FocusRange(bars, new ChartDataRange(T, T.AddMinutes(320))));
            var layout = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(20, layout.FirstIndex); Assert.AreEqual(300, layout.Candles.Count); Assert.AreEqual(3, layout.SmaPlots.Count);
            Assert.AreEqual(299, layout.SmaPlots[1].Segments.Count); Assert.AreEqual(270, layout.SmaPlots[2].Segments.Count);
            viewport.ZoomX(0.5, 0.5); viewport.PanX(-10000);
            layout = CandleLayoutCalculator.Calculate(bars, 900, 400, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(0, layout.FirstIndex); Assert.AreEqual(150, layout.Candles.Count);
            Assert.AreEqual(layout.Candles[19].X, layout.SmaPlots[1].Segments[0].X1); Assert.AreEqual(layout.PriceToY(100m), layout.SmaPlots[1].Segments[0].Y1);
            viewport.ZoomY(0.5m, 0.5m); var min = viewport.MinimumPrice; var max = viewport.MaximumPrice;
            layout = CandleLayoutCalculator.Calculate(bars, 500, 240, viewport: viewport, indicatorSeries: series);
            Assert.AreEqual(min, layout.MinimumPrice); Assert.AreEqual(max, layout.MaximumPrice);
            Assert.AreEqual(420, series[1].Values.Count); Assert.AreEqual(100m, series[1].Values[419]);
        }
        private static void EqualScalars(object expected, object actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.GetType(), actual.GetType());
            foreach (var p in expected.GetType().GetProperties())
            {
                object left = p.GetValue(expected), right = p.GetValue(actual);
                // Decisions now own immutable typed evidence. Compare every nested field,
                // not reference identity, between independent runs. Never skip the evidence.
                if (left is StrategyDecisionEvidence || left is BuyAndHoldDecisionContext
                    || left is SmaCrossoverDecisionContext)
                    EqualScalars(left, right);
                else Assert.AreEqual(left, right, expected.GetType().Name + "." + p.Name);
            }
        }
        [TestMethod]
        public void MultipleRsiNativePanelsCrosshairWarmupLocksAndLastRemovalPreservePriceOverlays()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var vm = Create())
                    {
                        vm.LoadAsync().GetAwaiter().GetResult(); vm.SelectedIndicatorKind = IndicatorKind.EMA; Add(vm, "3");
                        vm.SelectedIndicatorKind = IndicatorKind.RSI; Add(vm, "2"); Add(vm, "5");
                        Assert.AreEqual(5, vm.Indicators.Count); var rsi2 = vm.Indicators.Single(r => r.Settings.Id == "rsi-2"); var color = rsi2.Color;
                        Assert.AreEqual("RSI 2", rsi2.Label); vm.IndicatorPeriodInput = "2";
                        Assert.IsFalse(vm.AddIndicatorCommand.CanExecute(null)); vm.AddIndicatorCommand.Execute(null); Assert.AreEqual(5, vm.Indicators.Count);
                        var full = vm.IndicatorSeries;
                        var view = new HistoricalChartView { DataContext = vm };
                        view.Measure(new Size(1100, 950)); view.Arrange(new Rect(0, 0, 1100, 950)); view.UpdateLayout();
                        var chart = Descendants<CandlestickChart>(view).Single();
                        // Generic chart component coverage remains; free indicator management is no longer a workspace feature.
                        chart.SetBinding(CandlestickChart.IndicatorSeriesProperty, new System.Windows.Data.Binding("IndicatorSeries"));
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(3, chart.CurrentLayout.SmaPlots.Count); Assert.AreEqual(2, chart.CurrentLayout.RsiPanel.Plots.Count);
                        Assert.IsTrue(chart.CurrentLayout.RsiPanel.Bottom - chart.CurrentLayout.RsiPanel.Top >= 60,
                            "RSI panel must retain readable height by scrolling query controls.");
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[3].X, chart.CurrentLayout.RsiPanel.ValueToY(50m))); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "RSI 2: 75"); StringAssert.Contains(chart.CrosshairReadout, "RSI 5: N/A"); StringAssert.Contains(chart.CrosshairReadout, "EMA 3: 10");
                        vm.StartReplayCommand.Execute(null); vm.PauseReplayCommand.Execute(null);
                        Assert.IsFalse(vm.CanEditIndicators); vm.SelectedIndicatorKind = IndicatorKind.SMA; Assert.AreEqual(IndicatorKind.RSI, vm.SelectedIndicatorKind);
                        rsi2.RemoveCommand.Execute(null); Assert.AreEqual(5, vm.Indicators.Count);
                        vm.StepReplayCommand.Execute(null); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.AreEqual(1, chart.CurrentLayout.Candles.Count); Assert.IsTrue(chart.CurrentLayout.RsiPanel.Plots.All(p => p.Segments.Count == 0));
                        Assert.IsNull(CandleLayoutCalculator.Calculate(vm.ChartBars, 900, 400, indicatorSeries: full).RsiPanel);
                        chart.SetCrosshair(new Point(chart.CurrentLayout.Candles[0].X, chart.CurrentLayout.RsiPanel.ValueToY(50m))); Render(chart);
                        StringAssert.Contains(chart.CrosshairReadout, "RSI 2: N/A"); StringAssert.Contains(chart.CrosshairReadout, "RSI 5: N/A");
                        Assert.IsTrue(vm.IndicatorSeries.All(s => s.Values.Count == 1)); Assert.IsNull(vm.Portfolio);
                        vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanEditIndicators);
                        rsi2.RemoveCommand.Execute(null); Add(vm, "2"); Assert.AreEqual(color, vm.Indicators.Single(r => r.Settings.Id == "rsi-2").Color);
                        foreach (var row in vm.Indicators.Where(r => r.Settings.Kind == IndicatorKind.RSI).ToArray()) row.RemoveCommand.Execute(null);
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); Render(chart);
                        Assert.IsNull(chart.CurrentLayout.RsiPanel); Assert.AreEqual(3, chart.CurrentLayout.SmaPlots.Count); Assert.AreEqual(6, chart.CurrentLayout.Candles.Count);
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(20000));
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
        [TestMethod]
        public void RsiSettingsNeverChangeFormalSmaDecisionOrderExecutionAccountOrPerformanceFields()
        {
            using (var baseline = CreateReal())
            {
                baseline.LoadAsync().GetAwaiter().GetResult(); for (int i = 0; i < 7; i++) baseline.StepReplayCommand.Execute(null);
                foreach (string period in new[] { "1", "5", "14" })
                    using (var edited = CreateReal())
                    {
                        edited.LoadAsync().GetAwaiter().GetResult(); edited.SelectedIndicatorKind = IndicatorKind.RSI; Add(edited, "3");
                        edited.Indicators.Single(r => r.Settings.Id == "rsi-3").RemoveCommand.Execute(null); Add(edited, period);
                        for (int i = 0; i < 7; i++) edited.StepReplayCommand.Execute(null);
                        Assert.AreEqual(7, edited.Decisions.Count); Assert.AreEqual(2, edited.StrategyOrders.Count); Assert.AreEqual(2, edited.Executions.Count);
                        for (int i = 0; i < 7; i++)
                        {
                            Assert.AreEqual(baseline.Decisions[i].EventSequence, edited.Decisions[i].EventSequence);
                            EqualScalars(baseline.Decisions[i].Decision, edited.Decisions[i].Decision);
                            EqualScalars(baseline.Decisions[i].Portfolio, edited.Decisions[i].Portfolio);
                        }
                        for (int i = 0; i < 2; i++)
                        {
                            EqualScalars(baseline.StrategyOrders[i].Order, edited.StrategyOrders[i].Order);
                            Assert.AreEqual(baseline.StrategyOrders[i].Status, edited.StrategyOrders[i].Status);
                            Assert.AreEqual(baseline.StrategyOrders[i].ScheduledTimeUtc, edited.StrategyOrders[i].ScheduledTimeUtc);
                            EqualScalars(baseline.Executions[i].Execution, edited.Executions[i].Execution);
                            EqualScalars(baseline.Executions[i].Transaction, edited.Executions[i].Transaction);
                        }
                        EqualScalars(baseline.Portfolio, edited.Portfolio); EqualScalars(baseline.Performance, edited.Performance);
                        Assert.AreEqual(16m, edited.Portfolio.NetPnl); Assert.AreEqual(10016m, edited.Portfolio.Equity); Assert.AreEqual(0L, edited.Portfolio.PositionQuantity);
                        Assert.IsFalse(edited.CanEditIndicators); Assert.IsTrue(edited.IndicatorSeries.All(s => s.Values.Count == 7));
                    }
            }
        }
        [TestMethod]
        public void RsiReloadFailureCancellationAndStaleSuccessPreserveEvidenceUntilOwnedSuccess()
        {
            var pending = new Pending();
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), interval => new Timer(), networkSourceFactory: () => pending))
            {
                vm.EndTimeUtc = "2026-10-01T00:06:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                vm.SelectedIndicatorKind = IndicatorKind.RSI; Add(vm, "1"); Add(vm, "2");
                var settings = vm.Indicators; var series = vm.IndicatorSeries; var bars = vm.Bars;
                vm.ApplyDataRange(DataRangePreset.All); Assert.AreSame(series, vm.IndicatorSeries); vm.SelectedSource = vm.SourceOptions[1];
                foreach (bool cancel in new[] { false, true })
                {
                    pending = new Pending(); var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000)); Assert.IsFalse(vm.CanEditIndicators);
                    if (cancel) vm.CancelLoadCommand.Execute(null);
                    pending.Done.SetException(new InvalidOperationException("fixture")); task.GetAwaiter().GetResult();
                    Assert.AreSame(settings, vm.Indicators); Assert.AreSame(series, vm.IndicatorSeries); Assert.AreSame(bars, vm.Bars);
                }
                pending = new Pending(); var oldSource = pending; var old = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                vm.SelectedTimeframe = vm.TimeframeOptions.Single(o => o.ShortLabel == "3m");
                pending = new Pending(); var latest = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(new HistoricalBarDownload(new Source().Load(pending.Request), "fixture")); latest.GetAwaiter().GetResult();
                Assert.AreSame(settings, vm.Indicators); Assert.AreEqual(4, vm.IndicatorSeries.Count);
                Assert.AreEqual(0m, vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.RSI && s.Period == 1).Values[1]);
                Assert.IsNull(vm.IndicatorSeries.Single(s => s.Kind == IndicatorKind.RSI && s.Period == 2).Values[1]);
                var current = vm.IndicatorSeries; oldSource.Done.SetResult(new HistoricalBarDownload(new Source().Load(oldSource.Request), "fixture")); old.GetAwaiter().GetResult();
                Assert.AreSame(current, vm.IndicatorSeries);
            }
        }
        private static IEnumerable<TElement> Descendants<TElement>(DependencyObject parent) where TElement : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i); if (child is TElement found) yield return found;
                foreach (var item in Descendants<TElement>(child)) yield return item;
            }
        }
        private sealed class Pending : IAsyncHistoricalBarSource
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly TaskCompletionSource<HistoricalBarDownload> Done = new TaskCompletionSource<HistoricalBarDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal HistoricalBarRequest Request;
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token)
            { Request = request; Entered.Set(); return Done.Task; }
        }
        private static void Add(HistoricalChartViewModel vm, string period)
        { vm.IndicatorPeriodInput = period; Assert.IsTrue(vm.AddIndicatorCommand.CanExecute(null)); vm.AddIndicatorCommand.Execute(null); }
        private static HistoricalChartViewModel Create()
        { var vm = new HistoricalChartViewModel(p => new Source(), a => a(), interval => new Timer()); vm.EndTimeUtc = "2026-10-01T00:06:00Z"; return vm; }
        private static HistoricalChartViewModel CreateReal()
        { var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "SIMULATED"), a => a(), interval => new Timer()); vm.UseSmaSampleCommand.Execute(null); return vm; }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
        private sealed class Source : IHistoricalBarSource
        {
            public HistoricalBarDataSet Load(HistoricalBarRequest r) => new BarResampler().Resample("fixture", r, TimeSpan.FromMinutes(1),
                new[] { 10m, 9m, 8m, 11m, 7m, 6m }.Select((c, i) => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), c, c, c, c, 0.1m)).ToArray(), T.AddDays(1));
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; } public void Stop() { IsRunning = false; } public void Dispose() { Stop(); }
        }
    }
}
