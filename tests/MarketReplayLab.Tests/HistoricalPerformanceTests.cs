using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Export;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalPerformanceTests
    {
        private static readonly DateTimeOffset Start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void RealSmaEquityHistoryHasManualReturnDrawdownAndClosedTrade()
        {
            using (var vm = Create(new Timer(), new Exporter()))
            {
                Complete(vm);
                CollectionAssert.AreEqual(new[] { 10000m, 10000m, 10000m, 10000m, 9958m, 9948m, 10016m },
                    vm.CreateRunSnapshot().EquityHistory.Select(point => point.Portfolio.Equity).ToArray());
                var p = vm.Performance;
                Assert.AreEqual(10000m, p.InitialEquity); Assert.AreEqual(10016m, p.CurrentEquity);
                Assert.AreEqual(16m, p.NetPnl); Assert.AreEqual(0.16m, p.TotalReturnPercent);
                Assert.AreEqual(52m, p.MaximumDrawdown); Assert.AreEqual(0.52m, p.MaximumDrawdownPercent);
                Assert.AreEqual(1, p.ClosedTrades); Assert.AreEqual(1, p.WinningTrades);
                Assert.AreEqual(0, p.LosingTrades); Assert.AreEqual(0, p.BreakevenTrades);
                Assert.AreEqual(100m, p.WinRatePercent);
                var fromRecord = HistoricalPerformanceCalculator.Calculate(vm.CreateRunSnapshot());
                Assert.AreEqual(52m, fromRecord.MaximumDrawdown); Assert.AreEqual(100m, fromRecord.WinRatePercent);
            }
        }

        [TestMethod]
        public void ManualMultiplePeaksAndLifecyclesIncludeEveryFee()
        {
            var tx = new[] { T(0, OrderSide.Buy, 1, 100, 899, 1, 0), T(4, OrderSide.Sell, 1, 602, 1500, 0, 502),
                T(5, OrderSide.Buy, 1, 100, 1399, 1, 0), T(6, OrderSide.Sell, 1, 92, 1490, 0, -8),
                T(7, OrderSide.Buy, 1, 100, 1389, 1, 0), T(8, OrderSide.Sell, 1, 102, 1490, 0, 2) };
            var points = new[] { P(1, 899, 1, 100, 301, 0, 1), P(2, 899, 1, 100, 181, 0, 1),
                P(3, 899, 1, 100, 601, 0, 1), P(4, 899, 1, 100, 451, 0, 1), P(5, 1500, 0, 0, 602, 502, 2),
                P(6, 1399, 1, 100, 100, 502, 3), P(7, 1490, 0, 0, 92, 494, 4),
                P(8, 1389, 1, 100, 100, 494, 5), P(9, 1490, 0, 0, 102, 496, 6) };
            var result = HistoricalPerformanceCalculator.Calculate(1000m, Array.AsReadOnly(points), Array.AsReadOnly(tx));
            Assert.AreEqual(150m, result.MaximumDrawdown); Assert.AreEqual(10m, result.MaximumDrawdownPercent);
            Assert.AreEqual(490m, result.NetPnl); Assert.AreEqual(49m, result.TotalReturnPercent);
            Assert.AreEqual(3, result.ClosedTrades); Assert.AreEqual(1, result.WinningTrades);
            Assert.AreEqual(1, result.LosingTrades); Assert.AreEqual(1, result.BreakevenTrades);
            Assert.AreEqual(33.333333333333333333333333330m, result.WinRatePercent);
            // Inputs are borrowed read-only; a completed scalar result cannot change with caller collections.
            points[0] = null; tx[0] = null;
            Assert.AreEqual(150m, result.MaximumDrawdown); Assert.AreEqual(3, result.ClosedTrades);
        }

        [TestMethod]
        public void FlatAndOpenOnlyHaveNoWinRateAndPartialExecutionsChargeEachFee()
        {
            var empty = HistoricalPerformanceCalculator.Calculate(1000m, new HistoricalEquityPoint[0], new PortfolioTransaction[0]);
            Assert.AreEqual(1000m, empty.CurrentEquity); Assert.AreEqual(0m, empty.MaximumDrawdown);
            Assert.IsNull(empty.WinRatePercent);
            var tx = new[] { T(0, OrderSide.Buy, 2, 100, 799, 2, 0), T(1, OrderSide.Buy, 1, 100, 698, 3, 0),
                T(2, OrderSide.Sell, 1, 101, 798, 2, 1), T(3, OrderSide.Sell, 2, 101, 999, 0, 2) };
            var points = new[] { P(1, 799, 2, 100, 100, 0, 1), P(2, 698, 3, 100, 100, 0, 2),
                P(3, 798, 2, 100, 101, 1, 3), P(4, 999, 0, 0, 101, 3, 4) };
            var open = HistoricalPerformanceCalculator.Calculate(1000m, points.Take(3), tx.Take(3));
            Assert.AreEqual(0, open.ClosedTrades); Assert.IsNull(open.WinRatePercent);
            var closed = HistoricalPerformanceCalculator.Calculate(1000m, points, tx);
            Assert.AreEqual(1, closed.ClosedTrades); Assert.AreEqual(1, closed.LosingTrades);
            Assert.AreEqual(-1m, closed.NetPnl); Assert.AreEqual(0m, closed.WinRatePercent);
        }

        [TestMethod]
        public void InconsistentOrderOrAccountStateIsRejectedWithoutMutatingInputs()
        {
            var tx = new[] { T(0, OrderSide.Buy, 1, 100, 899, 1, 0), T(1, OrderSide.Sell, 1, 102, 1000, 0, 2) };
            var points = new[] { P(1, 899, 1, 100, 100, 0, 1), P(2, 1000, 0, 0, 102, 2, 2) };
            Reject(() => HistoricalPerformanceCalculator.Calculate(0, points, tx));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points.Reverse(), tx));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, new[] { points[0], points[0] }, tx));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points, tx.Reverse()));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points, new[] { T(0, OrderSide.Buy, 1, 100, 899, 2, 0) }));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points, new[] { T(0, OrderSide.Buy, 1, 100, 898, 1, 0) }));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points.Take(1), tx));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, points, new PortfolioTransaction[] { null }));
            Reject(() => HistoricalPerformanceCalculator.Calculate(1000, new[] { P(1, 899, 1, 100, 100, 0, 2) }, tx.Take(1)));
            Assert.AreEqual(2, tx.Length); Assert.AreEqual(1L, tx[0].PositionAfter);
            var valid = HistoricalPerformanceCalculator.Calculate(1000, points, tx);
            Assert.AreEqual(1, valid.BreakevenTrades); Assert.AreEqual(0m, valid.WinRatePercent);
        }

        [TestMethod]
        public void PlaybackInspectionAndSaveDoNotRecalculateButLifecycleClearsOrRetainsEvidence()
        {
            var timer = new Timer(); var exporter = new Exporter();
            using (var vm = Create(timer, exporter))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.IsNull(vm.Performance);
                vm.StartReplayCommand.Execute(null);
                for (int i = 0; i < 6; i++) timer.Fire();
                var before = vm.Performance;
                Assert.AreEqual(9948m, before.CurrentEquity); Assert.IsNull(before.WinRatePercent);
                vm.PauseReplayCommand.Execute(null); Assert.AreSame(before, vm.Performance);
                vm.SelectedDecision = vm.Decisions[3]; Assert.AreSame(before, vm.Performance);
                vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult(); Assert.AreSame(before, vm.Performance);
                Assert.AreEqual(1, exporter.Calls);
                vm.StartReplayCommand.Execute(null); Assert.AreSame(before, vm.Performance); timer.Fire();
                Assert.AreEqual(16m, vm.Performance.NetPnl);
                before = vm.Performance; vm.CsvPath = "missing-performance.csv";
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreSame(before, vm.Performance);
                vm.CsvPath = Fixture; vm.LoadAsync().GetAwaiter().GetResult(); Assert.IsNull(vm.Performance);
                vm.InitialCash = "100"; vm.StartReplayCommand.Execute(null);
                for (int i = 0; i < 5; i++) timer.Fire();
                Assert.IsTrue(vm.IsStrategyFaulted); Assert.AreEqual(100m, vm.Performance.CurrentEquity);
                Assert.AreEqual(0m, vm.Performance.NetPnl); Assert.IsNull(vm.Performance.WinRatePercent);
                StringAssert.Contains(vm.PerformanceDescription, "N/A");
                vm.ResetReplayCommand.Execute(null); Assert.IsNull(vm.Performance);
                vm.SelectedStrategy = vm.StrategyOptions[0]; vm.StepReplayCommand.Execute(null); Assert.IsNull(vm.Performance);
            }
        }

        private static HistoricalEquityPoint P(int minute, decimal cash, long position, decimal average, decimal mark, decimal gross, decimal fees)
        {
            var bar = new Bar("BTCUSDT", Start.AddMinutes(minute - 1), Start.AddMinutes(minute), mark, mark, mark, mark, 0.1m);
            return new HistoricalEquityPoint(new HistoricalBarStrategyStepResult(bar, null, null, null,
                new PortfolioSnapshot(1000m, cash, position, average, mark, gross, fees), minute, false, false, null, null));
        }
        private static PortfolioTransaction T(int minute, OrderSide side, long quantity, decimal price, decimal cash, long position, decimal gross)
            => new PortfolioTransaction(new OrderExecution("manual-" + minute, "BTCUSDT", side, price, quantity, Start.AddMinutes(minute)),
                new ExecutionCost(price, 1m), cash, position, gross);
        private static void Reject(Action action) { try { action(); } catch (ArgumentException) { return; } Assert.Fail("Expected rejection."); }
        private static string Fixture => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
        private static HistoricalChartViewModel Create(Timer timer, Exporter exporter)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), interval => timer, new Dialog(), exporter);
            vm.CsvPath = Fixture; vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover"); return vm;
        }
        private static void Complete(HistoricalChartViewModel vm) { vm.LoadAsync().GetAwaiter().GetResult(); for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null); }
        private sealed class Dialog : ISaveRunDialog { public string ChoosePath(string suggestedFileName) => "fake.mrlrun.zip"; }
        private sealed class Exporter : IHistoricalRunExporter { internal int Calls; public void Export(HistoricalRunRecord record, string path) { Calls++; } }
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
