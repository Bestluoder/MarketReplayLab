using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.Views;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class DataRangeTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
        [TestMethod]
        public void CalendarMonthsLeapYearsAndYtdUseUtcAnchorNotLocalDst()
        {
            var march = new DateTimeOffset(2024, 3, 31, 0, 0, 0, TimeSpan.Zero);
            Assert.AreEqual(new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero), UtcDataRangeCalculator.Calculate(DataRangePreset.OneMonth, march, Minute).StartTimeUtc);
            Assert.AreEqual(new DateTimeOffset(2023, 12, 31, 0, 0, 0, TimeSpan.Zero), UtcDataRangeCalculator.Calculate(DataRangePreset.ThreeMonths, march, Minute).StartTimeUtc);
            Assert.AreEqual(new DateTimeOffset(2023, 9, 30, 0, 0, 0, TimeSpan.Zero), UtcDataRangeCalculator.Calculate(DataRangePreset.SixMonths, march, Minute).StartTimeUtc);
            Assert.AreEqual(T, UtcDataRangeCalculator.Calculate(DataRangePreset.YearToDate, march, Minute).StartTimeUtc);
            var leap = new DateTimeOffset(2024, 2, 29, 0, 0, 0, TimeSpan.Zero);
            Assert.AreEqual(new DateTimeOffset(2023, 2, 28, 0, 0, 0, TimeSpan.Zero), UtcDataRangeCalculator.Calculate(DataRangePreset.OneYear, leap, Minute).StartTimeUtc);
            Assert.AreEqual(new DateTimeOffset(2019, 2, 28, 0, 0, 0, TimeSpan.Zero), UtcDataRangeCalculator.Calculate(DataRangePreset.FiveYears, leap, Minute).StartTimeUtc);
            var dst = new DateTimeOffset(2024, 3, 10, 3, 30, 0, TimeSpan.FromHours(-4));
            var day = UtcDataRangeCalculator.Calculate(DataRangePreset.OneDay, dst, Minute);
            Assert.AreEqual(new DateTimeOffset(2024, 3, 9, 7, 30, 0, TimeSpan.Zero), day.StartTimeUtc);
            Assert.AreEqual(1440L, day.EstimatedBars); Assert.AreEqual(TimeSpan.Zero, day.EndTimeUtc.Offset);
        }
        [TestMethod]
        public void AlignmentEstimatesAndLargeWarningAreExactWithoutOverflowOrInvalidPublication()
        {
            var year = UtcDataRangeCalculator.Calculate(DataRangePreset.OneYear, T, Minute);
            Assert.AreEqual(525600L, year.EstimatedBars); Assert.IsTrue(year.IsLargeRequest);
            Assert.AreEqual(100000L, UtcDataRangeCalculator.LargeRequestThreshold);
            Assert.IsFalse(UtcDataRangeCalculator.Estimate(T, T.AddMinutes(99999), Minute).IsLargeRequest);
            Assert.IsTrue(UtcDataRangeCalculator.Estimate(T, T.AddMinutes(100000), Minute).IsLargeRequest);
            var aligned = UtcDataRangeCalculator.Calculate(DataRangePreset.FiveDays, T.AddDays(6).AddMinutes(7), TimeSpan.FromMinutes(15));
            Assert.AreEqual(T.AddDays(1), aligned.StartTimeUtc); Assert.AreEqual(T.AddDays(6), aligned.EndTimeUtc); Assert.AreEqual(480L, aligned.EstimatedBars);
            Reject<ArgumentException>(() => UtcDataRangeCalculator.Calculate(DataRangePreset.YearToDate, T, Minute));
            Reject<ArgumentOutOfRangeException>(() => UtcDataRangeCalculator.Calculate(DataRangePreset.FiveYears, DateTimeOffset.MinValue, Minute));
            Reject<ArgumentOutOfRangeException>(() => UtcDataRangeCalculator.Estimate(T, T.AddDays(1), TimeSpan.Zero));
            Reject<ArgumentException>(() => UtcDataRangeCalculator.Estimate(T.AddTicks(1), T.AddMinutes(1), Minute));
            Assert.AreEqual(3155378975999999999L, UtcDataRangeCalculator.Estimate(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, TimeSpan.FromTicks(1)).EstimatedBars);
        }
        [TestMethod]
        public void PresetsNeverLoadAndInvalidInputDoesNotPartiallyChangeUi()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => { calls++; return new Source(); }, a => a()))
            {
                Assert.IsFalse(vm.RangeOptions.Single(o => o.Preset == DataRangePreset.All).SelectCommand.CanExecute(null));
                vm.EndTimeUtc = "2024-01-01T00:00:00Z";
                vm.ApplyDataRange(DataRangePreset.OneYear);
                Assert.AreEqual("2023-01-01T00:00:00Z", vm.StartTimeUtc); Assert.AreEqual(525600L, vm.EstimatedBars);
                Assert.IsTrue(vm.IsLargeRequest); Assert.AreEqual(0, calls); Assert.AreEqual("Load required", vm.RangeCoverageMessage);
                var start = vm.StartTimeUtc; var end = vm.EndTimeUtc; var count = vm.EstimatedBars;
                vm.ApplyDataRange(DataRangePreset.YearToDate);
                Assert.AreEqual(start, vm.StartTimeUtc); Assert.AreEqual(end, vm.EndTimeUtc); Assert.AreEqual(count, vm.EstimatedBars); Assert.IsNotNull(vm.RangeErrorMessage);
            }
        }
        [TestMethod]
        public void CoveredRangeFocusAllAndUncoveredRangePreserveLoadedEvidenceAndIntervalIsOrthogonal()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => { calls++; return new Source(); }, a => a()))
            {
                vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-01-06T00:00:00Z";
                vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars; var sma = vm.FastSma;
                vm.ApplyDataRange(DataRangePreset.OneDay);
                Assert.AreEqual(1440L, vm.EstimatedBars); Assert.IsNotNull(vm.ChartRange);
                Assert.AreEqual(T.AddDays(4), vm.ChartRange.StartTimeUtc); Assert.AreSame(bars, vm.Bars); Assert.AreSame(sma, vm.FastSma);
                var focused = vm.ChartRange;
                vm.ApplyDataRange(DataRangePreset.OneYear);
                Assert.AreSame(focused, vm.ChartRange); Assert.AreEqual("Load required", vm.RangeCoverageMessage); Assert.AreEqual(1, calls);
                string start = vm.StartTimeUtc, end = vm.EndTimeUtc;
                vm.SwitchTimeframeAsync(vm.TimeframeOptions.Single(o => o.ShortLabel == "1h")).GetAwaiter().GetResult();
                Assert.AreEqual(start, vm.StartTimeUtc); Assert.AreEqual(end, vm.EndTimeUtc); Assert.AreEqual(8760L, vm.EstimatedBars); Assert.AreEqual(1, calls);
                vm.SelectedTimeframe = vm.TimeframeOptions[0]; vm.ApplyDataRange(DataRangePreset.All);
                Assert.AreEqual(T, vm.ChartRange.StartTimeUtc); Assert.AreEqual(T.AddDays(5), vm.ChartRange.EndTimeUtc);
                Assert.AreEqual(7200L, vm.EstimatedBars); Assert.AreEqual(1, calls);
                vm.StepReplayCommand.Execute(null); Assert.IsFalse(vm.CanSelectDataRange);
                start = vm.StartTimeUtc; vm.ApplyDataRange(DataRangePreset.OneMonth); Assert.AreEqual(start, vm.StartTimeUtc);
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanSelectDataRange);
            }
        }
        [TestMethod]
        public void ViewportFocusCapsGlyphsAndLeavesEarlierLoadedBarsReachable()
        {
            var bars = Source.Bars(); var viewport = new CandleViewport(); viewport.Update(bars);
            Assert.IsTrue(viewport.FocusRange(bars, new ChartDataRange(T.AddDays(1), T.AddDays(2))));
            Assert.AreEqual(2580, viewport.FirstIndex); Assert.AreEqual(300, viewport.VisibleCount);
            viewport.PanX(-10000); Assert.AreEqual(0, viewport.FirstIndex);
            viewport.ZoomX(0.5, 0.5); Assert.AreEqual(150, viewport.VisibleCount);
            int first = viewport.FirstIndex;
            Assert.IsFalse(viewport.FocusRange(bars, new ChartDataRange(T.AddDays(-1), T.AddDays(1)))); Assert.AreEqual(first, viewport.FirstIndex);
        }
        [TestMethod]
        public void InvalidCalendarBoundsAreAtomicAndAllIsNotAnUnknownProviderExtent()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a()))
            {
                vm.EndTimeUtc = "0001-01-01T00:00:00Z";
                string start = vm.StartTimeUtc, end = vm.EndTimeUtc; var count = vm.EstimatedBars;
                vm.ApplyDataRange(DataRangePreset.FiveYears);
                Assert.AreEqual(start, vm.StartTimeUtc); Assert.AreEqual(end, vm.EndTimeUtc); Assert.AreEqual(count, vm.EstimatedBars);
                Assert.IsNotNull(vm.RangeErrorMessage);
                vm.ApplyDataRange(DataRangePreset.All); Assert.IsNull(vm.ChartRange); Assert.IsNotNull(vm.RangeErrorMessage);
                var all = new ChartDataRange(T, T.AddMinutes(3)); var viewport = new CandleViewport();
                var gap = new[] { Source.Bars()[0], Source.Bars()[2] }; viewport.Update(gap);
                Assert.IsFalse(viewport.FocusRange(gap, all)); Assert.AreEqual(2, viewport.VisibleCount);
            }
        }
        [TestMethod]
        public void DelayedDuplicateAndReentrantRangeCallbacksPublishOneCompleteStateWithoutLoading()
        {
            bool delayed = false; var queue = new Queue<Action>(); int calls = 0, notices = 0;
            using (var vm = new HistoricalChartViewModel(p => { calls++; return new Source(); }, a => { if (delayed) queue.Enqueue(a); else a(); }))
            {
                vm.EndTimeUtc = "2024-01-01T00:00:00Z";
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != "StartTimeUtc") return;
                    notices++; Assert.AreEqual("2023-01-01T00:00:00Z", vm.StartTimeUtc);
                    Assert.AreEqual(525600L, vm.EstimatedBars); Assert.IsTrue(vm.IsLargeRequest);
                    vm.ApplyDataRange(DataRangePreset.OneDay); vm.LoadAsync();
                };
                delayed = true; var before = vm.StartTimeUtc; vm.ApplyDataRange(DataRangePreset.OneYear);
                Assert.AreEqual(before, vm.StartTimeUtc); var callback = queue.Dequeue(); delayed = false;
                callback(); callback(); Assert.AreEqual(1, notices); Assert.AreEqual(0, calls);
                Assert.AreEqual("2023-01-01T00:00:00Z", vm.StartTimeUtc);
            }
        }
        [TestMethod]
        public void CancelFailureAndStaleLoadsRetainFocusAndActualRangeUntilOwnedSuccess()
        {
            var pending = new Pending();
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), networkSourceFactory: () => pending))
            {
                vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-01-06T00:00:00Z";
                vm.LoadAsync().GetAwaiter().GetResult(); vm.ApplyDataRange(DataRangePreset.OneDay);
                var bars = vm.Bars; var focus = vm.ChartRange; var sma = vm.FastSma; var reset = vm.ChartViewportResetToken;
                vm.SelectedSource = vm.SourceOptions[1];
                foreach (bool cancel in new[] { false, true })
                {
                    pending = new Pending(); var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                    Assert.IsFalse(vm.CanSelectDataRange); var staged = vm.StartTimeUtc; vm.ApplyDataRange(DataRangePreset.OneMonth); Assert.AreEqual(staged, vm.StartTimeUtc);
                    if (cancel) vm.CancelLoadCommand.Execute(null);
                    pending.Done.SetException(new InvalidOperationException("offline fixture")); task.GetAwaiter().GetResult();
                    Assert.AreSame(bars, vm.Bars); Assert.AreSame(sma, vm.FastSma); Assert.AreSame(focus, vm.ChartRange);
                    Assert.AreSame(reset, vm.ChartViewportResetToken); Assert.AreEqual(T, vm.ActualStart); Assert.AreEqual(T.AddDays(5), vm.ActualEnd);
                    Assert.AreEqual(cancel ? "Cancelled" : "Error", vm.LoadStatus);
                }
                pending = new Pending(); var oldSource = pending; var old = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending = new Pending(); var latest = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                Assert.IsTrue(oldSource.Token.IsCancellationRequested);
                pending.Done.SetResult(new HistoricalBarDownload(new Source().Load(pending.Request), "fixture")); latest.GetAwaiter().GetResult();
                var newBars = vm.Bars; var newReset = vm.ChartViewportResetToken;
                oldSource.Done.SetResult(new HistoricalBarDownload(new Source().Load(oldSource.Request), "fixture")); old.GetAwaiter().GetResult();
                Assert.AreSame(newBars, vm.Bars); Assert.AreSame(newReset, vm.ChartViewportResetToken); Assert.IsNull(vm.ChartRange);
                Assert.AreEqual(T.AddDays(4), vm.ActualStart); Assert.AreEqual(1440, vm.LoadedBarCount);
            }
        }
        [TestMethod]
        public void PendingExplicitRangeLoadIsCancelledByIntervalStagingWithoutAnotherRequest()
        {
            int calls = 0; var pending = new Pending();
            using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), networkSourceFactory: () => { calls++; return pending; }))
            {
                vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-01-06T00:00:00Z";
                vm.LoadAsync().GetAwaiter().GetResult(); vm.ApplyDataRange(DataRangePreset.OneDay);
                var bars = vm.Bars; var focus = vm.ChartRange; string start = vm.StartTimeUtc, end = vm.EndTimeUtc;
                vm.SelectedSource = vm.SourceOptions[1]; var load = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                vm.SwitchTimeframeAsync(vm.TimeframeOptions.Single(o => o.ShortLabel == "15m")).GetAwaiter().GetResult();
                Assert.IsTrue(pending.Token.IsCancellationRequested); Assert.AreEqual(96L, vm.EstimatedBars);
                vm.SwitchTimeframeAsync(vm.TimeframeOptions.Single(o => o.ShortLabel == "30m")).GetAwaiter().GetResult();
                Assert.AreEqual(48L, vm.EstimatedBars); Assert.AreEqual(start, vm.StartTimeUtc); Assert.AreEqual(end, vm.EndTimeUtc);
                pending.Done.SetResult(new HistoricalBarDownload(new Source().Load(pending.Request), "fixture")); load.GetAwaiter().GetResult();
                Assert.AreEqual(1, calls); Assert.AreSame(bars, vm.Bars); Assert.AreSame(focus, vm.ChartRange);
                Assert.AreEqual("30m", vm.ToolbarTimeframe.ShortLabel); Assert.AreEqual("1m", vm.LoadedTimeframeLabel);
                Assert.AreEqual("Cancelled", vm.LoadStatus); Assert.AreEqual("Load required", vm.RangeCoverageMessage);
            }
        }
        [TestMethod]
        public void PlayingPausedAndCompletedLockPresetsAndFailedReloadPreservesRunEvidence()
        {
            bool fail = false;
            using (var vm = new HistoricalChartViewModel(p => fail ? throw new InvalidOperationException("fixture") : new Source(), a => a(), interval => new Timer()))
            {
                vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-01-01T00:03:00Z";
                vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "buy-and-hold"); vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null); Assert.IsFalse(vm.CanSelectDataRange);
                vm.PauseReplayCommand.Execute(null); Assert.IsFalse(vm.CanSelectDataRange);
                for (int i = 0; i < 3; i++) vm.StepReplayCommand.Execute(null);
                Assert.IsFalse(vm.CanSelectDataRange); vm.SelectedDecision = vm.Decisions[0];
                var account = vm.Portfolio; var decisions = vm.Decisions; var inspected = vm.InspectedBar; var actual = vm.ActualEnd;
                string start = vm.StartTimeUtc; vm.ApplyDataRange(DataRangePreset.OneYear); Assert.AreEqual(start, vm.StartTimeUtc);
                fail = true; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(decisions, vm.Decisions); Assert.AreSame(inspected, vm.InspectedBar);
                Assert.AreEqual(actual, vm.ActualEnd); Assert.AreEqual("3 / 3", vm.ReplayProgress);
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanSelectDataRange);
            }
        }
        [TestMethod]
        public void ActualRangeBindingFocusesNativeChartWithoutChangingOriginalBarsOrSma()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var vm = new HistoricalChartViewModel(p => new Source(), a => a(), interval => new Timer()))
                    {
                        vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-01-06T00:00:00Z";
                        vm.LoadAsync().GetAwaiter().GetResult(); vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "sma-crossover"); var view = new HistoricalChartView { DataContext = vm };
                        view.Measure(new Size(1100, 850)); view.Arrange(new Rect(0, 0, 1100, 850)); view.UpdateLayout();
                        vm.EndTimeUtc = "2024-01-03T00:00:00Z"; vm.ApplyDataRange(DataRangePreset.OneDay);
                        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { })); view.UpdateLayout();
                        var chart = Descendants<CandlestickChart>(view).Single();
                        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(1100, 850, 96, 96, PixelFormats.Pbgra32); image.Render(view);
                        Assert.AreSame(vm.ChartRange, chart.DataRange); Assert.AreSame(vm.Bars, chart.Bars);
                        Assert.AreEqual(2580, chart.CurrentLayout.FirstIndex); Assert.AreEqual(300, chart.CurrentLayout.Candles.Count);
                        Assert.AreSame(vm.FastSma, chart.IndicatorSeries.First(s => s.Period == 2)); Assert.IsTrue(chart.ActualHeight >= 120);
                    }
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.IsTrue(thread.Join(20000));
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        private static IEnumerable<TElement> Descendants<TElement>(DependencyObject parent) where TElement : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i); if (child is TElement found) yield return found;
                foreach (var item in Descendants<TElement>(child)) yield return item;
            }
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; } public void Stop() { IsRunning = false; } public void Dispose() { Stop(); }
        }
        private sealed class Pending : IAsyncHistoricalBarSource
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly TaskCompletionSource<HistoricalBarDownload> Done = new TaskCompletionSource<HistoricalBarDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal HistoricalBarRequest Request; internal CancellationToken Token;
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token)
            { Request = request; Token = token; Entered.Set(); return Done.Task; }
        }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
        private sealed class Source : IHistoricalBarSource
        {
            internal static Bar[] Bars() => Enumerable.Range(0, 7200).Select(i => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), 100m, 102m, 99m, 101m, 0.1m)).ToArray();
            public HistoricalBarDataSet Load(HistoricalBarRequest request) => new BarResampler().Resample("fixture", request, Minute, Bars(), T.AddDays(5));
        }
    }
}
