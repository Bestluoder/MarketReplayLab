using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalStrategyComparisonTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void SameSevenBarsAndCostsProduceManualSmaAndBuyHoldResults()
        {
            var data = Sample();
            var request = Request(data);
            var results = new HistoricalStrategyComparisonRunner().Run(request);
            CollectionAssert.AreEqual(new[] { "sma-crossover", "buy-and-hold" }, results.Select(r => r.StrategyId).ToArray());
            foreach (var r in results)
            {
                Assert.AreSame(request, r.Request);
                Assert.AreEqual(StrategyComparisonStatus.Completed, r.Status);
                Assert.IsNull(r.ErrorMessage);
                Assert.IsNull(r.FailureStage);
                Assert.AreEqual(8, r.Steps.Count);
                Assert.IsTrue(r.Steps[7].IsCompleted);
                Assert.AreEqual(10000m, r.Portfolio.InitialCash);
                for (int i = 0; i < 7; i++) Assert.AreSame(data.Bars[i], r.Steps[i].Bar);
                foreach (var transaction in r.Transactions)
                { Assert.AreEqual(10L, transaction.Quantity); Assert.AreEqual(1m, transaction.Fee); }
            }
            var sma = results[0];
            Assert.AreEqual(2, sma.OrderCount); Assert.AreEqual(2, sma.TransactionCount);
            Assert.AreEqual(101.1m, sma.Transactions[0].EffectivePrice);
            Assert.AreEqual(102.9m, sma.Transactions[1].EffectivePrice);
            Assert.AreEqual(T.AddMinutes(12), sma.Transactions[0].ExecutionTimeUtc);
            Assert.AreEqual(T.AddMinutes(18), sma.Transactions[1].ExecutionTimeUtc);
            Assert.IsNull(sma.Steps[3].Execution); Assert.IsNull(sma.Steps[5].Execution);
            Assert.AreEqual(10016m, sma.Portfolio.Cash); Assert.AreEqual(10016m, sma.Portfolio.Equity);
            Assert.AreEqual(0L, sma.Portfolio.PositionQuantity);
            Assert.AreEqual(18m, sma.Portfolio.RealizedPnlGross); Assert.AreEqual(2m, sma.Portfolio.TotalFees);
            Assert.AreEqual(16m, sma.Performance.NetPnl); Assert.AreEqual(0.16m, sma.Performance.TotalReturnPercent);
            Assert.AreEqual(52m, sma.Performance.MaximumDrawdown); Assert.AreEqual(0.52m, sma.Performance.MaximumDrawdownPercent);
            Assert.AreEqual(1, sma.Performance.ClosedTrades); Assert.AreEqual(100m, sma.Performance.WinRatePercent);
            var hold = results[1];
            Assert.AreEqual(1, hold.OrderCount); Assert.AreEqual(1, hold.TransactionCount);
            Assert.IsNull(hold.Steps[0].Execution);
            Assert.AreEqual(T.AddMinutes(3), hold.Transactions[0].ExecutionTimeUtc);
            Assert.AreEqual(99m, hold.Transactions[0].ExecutionPrice); Assert.AreEqual(99.1m, hold.Transactions[0].EffectivePrice);
            Assert.AreEqual(9008m, hold.Portfolio.Cash); Assert.AreEqual(9958m, hold.Portfolio.Equity);
            Assert.AreEqual(10L, hold.Portfolio.PositionQuantity); Assert.AreEqual(99.1m, hold.Portfolio.AverageEntryPrice);
            Assert.AreEqual(-41m, hold.Portfolio.UnrealizedPnl); Assert.AreEqual(1m, hold.Portfolio.TotalFees);
            Assert.AreEqual(-42m, hold.Performance.NetPnl); Assert.AreEqual(-0.42m, hold.Performance.TotalReturnPercent);
            Assert.AreEqual(60m, hold.Performance.MaximumDrawdown);
            Assert.IsTrue(Math.Abs(hold.Performance.MaximumDrawdownPercent - 0.598922m) <= 0.000001m);
            Assert.AreEqual(0, hold.Performance.ClosedTrades); Assert.IsNull(hold.Performance.WinRatePercent);
        }

        [TestMethod]
        public void ReversingAndRepeatingCandidatesDoesNotShareStrategyOrAccountState()
        {
            var data = Sample(); var runner = new HistoricalStrategyComparisonRunner();
            var original = runner.Run(Request(data));
            var reversed = runner.Run(new HistoricalStrategyComparisonRequest(data,
                new[] { "buy-and-hold", "sma-crossover" }, 10000m, 10L, 1m, 0.1m));
            var repeated = runner.Run(Request(data));
            Assert.AreEqual("buy-and-hold", reversed[0].StrategyId);
            Assert.AreEqual(-42m, reversed[0].Performance.NetPnl); Assert.AreEqual(16m, reversed[1].Performance.NetPnl);
            Assert.AreEqual(16m, repeated[0].Performance.NetPnl); Assert.AreEqual(-42m, repeated[1].Performance.NetPnl);
            Assert.AreEqual("sma-crossover-1", repeated[0].Orders[0].Order.OrderId);
            Assert.AreEqual("buy-and-hold-1", repeated[1].Orders[0].Order.OrderId);
            Assert.AreNotSame(original[0].Steps[0], repeated[0].Steps[0]);
            Assert.AreNotSame(original[0].Portfolio, repeated[0].Portfolio);
            var noCosts = runner.Run(new HistoricalStrategyComparisonRequest(data,
                new[] { "sma-crossover", "buy-and-hold" }, 10000m, 10L, 0m, 0m));
            Assert.AreEqual(20m, noCosts[0].Performance.NetPnl); Assert.AreEqual(-40m, noCosts[1].Performance.NetPnl);
            Assert.AreEqual(0m, noCosts[0].Portfolio.TotalFees); Assert.AreEqual(0m, noCosts[1].Portfolio.TotalFees);
        }

        [TestMethod]
        public void FaultedSmaRetainsEvidenceAndDoesNotPreventNextCandidateCompleting()
        {
            // SMA needs 1012 at Bar 5; Buy/Hold needs 992 at Bar 2. Same cash/costs for both.
            var results = new HistoricalStrategyComparisonRunner().Run(Request(Sample(), 1000m));
            var fault = results[0];
            Assert.AreEqual(StrategyComparisonStatus.Faulted, fault.Status);
            StringAssert.Contains(fault.ErrorMessage, "Insufficient cash");
            Assert.AreEqual("BookExecution", fault.FailureStage);
            Assert.AreEqual(5, fault.Steps.Count); Assert.IsTrue(fault.Steps[4].IsFaulted);
            Assert.AreEqual(HistoricalBarOrderOutcome.BookingFailed, fault.Orders[0].Outcome);
            Assert.AreEqual(1, fault.OrderCount); Assert.AreEqual(0, fault.TransactionCount);
            Assert.IsNotNull(fault.Steps[4].Execution); Assert.IsNull(fault.Steps[4].Transaction);
            Assert.AreEqual(1000m, fault.Portfolio.Cash); Assert.AreEqual(0m, fault.Performance.NetPnl);
            Assert.AreEqual(0L, fault.Portfolio.PositionQuantity);
            Assert.AreEqual(StrategyComparisonStatus.Completed, results[1].Status);
            Assert.AreEqual(8m, results[1].Portfolio.Cash); Assert.AreEqual(958m, results[1].Portfolio.Equity);
            Assert.AreEqual(-42m, results[1].Performance.NetPnl); Assert.AreEqual(1, results[1].TransactionCount);
        }

        [TestMethod]
        public void InvalidCandidateIdsAndSettingsAreRejectedBeforeRunning()
        {
            var data = Sample();
            foreach (var ids in new[] { new string[0], new[] { "sma-crossover", "sma-crossover" },
                new[] { "sma-crossover", "SMA-CROSSOVER" }, new[] { "unknown" }, new[] { "" }, new string[] { null } })
                Reject<ArgumentException>(() => new HistoricalStrategyComparisonRequest(data, ids, 10000m, 10, 1m, 0.1m));
            Reject<ArgumentNullException>(() => new HistoricalStrategyComparisonRequest(data, null, 10000m, 10, 1m, 0.1m));
            Reject<ArgumentNullException>(() => Request(null));
            foreach (decimal cash in new[] { 0m, -1m }) Reject<ArgumentOutOfRangeException>(() => Request(data, cash));
            foreach (long qty in new[] { 0L, -1L }) Reject<ArgumentOutOfRangeException>(() =>
                new HistoricalStrategyComparisonRequest(data, new[] { "buy-and-hold" }, 10000m, qty, 1m, 0.1m));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalStrategyComparisonRequest(data, new[] { "buy-and-hold" }, 10000m, 10, -1m, 0m));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalStrategyComparisonRequest(data, new[] { "buy-and-hold" }, 10000m, 10, 0m, -1m));
            Reject<ArgumentNullException>(() => new HistoricalStrategyComparisonRunner().Run(null));
        }

        [TestMethod]
        public void InputsAndResultEvidenceAreImmutableAndDatasetBarsRemainIdentical()
        {
            var data = Sample(); var bars = data.Bars.ToArray(); var ids = new List<string> { "sma-crossover", "buy-and-hold" };
            var request = new HistoricalStrategyComparisonRequest(data, ids, 10000m, 10, 1m, 0.1m);
            ids.Clear(); ids.Add("unknown");
            var results = new HistoricalStrategyComparisonRunner().Run(request);
            Assert.AreEqual(2, results.Count); Assert.AreSame(data, request.DataSet);
            for (int i = 0; i < 7; i++) Assert.AreSame(bars[i], data.Bars[i]);
            CollectionAssert.AreEqual(new decimal[] { 100m, 99m, 98m, 101m, 97m, 96m, 95m }, data.Bars.Select(b => b.Close).ToArray());
            Assert.IsTrue(data.Bars.All(b => b.Volume == 0.3m));
            foreach (var type in new[] { typeof(HistoricalStrategyComparisonRequest), typeof(HistoricalStrategyComparisonResult) })
                Assert.IsTrue(type.IsSealed && type.GetProperties().All(p => p.GetSetMethod(true) == null));
            Reject<NotSupportedException>(() => ((IList<string>)request.StrategyIds).Clear());
            Reject<NotSupportedException>(() => ((IList<HistoricalStrategyComparisonResult>)results).Clear());
            Reject<NotSupportedException>(() => ((IList<HistoricalBarStrategyStepResult>)results[0].Steps).Clear());
            Reject<NotSupportedException>(() => ((IList<HistoricalBarOrderResult>)results[0].Orders).Clear());
            Reject<NotSupportedException>(() => ((IList<PortfolioTransaction>)results[0].Transactions).Clear());
        }

        [TestMethod]
        public void CancelledTokenStopsBeforeWorkAndLegacyApiRemainsEquivalent()
        {
            var request = Request(Sample());
            using (var cancel = new CancellationTokenSource())
            {
                cancel.Cancel(); int callbacks = 0;
                var runner = new HistoricalStrategyComparisonRunner((id, stage) => callbacks++);
                try { runner.Run(request, cancel.Token); Assert.Fail("Expected cancellation"); }
                catch (OperationCanceledException error) { Assert.AreEqual(cancel.Token, error.CancellationToken); }
                Assert.AreEqual(0, callbacks);
            }
            var old = new HistoricalStrategyComparisonRunner().Run(request);
            var explicitNone = new HistoricalStrategyComparisonRunner().Run(request, CancellationToken.None);
            Assert.AreEqual(16m, old[0].Performance.NetPnl); Assert.AreEqual(16m, explicitNone[0].Performance.NetPnl);
            Assert.AreEqual(-42m, old[1].Performance.NetPnl); Assert.AreEqual(-42m, explicitNone[1].Performance.NetPnl);
        }

        [TestMethod]
        public void CancellationAtCandidateBarAndPerformanceBoundariesNeverReturnsPartialResults()
        {
            foreach (string boundary in new[] { "CandidateStarting", "BarProcessed", "BeforePerformance", "AfterPerformance", "CandidateCompleted" })
            using (var cancel = new CancellationTokenSource())
            {
                int processed = 0, candidates = 0; bool triggered = false;
                var runner = new HistoricalStrategyComparisonRunner((id, stage) =>
                {
                    Assert.IsFalse(triggered, "Work continued beyond cancellation checkpoint");
                    if (stage == "CandidateStarting") candidates++;
                    if (stage == "BarProcessed") processed++;
                    if (stage == boundary && (stage != "BarProcessed" || processed == 3))
                    { triggered = true; cancel.Cancel(); }
                });
                IReadOnlyList<HistoricalStrategyComparisonResult> result = null;
                try { result = runner.Run(Request(Sample()), cancel.Token); Assert.Fail("Expected cancellation"); }
                catch (OperationCanceledException error) { Assert.AreEqual(cancel.Token, error.CancellationToken); }
                Assert.IsNull(result); Assert.IsTrue(triggered); Assert.AreEqual(1, candidates);
                if (boundary == "BarProcessed") Assert.AreEqual(3, processed);
                if (boundary == "CandidateCompleted") Assert.AreEqual(7, processed);
            }
        }

        private static HistoricalBarDataSet Sample() => new CsvHistoricalBarSource(Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv"),
            "simulated-comparison", () => T).Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(21), TimeSpan.FromMinutes(3)));
        private static HistoricalStrategyComparisonRequest Request(HistoricalBarDataSet data, decimal cash = 10000m)
            => new HistoricalStrategyComparisonRequest(data, new[] { "sma-crossover", "buy-and-hold" }, cash, 10L, 1m, 0.1m);
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); } catch (T) { return; } Assert.Fail("Expected " + typeof(T).Name); }
    }
}
