using System;
using System.Collections.Generic;
using System.Reflection;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class PortfolioTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void InitialSnapshot_IsFlatWithNoInventedMarketPrice()
        {
            var portfolio = NewPortfolio();
            Assert.AreEqual("AAPL", portfolio.Symbol);
            AssertSnapshot(portfolio.Snapshot, 10000m, 10000m, 0L, 0m, null,
                0m, 0m, 0m, 0m, 0m, 10000m);
            Assert.AreEqual(0, portfolio.Transactions.Count);
            Assert.AreEqual(0m, new LongOnlyPortfolio("AAPL", 0m,
                new FixedExecutionCostModel(0m, 0m)).Snapshot.Equity);
        }

        [TestMethod]
        public void FixedRoundTrip_AppliesAdverseSlippageAndFeePerExecution()
        {
            var portfolio = NewPortfolio();
            var initial = portfolio.Snapshot;
            PortfolioTransaction buy = portfolio.ApplyExecution(E(OrderSide.Buy, 101m, 10L));
            AssertSnapshot(portfolio.Snapshot, 10000m, 8988m, 10L, 101.1m, 101m,
                1010m, 0m, -1m, 1m, -2m, 9998m);
            Assert.AreEqual("buy", buy.OrderId);
            Assert.AreEqual("AAPL", buy.Symbol);
            Assert.AreEqual(OrderSide.Buy, buy.Side);
            Assert.AreEqual(10L, buy.Quantity);
            Assert.AreEqual(101m, buy.ExecutionPrice);
            Assert.AreEqual(101.1m, buy.EffectivePrice);
            Assert.AreEqual(1m, buy.Fee);
            Assert.AreEqual(T, buy.ExecutionTimeUtc);
            Assert.AreEqual(8988m, buy.CashAfter);
            Assert.AreEqual(10L, buy.PositionAfter);
            Assert.AreEqual(0m, buy.RealizedPnlGross);

            PortfolioTransaction sell = portfolio.ApplyExecution(E(OrderSide.Sell, 103m, 10L, 1));
            AssertSnapshot(portfolio.Snapshot, 10000m, 10016m, 0L, 0m, 103m,
                0m, 18m, 0m, 2m, 16m, 10016m);
            Assert.AreEqual("sell", sell.OrderId);
            Assert.AreEqual(OrderSide.Sell, sell.Side);
            Assert.AreEqual(103m, sell.ExecutionPrice);
            Assert.AreEqual(102.9m, sell.EffectivePrice);
            Assert.AreEqual(18m, sell.RealizedPnlGross);
            Assert.AreEqual(10016m, sell.CashAfter);
            Assert.AreEqual(0L, sell.PositionAfter);
            Assert.AreEqual(T.AddSeconds(1), sell.ExecutionTimeUtc);
            Assert.AreEqual(2, portfolio.Transactions.Count);
            Assert.AreEqual(10000m, initial.Cash);
            Assert.AreEqual(8988m, buy.CashAfter);
        }

        [TestMethod]
        public void MarkToMarket_UsesLatestRawPriceWithoutAddingTransactionOrFee()
        {
            var portfolio = NewPortfolio();
            portfolio.ApplyExecution(E(OrderSide.Buy, 101m, 10L));
            portfolio.MarkToMarket(Tick(105m, 1));
            AssertSnapshot(portfolio.Snapshot, 10000m, 8988m, 10L, 101.1m, 105m,
                1050m, 0m, 39m, 1m, 38m, 10038m);
            Assert.AreEqual(1, portfolio.Transactions.Count);
        }

        [TestMethod]
        public void ManualThousandCash_WinningAndLosingPartialSales_EndAt997AfterThreeFees()
        {
            // Independent worksheet: buy costs 201; sales return 109 and 89.
            // Gross deltas are +10 and -10; three execution fees leave a net loss of 3.
            var portfolio = new LongOnlyPortfolio("AAPL", 1000m,
                new FixedExecutionCostModel(1m, 0m));
            AssertSnapshot(portfolio.Snapshot, 1000m, 1000m, 0L, 0m, null,
                0m, 0m, 0m, 0m, 0m, 1000m);

            var buy = portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 2L));
            var afterBuy = portfolio.Snapshot;
            AssertSnapshot(afterBuy, 1000m, 799m, 2L, 100m, 100m,
                200m, 0m, 0m, 1m, -1m, 999m);
            Assert.AreEqual(100m, buy.ExecutionPrice);
            Assert.AreEqual(100m, buy.EffectivePrice);
            Assert.AreEqual(1m, buy.Fee);
            Assert.AreEqual(2L, buy.Quantity);
            Assert.AreEqual(799m, buy.CashAfter);
            Assert.AreEqual(2L, buy.PositionAfter);
            Assert.AreEqual(0m, buy.RealizedPnlGross);
            Assert.AreEqual(T, buy.ExecutionTimeUtc);

            portfolio.MarkToMarket(Tick(110m, 1));
            var afterMark = portfolio.Snapshot;
            AssertSnapshot(afterMark, 1000m, 799m, 2L, 100m, 110m,
                220m, 0m, 20m, 1m, 19m, 1019m);
            Assert.AreEqual(1, portfolio.Transactions.Count);

            var winningSale = portfolio.ApplyExecution(E(OrderSide.Sell, 110m, 1L, 2));
            var afterPartialSale = portfolio.Snapshot;
            AssertSnapshot(afterPartialSale, 1000m, 908m, 1L, 100m, 110m,
                110m, 10m, 10m, 2m, 18m, 1018m);
            Assert.AreEqual(110m, winningSale.ExecutionPrice);
            Assert.AreEqual(110m, winningSale.EffectivePrice);
            Assert.AreEqual(1m, winningSale.Fee);
            Assert.AreEqual(1L, winningSale.Quantity);
            Assert.AreEqual(908m, winningSale.CashAfter);
            Assert.AreEqual(1L, winningSale.PositionAfter);
            Assert.AreEqual(10m, winningSale.RealizedPnlGross);
            Assert.AreEqual(T.AddSeconds(2), winningSale.ExecutionTimeUtc);

            var losingSale = portfolio.ApplyExecution(E(OrderSide.Sell, 90m, 1L, 3));
            AssertSnapshot(portfolio.Snapshot, 1000m, 997m, 0L, 0m, 90m,
                0m, 0m, 0m, 3m, -3m, 997m);
            Assert.AreEqual(90m, losingSale.ExecutionPrice);
            Assert.AreEqual(90m, losingSale.EffectivePrice);
            Assert.AreEqual(1m, losingSale.Fee);
            Assert.AreEqual(1L, losingSale.Quantity);
            Assert.AreEqual(997m, losingSale.CashAfter);
            Assert.AreEqual(0L, losingSale.PositionAfter);
            Assert.AreEqual(-10m, losingSale.RealizedPnlGross);
            Assert.AreEqual(T.AddSeconds(3), losingSale.ExecutionTimeUtc);
            Assert.AreEqual(3, portfolio.Transactions.Count);
            Assert.AreSame(buy, portfolio.Transactions[0]);
            Assert.AreSame(winningSale, portfolio.Transactions[1]);
            Assert.AreSame(losingSale, portfolio.Transactions[2]);
            Assert.AreEqual(999m, afterBuy.Equity);
            Assert.AreEqual(1019m, afterMark.Equity);
            Assert.AreEqual(1018m, afterPartialSale.Equity);
        }

        [TestMethod]
        public void MultipleBuysAndPartialSale_KeepWeightedCostExclusiveOfFees()
        {
            var portfolio = NewPortfolio();
            portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 2L));
            portfolio.ApplyExecution(E(OrderSide.Buy, 110m, 3L, 1));
            AssertSnapshot(portfolio.Snapshot, 10000m, 9467.5m, 5L, 106.1m, 110m,
                550m, 0m, 19.5m, 2m, 17.5m, 10017.5m);
            var transaction = portfolio.ApplyExecution(E(OrderSide.Sell, 120m, 2L, 2));
            Assert.AreEqual(27.6m, transaction.RealizedPnlGross);
            AssertSnapshot(portfolio.Snapshot, 10000m, 9706.3m, 3L, 106.1m, 120m,
                360m, 27.6m, 41.7m, 3m, 66.3m, 10066.3m);
        }

        [TestMethod]
        public void PartialExecutionsOfSameOrder_AreChargedSeparately()
        {
            var portfolio = NewPortfolio();
            var order = new LimitOrder("partial", "AAPL", OrderSide.Buy, 100m, 10L);
            var matcher = new LimitOrderMatcher();
            portfolio.ApplyExecution(matcher.Match(new MarketTick("AAPL", T, 100m, 4L),
                new[] { order })[0]);
            portfolio.ApplyExecution(matcher.Match(new MarketTick("AAPL", T.AddSeconds(1), 100m, 6L),
                new[] { order })[0]);
            Assert.AreEqual(2, portfolio.Transactions.Count);
            Assert.AreEqual("partial", portfolio.Transactions[0].OrderId);
            Assert.AreEqual("partial", portfolio.Transactions[1].OrderId);
            Assert.AreEqual(4L, portfolio.Transactions[0].Quantity);
            Assert.AreEqual(6L, portfolio.Transactions[1].Quantity);
            Assert.AreEqual(1m, portfolio.Transactions[0].Fee);
            Assert.AreEqual(1m, portfolio.Transactions[1].Fee);
            Assert.AreEqual(8997m, portfolio.Snapshot.Cash);
            Assert.AreEqual(2m, portfolio.Snapshot.TotalFees);
        }

        [TestMethod]
        public void InsufficientCashAndOversell_DoNotChangeAnyLedgerState()
        {
            var portfolio = NewPortfolio();
            AssertAtomic<InvalidOperationException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 1000m, 10L, 10)));
            portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 1L));
            AssertAtomic<InvalidOperationException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Sell, 103m, 2L, 10)));
            portfolio.ApplyExecution(E(OrderSide.Sell, 103m, 1L, 1));
            Assert.AreEqual(10000.8m, portfolio.Snapshot.Cash);
            Assert.AreEqual(2, portfolio.Transactions.Count);
        }

        [TestMethod]
        public void InvalidSymbolNullAndBackwardInputs_AreAtomicAcrossMarksAndExecutions()
        {
            var portfolio = NewPortfolio();
            AssertAtomic<ArgumentNullException>(portfolio, () => portfolio.ApplyExecution(null));
            AssertAtomic<ArgumentNullException>(portfolio, () => portfolio.MarkToMarket(null));
            AssertAtomic<ArgumentException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 1L, 10, "MSFT")));
            AssertAtomic<ArgumentException>(portfolio,
                () => portfolio.MarkToMarket(Tick(100m, 10, "MSFT")));
            portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 1L, 1));
            AssertAtomic<ArgumentException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 1L)));
            AssertAtomic<ArgumentException>(portfolio, () => portfolio.MarkToMarket(Tick(100m, 0)));
            portfolio.MarkToMarket(Tick(101m, 2));
            AssertAtomic<ArgumentException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Sell, 102m, 1L, 1)));
            portfolio.ApplyExecution(E(OrderSide.Sell, 102m, 1L, 2));
            Assert.AreEqual(9999.8m, portfolio.Snapshot.Cash);
        }

        [TestMethod]
        public void SameTimeInputs_PreserveCallOrderAndDoNotDeduplicateExecutions()
        {
            var portfolio = NewPortfolio();
            var execution = E(OrderSide.Buy, 100m, 1L);
            portfolio.ApplyExecution(execution);
            portfolio.ApplyExecution(execution);
            portfolio.MarkToMarket(Tick(105m, 0));
            portfolio.ApplyExecution(E(OrderSide.Sell, 102m, 2L));
            Assert.AreEqual(3, portfolio.Transactions.Count);
            Assert.AreEqual(1L, portfolio.Transactions[0].PositionAfter);
            Assert.AreEqual(2L, portfolio.Transactions[1].PositionAfter);
            Assert.AreEqual(0L, portfolio.Transactions[2].PositionAfter);
            Assert.AreEqual(10000.6m, portfolio.Snapshot.Cash);
            Assert.AreEqual(3m, portfolio.Snapshot.TotalFees);
            Assert.AreEqual(102m, portfolio.Snapshot.LastMarketPrice);
        }

        [TestMethod]
        public void ArithmeticOverflowInTradeAndMark_IsAtomicAndDoesNotAdvanceTime()
        {
            var portfolio = new LongOnlyPortfolio("AAPL", decimal.MaxValue,
                new FixedExecutionCostModel(0m, 0m));
            AssertAtomic<OverflowException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, decimal.MaxValue, 2L, 10)));
            portfolio.ApplyExecution(E(OrderSide.Buy, 1m, 2L));
            AssertAtomic<OverflowException>(portfolio,
                () => portfolio.MarkToMarket(Tick(decimal.MaxValue, 10)));
            AssertAtomic<OverflowException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Sell, 100m, 1L, 10)));
            portfolio.MarkToMarket(Tick(1m, 1));
            Assert.AreEqual(2L, portfolio.Snapshot.PositionQuantity);
            Assert.AreEqual(1, portfolio.Transactions.Count);
        }

        [TestMethod]
        public void PositionLongOverflow_IsAtomic()
        {
            var portfolio = new LongOnlyPortfolio("AAPL", decimal.MaxValue,
                new FixedExecutionCostModel(0m, 0m));
            portfolio.ApplyExecution(E(OrderSide.Buy, 1m, long.MaxValue));
            AssertAtomic<OverflowException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 1m, 1L, 10)));
            portfolio.ApplyExecution(E(OrderSide.Sell, 1m, 1L, 1));
            Assert.AreEqual(9223372036854775806L, portfolio.Snapshot.PositionQuantity);
            Assert.AreEqual(2, portfolio.Transactions.Count);
        }

        [TestMethod]
        public void CostFailureAndSellFeeFundingFailure_LeavePortfolioUntouched()
        {
            var portfolio = new LongOnlyPortfolio("AAPL", 10m,
                new FixedExecutionCostModel(1m, 1m));
            portfolio.ApplyExecution(E(OrderSide.Buy, 8m, 1L));
            AssertAtomic<ArgumentOutOfRangeException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Sell, 1m, 1L, 10)));
            AssertAtomic<InvalidOperationException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Sell, 1.5m, 1L, 10)));
            portfolio.ApplyExecution(E(OrderSide.Sell, 2m, 1L, 1));
            Assert.AreEqual(0m, portfolio.Snapshot.Cash);
            Assert.AreEqual(-10m, portfolio.Snapshot.NetPnl);
        }

        [TestMethod]
        public void ReplacedCostModel_IsUsedAndThrownOrNullResultIsAtomic()
        {
            var cost = new StubCostModel();
            var portfolio = new LongOnlyPortfolio("AAPL", 100m, cost);
            cost.Fail = true;
            AssertAtomic<InvalidOperationException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 10m, 1L, 10)));
            cost.Fail = false;
            cost.ReturnNull = true;
            AssertAtomic<InvalidOperationException>(portfolio,
                () => portfolio.ApplyExecution(E(OrderSide.Buy, 10m, 1L, 10)));
            cost.ReturnNull = false;
            portfolio.ApplyExecution(E(OrderSide.Buy, 10m, 1L));
            Assert.AreEqual(86m, portfolio.Snapshot.Cash);
            Assert.AreEqual(12m, portfolio.Snapshot.AverageEntryPrice);
            Assert.AreEqual(2m, portfolio.Snapshot.TotalFees);
        }

        [TestMethod]
        public void FixedCost_ValidatesParametersAndEffectiveSellPrice()
        {
            Reject<ArgumentOutOfRangeException>(() => new FixedExecutionCostModel(-1m, 0m));
            Reject<ArgumentOutOfRangeException>(() => new FixedExecutionCostModel(0m, -0.1m));
            Reject<ArgumentOutOfRangeException>(() => new ExecutionCost(0m, 0m));
            Reject<ArgumentOutOfRangeException>(() => new ExecutionCost(1m, -1m));
            var cost = new FixedExecutionCostModel(1m, 0.1m);
            Reject<ArgumentNullException>(() => cost.Calculate(null));
            Reject<ArgumentOutOfRangeException>(() => cost.Calculate(E(OrderSide.Sell, 0.1m, 1L)));
            Reject<ArgumentOutOfRangeException>(() => cost.Calculate(E(OrderSide.Sell, 0.05m, 1L)));
            Reject<OverflowException>(() => new FixedExecutionCostModel(0m, decimal.MaxValue)
                .Calculate(E(OrderSide.Buy, 1m, 1L)));
            ExecutionCost zero = new FixedExecutionCostModel(0m, 0m).Calculate(E(OrderSide.Sell, 1m, 1L));
            Assert.AreEqual(1m, zero.EffectivePrice);
            Assert.AreEqual(0m, zero.Fee);
        }

        [TestMethod]
        public void PortfolioConstructor_ValidatesInputsAndNormalizesLikeMarketTick()
        {
            var cost = new FixedExecutionCostModel(0m, 0m);
            Reject<ArgumentNullException>(() => new LongOnlyPortfolio(null, 0m, cost));
            Reject<ArgumentException>(() => new LongOnlyPortfolio(" ", 0m, cost));
            Reject<ArgumentOutOfRangeException>(() => new LongOnlyPortfolio("AAPL", -1m, cost));
            Reject<ArgumentNullException>(() => new LongOnlyPortfolio("AAPL", 0m, null));
            Assert.AreEqual("AAPL", new LongOnlyPortfolio(" aapl ", 0m, cost).Symbol);
        }

        [TestMethod]
        public void SnapshotTransactionAndCost_AreImmutableAndHistoryCannotBeEdited()
        {
            foreach (Type type in new[] { typeof(PortfolioSnapshot), typeof(PortfolioTransaction), typeof(ExecutionCost) })
            {
                Assert.IsTrue(type.IsSealed);
                foreach (PropertyInfo property in type.GetProperties())
                    Assert.IsNull(property.GetSetMethod(true), property.Name);
                Assert.AreEqual(0, type.GetFields(BindingFlags.Public | BindingFlags.Instance).Length);
            }
            var portfolio = NewPortfolio();
            portfolio.ApplyExecution(E(OrderSide.Buy, 100m, 1L));
            var history = (IList<PortfolioTransaction>)portfolio.Transactions;
            Reject<NotSupportedException>(() => history.Clear());
            Reject<NotSupportedException>(() => history.Add(history[0]));
            Assert.AreEqual(1, portfolio.Transactions.Count);
        }

        private static LongOnlyPortfolio NewPortfolio()
        {
            return new LongOnlyPortfolio("AAPL", 10000m, new FixedExecutionCostModel(1m, 0.1m));
        }

        // Real matcher creates inputs only; expected ledger numbers are fixed, independently calculated constants.
        private static OrderExecution E(OrderSide side, decimal price, long quantity, int second = 0,
            string symbol = "AAPL")
        {
            var order = new LimitOrder(side == OrderSide.Buy ? "buy" : "sell", symbol, side, price, quantity);
            return new LimitOrderMatcher().Match(new MarketTick(symbol, T.AddSeconds(second), price, quantity),
                new[] { order })[0];
        }

        private static MarketTick Tick(decimal price, int second, string symbol = "AAPL")
        {
            return new MarketTick(symbol, T.AddSeconds(second), price, 0L);
        }

        private static void AssertSnapshot(PortfolioSnapshot s, decimal initial, decimal cash, long quantity,
            decimal average, decimal? lastPrice, decimal value, decimal realized, decimal unrealized,
            decimal fees, decimal net, decimal equity)
        {
            Assert.AreEqual(initial, s.InitialCash);
            Assert.AreEqual(cash, s.Cash);
            Assert.AreEqual(quantity, s.PositionQuantity);
            Assert.AreEqual(average, s.AverageEntryPrice);
            Assert.AreEqual(lastPrice, s.LastMarketPrice);
            Assert.AreEqual(value, s.MarketValue);
            Assert.AreEqual(realized, s.RealizedPnlGross);
            Assert.AreEqual(unrealized, s.UnrealizedPnl);
            Assert.AreEqual(fees, s.TotalFees);
            Assert.AreEqual(net, s.NetPnl);
            Assert.AreEqual(equity, s.Equity);
        }

        private static void AssertAtomic<TException>(LongOnlyPortfolio portfolio, Action operation)
            where TException : Exception
        {
            var before = portfolio.Snapshot;
            int count = portfolio.Transactions.Count;
            Reject<TException>(operation);
            Assert.AreSame(before, portfolio.Snapshot);
            Assert.AreEqual(count, portfolio.Transactions.Count);
        }

        private static void Reject<TException>(Action action) where TException : Exception
        {
            try { action(); }
            catch (TException) { return; }
            Assert.Fail("Expected " + typeof(TException).Name);
        }

        private sealed class StubCostModel : IExecutionCostModel
        {
            public bool Fail;
            public bool ReturnNull;
            public ExecutionCost Calculate(OrderExecution execution)
            {
                if (Fail) throw new InvalidOperationException("Test cost calculation failure.");
                return ReturnNull ? null : new ExecutionCost(12m, 2m);
            }
        }
    }
}
