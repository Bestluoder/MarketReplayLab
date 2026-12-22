using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalStrategyPlaybackTests
    {
        [TestMethod]
        public void RegistryOptionsAndNonePreservePureChartPlayback()
        {
            var timers = new Timers();
            using (var vm = Create(timers))
            {
                CollectionAssert.AreEqual(new BuiltInStrategyRegistry().Descriptors.Select(d => d.Id).ToArray(),
                    vm.StrategyOptions.Skip(1).Select(o => o.Id).ToArray());
                Assert.AreEqual("None", vm.SelectedStrategy.Label);
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual("7 / 7", vm.ReplayProgress);
                Assert.IsNull(vm.Portfolio);
                Assert.AreEqual(0, vm.Decisions.Count);
                Assert.AreEqual(0, vm.StrategyOrders.Count);
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.IsFalse(vm.CanEditStrategySettings);
            }
        }

        [TestMethod]
        public void InvalidSettingsDoNotClearPreviewOrStartScheduler()
        {
            foreach (string invalid in new[] { "0", "-1", "abc", "79228162514264337593543950336" })
            {
                var timers = new Timers();
                using (var vm = Create(timers, "sma-crossover"))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    var preview = vm.ChartBars;
                    vm.InitialCash = invalid;
                    vm.StartReplayCommand.Execute(null);
                    Assert.AreSame(preview, vm.ChartBars);
                    Assert.AreEqual(ReplayState.Ready, vm.ReplayState);
                    Assert.IsTrue(vm.CanEditStrategySettings);
                    Assert.IsNotNull(vm.ErrorMessage);
                    Assert.AreEqual(0, timers.All.Count);
                    Assert.IsNull(vm.Portfolio);
                }
            }
            using (var vm = Create(new Timers(), "sma-crossover"))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                foreach (Action invalidate in new Action[] { () => vm.FixedOrderQuantity = "0", () => vm.FixedOrderQuantity = "1.5",
                    () => vm.FeePerExecution = "-1", () => vm.SlippagePerUnit = "-0.1" })
                {
                    vm.FixedOrderQuantity = "10"; vm.FeePerExecution = "1"; vm.SlippagePerUnit = "0.1";
                    invalidate(); vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(ReplayState.Ready, vm.ReplayState);
                    Assert.IsNull(vm.Portfolio);
                    Assert.IsTrue(vm.CanEditStrategySettings);
                }
            }
        }

        [TestMethod]
        public void RealSmaStepPauseResumeAndEverySpeedProduceIdenticalNetSixteen()
        {
            foreach (decimal speed in new[] { 0.5m, 1m, 2m, 5m, 10m })
            {
                var timers = new Timers();
                using (var vm = Create(timers, "sma-crossover"))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    vm.StepReplayCommand.Execute(null);
                    var selected = vm.SelectedStrategy;
                    vm.SelectedStrategy = vm.StrategyOptions[0]; vm.InitialCash = "1";
                    Assert.AreSame(selected, vm.SelectedStrategy);
                    Assert.AreEqual("10000", vm.InitialCash);
                    vm.StartReplayCommand.Execute(null);
                    timers.Last.Fire();
                    vm.PauseReplayCommand.Execute(null);
                    var snapshot = vm.Portfolio;
                    int count = vm.Decisions.Count;
                    timers.Last.Fire();
                    Assert.AreSame(snapshot, vm.Portfolio);
                    Assert.AreEqual(count, vm.Decisions.Count);
                    vm.StepReplayCommand.Execute(null);
                    vm.SelectedReplaySpeed = speed;
                    vm.StartReplayCommand.Execute(null);
                    for (int i = 0; i < 4; i++) timers.Last.Fire();
                    AssertSma(vm);
                    Assert.IsFalse(timers.Last.IsRunning);
                    timers.Last.Fire(); vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(7, vm.Decisions.Count);
                    Assert.AreEqual(2, vm.Executions.Count);
                }
            }
        }

        [TestMethod]
        public void ResetAndSuccessfulReloadDiscardRunAndCreateFreshStrategy()
        {
            using (var vm = Create(new Timers(), "sma-crossover"))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                AssertSma(vm);
                vm.ResetReplayCommand.Execute(null);
                AssertCleared(vm);
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                AssertSma(vm);
                vm.LoadAsync().GetAwaiter().GetResult();
                AssertCleared(vm);
                vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "buy-and-hold");
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(StrategyDecisionKind.EnterLong, vm.Decisions[0].Decision.Kind);
            }
        }

        [TestMethod]
        public void FaultStopsSchedulerAndRetainsAttemptedExecutionAndDecisions()
        {
            var timers = new Timers();
            using (var vm = Create(timers, "sma-crossover"))
            {
                vm.InitialCash = "100";
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                for (int i = 0; i < 5; i++) timers.Last.Fire();
                Assert.IsTrue(vm.IsStrategyFaulted);
                Assert.IsFalse(timers.Last.IsRunning);
                Assert.AreEqual("5 / 7", vm.ReplayProgress);
                Assert.AreEqual(4, vm.Decisions.Count);
                Assert.AreEqual(1, vm.Executions.Count);
                Assert.AreEqual(HistoricalBarOrderOutcome.BookingFailed, vm.Executions[0].Outcome);
                Assert.IsNull(vm.Executions[0].Transaction);
                Assert.AreEqual(100m, vm.Portfolio.Cash);
                Assert.IsFalse(vm.StartReplayCommand.CanExecute(null));
                Assert.IsFalse(vm.StepReplayCommand.CanExecute(null));
                Assert.IsNotNull(vm.ErrorMessage);
                vm.ResetReplayCommand.Execute(null);
                AssertCleared(vm);
            }
        }

        [TestMethod]
        public void BuyAndHoldFillsNextOpenAndRetainsFinalCloseValuation()
        {
            using (var vm = Create(new Timers(), "buy-and-hold"))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.Executions.Count);
                for (int i = 0; i < 6; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.Executions.Count);
                Assert.AreEqual(99m, vm.Executions[0].Execution.ExecutionPrice);
                Assert.AreEqual(95m, vm.Portfolio.LastMarketPrice);
                Assert.AreEqual(10L, vm.Portfolio.PositionQuantity);
                Assert.AreEqual(9958m, vm.Portfolio.Equity);
                Assert.AreEqual(-42m, vm.Portfolio.NetPnl);
                Assert.IsTrue(vm.IsStrategyCompleted);
            }
        }

        [TestMethod]
        public void FinalSignalIsUnexecutedAndFailedReloadPreservesCompletedRun()
        {
            using (var vm = Create(new Timers(), "sma-crossover"))
            {
                vm.EndTimeUtc = "2026-10-01T00:12:00Z";
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(4, vm.Decisions.Count);
                Assert.AreEqual(1, vm.StrategyOrders.Count);
                Assert.IsNull(vm.StrategyOrders[0].ScheduledTimeUtc);
                Assert.AreEqual(HistoricalBarOrderOutcome.UnexecutedNoNextBar, vm.StrategyOrders[0].Result.Outcome);
                Assert.IsFalse(string.IsNullOrEmpty(vm.StrategyOrders[0].Reason));
                Assert.AreEqual(0, vm.Executions.Count);
                Assert.AreEqual(10000m, vm.Portfolio.Equity);
                var before = vm.Portfolio;
                vm.CsvPath = "missing-strategy-test.csv";
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreSame(before, vm.Portfolio);
                Assert.AreEqual(4, vm.Decisions.Count);
                Assert.IsTrue(vm.IsStrategyCompleted);
                Assert.IsFalse(vm.CanEditStrategySettings);
            }
        }

        [TestMethod]
        public void PortfolioBindingNotificationCannotReenterStep()
        {
            using (var vm = Create(new Timers(), "sma-crossover"))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "Portfolio") vm.StepReplayCommand.Execute(null); };
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual("1 / 7", vm.ReplayProgress);
                Assert.AreEqual(1, vm.Decisions.Count);
            }
        }

        [TestMethod]
        public void StrategyProjectionIsReadOnlyDispatchedAndDisposeStopsFurtherPulse()
        {
            var timers = new Timers();
            bool defer = false;
            var queue = new Queue<Action>();
            using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "sample"),
                a => { if (defer) queue.Enqueue(a); else a(); }, timers.Create))
            {
                vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "buy-and-hold");
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                defer = true;
                timers.Last.Fire();
                Assert.AreEqual(0, vm.Decisions.Count);
                Assert.AreEqual(0, vm.ChartBars.Count);
                while (queue.Count > 0) queue.Dequeue()();
                Assert.AreEqual(1, vm.Decisions.Count);
                Assert.AreEqual(1, vm.StrategyOrders.Count);
                bool rejected = false;
                try { ((IList<HistoricalBarStrategyStepResult>)vm.Decisions).Clear(); }
                catch (NotSupportedException) { rejected = true; }
                Assert.IsTrue(rejected);
                var first = vm.Decisions;
                defer = false;
                timers.Last.Fire();
                Assert.AreEqual(1, first.Count, "Previous projection remains unchanged.");
                Assert.AreEqual(2, vm.Decisions.Count);
                vm.Dispose();
                timers.Last.Fire();
                Assert.IsFalse(timers.Last.IsRunning);
                Assert.AreEqual(2, vm.Decisions.Count);
                Assert.IsFalse(vm.StartReplayCommand.CanExecute(null));
            }
        }

        private static void AssertCleared(HistoricalChartViewModel vm)
        {
            Assert.IsTrue(vm.CanEditStrategySettings);
            Assert.IsFalse(vm.IsStrategyFaulted);
            Assert.AreEqual(0, vm.Decisions.Count);
            Assert.AreEqual(0, vm.StrategyOrders.Count);
            Assert.AreEqual(0, vm.Executions.Count);
            Assert.IsNull(vm.Portfolio);
            Assert.AreEqual(7, vm.ChartBars.Count);
            Assert.AreEqual("0 / 7", vm.ReplayProgress);
        }
        private static void AssertSma(HistoricalChartViewModel vm)
        {
            Assert.AreEqual(ReplayState.Completed, vm.ReplayState);
            Assert.IsTrue(vm.IsStrategyCompleted);
            Assert.AreEqual(7, vm.ChartBars.Count);
            Assert.AreEqual(7, vm.Decisions.Count);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, vm.Decisions[3].Decision.Kind);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, vm.Decisions[5].Decision.Kind);
            Assert.AreEqual(2, vm.StrategyOrders.Count);
            Assert.AreEqual(2, vm.Executions.Count);
            Assert.AreEqual(5L, vm.Executions[0].EventSequence);
            Assert.AreEqual(7L, vm.Executions[1].EventSequence);
            Assert.AreEqual(101m, vm.Executions[0].Execution.ExecutionPrice);
            Assert.AreEqual(103m, vm.Executions[1].Execution.ExecutionPrice);
            Assert.AreEqual(101.1m, vm.Executions[0].Transaction.EffectivePrice);
            Assert.AreEqual(102.9m, vm.Executions[1].Transaction.EffectivePrice);
            Assert.AreEqual(18m, vm.Portfolio.RealizedPnlGross);
            Assert.AreEqual(2m, vm.Portfolio.TotalFees);
            Assert.AreEqual(16m, vm.Portfolio.NetPnl);
            Assert.AreEqual(10016m, vm.Portfolio.Cash);
            Assert.AreEqual(10016m, vm.Portfolio.Equity);
            Assert.AreEqual(0L, vm.Portfolio.PositionQuantity);
        }
        private static HistoricalChartViewModel Create(Timers timers, string id = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), timers.Create);
            vm.CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            vm.EndTimeUtc = "2026-10-01T00:21:00Z";
            vm.SelectedTimeframe = vm.TimeframeOptions[1];
            if (id != null) vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == id);
            return vm;
        }
        private sealed class Timers
        {
            internal readonly List<Timer> All = new List<Timer>();
            internal Timer Last => All.Last();
            internal IReplayPulseScheduler Create(TimeSpan interval) { var t = new Timer(); All.Add(t); return t; }
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse;
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
            internal void Fire() { Pulse?.Invoke(this, EventArgs.Empty); }
        }
    }
}
