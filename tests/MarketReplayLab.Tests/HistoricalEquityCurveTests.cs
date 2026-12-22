using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalEquityCurveTests
    {
        [TestMethod]
        public void SmaCurveUsesOnlyCommittedPrefixAndMatchesInitialAccountAndPerformance()
        {
            var timer = new Timer();
            using (var vm = Create(timer))
            {
                Assert.IsNull(vm.EquityCurve);
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.IsNull(vm.EquityCurve);
                vm.StartReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.EquityCurve.Points.Count);
                Assert.AreEqual(10000m, vm.EquityCurve.Points[0].Equity);
                Assert.IsTrue(vm.EquityCurve.Points[0].IsInitial);
                decimal[] expected = { 10000m, 10000m, 10000m, 10000m, 9958m, 9948m, 10016m };
                for (int i = 0; i < 7; i++)
                {
                    timer.Fire();
                    Assert.AreEqual(i + 2, vm.EquityCurve.Points.Count);
                    Assert.AreEqual(i + 1, vm.EquityHistory.Count);
                    Assert.AreEqual(expected[i], vm.EquityCurve.Points.Last().Equity);
                    Assert.AreEqual(vm.Portfolio.Equity, vm.EquityCurve.Points.Last().Equity);
                    Assert.AreEqual(vm.Performance.CurrentEquity, vm.EquityCurve.Points.Last().Equity);
                    Assert.AreSame(vm.EquityHistory.Last().Portfolio, vm.Portfolio);
                    Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, (i + 1) * 3, 0, TimeSpan.Zero), vm.EquityCurve.Points.Last().TimeUtc);
                    if (i == 3)
                    {
                        var curve = vm.EquityCurve;
                        vm.PauseReplayCommand.Execute(null); timer.Fire();
                        vm.SelectedDecision = vm.Decisions[3];
                        Assert.AreSame(curve, vm.EquityCurve);
                        vm.SelectedReplaySpeed = 10m; Assert.AreSame(curve, vm.EquityCurve);
                        vm.StartReplayCommand.Execute(null); Assert.AreSame(curve, vm.EquityCurve);
                    }
                }
                CollectionAssert.AreEqual(new[] { 10000m, 10000m, 10000m, 10000m, 10000m, 9958m, 9948m, 10016m },
                    vm.EquityCurve.Points.Select(p => p.Equity).ToArray());
                var record = vm.CreateRunSnapshot();
                CollectionAssert.AreEqual(record.EquityHistory.Select(p => p.Portfolio).ToArray(), vm.EquityHistory.Select(p => p.Portfolio).ToArray());
                Assert.AreEqual(0.16m, vm.Performance.TotalReturnPercent);
                Assert.AreEqual(52m, vm.Performance.MaximumDrawdown); Assert.AreEqual(0.52m, vm.Performance.MaximumDrawdownPercent);
                var completed = vm.EquityCurve; vm.SelectedExecution = vm.Executions[0];
                Assert.AreSame(completed, vm.EquityCurve); Assert.AreEqual(10016m, vm.Portfolio.Cash);
                AssertReadOnly(() => ((IList<EquityCurvePoint>)completed.Points).Clear());
                AssertReadOnly(() => ((IList<HistoricalEquityPoint>)vm.EquityHistory).Clear());
                vm.CsvPath = "missing-equity.csv"; vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreSame(completed, vm.EquityCurve);
                vm.ResetReplayCommand.Execute(null); Assert.IsNull(vm.EquityCurve); Assert.AreEqual(0, vm.EquityHistory.Count);
                vm.SelectedStrategy = vm.StrategyOptions[0]; vm.StepReplayCommand.Execute(null); Assert.IsNull(vm.EquityCurve);
            }
        }

        [TestMethod]
        public void BookingFaultKeepsSuccessfulCurvePrefixWithoutInventingClosePoint()
        {
            var timer = new Timer();
            using (var vm = Create(timer))
            {
                vm.InitialCash = "100"; vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                var prefix = vm.EquityCurve.Points.ToArray();
                vm.StepReplayCommand.Execute(null);
                Assert.IsTrue(vm.IsStrategyFaulted); Assert.IsTrue(vm.EquityCurve.IsFaulted);
                Assert.AreEqual(5, vm.EquityCurve.Points.Count); // initial + four completed valuations, not failed fifth close
                CollectionAssert.AreEqual(prefix.Select(p => p.TimeUtc).ToArray(), vm.EquityCurve.Points.Select(p => p.TimeUtc).ToArray());
                Assert.AreEqual(100m, vm.EquityCurve.Points.Last().Equity);
                Assert.AreEqual(100m, vm.Performance.CurrentEquity); Assert.AreEqual(100m, vm.Portfolio.Equity);
                Assert.IsTrue(vm.EquityHistory.Last().IsFaulted); Assert.IsNull(vm.Executions[0].Transaction);
                var curve = vm.EquityCurve; timer.Fire(); vm.StepReplayCommand.Execute(null);
                Assert.AreSame(curve, vm.EquityCurve);
                StringAssert.Contains(curve.Status, "last committed");
            }
        }

        [TestMethod]
        public void LayoutIsReadOnlyHandlesFlatInitialAndResizeAndMapsExactEndpoints()
        {
            using (var vm = Create(new Timer()))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.StartReplayCommand.Execute(null);
                var single = EquityCurveLayout.Calculate(vm.EquityCurve, 600, 200);
                Assert.AreEqual(1, single.Points.Count); Assert.IsFalse(double.IsNaN(single.Points[0].Y));
                vm.PauseReplayCommand.Execute(null);
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                var curve = vm.EquityCurve;
                var layout = EquityCurveLayout.Calculate(curve, 600, 200);
                Assert.AreEqual(8, layout.Points.Count);
                Assert.AreEqual(58d, layout.Points[0].X); Assert.AreEqual(580d, layout.Points.Last().X);
                Assert.AreEqual(9948m, layout.Minimum); Assert.AreEqual(10016m, layout.Maximum);
                Assert.AreEqual(22d, layout.Points.Last().Y, 0.00001);
                Assert.AreEqual(164d, layout.Points[6].Y, 0.00001);
                Assert.AreEqual(0, EquityCurveLayout.Calculate(curve, 20, 20).Points.Count);
                Assert.AreEqual(0, EquityCurveLayout.Calculate(null, 600, 200).Points.Count);
                EquityCurveLayout.Calculate(curve, 900, 300); Assert.AreSame(curve, vm.EquityCurve);
            }
        }

        [TestMethod]
        public void FaultAfterCommittedBookingRetainsExplicitFaultEvidenceNotSuccessfulClose()
        {
            var account = new LongOnlyPortfolio("BTCUSDT", 10000m, new FixedExecutionCostModel(1m, 0.1m));
            var initial = account.Snapshot;
            var coordinator = new HistoricalBarStrategyCoordinator(new HistoricalBarStrategySettings("BTCUSDT", 10),
                new FailingStrategy(), account);
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var first = coordinator.ProcessBar(new Bar("BTCUSDT", start, start.AddMinutes(1), 100m, 100m, 100m, 100m, 1m));
            try
            {
                coordinator.ProcessBar(new Bar("BTCUSDT", start.AddMinutes(1), start.AddMinutes(2), 101m, 101m, 97m, 97m, 1m));
                Assert.Fail("Strategy failure must stop the coordinator.");
            }
            catch (InvalidOperationException) { }
            var failed = coordinator.LastStepResult;
            Assert.AreEqual("Strategy", failed.FailureStage); Assert.IsNotNull(failed.Transaction);
            var history = HistoricalEquityPoint.FromSteps(new[] { first, failed });
            var curve = new EquityCurveData(initial, start, history);
            Assert.AreEqual(3, curve.Points.Count); Assert.IsTrue(curve.Points[2].IsFaulted);
            Assert.IsTrue(curve.IsFaulted); Assert.AreEqual(9958m, curve.Points[2].Equity);
            Assert.AreEqual(8988m, failed.Portfolio.Cash); Assert.AreEqual(10L, failed.Portfolio.PositionQuantity);
            Assert.AreEqual(9958m, HistoricalPerformanceCalculator.FromSteps(10000m, new[] { first, failed }).CurrentEquity);
            StringAssert.Contains(curve.Status, "not a successful Bar close");
            AssertReadOnly(() => ((IList<System.Windows.Point>)EquityCurveLayout.Calculate(curve, 600, 200).Points).Clear());
        }

        private sealed class FailingStrategy : IStrategy
        {
            private bool entered;
            public string Id => "fault-after-commit";
            public string Symbol => "BTCUSDT";
            public StrategyDecision OnBarClosed(Bar bar)
            {
                if (entered) throw new InvalidOperationException("Test strategy failure after valuation.");
                entered = true; return new StrategyDecision(Id, bar, StrategyDecisionKind.EnterLong);
            }
            public void Reset() { entered = false; }
        }

        private static void AssertReadOnly(Action action)
        {
            try { action(); Assert.Fail("Collection must reject mutation."); }
            catch (NotSupportedException) { }
        }
        private static HistoricalChartViewModel Create(Timer timer)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), interval => timer);
            vm.CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover"); return vm;
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse;
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
            internal void Fire() { if (IsRunning) Pulse?.Invoke(this, EventArgs.Empty); }
        }
    }
}
