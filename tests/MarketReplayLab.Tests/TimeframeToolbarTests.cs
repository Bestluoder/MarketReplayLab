using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.ViewModels;
using MarketReplayLab.Wpf.Timing;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class TimeframeToolbarTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        private static Bar[] MinuteBars() => Enumerable.Range(0, 1440).Select(i => new Bar("BTCUSDT", T.AddMinutes(i), T.AddMinutes(i + 1), 100m, 102m, 99m, 101m, 0.1m)).ToArray();
        private static HistoricalBarDataSet Data(HistoricalBarRequest r) => new BarResampler().Resample("fixture", r, TimeSpan.FromMinutes(1), MinuteBars(), T.AddDays(1));
        private static TimeframeOption Option(HistoricalChartViewModel vm, int minutes) => vm.TimeframeOptions.Single(o => o.Interval == TimeSpan.FromMinutes(minutes));
        [TestMethod]
        public void DisplayAvailabilityExplainsEmptyBucketsAndFinerDataWithoutReloading()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => new Source(r => { calls++; return Data(r); }),
                a => a(), interval => new FakeScheduler()))
            {
                Assert.AreEqual("Load data to choose a chart view interval.", vm.DisplayTimeframeStatus);
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.DisplayTimeframe = Option(vm, 3);
                Assert.AreEqual("Loaded/run: 1m. View: 3m. Complete visible candles: 4.", vm.DisplayTimeframeStatus);
                var notifications = new List<string>();
                vm.PropertyChanged += (s, e) => notifications.Add(e.PropertyName);
                vm.StepReplayCommand.Execute(null);
                StringAssert.Contains(vm.DisplayTimeframeStatus, "No complete display candle in the published replay data");
                CollectionAssert.Contains(notifications, "DisplayTimeframeStatus");
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.AreEqual("Loaded/run: 1m. View: 3m. Complete visible candles: 1.", vm.DisplayTimeframeStatus);
                vm.ResetReplayCommand.Execute(null);
                vm.DisplayTimeframe = Option(vm, 1440);
                StringAssert.Contains(vm.DisplayTimeframeStatus, "No complete display candle in the loaded range");
                vm.SelectedTimeframe = Option(vm, 3); vm.LoadAsync().GetAwaiter().GetResult();
                var bars = vm.DisplayBars; var progress = vm.ReplayProgress;
                vm.DisplayTimeframe = Option(vm, 1);
                StringAssert.Contains(vm.DisplayTimeframeError, "Loaded/run: 3m; requested view: 1m");
                StringAssert.Contains(vm.DisplayTimeframeError, "Reset then Load finer source data");
                Assert.AreSame(bars, vm.DisplayBars); Assert.AreEqual(progress, vm.ReplayProgress);
                Assert.AreEqual(2, calls);
            }
        }
        [TestMethod]
        public void DisplayIntervalPreservesRunAndUsesOnlyPublishedCompleteBars()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => new Source(r => { calls++; return Data(r); }), a => a(), interval => new FakeScheduler()))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                var loaded = vm.Bars; var viewport = vm.ChartViewportResetToken;
                vm.DisplayTimeframe = Option(vm, 3);
                Assert.AreEqual(4, vm.DisplayBars.Count);
                Assert.AreSame(Option(vm, 1), vm.LoadedTimeframe);
                vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "buy-and-hold");
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.DisplayBars.Count);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.DisplayBars.Count);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.DisplayBars.Count);
                Assert.AreEqual(0.3m, vm.DisplayBars[0].Volume);
                Assert.AreEqual(T.AddMinutes(3), vm.DisplayBars[0].EndTimeUtc);
                var account = vm.Portfolio; var decisions = vm.Decisions;
                var published = vm.ChartBars; var performance = vm.Performance;
                vm.DisplayTimeframe = Option(vm, 1);
                Assert.AreSame(published, vm.DisplayBars);
                vm.DisplayTimeframe = Option(vm, 3);
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(decisions, vm.Decisions);
                Assert.AreSame(performance, vm.Performance); Assert.AreSame(loaded, vm.Bars);
                Assert.AreSame(viewport, vm.ChartViewportResetToken);
                Assert.AreEqual("3 / 12", vm.ReplayProgress);
                Assert.AreEqual(T.AddMinutes(3), vm.ReplayVirtualTimeUtc);
                Assert.AreEqual(1, calls);
                vm.StartReplayCommand.Execute(null);
                vm.DisplayTimeframe = Option(vm, 1);
                Assert.AreEqual(Core.Replay.ReplayState.Playing, vm.ReplayState);
                Assert.AreSame(account, vm.Portfolio);
                vm.ResetReplayCommand.Execute(null);
                vm.SelectedTimeframe = Option(vm, 3);
                vm.LoadAsync().GetAwaiter().GetResult();
                var coarse = vm.DisplayBars;
                vm.DisplayTimeframe = Option(vm, 1);
                Assert.AreSame(coarse, vm.DisplayBars);
                Assert.AreSame(Option(vm, 3), vm.DisplayTimeframe);
                Assert.IsFalse(string.IsNullOrEmpty(vm.DisplayTimeframeError));
                Assert.AreEqual(2, calls);
            }
        }
        [TestMethod]
        public void DisplaySelectionIsDispatchedRejectsReentryAndIgnoresDisposedCallback()
        {
            var queue = new Queue<Action>(); bool defer = false;
            using (var vm = new HistoricalChartViewModel(p => new Source(Data), a => { if (defer) queue.Enqueue(a); else a(); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                var original = vm.DisplayBars;
                defer = true; vm.DisplayTimeframe = Option(vm, 3);
                Assert.AreSame(original, vm.DisplayBars);
                defer = false;
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName == "DisplayBars")
                    { vm.DisplayTimeframe = Option(vm, 1); vm.StepReplayCommand.Execute(null); }
                };
                queue.Dequeue()();
                Assert.AreSame(Option(vm, 3), vm.DisplayTimeframe);
                Assert.AreEqual(4, vm.DisplayBars.Count);
                Assert.AreEqual("0 / 12", vm.ReplayProgress);
                var projected = vm.DisplayBars;
                defer = true; vm.DisplayTimeframe = Option(vm, 1);
                defer = false; vm.Dispose(); queue.Dequeue()();
                Assert.AreSame(projected, vm.DisplayBars);
                Assert.AreSame(Option(vm, 3), vm.DisplayTimeframe);
            }
        }
        [TestMethod]
        public void CatalogMapsAllFixedIntervalsAndRejectsCalendarPeriods()
        {
            CollectionAssert.AreEqual(new[] { 1d, 3d, 5d, 15d, 30d, 60d, 120d, 240d, 1440d }, FixedBarIntervalCatalog.All.Select(x => x.Interval.TotalMinutes).ToArray());
            CollectionAssert.AreEqual(new[] { "1m", "3m", "5m", "15m", "30m", "1h", "2h", "4h", "1d" }, FixedBarIntervalCatalog.All.Select(x => x.BinanceCode).ToArray());
            Assert.IsNull(FixedBarIntervalCatalog.Find(TimeSpan.FromDays(7)));
            Reject<NotSupportedException>(() => ((IList<FixedBarInterval>)FixedBarIntervalCatalog.All).Clear());
        }
        [TestMethod]
        public void EveryIntervalRequiresCompleteBucketsAndUtcDayDoesNotFabricateGaps()
        {
            int[] widths = { 1, 3, 5, 15, 30, 60, 120, 240, 1440 };
            int[] counts = { 1440, 480, 288, 96, 48, 24, 12, 6, 1 };
            decimal[] volumes = { 0.1m, 0.3m, 0.5m, 1.5m, 3m, 6m, 12m, 24m, 144m };
            for (int i = 0; i < widths.Length; i++)
            {
                var request = new HistoricalBarRequest("BTCUSDT", T, T.AddDays(1), TimeSpan.FromMinutes(widths[i]));
                var d = Data(request);
                Assert.AreEqual(counts[i], d.Bars.Count); Assert.AreEqual(volumes[i], d.Bars[0].Volume);
                Assert.AreEqual(T, d.Bars[0].StartTimeUtc); Assert.AreEqual(T.AddDays(1), d.Bars.Last().EndTimeUtc);
                Reject<ArgumentException>(() => new BarResampler().Resample("fixture", request, TimeSpan.FromMinutes(1), MinuteBars().Where((b, n) => n != 17).ToArray(), T.AddDays(1)));
            }
            var partial = Data(new HistoricalBarRequest("BTCUSDT", T.AddMinutes(1), T.AddMinutes(61), TimeSpan.FromMinutes(30)));
            Assert.AreEqual(1, partial.Bars.Count); Assert.AreEqual(T.AddMinutes(30), partial.Bars[0].StartTimeUtc);
            Assert.IsTrue(partial.SkippedLeadingPartialBucket && partial.SkippedTrailingPartialBucket);
        }
        [TestMethod]
        public void ToolbarStagesBeforeLoadThenAtomicallyReloadsOwnedRangeAndLocksDuringRun()
        {
            int calls = 0; HistoricalBarRequest captured = null;
            using (var vm = new HistoricalChartViewModel(p => new Source(r => { calls++; captured = r; return Data(r); }), a => a()))
            {
                vm.EndTimeUtc = "2026-10-02T00:00:00Z";
                vm.SwitchTimeframeAsync(Option(vm, 15)).GetAwaiter().GetResult(); Assert.AreEqual(0, calls);
                Assert.IsNull(vm.LoadedTimeframe); Assert.AreEqual(TimeSpan.FromMinutes(15), vm.SelectedTimeframe.Interval);
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreEqual(96, vm.Bars.Count);
                var old = vm.Bars; var oldSma = vm.FastSma;
                vm.Symbol = "EDITED"; vm.EndTimeUtc = "invalid";
                vm.SwitchTimeframeAsync(Option(vm, 30)).GetAwaiter().GetResult();
                Assert.AreEqual("BTCUSDT", captured.Symbol); Assert.AreEqual(T.AddDays(1), captured.EndTimeUtc);
                Assert.AreEqual(48, vm.Bars.Count); Assert.AreNotSame(old, vm.Bars); Assert.AreNotSame(oldSma, vm.FastSma);
                Assert.IsTrue(Option(vm, 30).IsLoaded); Assert.IsFalse(Option(vm, 15).IsLoaded);
                Assert.AreEqual("30m", vm.LoadedTimeframeLabel);
                CollectionAssert.AreEqual(new[] { "1m", "5m", "15m", "30m", "1h", "4h", "1D" }, vm.QuickTimeframes.Select(o => o.ShortLabel).ToArray());
                vm.StepReplayCommand.Execute(null); Assert.IsFalse(vm.CanSwitchTimeframe);
                vm.SwitchTimeframeAsync(Option(vm, 60)).GetAwaiter().GetResult(); Assert.AreEqual(2, calls); Assert.AreEqual("1 / 48", vm.ReplayProgress);
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanSwitchTimeframe);
            }
        }
        [TestMethod]
        public void RapidSwitchCancelsOldAndLateSuccessCannotReplaceLatestOrItsHighlight()
        {
            var first = new Pending(); var second = new Pending(); int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => new Source(Data), a => a(), networkSourceFactory: () => Interlocked.Increment(ref calls) == 1 ? first : second))
            {
                vm.EndTimeUtc = "2026-10-02T00:00:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                // Establish a successfully loaded network dataset without real HTTP.
                vm.SelectedSource = vm.SourceOptions[1]; var initial = vm.LoadAsync(); Assert.IsTrue(first.Entered.Wait(5000));
                first.Done.SetResult(new HistoricalBarDownload(Data(first.Request), "unit")); initial.GetAwaiter().GetResult();
                var old = vm.Bars; first = new Pending(); calls = 0;
                var a = vm.SwitchTimeframeAsync(Option(vm, 15)); Assert.IsTrue(first.Entered.Wait(5000));
                Assert.AreSame(old, vm.Bars); Assert.IsTrue(Option(vm, 1).IsLoaded); Assert.IsTrue(vm.CanSwitchTimeframe);
                var b = vm.SwitchTimeframeAsync(Option(vm, 30)); Assert.IsTrue(second.Entered.Wait(5000)); Assert.IsTrue(first.Token.IsCancellationRequested);
                second.Done.SetResult(new HistoricalBarDownload(Data(second.Request), "unit")); b.GetAwaiter().GetResult();
                first.Done.SetResult(new HistoricalBarDownload(Data(first.Request), "unit")); a.GetAwaiter().GetResult();
                Assert.AreEqual(48, vm.Bars.Count); Assert.IsTrue(Option(vm, 30).IsLoaded); Assert.AreSame(Option(vm, 30), vm.ToolbarTimeframe);
                Assert.IsNull(vm.ErrorMessage);
            }
        }
        [TestMethod]
        public void FailedOrCancelledSwitchPreservesBarsSmaViewportAndRestoresSelection()
        {
            Pending current = new Pending();
            using (var vm = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => current))
            {
                vm.EndTimeUtc = "2026-10-02T00:00:00Z"; vm.SelectedSource = vm.SourceOptions[1];
                var initial = vm.LoadAsync(); Assert.IsTrue(current.Entered.Wait(5000)); current.Done.SetResult(new HistoricalBarDownload(Data(current.Request), "unit")); initial.GetAwaiter().GetResult();
                var bars = vm.Bars; var sma = vm.FastSma; var viewport = vm.ChartViewportResetToken;
                foreach (bool cancel in new[] { false, true })
                {
                    current = new Pending(); var task = vm.SwitchTimeframeAsync(Option(vm, 120)); Assert.IsTrue(current.Entered.Wait(5000));
                    if (cancel) { vm.CancelLoadCommand.Execute(null); current.Done.SetCanceled(); }
                    else current.Done.SetException(new ArgumentException("misaligned"));
                    task.GetAwaiter().GetResult();
                    Assert.AreSame(bars, vm.Bars); Assert.AreSame(sma, vm.FastSma); Assert.AreSame(viewport, vm.ChartViewportResetToken);
                    Assert.AreSame(Option(vm, 1), vm.ToolbarTimeframe); Assert.IsTrue(Option(vm, 1).IsLoaded);
                    Assert.AreEqual(cancel ? "Cancelled" : "Error", vm.LoadStatus);
                }
            }
        }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
        [TestMethod]
        public void ProgrammaticSampleStagingNotifiesToolbarWithoutReloadingOldChart()
        {
            using (var vm = new HistoricalChartViewModel(p => new Source(Data), a => a()))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars; int toolbarChanges = 0;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "ToolbarTimeframe") toolbarChanges++; };
                vm.UseSmaSampleCommand.Execute(null);
                Assert.AreEqual(1, toolbarChanges); Assert.AreSame(Option(vm, 3), vm.ToolbarTimeframe);
                Assert.AreSame(bars, vm.Bars); Assert.IsTrue(Option(vm, 1).IsLoaded); Assert.IsFalse(vm.IsLoading);
            }
        }
        [TestMethod]
        public void UnalignedToolbarRangeRejectsBeforeSourceAndRestoresLoadedSelection()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => new Source(r => { calls++; return Data(r); }), a => a()))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars;
                vm.SwitchTimeframeAsync(Option(vm, 15)).GetAwaiter().GetResult();
                Assert.AreEqual(1, calls); Assert.AreSame(bars, vm.Bars); Assert.AreEqual(12, vm.Bars.Count);
                Assert.AreEqual("Error", vm.LoadStatus); Assert.AreSame(Option(vm, 1), vm.ToolbarTimeframe);
                Assert.IsTrue(Option(vm, 1).IsLoaded); Assert.IsFalse(vm.IsLoading);
            }
        }
        [TestMethod]
        public void DeferredDuplicateDispatcherClicksAndNotificationReentryCannotPublishOldInterval()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false; var pending = new Pending();
            var oldPending = new Pending(); var newPending = new Pending();
            Action<Action> dispatch = a => { if (defer) queue.Enqueue(a); else a(); };
            using (var vm = new HistoricalChartViewModel(p => new Source(Data), dispatch, networkSourceFactory: () =>
                new Routing((r, t) => (r.TargetInterval == TimeSpan.FromMinutes(1) ? pending : r.TargetInterval == TimeSpan.FromMinutes(15) ? oldPending : newPending).LoadAsync(r, t))))
            {
                vm.EndTimeUtc = "2026-10-02T00:00:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                vm.SelectedSource = vm.SourceOptions[1]; var initial = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(new HistoricalBarDownload(Data(pending.Request), "unit")); initial.GetAwaiter().GetResult();
                defer = true;
                var old = vm.SwitchTimeframeAsync(Option(vm, 15)); var newest = vm.SwitchTimeframeAsync(Option(vm, 30));
                Action a; Assert.IsTrue(queue.TryDequeue(out a)); a(); a(); // first capture exactly once
                Assert.IsTrue(queue.TryDequeue(out a)); a(); a(); // second capture cancels first, before workers can publish
                Assert.IsTrue(newPending.Entered.Wait(5000));
                Assert.AreEqual(TimeSpan.FromMinutes(30), newPending.Request.TargetInterval);
                // Binding notifications may attempt another selection; it must be rejected synchronously.
                defer = false;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "LoadedTimeframe") vm.SwitchTimeframeAsync(Option(vm, 240)); };
                newPending.Done.SetResult(new HistoricalBarDownload(Data(newPending.Request), "unit"));
                oldPending.Done.SetException(new InvalidOperationException("stale error"));
                Pump(queue, Task.WhenAll(old, newest));
                Assert.AreEqual(48, vm.Bars.Count); Assert.AreSame(Option(vm, 30), vm.LoadedTimeframe);
            }
        }
        [TestMethod]
        public void ComparisonSurvivesFailureAndSuccessClearsItWhileRunStatesLockToolbar()
        {
            bool fail = false;
            using (var vm = new HistoricalChartViewModel(p => new Source(r => fail ? throw new InvalidOperationException("fixture failure") : Data(r)), a => a(), interval => new FakeScheduler()))
            {
                vm.EndTimeUtc = "2026-10-01T04:00:00Z"; vm.LoadAsync().GetAwaiter().GetResult();
                vm.CompareStrategiesAsync().GetAwaiter().GetResult(); var comparison = vm.ComparisonResults;
                Assert.AreEqual(2, comparison.Count);
                fail = true; vm.SwitchTimeframeAsync(Option(vm, 30)).GetAwaiter().GetResult(); Assert.AreSame(comparison, vm.ComparisonResults);
                fail = false; vm.SwitchTimeframeAsync(Option(vm, 60)).GetAwaiter().GetResult(); Assert.AreEqual(0, vm.ComparisonResults.Count);
                vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "buy-and-hold");
                vm.StartReplayCommand.Execute(null); Assert.IsFalse(vm.CanSwitchTimeframe);
                vm.PauseReplayCommand.Execute(null); Assert.IsFalse(vm.CanSwitchTimeframe);
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                Assert.IsFalse(vm.CanSwitchTimeframe); // Completed run settings still locked
                var account = vm.Portfolio; var decisions = vm.Decisions; vm.SelectedDecision = decisions[0]; var inspected = vm.InspectedBar;
                vm.SwitchTimeframeAsync(Option(vm, 15)).GetAwaiter().GetResult();
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(decisions, vm.Decisions); Assert.AreSame(inspected, vm.InspectedBar);
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanSwitchTimeframe);
            }
        }
        [TestMethod]
        public void CalendarDisplayUsesOnlyCompletedPublishedBucketsAndPreservesDailyRun()
        {
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var days = Enumerable.Range(0, 31).Select(i => new Bar("BTCUSDT", start.AddDays(i),
                start.AddDays(i + 1), 100m, 102m, 99m, 101m, 0.1m)).ToList().AsReadOnly();
            using (var vm = new HistoricalChartViewModel(p => new Source(r =>
                new BarResampler().Resample("fixture", r, TimeSpan.FromDays(1), days, start)),
                a => a(), interval => new FakeScheduler()))
            {
                vm.StartTimeUtc = "2026-10-01T00:00:00Z"; vm.EndTimeUtc = "2026-11-01T00:00:00Z";
                vm.SelectedTimeframe = Option(vm, 1440); vm.LoadAsync().GetAwaiter().GetResult();
                var loaded = vm.Bars;
                var month = vm.TimeframeOptions.Single(o => o.CandleInterval.Kind == BarIntervalKind.UtcMonth);
                var week = vm.TimeframeOptions.Single(o => o.CandleInterval.Kind == BarIntervalKind.UtcWeek);
                vm.DisplayTimeframe = month;
                Assert.IsNull(vm.DisplayTimeframeError); Assert.AreEqual(1, vm.DisplayBars.Count);
                Assert.AreEqual(3.1m, vm.DisplayBars[0].Volume);
                vm.DisplayTimeframe = week;
                Assert.AreEqual(3, vm.DisplayBars.Count);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 5, 0, 0, 0, TimeSpan.Zero), vm.DisplayBars[0].StartTimeUtc);
                Assert.AreEqual(0.7m, vm.DisplayBars[0].Volume);
                vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "buy-and-hold");
                for (int i = 0; i < 10; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.DisplayBars.Count);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.DisplayBars.Count);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 12, 0, 0, 0, TimeSpan.Zero), vm.DisplayBars[0].EndTimeUtc);
                var account = vm.Portfolio; var decisions = vm.Decisions; var progress = vm.ReplayProgress;
                vm.DisplayTimeframe = month;
                Assert.AreEqual(0, vm.DisplayBars.Count);
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(decisions, vm.Decisions);
                Assert.AreEqual(progress, vm.ReplayProgress); Assert.AreSame(loaded, vm.Bars);
                Assert.AreSame(Option(vm, 1440), vm.LoadedTimeframe);
                for (int i = 11; i < 30; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.DisplayBars.Count);
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.DisplayBars.Count);
                Assert.AreEqual(100m, vm.DisplayBars[0].Open); Assert.AreEqual(102m, vm.DisplayBars[0].High);
                Assert.AreEqual(99m, vm.DisplayBars[0].Low); Assert.AreEqual(101m, vm.DisplayBars[0].Close);
                Assert.AreEqual(3.1m, vm.DisplayBars[0].Volume);
                Assert.AreEqual(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero), vm.DisplayBars[0].EndTimeUtc);
            }
        }
        private static void Pump(ConcurrentQueue<Action> queue, Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!task.IsCompleted && DateTime.UtcNow < until) { Action a; if (queue.TryDequeue(out a)) { a(); a(); } else Thread.Yield(); }
            Assert.IsTrue(task.IsCompleted); task.GetAwaiter().GetResult();
        }
        private sealed class FakeScheduler : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
        }
        private sealed class Routing : IAsyncHistoricalBarSource
        {
            private readonly Func<HistoricalBarRequest, CancellationToken, Task<HistoricalBarDownload>> load;
            internal Routing(Func<HistoricalBarRequest, CancellationToken, Task<HistoricalBarDownload>> load) { this.load = load; }
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token) => load(request, token);
        }
        private sealed class Source : IHistoricalBarSource
        {
            private readonly Func<HistoricalBarRequest, HistoricalBarDataSet> load;
            internal Source(Func<HistoricalBarRequest, HistoricalBarDataSet> load) { this.load = load; }
            public HistoricalBarDataSet Load(HistoricalBarRequest request) => load(request);
        }
        private sealed class Pending : IAsyncHistoricalBarSource
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly TaskCompletionSource<HistoricalBarDownload> Done = new TaskCompletionSource<HistoricalBarDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal HistoricalBarRequest Request; internal CancellationToken Token;
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token)
            { Request = request; Token = token; Entered.Set(); return Done.Task; }
        }
    }
}
