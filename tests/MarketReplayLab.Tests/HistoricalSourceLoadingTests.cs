using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalSourceLoadingTests
    {
        [TestMethod]
        public void SourcesRouteRequestsAndCancelPreservesCompletedSmaEvidence()
        {
            var fake = new PendingSource(); int csvCalls = 0;
            using (var vm = new HistoricalChartViewModel(p => { csvCalls++; return new CsvHistoricalBarSource(p, "simulated"); }, a => a(),
                networkSourceFactory: () => fake))
            {
                vm.UseSmaSampleCommand.Execute(null); vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[3];
                var bars = vm.Bars; var portfolio = vm.Portfolio; var performance = vm.Performance; var inspected = vm.InspectedBar;
                var curve = vm.EquityCurve;
                vm.SelectedSource = vm.SourceOptions[1]; vm.CsvPath = "";
                Assert.IsFalse(vm.IsCsvSource); Assert.IsTrue(vm.LoadCommand.CanExecute(null));
                Task load = vm.LoadAsync(); Assert.IsTrue(fake.Entered.Wait(5000));
                Assert.AreEqual("BTCUSDT", fake.Request.Symbol); Assert.AreEqual(TimeSpan.FromMinutes(3), fake.Request.TargetInterval);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), fake.Request.StartTimeUtc);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, 21, 0, TimeSpan.Zero), fake.Request.EndTimeUtc);
                Assert.AreEqual("Loading", vm.LoadStatus); Assert.IsFalse(vm.CanEditSourceInputs);
                Assert.IsFalse(vm.LoadCommand.CanExecute(null)); Assert.IsFalse(vm.ResetReplayCommand.CanExecute(null));
                vm.CancelLoadCommand.Execute(null);
                Assert.IsTrue(fake.Token.IsCancellationRequested); Assert.AreEqual("Cancelling", vm.LoadStatus);
                Assert.IsFalse(vm.CancelLoadCommand.CanExecute(null));
                fake.Done.SetResult(new HistoricalBarDownload(Data(), "base units")); load.GetAwaiter().GetResult();
                Assert.AreEqual("Cancelled", vm.LoadStatus); Assert.IsNull(vm.ErrorMessage); Assert.IsFalse(vm.IsLoading);
                Assert.AreSame(bars, vm.Bars); Assert.AreSame(portfolio, vm.Portfolio); Assert.AreSame(performance, vm.Performance);
                Assert.AreSame(inspected, vm.InspectedBar); Assert.AreEqual("7 / 7", vm.ReplayProgress);
                Assert.AreSame(curve, vm.EquityCurve);
                Assert.AreEqual(16m, vm.Performance.NetPnl); Assert.AreEqual(1, csvCalls);
                Assert.IsTrue(fake.Disposed);
            }
        }

        [TestMethod]
        public void FaultAndTimeoutPreserveRunWhileSuccessReplacesItOnce()
        {
            PendingSource next = null;
            using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), networkSourceFactory: () => next))
            {
                vm.UseSmaSampleCommand.Execute(null); vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[0]; var bars = vm.Bars; var account = vm.Portfolio; var inspection = vm.InspectedBar;
                var curve = vm.EquityCurve;
                vm.SelectedSource = vm.SourceOptions[1];
                foreach (Exception error in new Exception[] { new TimeoutException("timeout"), new IOException("source failed") })
                {
                    next = new PendingSource(); Task task = vm.LoadAsync(); Assert.IsTrue(next.Entered.Wait(5000));
                    next.Done.SetException(error); task.GetAwaiter().GetResult();
                    Assert.AreEqual("Error", vm.LoadStatus); Assert.AreEqual(error.Message, vm.ErrorMessage);
                    Assert.AreSame(bars, vm.Bars); Assert.AreSame(account, vm.Portfolio); Assert.AreSame(inspection, vm.InspectedBar);
                    Assert.AreEqual("1 / 7", vm.ReplayProgress);
                    Assert.AreSame(curve, vm.EquityCurve);
                }
                int changes = 0; vm.PropertyChanged += (s, e) => { if (e.PropertyName == "Bars") changes++; };
                next = new PendingSource(); var success = vm.LoadAsync(); Assert.IsTrue(next.Entered.Wait(5000));
                next.Done.SetResult(new HistoricalBarDownload(Data(), "Binance Spot base-asset quantity")); success.GetAwaiter().GetResult();
                Assert.AreEqual(1, changes); Assert.AreEqual(1, vm.Bars.Count); Assert.IsNull(vm.Portfolio);
                Assert.IsNull(vm.Performance); Assert.IsNull(vm.InspectedBar); Assert.AreEqual("0 / 1", vm.ReplayProgress);
                Assert.IsNull(vm.EquityCurve); Assert.AreEqual(0, vm.EquityHistory.Count);
                Assert.AreEqual("Loaded", vm.LoadStatus); Assert.AreEqual("Binance Spot base-asset quantity", vm.LoadedVolumeUnit);
            }
        }

        [TestMethod]
        public void NewLoadCancelsOldAndLateCompletionCannotOverwriteNewData()
        {
            var first = new PendingSource(); var second = new PendingSource(); int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => Interlocked.Increment(ref calls) == 1 ? first : second))
            {
                vm.SelectedSource = vm.SourceOptions[1]; var old = vm.LoadAsync(); Assert.IsTrue(first.Entered.Wait(5000));
                var current = vm.LoadAsync(); Assert.IsTrue(second.Entered.Wait(5000)); Assert.IsTrue(first.Token.IsCancellationRequested);
                var data = Data(); second.Done.SetResult(new HistoricalBarDownload(data, "new units")); current.GetAwaiter().GetResult();
                first.Done.SetException(new IOException("stale error")); old.GetAwaiter().GetResult();
                Assert.AreSame(data.Bars, vm.Bars); Assert.AreEqual("Loaded", vm.LoadStatus); Assert.IsNull(vm.ErrorMessage);
                Assert.AreEqual("new units", vm.LoadedVolumeUnit);
            }
        }

        [TestMethod]
        public void DelayedDuplicateDispatchAndReentryCommitAtMostOnce()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false; var fake = new PendingSource(); int notifications = 0;
            Action<Action> dispatch = a => { if (defer) queue.Enqueue(a); else a(); };
            var vm = new HistoricalChartViewModel(p => null, dispatch, networkSourceFactory: () => fake);
            vm.SelectedSource = vm.SourceOptions[1]; defer = true;
            var load = vm.LoadAsync(); Assert.IsFalse(vm.IsLoading); Assert.IsFalse(fake.Entered.IsSet);
            Action first; Assert.IsTrue(queue.TryDequeue(out first)); first(); first();
            Assert.IsTrue(fake.Entered.Wait(5000)); Assert.IsTrue(vm.IsLoading);
            vm.PropertyChanged += (s, e) => { if (e.PropertyName == "Bars") { notifications++; vm.LoadCommand.Execute(null); vm.StepReplayCommand.Execute(null); } };
            var data = Data(); fake.Done.SetResult(new HistoricalBarDownload(data, "unit"));
            Pump(queue, load); Assert.AreEqual(1, notifications); Assert.AreSame(data.Bars, vm.Bars); Assert.AreEqual("0 / 1", vm.ReplayProgress);
            defer = false; vm.Dispose();
        }

        [TestMethod]
        public void DisposeCancelsAndFactoryFailureIsSafe()
        {
            var fake = new PendingSource();
            var vm = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => fake);
            vm.SelectedSource = vm.SourceOptions[1]; var task = vm.LoadAsync(); Assert.IsTrue(fake.Entered.Wait(5000));
            vm.Dispose(); Assert.IsTrue(fake.Token.IsCancellationRequested);
            int changes = 0; vm.PropertyChanged += (s, e) => changes++;
            fake.Done.SetResult(new HistoricalBarDownload(Data(), "unit")); task.GetAwaiter().GetResult();
            Assert.AreEqual(0, changes); Assert.AreEqual(0, vm.Bars.Count); Assert.IsTrue(fake.Disposed);
            using (var broken = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => { throw new IOException("factory failed"); }))
            {
                broken.SelectedSource = broken.SourceOptions[1]; broken.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual("factory failed", broken.ErrorMessage); Assert.AreEqual("Error", broken.LoadStatus);
                Assert.IsFalse(broken.IsLoading); Assert.IsFalse(broken.CancelLoadCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void CancelBeforeQueuedPublicationPreventsSuccessAndDoesNotBecomeError()
        {
            var queue = new ConcurrentQueue<Action>(); bool defer = false; var fake = new PendingSource();
            using (var vm = new HistoricalChartViewModel(p => null, a => { if (defer) queue.Enqueue(a); else a(); }, networkSourceFactory: () => fake))
            {
                vm.SelectedSource = vm.SourceOptions[1]; var task = vm.LoadAsync(); Assert.IsTrue(fake.Entered.Wait(5000));
                defer = true; fake.Done.SetResult(new HistoricalBarDownload(Data(), "units"));
                Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                defer = false; vm.CancelLoadCommand.Execute(null); defer = true;
                Pump(queue, task); Assert.AreEqual("Cancelled", vm.LoadStatus); Assert.AreEqual(0, vm.Bars.Count);
                Assert.IsNull(vm.ErrorMessage); defer = false;
            }
        }

        [TestMethod]
        public void CsvCancellationAfterReadSuppressesPublicationAndKeepsPreview()
        {
            using (var release = new ManualResetEventSlim())
            using (var entered = new ManualResetEventSlim())
            using (var vm = new HistoricalChartViewModel(p => new SlowCsv(entered, release), a => a()))
            {
                var task = vm.LoadAsync(); Assert.IsTrue(entered.Wait(5000));
                vm.CancelLoadCommand.Execute(null); Assert.AreEqual("Cancelling", vm.LoadStatus);
                release.Set(); task.GetAwaiter().GetResult(); Assert.AreEqual("Cancelled", vm.LoadStatus);
                Assert.AreEqual(0, vm.Bars.Count); Assert.IsNull(vm.ErrorMessage);
                Assert.IsTrue(vm.CanEditCsvPath); Assert.IsTrue(vm.LoadCommand.CanExecute(null));
            }
        }

        private sealed class SlowCsv : IHistoricalBarSource
        {
            private readonly ManualResetEventSlim entered, release;
            public SlowCsv(ManualResetEventSlim entered, ManualResetEventSlim release) { this.entered = entered; this.release = release; }
            public HistoricalBarDataSet Load(HistoricalBarRequest request) { entered.Set(); if (!release.Wait(5000)) throw new TimeoutException("Test gate"); return Data(); }
        }

        private static void Pump(ConcurrentQueue<Action> queue, Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!task.IsCompleted && DateTime.UtcNow < until) { Action a; if (queue.TryDequeue(out a)) { a(); a(); } else Thread.Yield(); }
            Assert.IsTrue(task.IsCompleted); task.GetAwaiter().GetResult();
        }
        private static HistoricalBarDataSet Data()
        {
            var t = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            return new BarResampler().Resample("fake", new HistoricalBarRequest("BTCUSDT", t, t.AddMinutes(1), TimeSpan.FromMinutes(1)),
                TimeSpan.FromMinutes(1), new[] { new Bar("BTCUSDT", t, t.AddMinutes(1), 100, 101, 99, 100, 0.1m) }, t.AddDays(1));
        }
        private sealed class PendingSource : IAsyncHistoricalBarSource, IDisposable
        {
            public readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            public readonly TaskCompletionSource<HistoricalBarDownload> Done = new TaskCompletionSource<HistoricalBarDownload>(TaskCreationOptions.RunContinuationsAsynchronously);
            public HistoricalBarRequest Request; public CancellationToken Token; public bool Disposed;
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token)
            { Request = request; Token = token; Entered.Set(); return Done.Task; }
            public void Dispose() { Disposed = true; }
        }
    }
}
