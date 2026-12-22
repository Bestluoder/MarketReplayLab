using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalBarStrategyCoordinatorTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void SimulatedCsv_ResamplesToSevenBars_RegistrySmaFillsNextOpenWithNetSixteen()
        {
            // Hand-authored simulated fixture, NOT exchange data. Expectations below are manual constants.
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData",
                "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            var source = new CsvHistoricalBarSource(path, "simulated-sma-regression", () => T.AddDays(1));
            var minuteData = source.Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(21), TimeSpan.FromMinutes(1)));
            Assert.AreEqual(21, minuteData.Bars.Count);
            Assert.AreEqual(T, minuteData.Bars[0].StartTimeUtc);
            Assert.AreEqual(T.AddMinutes(21), minuteData.Bars[20].EndTimeUtc);
            for (int index = 0; index < minuteData.Bars.Count; index++)
            {
                Assert.AreEqual(0.1m, minuteData.Bars[index].Volume);
                Assert.AreEqual(TimeSpan.FromMinutes(1), minuteData.Bars[index].EndTimeUtc - minuteData.Bars[index].StartTimeUtc);
                if (index > 0) Assert.AreEqual(minuteData.Bars[index - 1].EndTimeUtc, minuteData.Bars[index].StartTimeUtc);
            }
            // Load calls the real parser AND resampler; no test-side aggregation or SMA implementation.
            var data = source.Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(21), TimeSpan.FromMinutes(3)));
            Assert.AreEqual(7, data.Bars.Count);
            Assert.AreEqual(TimeSpan.FromMinutes(1), data.BaseInterval);
            Assert.AreEqual(TimeSpan.FromMinutes(3), data.TargetInterval);
            Assert.AreEqual("BTCUSDT", data.Symbol);
            Assert.AreEqual("simulated-sma-regression", data.SourceId);
            Assert.AreEqual(T, data.RequestedStartTimeUtc);
            Assert.AreEqual(T.AddMinutes(21), data.RequestedEndTimeUtc);
            Assert.IsFalse(data.SkippedLeadingPartialBucket);
            Assert.IsFalse(data.SkippedTrailingPartialBucket);
            CollectionAssert.AreEqual(new decimal[] { 100m, 99m, 98m, 101m, 97m, 96m, 95m }, data.Bars.Select(b => b.Close).ToArray());
            CollectionAssert.AreEqual(new decimal[] { 100m, 99m, 98m, 98m, 101m, 97m, 103m }, data.Bars.Select(b => b.Open).ToArray());
            CollectionAssert.AreEqual(new decimal[] { 101m, 100m, 99m, 102m, 102m, 98m, 104m }, data.Bars.Select(b => b.High).ToArray());
            CollectionAssert.AreEqual(new decimal[] { 99m, 98m, 97m, 97m, 96m, 95m, 94m }, data.Bars.Select(b => b.Low).ToArray());
            CollectionAssert.AreEqual(new decimal[] { 0.3m, 0.3m, 0.3m, 0.3m, 0.3m, 0.3m, 0.3m }, data.Bars.Select(b => b.Volume).ToArray());
            CollectionAssert.AreEqual(new[] { T, T.AddMinutes(3), T.AddMinutes(6), T.AddMinutes(9), T.AddMinutes(12), T.AddMinutes(15), T.AddMinutes(18) },
                data.Bars.Select(b => b.StartTimeUtc).ToArray());
            CollectionAssert.AreEqual(new[] { T.AddMinutes(3), T.AddMinutes(6), T.AddMinutes(9), T.AddMinutes(12), T.AddMinutes(15), T.AddMinutes(18), T.AddMinutes(21) },
                data.Bars.Select(b => b.EndTimeUtc).ToArray());

            var strategy = new BuiltInStrategyRegistry().Create("sma-crossover", "BTCUSDT");
            Assert.IsInstanceOfType(strategy, typeof(SmaCrossoverStrategy));
            Assert.AreEqual(2, ((SmaCrossoverStrategy)strategy).FastPeriod);
            Assert.AreEqual(3, ((SmaCrossoverStrategy)strategy).SlowPeriod);
            var portfolio = new LongOnlyPortfolio("BTCUSDT", 10000m, new FixedExecutionCostModel(1m, 0.1m));
            var coordinator = new HistoricalBarStrategyCoordinator(new HistoricalBarStrategySettings("BTCUSDT", 10), strategy, portfolio);
            var steps = data.Bars.Select(coordinator.ProcessBar).ToArray();
            // Third baseline: 98.5 < 99; fourth: 99.5 > 99 1/3; fifth: 99 > 98 2/3;
            // sixth: 96.5 < 98; seventh: 95.5 < 96. Reference closes are NOT fill prices.
            CollectionAssert.AreEqual(new[] { StrategyDecisionKind.Hold, StrategyDecisionKind.Hold, StrategyDecisionKind.Hold,
                StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold, StrategyDecisionKind.ExitLong, StrategyDecisionKind.Hold },
                steps.Select(s => s.Decision.Kind).ToArray());
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4, 5, 6, 7 }, steps.Select(s => s.EventSequence).ToArray());
            Assert.AreEqual(2, steps.Count(s => s.NewPendingOrder != null));
            Assert.AreEqual(2, steps.Count(s => s.Execution != null));
            Assert.AreEqual(2, steps.Count(s => s.Transaction != null));
            foreach (int index in new[] { 0, 1, 2, 3, 5 }) Assert.IsNull(steps[index].Execution);
            Assert.IsTrue(steps.All(s => !s.IsFaulted && !s.IsCompleted));

            var buySignal = steps[3].NewPendingOrder;
            var buy = steps[4];
            Assert.AreEqual("sma-crossover-1", buySignal.OrderId);
            Assert.AreEqual(101m, buySignal.ReferencePrice);
            Assert.AreEqual(4L, buySignal.CreatedEventSequence);
            Assert.AreSame(buySignal, buy.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.Executed, buy.OrderResult.Outcome);
            Assert.AreEqual(5L, buy.OrderResult.EventSequence);
            Assert.AreEqual(T.AddMinutes(12), buySignal.CreatedTimeUtc);
            Assert.AreEqual(T.AddMinutes(12), buy.Execution.TimestampUtc);
            Assert.AreEqual(OrderSide.Buy, buy.Execution.Side);
            Assert.AreEqual(10L, buy.Execution.ExecutedQuantity);
            Assert.AreEqual(101m, buy.Execution.ExecutionPrice);
            Assert.AreEqual(101.1m, buy.Transaction.EffectivePrice);
            Assert.AreEqual(1m, buy.Transaction.Fee);
            Assert.AreEqual(8988m, buy.Portfolio.Cash);
            Assert.AreEqual(10L, buy.Portfolio.PositionQuantity);

            var sellSignal = steps[5].NewPendingOrder;
            var sell = steps[6];
            Assert.AreEqual("sma-crossover-2", sellSignal.OrderId);
            Assert.AreEqual(96m, sellSignal.ReferencePrice);
            Assert.AreEqual(6L, sellSignal.CreatedEventSequence);
            Assert.AreSame(sellSignal, sell.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.Executed, sell.OrderResult.Outcome);
            Assert.AreEqual(7L, sell.OrderResult.EventSequence);
            Assert.AreEqual(T.AddMinutes(18), sellSignal.CreatedTimeUtc);
            Assert.AreEqual(T.AddMinutes(18), sell.Execution.TimestampUtc);
            Assert.AreEqual(OrderSide.Sell, sell.Execution.Side);
            Assert.AreEqual(10L, sell.Execution.ExecutedQuantity);
            Assert.AreEqual(103m, sell.Execution.ExecutionPrice);
            Assert.AreEqual(102.9m, sell.Transaction.EffectivePrice);
            Assert.AreEqual(1m, sell.Transaction.Fee);
            Assert.AreEqual(18m, sell.Transaction.RealizedPnlGross);
            Assert.IsNull(sell.NewPendingOrder);
            Assert.IsNull(coordinator.PendingOrder);

            var finished = coordinator.Complete();
            Assert.IsTrue(finished.IsCompleted);
            Assert.IsFalse(finished.IsFaulted);
            Assert.AreEqual(8L, finished.EventSequence);
            Assert.IsNull(finished.OrderResult);
            Assert.IsNull(finished.Execution);
            Assert.IsNull(finished.Transaction);
            Assert.IsNull(finished.Decision);
            Assert.AreEqual(2, coordinator.OrderResults.Count);
            Assert.AreEqual(2, portfolio.Transactions.Count);
            Assert.AreSame(buy.Transaction, portfolio.Transactions[0]);
            Assert.AreSame(sell.Transaction, portfolio.Transactions[1]);
            Assert.AreEqual(18m, finished.Portfolio.RealizedPnlGross);
            Assert.AreEqual(2m, finished.Portfolio.TotalFees);
            Assert.AreEqual(16m, finished.Portfolio.NetPnl);
            Assert.AreEqual(10016m, finished.Portfolio.Cash);
            Assert.AreEqual(10016m, finished.Portfolio.Equity);
            Assert.AreEqual(0L, finished.Portfolio.PositionQuantity);
            Assert.AreEqual(95m, finished.Portfolio.LastMarketPrice);
            Assert.AreSame(finished, coordinator.Complete());
            Assert.AreEqual(2, portfolio.Transactions.Count);
        }

        [TestMethod]
        public void FixedFourBars_FillOnlyNextOpenAndFinishWithNetSixteen()
        {
            var portfolio = Portfolio();
            var strategy = new Script(StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold,
                StrategyDecisionKind.ExitLong, StrategyDecisionKind.Hold);
            var c = Coordinator(strategy, portfolio);
            var one = c.ProcessBar(B(0, 99m, 100m));
            Assert.AreEqual(1L, one.EventSequence);
            Assert.IsNull(one.OrderResult);
            Assert.IsNull(one.Execution);
            Assert.AreEqual("script-1", one.NewPendingOrder.OrderId);
            Assert.AreEqual(100m, one.Decision.ReferencePrice);
            Assert.AreEqual(0L, one.Portfolio.PositionQuantity);
            Assert.AreEqual(1L, one.NewPendingOrder.CreatedEventSequence);

            var two = c.ProcessBar(B(1, 101m, 102m));
            Assert.AreEqual(2L, two.EventSequence);
            Assert.AreSame(one.NewPendingOrder, two.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.Executed, two.OrderResult.Outcome);
            Assert.AreEqual(2L, two.OrderResult.EventSequence);
            Assert.AreEqual(T.AddMinutes(1), two.Execution.TimestampUtc);
            Assert.AreEqual(one.Decision.BarEndTimeUtc, two.Execution.TimestampUtc);
            Assert.IsTrue(one.NewPendingOrder.CreatedEventSequence < two.EventSequence);
            Assert.AreEqual(101m, two.Execution.ExecutionPrice);
            Assert.AreEqual(10L, two.Execution.ExecutedQuantity);
            Assert.AreEqual(OrderSide.Buy, two.Execution.Side);
            Assert.AreEqual(101.1m, two.Transaction.EffectivePrice);
            Assert.AreEqual(8988m, two.Portfolio.Cash);
            Assert.AreEqual(102m, two.Portfolio.LastMarketPrice);
            Assert.AreEqual(9m, two.Portfolio.UnrealizedPnl);
            Assert.AreEqual(10L, two.Portfolio.PositionQuantity);

            var three = c.ProcessBar(B(2, 102m, 104m));
            Assert.IsNull(three.Execution);
            Assert.AreEqual(3L, three.EventSequence);
            Assert.AreEqual("script-2", three.NewPendingOrder.OrderId);
            Assert.AreEqual(OrderSide.Sell, three.NewPendingOrder.Side);
            Assert.AreEqual(10L, three.NewPendingOrder.Quantity);
            Assert.AreEqual(104m, three.NewPendingOrder.ReferencePrice);
            var four = c.ProcessBar(B(3, 103m, 99m));
            Assert.AreEqual(4L, four.EventSequence);
            Assert.AreEqual(T.AddMinutes(3), four.Execution.TimestampUtc);
            Assert.AreEqual(103m, four.Execution.ExecutionPrice);
            Assert.AreEqual(102.9m, four.Transaction.EffectivePrice);
            Assert.AreEqual(18m, four.Transaction.RealizedPnlGross);
            Assert.AreEqual(18m, four.Portfolio.RealizedPnlGross);
            Assert.AreEqual(2m, four.Portfolio.TotalFees);
            Assert.AreEqual(16m, four.Portfolio.NetPnl);
            Assert.AreEqual(10016m, four.Portfolio.Cash);
            Assert.AreEqual(10016m, four.Portfolio.Equity);
            Assert.AreEqual(0L, four.Portfolio.PositionQuantity);
            Assert.AreEqual(2, portfolio.Transactions.Count);
            Assert.IsFalse(four.IsCompleted);
            var complete = c.Complete();
            Assert.AreEqual(5L, complete.EventSequence);
            Assert.IsTrue(complete.IsCompleted);
            Assert.AreEqual(10016m, complete.Portfolio.Equity);
            Assert.IsNull(complete.Bar);
            Assert.IsNull(complete.Execution);
            Assert.AreSame(complete, c.Complete());
            Assert.AreEqual(5L, c.EventSequence);
            Reject<InvalidOperationException>(() => c.ProcessBar(B(4, 100m, 100m)));
            Assert.AreEqual(0L, one.Portfolio.PositionQuantity, "Earlier step remains immutable.");
        }

        [TestMethod]
        public void FillThenCloseMarkAreVisibleBeforeStrategyAndExitCanBeQueued()
        {
            var p = Portfolio();
            var s = new Script(StrategyDecisionKind.EnterLong, StrategyDecisionKind.ExitLong);
            s.Observe = bar =>
            {
                if (bar.StartTimeUtc != T.AddMinutes(1)) return;
                Assert.AreEqual(1, p.Transactions.Count);
                Assert.AreEqual(10L, p.Snapshot.PositionQuantity);
                Assert.AreEqual(105m, p.Snapshot.LastMarketPrice);
                Assert.AreEqual(39m, p.Snapshot.UnrealizedPnl);
            };
            var c = Coordinator(s, p);
            c.ProcessBar(B(0, 100m, 100m));
            var step = c.ProcessBar(B(1, 101m, 105m));
            Assert.AreEqual(OrderSide.Buy, step.Execution.Side);
            Assert.AreEqual(OrderSide.Sell, step.NewPendingOrder.Side);
            Assert.AreEqual(1, p.Transactions.Count, "New sell cannot fill on this bar.");
        }

        [TestMethod]
        public void HoldFlatExitAndLongEntryPreserveDecisionsWithoutNewOrders()
        {
            var c = Coordinator(new Script(StrategyDecisionKind.Hold, StrategyDecisionKind.ExitLong,
                StrategyDecisionKind.EnterLong, StrategyDecisionKind.EnterLong));
            var hold = c.ProcessBar(B(0, 100m, 100m));
            Assert.AreEqual(StrategyDecisionKind.Hold, hold.Decision.Kind);
            Assert.IsNull(hold.NewPendingOrder);
            var exit = c.ProcessBar(B(1, 100m, 100m));
            Assert.AreEqual(StrategyDecisionKind.ExitLong, exit.Decision.Kind);
            Assert.IsNull(exit.NewPendingOrder);
            c.ProcessBar(B(2, 100m, 100m));
            var entry = c.ProcessBar(B(3, 101m, 101m));
            Assert.AreEqual(StrategyDecisionKind.EnterLong, entry.Decision.Kind);
            Assert.IsNull(entry.NewPendingOrder);
            Assert.AreEqual(10L, entry.Portfolio.PositionQuantity);
        }

        [TestMethod]
        public void InvalidBarsLeavePendingPortfolioSequenceAndStrategyUntouched()
        {
            var p = Portfolio();
            var s = new Script(StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold);
            var c = Coordinator(s, p);
            var first = c.ProcessBar(B(0, 100m, 100m));
            var original = p.Snapshot;
            foreach (Bar invalid in new[] { B(0, 100m, 100m), B(-1, 100m, 100m),
                new Bar("ETHUSDT", T.AddMinutes(1), T.AddMinutes(2), 100, 100, 100, 100, 1),
                new Bar("BTCUSDT", T.AddSeconds(30), T.AddSeconds(90), 100, 100, 100, 100, 1) })
            {
                Reject<ArgumentException>(() => c.ProcessBar(invalid));
                Assert.AreSame(first.NewPendingOrder, c.PendingOrder);
                Assert.AreSame(first, c.LastStepResult);
                Assert.AreSame(original, p.Snapshot);
                Assert.AreEqual(0, p.Transactions.Count);
                Assert.AreEqual(1L, c.EventSequence);
                Assert.AreEqual(1, s.Calls);
                Assert.IsFalse(c.IsFaulted);
            }
            Reject<ArgumentNullException>(() => c.ProcessBar(null));
            Assert.AreSame(first.NewPendingOrder, c.PendingOrder);
            var second = c.ProcessBar(B(1, 101m, 101m));
            Assert.AreEqual("script-1", second.Execution.OrderId);
            Assert.IsNull(c.PendingOrder);
        }

        [TestMethod]
        public void PendingOrderCannotBeOverwrittenByDuplicateOrReentrantDecision()
        {
            var s = new Script(StrategyDecisionKind.EnterLong, StrategyDecisionKind.EnterLong);
            var c = Coordinator(s);
            s.Observe = bar =>
            {
                Reject<InvalidOperationException>(() => c.ProcessBar(bar));
                Reject<InvalidOperationException>(() => c.Complete());
            };
            var first = c.ProcessBar(B(0, 100m, 100m));
            Reject<ArgumentException>(() => c.ProcessBar(B(0, 100m, 100m)));
            Assert.AreSame(first.NewPendingOrder, c.PendingOrder);
            Assert.AreEqual(1, s.Calls);
            var second = c.ProcessBar(B(1, 101m, 101m));
            Assert.AreEqual("script-1", second.Execution.OrderId);
            Assert.IsNull(second.NewPendingOrder);
            Assert.AreEqual(1, c.OrderResults.Count);
        }

        [TestMethod]
        public void BuyAndHoldKeepsOpenPositionValuedAtFinalCloseWithoutLiquidation()
        {
            var p = Portfolio();
            var c = Coordinator(new BuyAndHoldStrategy("BTCUSDT"), p);
            var first = c.ProcessBar(B(0, 100m, 100m));
            Assert.IsNull(first.Execution);
            Assert.AreEqual("buy-and-hold-1", first.NewPendingOrder.OrderId);
            c.ProcessBar(B(1, 101m, 105m));
            var done = c.Complete();
            Assert.AreEqual(10L, done.Portfolio.PositionQuantity);
            Assert.AreEqual(8988m, done.Portfolio.Cash);
            Assert.AreEqual(101.1m, done.Portfolio.AverageEntryPrice);
            Assert.AreEqual(39m, done.Portfolio.UnrealizedPnl);
            Assert.AreEqual(38m, done.Portfolio.NetPnl);
            Assert.AreEqual(10038m, done.Portfolio.Equity);
            Assert.AreEqual(1, p.Transactions.Count);
            Assert.IsNull(done.Execution);
            Assert.IsNull(done.OrderResult);
        }

        [TestMethod]
        public void FinalSignalIsRecordedUnexecutedAndCompleteIsIdempotent()
        {
            var c = Coordinator(new Script(StrategyDecisionKind.EnterLong));
            var first = c.ProcessBar(B(0, 100m, 100m));
            var done = c.Complete();
            Assert.AreSame(first.NewPendingOrder, done.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.UnexecutedNoNextBar, done.OrderResult.Outcome);
            Assert.IsNull(done.Execution);
            Assert.IsNull(done.Transaction);
            Assert.IsNull(done.Decision);
            Assert.IsNull(c.PendingOrder);
            Assert.AreEqual(0L, done.Portfolio.PositionQuantity);
            Assert.AreEqual(10000m, done.Portfolio.Cash);
            Assert.AreEqual(1, c.OrderResults.Count);
            Assert.AreSame(done, c.Complete());
            Assert.AreEqual(1, c.OrderResults.Count);
            Assert.AreEqual(2L, done.EventSequence);
        }

        [TestMethod]
        public void InsufficientCashFaultRetainsAttemptedExecutionAndCannotContinueOrFinish()
        {
            var p = Portfolio(100m);
            var c = Coordinator(new Script(StrategyDecisionKind.EnterLong), p);
            var first = c.ProcessBar(B(0, 100m, 100m));
            var snapshot = p.Snapshot;
            Reject<InvalidOperationException>(() => c.ProcessBar(B(1, 101m, 103m)));
            Assert.IsTrue(c.IsFaulted);
            Assert.IsNotNull(c.Failure);
            var failed = c.LastStepResult;
            Assert.IsTrue(failed.IsFaulted);
            Assert.IsFalse(failed.IsCompleted);
            Assert.AreEqual("BookExecution", failed.FailureStage);
            Assert.AreEqual(2L, failed.EventSequence);
            Assert.AreSame(first.NewPendingOrder, failed.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.BookingFailed, failed.OrderResult.Outcome);
            Assert.AreEqual(101m, failed.Execution.ExecutionPrice);
            Assert.AreEqual(T.AddMinutes(1), failed.Execution.TimestampUtc);
            Assert.IsNull(failed.Transaction);
            Assert.IsNull(failed.Decision);
            Assert.AreSame(snapshot, failed.Portfolio);
            Assert.AreEqual(0, p.Transactions.Count);
            Reject<InvalidOperationException>(() => c.ProcessBar(B(2, 101m, 103m)));
            Reject<InvalidOperationException>(() => c.Complete());
            Assert.AreSame(failed, c.LastStepResult);
            Assert.AreEqual(2L, c.EventSequence);
        }

        [TestMethod]
        public void ValuationFailureRetainsSuccessfulBookingWithoutPretendingRollback()
        {
            var p = Portfolio();
            var c = Coordinator(new Script(StrategyDecisionKind.EnterLong), p);
            c.ProcessBar(B(0, 100m, 100m));
            Reject<InvalidOperationException>(() => c.ProcessBar(B(1, 101m, decimal.MaxValue)));
            Assert.AreEqual("MarkToMarket", c.LastStepResult.FailureStage);
            Assert.AreEqual(HistoricalBarOrderOutcome.Executed, c.LastStepResult.OrderResult.Outcome);
            Assert.AreEqual(1, p.Transactions.Count);
            Assert.AreEqual(8988m, c.LastStepResult.Portfolio.Cash);
            Assert.AreEqual(10L, c.LastStepResult.Portfolio.PositionQuantity);
            Assert.IsNull(c.LastStepResult.Decision);
        }

        [TestMethod]
        public void GapsUseNextObservedOpenEvenWithZeroBarVolumeAndIdsRepeatAcrossFreshRuns()
        {
            foreach (int run in new[] { 1, 2 })
            {
                var c = Coordinator(new Script(StrategyDecisionKind.EnterLong));
                c.ProcessBar(B(0, 100m, 100m));
                var next = c.ProcessBar(B(10, 101m, 102m));
                Assert.AreEqual("script-1", next.Execution.OrderId);
                Assert.AreEqual(T.AddMinutes(10), next.Execution.TimestampUtc);
                Assert.AreEqual(10L, next.Execution.ExecutedQuantity);
                Assert.AreEqual(0m, next.Bar.Volume);
            }
        }

        [TestMethod]
        public void ResultsAreGetOnlyAndOrderHistoryIsReadOnly()
        {
            var c = Coordinator(new Script(StrategyDecisionKind.EnterLong));
            var result = c.ProcessBar(B(0, 100m, 100m));
            c.Complete();
            foreach (Type type in new[] { typeof(HistoricalBarStrategyStepResult), typeof(HistoricalBarPendingOrder), typeof(HistoricalBarOrderResult) })
            {
                Assert.IsTrue(type.IsSealed);
                Assert.IsTrue(type.GetProperties().All(p => p.GetSetMethod(true) == null));
            }
            Reject<NotSupportedException>(() => ((IList<HistoricalBarOrderResult>)c.OrderResults).Clear());
            Assert.AreEqual("script-1", result.NewPendingOrder.OrderId);
            Assert.AreEqual(0L, result.Portfolio.PositionQuantity);
        }

        [TestMethod]
        public void SettingsValidateIdentityQuantityAndDependenciesBeforeStrategyReset()
        {
            Reject<ArgumentException>(() => new HistoricalBarStrategySettings(" ", 10));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalBarStrategySettings("BTCUSDT", 0));
            Reject<ArgumentOutOfRangeException>(() => new HistoricalBarStrategySettings("BTCUSDT", -1));
            var s = new Script();
            Reject<ArgumentException>(() => new HistoricalBarStrategyCoordinator(new HistoricalBarStrategySettings("ETHUSDT", 10), s, Portfolio()));
            Assert.AreEqual(0, s.Resets);
            var c = Coordinator(s);
            Assert.AreEqual(1, s.Resets);
            var empty = c.Complete();
            Assert.IsTrue(empty.IsCompleted);
            Assert.AreEqual(1L, empty.EventSequence);
            Assert.AreEqual(10000m, empty.Portfolio.Equity);
            Assert.AreSame(empty, c.Complete());
        }

        [TestMethod]
        public void FinalExitIsUnexecutedAndDoesNotLiquidateExistingPosition()
        {
            var p = Portfolio();
            var c = Coordinator(new Script(StrategyDecisionKind.EnterLong, StrategyDecisionKind.ExitLong), p);
            c.ProcessBar(B(0, 100m, 100m));
            var last = c.ProcessBar(B(1, 101m, 105m));
            Assert.AreEqual(OrderSide.Sell, last.NewPendingOrder.Side);
            var complete = c.Complete();
            Assert.AreSame(last.NewPendingOrder, complete.OrderResult.Order);
            Assert.AreEqual(HistoricalBarOrderOutcome.UnexecutedNoNextBar, complete.OrderResult.Outcome);
            Assert.AreEqual(10L, complete.Portfolio.PositionQuantity);
            Assert.AreEqual(10038m, complete.Portfolio.Equity);
            Assert.AreEqual(1m, complete.Portfolio.TotalFees);
            Assert.AreEqual(1, p.Transactions.Count);
            Assert.IsNull(complete.Execution);
            Assert.AreEqual(2, c.OrderResults.Count);
        }

        [TestMethod]
        public void InvalidStrategyDecisionFaultsAfterCloseMarkWithoutQueueing()
        {
            foreach (Func<Bar, StrategyDecision> invalid in new Func<Bar, StrategyDecision>[]
            {
                bar => null,
                bar => new StrategyDecision("wrong-id", bar, StrategyDecisionKind.EnterLong),
                bar => new StrategyDecision("script", bar, (StrategyDecisionKind)99),
                bar => new StrategyDecision("script", B(1, 100m, 100m), StrategyDecisionKind.EnterLong)
            })
            {
                var p = Portfolio();
                var s = new Script { DecisionFactory = invalid };
                var c = Coordinator(s, p);
                Reject<InvalidOperationException>(() => c.ProcessBar(B(0, 100m, 102m)));
                Assert.IsTrue(c.IsFaulted);
                Assert.AreEqual("Strategy", c.LastStepResult.FailureStage);
                Assert.AreEqual(102m, c.LastStepResult.Portfolio.LastMarketPrice);
                Assert.AreEqual(0, c.OrderResults.Count);
                Assert.IsNull(c.PendingOrder);
                Assert.IsNull(c.LastStepResult.Execution);
                Reject<InvalidOperationException>(() => c.ProcessBar(B(1, 101m, 102m)));
            }
        }

        [TestMethod]
        public void ConstructorRejectsMissingOrUsedDependenciesWithoutResettingStrategy()
        {
            var settings = new HistoricalBarStrategySettings("BTCUSDT", 10);
            var s = new Script();
            Reject<ArgumentNullException>(() => new HistoricalBarStrategyCoordinator(null, s, Portfolio()));
            Reject<ArgumentNullException>(() => new HistoricalBarStrategyCoordinator(settings, null, Portfolio()));
            Reject<ArgumentNullException>(() => new HistoricalBarStrategyCoordinator(settings, s, null));
            var p = Portfolio();
            p.MarkToMarket(new MarketTick("BTCUSDT", T, 100m, 0));
            var snapshot = p.Snapshot;
            Reject<ArgumentException>(() => new HistoricalBarStrategyCoordinator(settings, s, p));
            Assert.AreSame(snapshot, p.Snapshot);
            Assert.AreEqual(0, s.Resets);
            Reject<ArgumentException>(() => new HistoricalBarStrategyCoordinator(settings, s,
                new LongOnlyPortfolio("ETHUSDT", 10000m, new FixedExecutionCostModel(0m, 0m))));
            Assert.AreEqual(0, s.Resets);
        }

        private static Bar B(int index, decimal open, decimal close) => new Bar("BTCUSDT", T.AddMinutes(index), T.AddMinutes(index + 1),
            open, Math.Max(open, close), Math.Min(open, close), close, 0m);
        private static LongOnlyPortfolio Portfolio(decimal cash = 10000m) => new LongOnlyPortfolio("BTCUSDT", cash, new FixedExecutionCostModel(1m, 0.1m));
        private static HistoricalBarStrategyCoordinator Coordinator(IStrategy s, LongOnlyPortfolio p = null)
            => new HistoricalBarStrategyCoordinator(new HistoricalBarStrategySettings("BTCUSDT", 10), s, p ?? Portfolio());
        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); } catch (T) { return; }
            Assert.Fail("Expected " + typeof(T).Name);
        }
        private sealed class Script : IStrategy
        {
            private readonly StrategyDecisionKind[] decisions;
            internal Action<Bar> Observe;
            internal Func<Bar, StrategyDecision> DecisionFactory;
            internal int Calls { get; private set; }
            internal int Resets { get; private set; }
            internal Script(params StrategyDecisionKind[] decisions) { this.decisions = decisions; }
            public string Id => "script";
            public string Symbol => "BTCUSDT";
            public StrategyDecision OnBarClosed(Bar bar)
            {
                Observe?.Invoke(bar);
                var kind = Calls < decisions.Length ? decisions[Calls] : StrategyDecisionKind.Hold;
                Calls++;
                return DecisionFactory == null ? new StrategyDecision(Id, bar, kind) : DecisionFactory(bar);
            }
            public void Reset() { Calls = 0; Resets++; }
        }
    }
}
