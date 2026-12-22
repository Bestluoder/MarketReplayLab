using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalComparisonViewModelTests
    {
        [TestMethod]
        public void RealComparisonKeepsRegistryOrderAndSingleStrategyRunCompletelyUnchanged()
        {
            using (var vm = Create())
            {
                Assert.IsFalse(vm.CompareStrategiesCommand.CanExecute(null));
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[3];
                var portfolio = vm.Portfolio; var performance = vm.Performance; var bars = vm.ChartBars;
                var decisions = vm.Decisions; var orders = vm.StrategyOrders; var executions = vm.Executions;
                var markers = vm.ChartMarkers; var inspected = vm.InspectedBar; var selection = vm.SelectedDecision;
                vm.CompareStrategiesCommand.Execute(null); vm.CurrentComparisonTask.GetAwaiter().GetResult();
                CollectionAssert.AreEqual(new[] { "buy-and-hold", "sma-crossover" }, vm.ComparisonResults.Select(r => r.Result.StrategyId).ToArray());
                Assert.AreEqual(-42m, vm.ComparisonResults[0].Result.Performance.NetPnl);
                Assert.AreEqual(16m, vm.ComparisonResults[1].Result.Performance.NetPnl);
                Assert.AreEqual("N/A (no closed trades)", vm.ComparisonResults[0].WinRateText);
                Assert.AreEqual("100%", vm.ComparisonResults[1].WinRateText);
                Assert.AreEqual(7, vm.ComparisonResults[0].ProcessedBarCount);
                Assert.AreEqual("Completed", vm.ComparisonResults[1].StatusText);
                Assert.AreSame(portfolio, vm.Portfolio); Assert.AreSame(performance, vm.Performance);
                Assert.AreSame(bars, vm.ChartBars); Assert.AreSame(decisions, vm.Decisions);
                Assert.AreSame(orders, vm.StrategyOrders); Assert.AreSame(executions, vm.Executions);
                Assert.AreSame(markers, vm.ChartMarkers); Assert.AreSame(inspected, vm.InspectedBar);
                Assert.AreSame(selection, vm.SelectedDecision); Assert.AreEqual(0, vm.SelectedDetailTabIndex);
                Assert.AreEqual("7 / 7", vm.ReplayProgress); Assert.IsTrue(vm.IsStrategyCompleted);
                Assert.IsFalse(vm.IsComparing); Assert.IsNull(vm.ComparisonErrorMessage);
                try { ((IList<HistoricalComparisonRow>)vm.ComparisonResults).Clear(); Assert.Fail("Mutable results"); }
                catch (NotSupportedException) { }
            }
        }

        [TestMethod]
        public void CaptureUsesLoadedDatasetAndSettingsOnceAndDoesNotRunOnDispatcher()
        {
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                HistoricalStrategyComparisonRequest captured = null; int calls = 0, workerThread = 0;
                int callerThread = Thread.CurrentThread.ManagedThreadId;
                using (var vm = Create(run: request =>
                {
                    captured = request; Interlocked.Increment(ref calls); workerThread = Thread.CurrentThread.ManagedThreadId;
                    entered.Set(); if (!release.Wait(5000)) throw new TimeoutException("test gate");
                    return new HistoricalStrategyComparisonRunner().Run(request);
                }))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars;
                    vm.Symbol = "ETHUSDT"; vm.SelectedTimeframe = vm.TimeframeOptions[5];
                    var task = vm.CompareStrategiesAsync(); Assert.IsTrue(entered.Wait(5000));
                    Assert.IsTrue(vm.IsComparing); Assert.IsFalse(vm.CompareStrategiesCommand.CanExecute(null));
                    vm.CompareStrategiesCommand.Execute(null); vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                    vm.InitialCash = "1000"; vm.FixedOrderQuantity = "1"; vm.FeePerExecution = "2"; vm.SlippagePerUnit = "3";
                    release.Set(); task.GetAwaiter().GetResult();
                    Assert.AreEqual(1, calls); Assert.AreNotEqual(callerThread, workerThread);
                    Assert.AreSame(bars, captured.DataSet.Bars); Assert.AreEqual("BTCUSDT", captured.DataSet.Symbol);
                    Assert.AreEqual(TimeSpan.FromMinutes(3), captured.DataSet.TargetInterval);
                    Assert.AreEqual(10000m, captured.InitialCash); Assert.AreEqual(10L, captured.FixedOrderQuantity);
                    Assert.AreEqual(1m, captured.FeePerExecution); Assert.AreEqual(0.1m, captured.SlippagePerUnit);
                    Assert.AreEqual(16m, vm.ComparisonResults[1].Result.Performance.NetPnl);
                    StringAssert.Contains(vm.ComparisonDescription, "10000");
                    Assert.AreEqual("0 / 7", vm.ReplayProgress); Assert.IsNull(vm.Portfolio);
                }
            }
        }

        [TestMethod]
        public void DispatcherDeferralDuplicatesAndNotificationReentryDoNotMutateReplay()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false; int calls = 0, publications = 0;
            using (var vm = Create(a => { if (defer) queue.Enqueue(a); else a(); }, request =>
                { Interlocked.Increment(ref calls); return new HistoricalStrategyComparisonRunner().Run(request); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != "ComparisonResults" || vm.ComparisonResults.Count == 0) return;
                    publications++; vm.CompareStrategiesCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                    vm.ResetReplayCommand.Execute(null); vm.LoadCommand.Execute(null);
                };
                defer = true; var task = vm.CompareStrategiesAsync();
                Assert.IsFalse(vm.IsComparing); Assert.AreEqual(0, calls);
                Action first; Assert.IsTrue(queue.TryDequeue(out first)); first(); first();
                Assert.IsTrue(vm.IsComparing);
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                Assert.AreEqual(0, vm.ComparisonResults.Count);
                // Reentrant dispatcher calls run inline during notification, like Dispatcher.Invoke.
                defer = false; Pump(queue, task);
                Assert.AreEqual(1, calls); Assert.AreEqual(1, publications);
                Assert.AreEqual("0 / 7", vm.ReplayProgress); Assert.IsNull(vm.Portfolio);
            }
        }

        [TestMethod]
        public void ResetInvalidatesOldWorkerAndNewComparisonWaitsWithoutParallelRunner()
        {
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                int calls = 0, active = 0, maximum = 0;
                using (var vm = Create(run: request =>
                {
                    int count = Interlocked.Increment(ref active); maximum = Math.Max(maximum, count);
                    try
                    {
                        if (Interlocked.Increment(ref calls) == 1)
                        { entered.Set(); if (!release.Wait(5000)) throw new TimeoutException("test gate"); }
                        return new HistoricalStrategyComparisonRunner().Run(request);
                    }
                    finally { Interlocked.Decrement(ref active); }
                }))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    var old = vm.CompareStrategiesAsync(); Assert.IsTrue(entered.Wait(5000));
                    vm.ResetReplayCommand.Execute(null); Assert.IsFalse(vm.IsComparing);
                    Assert.AreEqual(0, vm.ComparisonResults.Count);
                    vm.InitialCash = "1000";
                    var current = vm.CompareStrategiesAsync(); Assert.IsTrue(vm.IsComparing);
                    release.Set(); Task.WhenAll(old, current).GetAwaiter().GetResult();
                    Assert.AreEqual(2, calls); Assert.AreEqual(1, maximum);
                    Assert.AreEqual(1000m, vm.ComparisonResults[0].Result.Request.InitialCash);
                    Assert.AreEqual("Faulted — partial period", vm.ComparisonResults[1].StatusText);
                    Assert.AreEqual(5, vm.ComparisonResults[1].ProcessedBarCount);
                    Assert.AreEqual("BookExecution", vm.ComparisonResults[1].Result.FailureStage);
                    Assert.AreEqual(958m, vm.ComparisonResults[0].Result.Portfolio.Equity);
                }
            }
        }

        [TestMethod]
        public void SuccessfulReloadAndDisposeRejectLateResultsButFailedReloadKeepsComparison()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false;
            var vm = Create(a => { if (defer) queue.Enqueue(a); else a(); });
            try
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                var rows = vm.ComparisonResults; string path = vm.CsvPath;
                vm.CsvPath = "missing-comparison-test.csv"; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreSame(rows, vm.ComparisonResults);
                vm.CsvPath = path;
                defer = true; var task = vm.CompareStrategiesAsync();
                Action firstCapture; Assert.IsTrue(queue.TryDequeue(out firstCapture)); firstCapture();
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                // Successful load wins over a completion already queued on the dispatcher.
                defer = false; vm.LoadAsync().GetAwaiter().GetResult(); Pump(queue, task);
                Assert.AreEqual(0, vm.ComparisonResults.Count);
                defer = true; var pending = vm.CompareStrategiesAsync();
                Action capture; Assert.IsTrue(queue.TryDequeue(out capture)); capture();
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                defer = false; vm.Dispose(); int notices = 0; vm.PropertyChanged += (s, e) => notices++;
                Pump(queue, pending);
                Assert.AreEqual(0, notices); Assert.AreEqual(0, vm.ComparisonResults.Count);
                Assert.IsFalse(vm.CompareStrategiesCommand.CanExecute(null));
            }
            finally { defer = false; vm.Dispose(); }
        }

        [TestMethod]
        public void ComparingDuringNonePlaybackDoesNotPauseOrCreateSingleRunTrades()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.SelectedStrategy = vm.StrategyOptions[0];
                vm.StartReplayCommand.Execute(null); vm.SelectedDetailTabIndex = 5;
                vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                Assert.AreEqual(MarketReplayLab.Core.Replay.ReplayState.Playing, vm.ReplayState);
                Assert.AreEqual("0 / 7", vm.ReplayProgress); Assert.AreEqual(5, vm.SelectedDetailTabIndex);
                Assert.IsNull(vm.Portfolio); Assert.AreEqual(0, vm.Decisions.Count); Assert.AreEqual(0, vm.ChartMarkers.Count);
                Assert.AreEqual(2, vm.ComparisonResults.Count);
                vm.PauseReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.AreEqual("1 / 7", vm.ReplayProgress); Assert.IsNull(vm.Portfolio);
                vm.ResetReplayCommand.Execute(null); Assert.AreEqual(0, vm.ComparisonResults.Count);
            }
        }

        [TestMethod]
        public void InvalidSettingsAndRunnerFailureLeavePausedRunUntouched()
        {
            int calls = 0;
            using (var vm = Create(run: r => { calls++; throw new IOException("comparison failed"); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.InitialCash = "bad";
                vm.CompareStrategiesAsync().GetAwaiter().GetResult(); Assert.AreEqual(0, calls);
                Assert.IsFalse(vm.IsComparing); Assert.IsNotNull(vm.ComparisonErrorMessage);
                vm.InitialCash = "10000"; vm.StepReplayCommand.Execute(null);
                var account = vm.Portfolio; var state = vm.ReplayState;
                vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                Assert.AreEqual(1, calls); Assert.AreEqual("comparison failed", vm.ComparisonErrorMessage);
                Assert.AreSame(account, vm.Portfolio); Assert.AreEqual(state, vm.ReplayState);
                Assert.AreEqual("1 / 7", vm.ReplayProgress); Assert.IsNull(vm.ErrorMessage);
                Assert.IsFalse(vm.IsComparing); Assert.IsTrue(vm.CompareStrategiesCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void CancelPreservesPreviousTableAndRunAndCanCompareAgain()
        {
            using (var entered = new ManualResetEventSlim())
            {
                int calls = 0; CancellationToken token = default(CancellationToken);
                using (var vm = CreateCancellable((request, cancellation) =>
                {
                    if (Interlocked.Increment(ref calls) == 2)
                    { token = cancellation; entered.Set(); cancellation.WaitHandle.WaitOne(); cancellation.ThrowIfCancellationRequested(); }
                    return new HistoricalStrategyComparisonRunner().Run(request, cancellation);
                }))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                    var rows = vm.ComparisonResults; var description = vm.ComparisonDescription;
                    var account = vm.Portfolio; var bars = vm.ChartBars; var decisions = vm.Decisions;
                    Assert.IsFalse(vm.CancelCompareCommand.CanExecute(null));
                    var pending = vm.CompareStrategiesAsync(); Assert.IsTrue(entered.Wait(5000));
                    Assert.IsTrue(vm.CancelCompareCommand.CanExecute(null)); Assert.AreSame(rows, vm.ComparisonResults);
                    vm.CancelCompareCommand.Execute(null); vm.CancelCompareCommand.Execute(null);
                    pending.GetAwaiter().GetResult(); Assert.IsTrue(token.IsCancellationRequested);
                    try { var handle = token.WaitHandle; Assert.Fail("Token source was not disposed"); }
                    catch (ObjectDisposedException) { }
                    Assert.AreEqual("Cancelled", vm.ComparisonStatus); Assert.IsFalse(vm.IsComparing);
                    Assert.IsNull(vm.ComparisonErrorMessage); Assert.AreSame(rows, vm.ComparisonResults);
                    Assert.AreEqual(description, vm.ComparisonDescription); Assert.AreSame(account, vm.Portfolio);
                    Assert.AreSame(bars, vm.ChartBars); Assert.AreSame(decisions, vm.Decisions);
                    Assert.AreEqual("1 / 7", vm.ReplayProgress);
                    vm.CompareStrategiesAsync().GetAwaiter().GetResult(); Assert.AreEqual(3, calls);
                    Assert.AreEqual("Completed", vm.ComparisonStatus); Assert.AreEqual(16m, vm.ComparisonResults[1].Result.Performance.NetPnl);
                }
            }
        }

        [TestMethod]
        public void CancelQueuedPublicationWinsAndDuplicateDeferredCancelCannotCancelNewWork()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false;
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            using (var vm = CreateCancellable((request, token) =>
            { entered.Set(); if (!release.Wait(5000)) throw new TimeoutException("test gate"); return new HistoricalStrategyComparisonRunner().Run(request, token); },
                a => { if (defer) queue.Enqueue(a); else a(); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                var old = vm.CompareStrategiesAsync(); Assert.IsTrue(entered.Wait(5000));
                defer = true; release.Set(); Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                Action publication; Assert.IsTrue(queue.TryDequeue(out publication));
                vm.CancelCompareCommand.Execute(null); Action cancel; Assert.IsTrue(queue.TryDequeue(out cancel));
                cancel(); cancel(); Assert.IsFalse(vm.IsComparing);
                defer = false; var current = vm.CompareStrategiesAsync();
                cancel(); publication(); publication(); Pump(queue, Task.WhenAll(old, current));
                Assert.AreEqual("Completed", vm.ComparisonStatus); Assert.AreEqual(2, vm.ComparisonResults.Count);
                Assert.IsNull(vm.ComparisonErrorMessage);
            }
        }

        [TestMethod]
        public void CancelWhileWaitingForGateNeverInvokesRunner()
        {
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                int calls = 0;
                using (var vm = CreateCancellable((request, token) =>
                {
                    Interlocked.Increment(ref calls); entered.Set();
                    if (!release.Wait(5000)) throw new TimeoutException("test gate");
                    return new HistoricalStrategyComparisonRunner().Run(request); // deliberately noncooperative old worker
                }))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    var old = vm.CompareStrategiesAsync(); Assert.IsTrue(entered.Wait(5000));
                    vm.ResetReplayCommand.Execute(null);
                    var waiting = vm.CompareStrategiesAsync(); Assert.IsTrue(vm.IsComparing);
                    vm.CancelCompareCommand.Execute(null); waiting.GetAwaiter().GetResult();
                    Assert.AreEqual(1, calls); Assert.AreEqual("Cancelled", vm.ComparisonStatus);
                    release.Set(); old.GetAwaiter().GetResult(); Assert.AreEqual(0, vm.ComparisonResults.Count);
                }
            }
        }

        [TestMethod]
        public void ResetReloadAndDisposeCancelActiveTokenWithoutLateNotifications()
        {
            foreach (string boundary in new[] { "Reset", "Load", "Dispose" })
            using (var entered = new ManualResetEventSlim())
            {
                CancellationToken token = default(CancellationToken);
                using (var vm = CreateCancellable((request, cancellation) =>
                { token = cancellation; entered.Set(); cancellation.WaitHandle.WaitOne(); cancellation.ThrowIfCancellationRequested(); return null; }))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); var pending = vm.CompareStrategiesAsync();
                    Assert.IsTrue(entered.Wait(5000));
                    if (boundary == "Reset") vm.ResetReplayCommand.Execute(null);
                    else if (boundary == "Load") vm.LoadAsync().GetAwaiter().GetResult();
                    else vm.Dispose();
                    int late = 0; vm.PropertyChanged += (s, e) => late++;
                    pending.GetAwaiter().GetResult(); Assert.IsTrue(token.IsCancellationRequested);
                    Assert.AreEqual(0, late); Assert.AreEqual(0, vm.ComparisonResults.Count);
                    Assert.IsFalse(vm.IsComparing); Assert.IsNull(vm.ComparisonErrorMessage);
                }
            }
        }

        [TestMethod]
        public void ReentrantCancelAtBusyNotificationDoesNotStartWorkerOrPublishError()
        {
            int calls = 0;
            using (var vm = CreateCancellable((request, token) =>
                { calls++; return new HistoricalStrategyComparisonRunner().Run(request, token); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                var rows = vm.ComparisonResults;
                vm.PropertyChanged += (s, e) =>
                { if (e.PropertyName == "IsComparing" && vm.IsComparing) vm.CancelCompareCommand.Execute(null); };
                vm.CompareStrategiesAsync().GetAwaiter().GetResult();
                Assert.AreEqual(1, calls); Assert.AreSame(rows, vm.ComparisonResults);
                Assert.AreEqual("Cancelled", vm.ComparisonStatus); Assert.IsNull(vm.ComparisonErrorMessage);
                Assert.IsFalse(vm.IsComparing); Assert.IsTrue(vm.CompareStrategiesCommand.CanExecute(null));
            }
        }

        private static HistoricalChartViewModel CreateCancellable(
            Func<HistoricalStrategyComparisonRequest, CancellationToken, IReadOnlyList<HistoricalStrategyComparisonResult>> run,
            Action<Action> dispatch = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), dispatch ?? (a => a()),
                interval => new Timer(), comparisonRunner: run);
            vm.CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover"); return vm;
        }

        private static HistoricalChartViewModel Create(Action<Action> dispatch = null,
            Func<HistoricalStrategyComparisonRequest, IReadOnlyList<HistoricalStrategyComparisonResult>> run = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), dispatch ?? (a => a()),
                interval => new Timer(), comparisonRunner: run == null ? null : new Func<HistoricalStrategyComparisonRequest, CancellationToken, IReadOnlyList<HistoricalStrategyComparisonResult>>((r, token) => run(r)));
            vm.CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover"); return vm;
        }
        private static void Pump(ConcurrentQueue<Action> queue, Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!task.IsCompleted && DateTime.UtcNow < until)
            { Action a; if (queue.TryDequeue(out a)) { a(); a(); } else Thread.Yield(); }
            Assert.IsTrue(task.IsCompleted); task.GetAwaiter().GetResult();
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; } public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
        }
    }
}
