using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class StrategyReplayCoordinatorTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void FixedRoundTrip_OrdersOnlyFillOnLaterTicksAndNetProfitIsSixteen()
        {
            var portfolio = Portfolio();
            var strategy = new ScriptedStrategy(StrategyDecisionKind.EnterLong, StrategyDecisionKind.ExitLong);
            var replay = NewReplay(FixedTicks(), strategy, portfolio);
            replay.Start();
            var first = Step(replay);
            Assert.AreEqual(T.AddSeconds(30), first.Tick.TimestampUtc);
            Assert.AreEqual(0, first.CompletedBars.Count);
            Assert.AreEqual(0, first.Executions.Count);
            Assert.AreEqual(100m, first.Portfolio.LastMarketPrice);

            var buySignal = Step(replay);
            Assert.AreEqual(T.AddMinutes(1), buySignal.Tick.TimestampUtc);
            Assert.AreEqual(0, buySignal.Executions.Count);
            Assert.AreEqual(1, buySignal.CompletedBars.Count);
            AssertBar(buySignal.CompletedBars[0], T, T.AddMinutes(1), 100m, 100m, 10m);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, buySignal.Decisions[0].Kind);
            Assert.AreEqual(T.AddMinutes(1), buySignal.Decisions[0].BarEndTimeUtc);
            Assert.AreEqual(100m, buySignal.Decisions[0].ReferencePrice);
            AssertOrder(buySignal.SubmittedOrders[0], "script-1", OrderSide.Buy, 102m, 10L, T.AddMinutes(1));
            Assert.AreEqual(0L, buySignal.Portfolio.PositionQuantity);

            var buyFill = Step(replay);
            Assert.AreEqual(1, buyFill.Executions.Count);
            Assert.AreEqual("script-1", buyFill.Executions[0].OrderId);
            Assert.AreEqual(T.AddSeconds(90), buyFill.Executions[0].TimestampUtc);
            Assert.AreEqual(101m, buyFill.Executions[0].ExecutionPrice);
            Assert.AreEqual(10L, buyFill.Executions[0].ExecutedQuantity);
            Assert.AreEqual(8988m, buyFill.Portfolio.Cash);
            Assert.AreEqual(101.1m, buyFill.Portfolio.AverageEntryPrice);
            Assert.AreEqual(10L, buyFill.Portfolio.PositionQuantity);

            var sellSignal = Step(replay);
            Assert.AreEqual(0, sellSignal.Executions.Count);
            AssertBar(sellSignal.CompletedBars[0], T.AddMinutes(1), T.AddMinutes(2), 101m, 101m, 20m);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, sellSignal.Decisions[0].Kind);
            Assert.AreEqual(101m, sellSignal.Decisions[0].ReferencePrice);
            AssertOrder(sellSignal.SubmittedOrders[0], "script-2", OrderSide.Sell, 100m, 10L, T.AddMinutes(2));
            Assert.AreEqual(103m, sellSignal.Portfolio.LastMarketPrice);
            Assert.AreEqual(19m, sellSignal.Portfolio.UnrealizedPnl);

            var final = Step(replay);
            Assert.AreEqual(1, final.Executions.Count);
            Assert.AreEqual("script-2", final.Executions[0].OrderId);
            Assert.AreEqual(T.AddSeconds(150), final.Executions[0].TimestampUtc);
            Assert.AreEqual(103m, final.Executions[0].ExecutionPrice);
            Assert.AreEqual(10L, final.Executions[0].ExecutedQuantity);
            AssertBar(final.CompletedBars[0], T.AddMinutes(2), T.AddMinutes(3), 103m, 103m, 20m);
            Assert.AreEqual(StrategyDecisionKind.Hold, final.Decisions[0].Kind);
            Assert.AreEqual(0, final.SubmittedOrders.Count);
            Assert.AreEqual(18m, final.Portfolio.RealizedPnlGross);
            Assert.AreEqual(2m, final.Portfolio.TotalFees);
            Assert.AreEqual(16m, final.Portfolio.NetPnl);
            Assert.AreEqual(10016m, final.Portfolio.Cash);
            Assert.AreEqual(10016m, final.Portfolio.Equity);
            Assert.AreEqual(0L, final.Portfolio.PositionQuantity);
            Assert.IsTrue(final.IsSessionCompleted);
            Assert.IsTrue(replay.IsCompleted);
            Assert.AreEqual(2, portfolio.Transactions.Count);
            Assert.AreEqual(101.1m, portfolio.Transactions[0].EffectivePrice);
            Assert.AreEqual(102.9m, portfolio.Transactions[1].EffectivePrice);
            Assert.AreEqual(3, strategy.Bars.Count);
            Assert.AreEqual(OrderStatus.Submitted, buySignal.SubmittedOrders[0].Status);
            Assert.AreEqual(0L, buySignal.Portfolio.PositionQuantity);
            StrategyReplayStepResult noMore;
            Assert.IsFalse(replay.TryStep(out noMore));
            Assert.IsNull(noMore);
            replay.Start();
            Assert.IsFalse(replay.TryStep(out noMore));
            Assert.AreEqual(3, strategy.Bars.Count);
        }

        [TestMethod]
        public void BoundaryTick_FillAndMarkAreVisibleToStrategyBeforeExitSubmission()
        {
            var portfolio = Portfolio();
            var strategy = new ScriptedStrategy(StrategyDecisionKind.EnterLong, StrategyDecisionKind.ExitLong);
            strategy.Observe = bar =>
            {
                if (bar.EndTimeUtc == T.AddMinutes(1))
                {
                    Assert.AreEqual(101m, portfolio.Snapshot.LastMarketPrice);
                    Assert.AreEqual(0L, portfolio.Snapshot.PositionQuantity);
                }
                if (bar.EndTimeUtc == T.AddMinutes(2))
                {
                    Assert.AreEqual(1, portfolio.Transactions.Count);
                    Assert.AreEqual(10L, portfolio.Snapshot.PositionQuantity);
                    Assert.AreEqual(8988m, portfolio.Snapshot.Cash);
                    Assert.AreEqual(101m, portfolio.Snapshot.LastMarketPrice);
                }
            };
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m), Tick(120, 101m), Tick(150, 103m) },
                strategy, portfolio);
            replay.Start();
            Step(replay);
            Step(replay);
            var boundary = Step(replay);
            Assert.AreEqual(1, boundary.Executions.Count);
            Assert.AreEqual("script-1", boundary.Executions[0].OrderId);
            Assert.AreEqual(1, boundary.BookedTransactions.Count);
            Assert.AreEqual(1, boundary.SubmittedOrders.Count);
            Assert.AreEqual("script-2", boundary.SubmittedOrders[0].OrderId);
            Assert.AreEqual(OrderSide.Sell, boundary.SubmittedOrders[0].Side);
            Assert.AreEqual(10L, boundary.SubmittedOrders[0].Quantity);
            Assert.AreEqual(10016m, Step(replay).Portfolio.Equity);
        }

        [TestMethod]
        public void HoldAndFlatExit_AreAuditedWithoutSubmittingOrders()
        {
            var replay = NewReplay(FixedTicks(), new ScriptedStrategy(StrategyDecisionKind.Hold,
                StrategyDecisionKind.ExitLong), Portfolio());
            replay.Start();
            Step(replay);
            var hold = Step(replay);
            Step(replay);
            var exit = Step(replay);
            Assert.AreEqual(StrategyDecisionKind.Hold, hold.Decisions[0].Kind);
            Assert.AreEqual(0, hold.SubmittedOrders.Count);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, exit.Decisions[0].Kind);
            Assert.AreEqual(0, exit.SubmittedOrders.Count);
            Assert.AreEqual(10000m, Step(replay).Portfolio.Cash);
        }

        [TestMethod]
        public void SubmittedUnfilledOrder_BlocksNewEntryUntilEndOfData()
        {
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m), Tick(120, 200m), Tick(180, 200m) },
                new ScriptedStrategy(StrategyDecisionKind.EnterLong, StrategyDecisionKind.EnterLong,
                    StrategyDecisionKind.EnterLong), Portfolio());
            replay.Start();
            Step(replay);
            Assert.AreEqual(1, Step(replay).SubmittedOrders.Count);
            var blocked = Step(replay);
            Assert.AreEqual(0, blocked.Executions.Count);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, blocked.Decisions[0].Kind);
            Assert.AreEqual(0, blocked.SubmittedOrders.Count);
            Assert.AreEqual(0L, blocked.Portfolio.PositionQuantity);
            Assert.AreEqual(0, Step(replay).SubmittedOrders.Count);
        }

        [TestMethod]
        public void PartialOrder_BlocksExitAndLaterCompletionAllowsFullPositionExit()
        {
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m), Tick(90, 101m, 4L),
                Tick(120, 101m, 0L), Tick(150, 101m, 6L), Tick(180, 103m), Tick(210, 103m) },
                new ScriptedStrategy(StrategyDecisionKind.EnterLong, StrategyDecisionKind.ExitLong,
                    StrategyDecisionKind.ExitLong), Portfolio());
            replay.Start();
            Step(replay);
            Step(replay);
            Assert.AreEqual(4L, Step(replay).Executions[0].ExecutedQuantity);
            var blocked = Step(replay);
            Assert.AreEqual(4L, blocked.Portfolio.PositionQuantity);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, blocked.Decisions[0].Kind);
            Assert.AreEqual(0, blocked.SubmittedOrders.Count);
            Assert.AreEqual(6L, Step(replay).Executions[0].ExecutedQuantity);
            var exit = Step(replay);
            Assert.AreEqual("script-2", exit.SubmittedOrders[0].OrderId);
            Assert.AreEqual(10L, exit.SubmittedOrders[0].Quantity);
            Assert.AreEqual(0L, Step(replay).Portfolio.PositionQuantity);
        }

        [TestMethod]
        public void LongPosition_BlocksRepeatedEntryEvenAfterBuyIsFilled()
        {
            var replay = NewReplay(FixedTicks(), new ScriptedStrategy(StrategyDecisionKind.EnterLong,
                StrategyDecisionKind.EnterLong), Portfolio());
            replay.Start();
            Step(replay);
            Step(replay);
            Step(replay);
            var blocked = Step(replay);
            Assert.AreEqual(10L, blocked.Portfolio.PositionQuantity);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, blocked.Decisions[0].Kind);
            Assert.AreEqual(0, blocked.SubmittedOrders.Count);
        }

        [TestMethod]
        public void LastTickBoundaryAndFlush_AuditBothBarsButCannotSubmitAnyOrder()
        {
            var strategy = new ScriptedStrategy(StrategyDecisionKind.EnterLong, StrategyDecisionKind.EnterLong);
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m) }, strategy, Portfolio());
            replay.Start();
            Step(replay);
            var last = Step(replay);
            Assert.AreEqual(2, last.CompletedBars.Count);
            Assert.AreEqual(T.AddMinutes(1), last.CompletedBars[0].EndTimeUtc);
            Assert.AreEqual(T.AddMinutes(2), last.CompletedBars[1].EndTimeUtc);
            Assert.AreEqual(2, last.Decisions.Count);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, last.Decisions[0].Kind);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, last.Decisions[1].Kind);
            Assert.AreEqual(0, last.SubmittedOrders.Count);
            StrategyReplayStepResult result;
            Assert.IsFalse(replay.TryStep(out result));
            Assert.IsFalse(replay.TryStep(out result));
            Assert.AreEqual(2, strategy.Bars.Count);
        }

        [TestMethod]
        public void SingleTickFlush_RecordsNonHoldButNeverCreatesAnOrder()
        {
            var replay = NewReplay(new[] { Tick(30, 100m) },
                new ScriptedStrategy(StrategyDecisionKind.EnterLong), Portfolio());
            replay.Start();
            var result = Step(replay);
            Assert.AreEqual(1, result.CompletedBars.Count);
            Assert.AreEqual(1, result.Decisions.Count);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, result.Decisions[0].Kind);
            Assert.AreEqual(0, result.SubmittedOrders.Count);
            Assert.IsTrue(result.IsSessionCompleted);
        }

        [TestMethod]
        public void PortfolioFailure_RetainsMatchedExecutionAndStopsWithoutPretendingRollback()
        {
            var portfolio = Portfolio(100m);
            var strategy = new ScriptedStrategy(StrategyDecisionKind.EnterLong);
            var replay = NewReplay(FixedTicks(), strategy, portfolio);
            replay.Start();
            Step(replay);
            Step(replay);
            var before = portfolio.Snapshot;
            StrategyReplayStepResult ignored;
            Reject<InvalidOperationException>(() => replay.TryStep(out ignored));
            Assert.IsTrue(replay.IsFaulted);
            Assert.IsNotNull(replay.Failure);
            Assert.AreEqual("BookExecutions", replay.LastStepResult.FailureStage);
            Assert.AreEqual(T.AddSeconds(90), replay.LastStepResult.Tick.TimestampUtc);
            Assert.AreEqual(1, replay.LastStepResult.Executions.Count);
            Assert.AreEqual(10L, replay.LastStepResult.Executions[0].ExecutedQuantity);
            Assert.AreEqual(0, replay.LastStepResult.BookedTransactions.Count);
            Assert.AreSame(before, replay.LastStepResult.Portfolio);
            Assert.AreEqual(0, replay.LastStepResult.CompletedBars.Count);
            Assert.AreEqual(0, portfolio.Transactions.Count);
            var failureStep = replay.LastStepResult;
            Reject<InvalidOperationException>(() => replay.TryStep(out ignored));
            Reject<InvalidOperationException>(() => replay.Start());
            Assert.AreSame(failureStep, replay.LastStepResult);
            Assert.AreEqual(1, strategy.Bars.Count);
        }

        [TestMethod]
        public void MarkFailure_AfterSuccessfulBookingRetainsTransactionAndStopsBeforeStrategy()
        {
            var portfolio = new LongOnlyPortfolio("AAPL", 10000m, new FixedExecutionCostModel(0m, 0m));
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m), Tick(90, 101m),
                Tick(120, decimal.MaxValue), Tick(150, 103m) },
                new ScriptedStrategy(StrategyDecisionKind.EnterLong), portfolio);
            replay.Start();
            Step(replay);
            Step(replay);
            Step(replay);
            StrategyReplayStepResult ignored;
            Reject<InvalidOperationException>(() => replay.TryStep(out ignored));
            Assert.AreEqual("MarkToMarket", replay.LastStepResult.FailureStage);
            Assert.AreEqual(1, portfolio.Transactions.Count);
            Assert.AreEqual(101m, replay.LastStepResult.Portfolio.LastMarketPrice);
            Assert.IsTrue(replay.IsFaulted);
        }

        [TestMethod]
        public void InvalidLimitAndBuyOverflow_FaultWithoutListingUnsubmittedOrders()
        {
            var sell = NewReplay(FixedTicks(), new ScriptedStrategy(StrategyDecisionKind.EnterLong,
                StrategyDecisionKind.ExitLong), Portfolio(), new StrategyReplaySettings("AAPL", 10L, 2m, 101m,
                    TimeSpan.FromMinutes(1)));
            sell.Start();
            Step(sell);
            Step(sell);
            Step(sell);
            StrategyReplayStepResult ignored;
            Reject<InvalidOperationException>(() => sell.TryStep(out ignored));
            Assert.AreEqual(1, sell.LastStepResult.Decisions.Count);
            Assert.AreEqual(0, sell.LastStepResult.SubmittedOrders.Count);
            Assert.AreEqual("SubmitOrder", sell.LastStepResult.FailureStage);
            var buy = NewReplay(FixedTicks(), new ScriptedStrategy(StrategyDecisionKind.EnterLong), Portfolio(),
                new StrategyReplaySettings("AAPL", 10L, decimal.MaxValue, 1m, TimeSpan.FromMinutes(1)));
            buy.Start();
            Step(buy);
            Reject<InvalidOperationException>(() => buy.TryStep(out ignored));
            Assert.AreEqual(0, buy.LastStepResult.SubmittedOrders.Count);
            Assert.IsInstanceOfType(buy.Failure, typeof(OverflowException));
        }

        [TestMethod]
        public void StepCollectionsAndSubmittedOrderSnapshots_AreReadOnlyAndStable()
        {
            var replay = NewReplay(FixedTicks(), new ScriptedStrategy(StrategyDecisionKind.EnterLong), Portfolio());
            replay.Start();
            Step(replay);
            var submission = Step(replay);
            Reject<NotSupportedException>(() => ((IList<Bar>)submission.CompletedBars).Clear());
            Reject<NotSupportedException>(() => ((IList<StrategyDecision>)submission.Decisions).Clear());
            Reject<NotSupportedException>(() => ((IList<StrategyReplayOrder>)submission.SubmittedOrders).Clear());
            var fill = Step(replay);
            Reject<NotSupportedException>(() => ((System.Collections.IList)fill.Executions).Clear());
            Reject<NotSupportedException>(() => ((System.Collections.IList)fill.BookedTransactions).Clear());
            Assert.AreEqual(OrderStatus.Submitted, submission.SubmittedOrders[0].Status);
            Assert.AreEqual(0L, submission.Portfolio.PositionQuantity);
            Assert.AreEqual(10L, fill.Portfolio.PositionQuantity);
            foreach (var property in typeof(StrategyReplayOrder).GetProperties())
                Assert.IsNull(property.GetSetMethod(true));
        }

        [TestMethod]
        public void EqualTimestampNextTick_CanFillButTriggeringTickCannot()
        {
            var replay = NewReplay(new[] { Tick(30, 100m), Tick(60, 101m), Tick(60, 101m) },
                new ScriptedStrategy(StrategyDecisionKind.EnterLong), Portfolio());
            replay.Start();
            Step(replay);
            Assert.AreEqual(0, Step(replay).Executions.Count);
            var next = Step(replay);
            Assert.AreEqual(T.AddMinutes(1), next.Executions[0].TimestampUtc);
            Assert.AreEqual(10L, next.Executions[0].ExecutedQuantity);
        }

        [TestMethod]
        public void EmptyAndNotStarted_ReplayNeverInventsBarOrDecision()
        {
            var strategy = new ScriptedStrategy(StrategyDecisionKind.EnterLong);
            var replay = NewReplay(new MarketTick[0], strategy, Portfolio());
            StrategyReplayStepResult result;
            Assert.IsFalse(replay.TryStep(out result));
            Assert.IsFalse(replay.IsCompleted);
            replay.Start();
            Assert.IsTrue(replay.IsCompleted);
            Assert.IsFalse(replay.TryStep(out result));
            Assert.IsNull(result);
            Assert.AreEqual(0, strategy.Bars.Count);
        }

        [TestMethod]
        public void SettingsAndConstruction_RejectInvalidInputsBeforeAdvancing()
        {
            Reject<ArgumentOutOfRangeException>(() => Settings(0L, 0m, 0m));
            Reject<ArgumentOutOfRangeException>(() => Settings(-1L, 0m, 0m));
            Reject<ArgumentOutOfRangeException>(() => Settings(1L, -1m, 0m));
            Reject<ArgumentOutOfRangeException>(() => Settings(1L, 0m, -1m));
            Reject<ArgumentOutOfRangeException>(() => new StrategyReplaySettings("AAPL", 1L, 0m, 0m, TimeSpan.Zero));
            Reject<ArgumentNullException>(() => new StrategyReplaySettings(null, 1L, 0m, 0m, TimeSpan.FromMinutes(1)));
            Reject<ArgumentException>(() => new StrategyReplaySettings(" ", 1L, 0m, 0m, TimeSpan.FromMinutes(1)));
            var settings = Settings();
            var strategy = new ScriptedStrategy();
            Reject<ArgumentNullException>(() => new StrategyReplayCoordinator(null, settings, strategy, Portfolio()));
            Reject<ArgumentNullException>(() => new StrategyReplayCoordinator(FixedTicks(), null, strategy, Portfolio()));
            Reject<ArgumentNullException>(() => NewReplay(FixedTicks(), null, Portfolio()));
            Reject<ArgumentNullException>(() => NewReplay(FixedTicks(), strategy, null));
            Reject<ArgumentException>(() => NewReplay(new[] { new MarketTick("MSFT", T, 100m, 10L) }, strategy, Portfolio()));
            Reject<ArgumentException>(() => NewReplay(FixedTicks(), strategy,
                new LongOnlyPortfolio("MSFT", 100m, new FixedExecutionCostModel(0m, 0m))));
            strategy.SymbolOverride = "aapl";
            Reject<ArgumentException>(() => NewReplay(FixedTicks(), strategy, Portfolio()));
            Assert.AreEqual(0, strategy.Bars.Count);
        }

        [TestMethod]
        public void StrategyException_StopsAndPreservesCompletedBarForAudit()
        {
            var strategy = new ScriptedStrategy { ThrowOnBar = true };
            var replay = NewReplay(FixedTicks(), strategy, Portfolio());
            replay.Start();
            Step(replay);
            StrategyReplayStepResult ignored;
            Reject<InvalidOperationException>(() => replay.TryStep(out ignored));
            Assert.AreEqual("Strategy", replay.LastStepResult.FailureStage);
            Assert.AreEqual(1, replay.LastStepResult.CompletedBars.Count);
            Assert.AreEqual(0, replay.LastStepResult.Decisions.Count);
            Assert.IsTrue(replay.IsFaulted);
        }

        private static StrategyReplaySettings Settings(long quantity = 10L, decimal buy = 2m, decimal sell = 1m)
        {
            return new StrategyReplaySettings("AAPL", quantity, buy, sell, TimeSpan.FromMinutes(1));
        }

        private static LongOnlyPortfolio Portfolio(decimal cash = 10000m)
        {
            return new LongOnlyPortfolio("AAPL", cash, new FixedExecutionCostModel(1m, 0.1m));
        }

        private static StrategyReplayCoordinator NewReplay(IReadOnlyList<MarketTick> ticks, IStrategy strategy,
            LongOnlyPortfolio portfolio, StrategyReplaySettings settings = null)
        {
            return new StrategyReplayCoordinator(ticks, settings ?? Settings(), strategy, portfolio);
        }

        private static MarketTick Tick(int seconds, decimal price, long volume = 10L)
        {
            return new MarketTick("AAPL", T.AddSeconds(seconds), price, volume);
        }

        private static MarketTick[] FixedTicks()
        {
            return new[] { Tick(30, 100m), Tick(60, 101m), Tick(90, 101m), Tick(120, 103m), Tick(150, 103m) };
        }

        private static StrategyReplayStepResult Step(StrategyReplayCoordinator replay)
        {
            StrategyReplayStepResult result;
            Assert.IsTrue(replay.TryStep(out result));
            Assert.IsNotNull(result);
            Assert.IsNull(result.FailureStage);
            return result;
        }

        private static void AssertBar(Bar bar, DateTimeOffset start, DateTimeOffset end,
            decimal open, decimal close, decimal volume)
        {
            Assert.AreEqual("AAPL", bar.Symbol);
            Assert.AreEqual(start, bar.StartTimeUtc);
            Assert.AreEqual(end, bar.EndTimeUtc);
            Assert.AreEqual(open, bar.Open);
            Assert.AreEqual(close, bar.Close);
            Assert.AreEqual(volume, bar.Volume);
        }

        private static void AssertOrder(StrategyReplayOrder order, string id, OrderSide side, decimal limit,
            long quantity, DateTimeOffset time)
        {
            Assert.AreEqual(id, order.OrderId);
            Assert.AreEqual("AAPL", order.Symbol);
            Assert.AreEqual(side, order.Side);
            Assert.AreEqual(limit, order.LimitPrice);
            Assert.AreEqual(quantity, order.Quantity);
            Assert.AreEqual(time, order.SubmittedTimeUtc);
            Assert.AreEqual(OrderStatus.Submitted, order.Status);
        }

        private static void Reject<TException>(Action action) where TException : Exception
        {
            try { action(); }
            catch (TException) { return; }
            Assert.Fail("Expected " + typeof(TException).Name);
        }

        private sealed class ScriptedStrategy : IStrategy
        {
            private readonly StrategyDecisionKind[] kinds;
            public ScriptedStrategy(params StrategyDecisionKind[] kinds) { this.kinds = kinds; }
            public string Id { get { return "script"; } }
            public string Symbol { get { return SymbolOverride ?? "AAPL"; } }
            public string SymbolOverride;
            public bool ThrowOnBar;
            public Action<Bar> Observe;
            public readonly List<Bar> Bars = new List<Bar>();
            public StrategyDecision OnBarClosed(Bar bar)
            {
                if (ThrowOnBar) throw new InvalidOperationException("Scripted failure.");
                if (!StringComparer.Ordinal.Equals(bar.Symbol, Symbol)
                    || (Bars.Count > 0 && bar.EndTimeUtc <= Bars[Bars.Count - 1].EndTimeUtc))
                    throw new ArgumentException("Invalid script input.");
                var kind = Bars.Count < kinds.Length ? kinds[Bars.Count] : StrategyDecisionKind.Hold;
                if (Observe != null) Observe(bar);
                Bars.Add(bar);
                return new StrategyDecision(Id, bar, kind);
            }
            public void Reset() { Bars.Clear(); }
        }
    }
}
