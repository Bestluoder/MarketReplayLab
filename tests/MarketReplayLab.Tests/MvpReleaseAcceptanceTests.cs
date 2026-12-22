using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class MvpReleaseAcceptanceTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenTrackedDemoCsv_WhenProductionReplayCompletes_ThenMvpResultsAreExact()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "samples", "market-replay-demo.csv");
            Assert.IsTrue(File.Exists(path),
                "The tracked demo CSV must be copied to the test output: " + path);

            var source = new CsvMarketDataSource(path);
            IReadOnlyList<MarketTick> loadedTicks = source.Load();
            Assert.AreEqual(3, loadedTicks.Count);
            AssertTick(loadedTicks[0], T, "AAPL", 100m, 40);
            AssertTick(loadedTicks[1], T.AddSeconds(1), "AAPL", 99m, 60);
            AssertTick(loadedTicks[2], T.AddSeconds(2), "MSFT", 200m, 25);

            var aaplBuy = new LimitOrder("DEMO-BUY-AAPL", "AAPL",
                OrderSide.Buy, 100m, 100);
            var msftSell = new LimitOrder("DEMO-SELL-MSFT", "MSFT",
                OrderSide.Sell, 200m, 25);
            var noFill = new LimitOrder("DEMO-NO-FILL", "MSFT",
                OrderSide.Buy, 199m, 10);
            var orders = new[] { aaplBuy, msftSell, noFill };

            ReplayMatchingSession session =
                new ReplayMatchingSessionFactory(source).Create(orders);
            Assert.IsNotNull(session);
            Assert.AreEqual(ReplayState.Ready, session.State);
            session.Play();

            ReplayMatchBatch first = session.Advance(TimeSpan.Zero);
            Assert.AreEqual(ReplayState.Playing, session.State);
            AssertOrder(aaplBuy, OrderStatus.PartiallyFilled, 40, 60);
            AssertOrder(msftSell, OrderStatus.Submitted, 0, 25);
            AssertOrder(noFill, OrderStatus.Submitted, 0, 10);

            ReplayMatchBatch second = session.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(ReplayState.Playing, session.State);
            AssertOrder(aaplBuy, OrderStatus.Filled, 100, 0);
            AssertOrder(msftSell, OrderStatus.Submitted, 0, 25);
            AssertOrder(noFill, OrderStatus.Submitted, 0, 10);

            ReplayMatchBatch third = session.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(ReplayState.Completed, session.State);
            AssertOrder(aaplBuy, OrderStatus.Filled, 100, 0);
            AssertOrder(msftSell, OrderStatus.Filled, 25, 0);
            AssertOrder(noFill, OrderStatus.Submitted, 0, 10);

            MarketTick[] emitted = first.MarketTicks.Concat(second.MarketTicks)
                .Concat(third.MarketTicks).ToArray();
            Assert.AreEqual(3, emitted.Length);
            AssertTick(emitted[0], T, "AAPL", 100m, 40);
            AssertTick(emitted[1], T.AddSeconds(1), "AAPL", 99m, 60);
            AssertTick(emitted[2], T.AddSeconds(2), "MSFT", 200m, 25);

            OrderExecution[] executions = first.Executions.Concat(second.Executions)
                .Concat(third.Executions).ToArray();
            Assert.AreEqual(3, executions.Length);
            AssertExecution(executions[0], "DEMO-BUY-AAPL", "AAPL",
                OrderSide.Buy, 100m, 40, T);
            AssertExecution(executions[1], "DEMO-BUY-AAPL", "AAPL",
                OrderSide.Buy, 99m, 60, T.AddSeconds(1));
            AssertExecution(executions[2], "DEMO-SELL-MSFT", "MSFT",
                OrderSide.Sell, 200m, 25, T.AddSeconds(2));
            Assert.IsFalse(executions.Any(execution =>
                StringComparer.Ordinal.Equals(execution.OrderId, "DEMO-NO-FILL")));

            Assert.AreEqual(3, session.TotalCount);
            Assert.AreEqual(3, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
            Assert.AreSame(emitted[2], session.Current);
            Assert.AreEqual(T.AddSeconds(2), session.VirtualTimeUtc);

            ReplayState terminalState = session.State;
            DateTimeOffset? terminalTime = session.VirtualTimeUtc;
            MarketTick terminalCurrent = session.Current;
            session.CancelOrder("DEMO-NO-FILL");

            AssertOrder(noFill, OrderStatus.Cancelled, 0, 10);
            Assert.AreEqual(terminalState, session.State);
            Assert.AreEqual(terminalTime, session.VirtualTimeUtc);
            Assert.AreSame(terminalCurrent, session.Current);
            Assert.AreEqual(3, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
            ReplayMatchBatch completedNoOp = session.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(0, completedNoOp.MarketTicks.Count);
            Assert.AreEqual(0, completedNoOp.Executions.Count);
            Assert.AreEqual(3, executions.Length,
                "Cancellation must not add or rewrite an execution.");
        }

        private static void AssertTick(MarketTick tick, DateTimeOffset timestamp,
            string symbol, decimal price, long volume)
        {
            Assert.AreEqual(timestamp, tick.TimestampUtc);
            Assert.AreEqual(symbol, tick.Symbol);
            Assert.AreEqual(price, tick.Price);
            Assert.AreEqual(volume, tick.Volume);
        }

        private static void AssertExecution(OrderExecution execution, string orderId,
            string symbol, OrderSide side, decimal price, long quantity,
            DateTimeOffset timestamp)
        {
            Assert.AreEqual(orderId, execution.OrderId);
            Assert.AreEqual(symbol, execution.Symbol);
            Assert.AreEqual(side, execution.Side);
            Assert.AreEqual(price, execution.ExecutionPrice);
            Assert.AreEqual(quantity, execution.ExecutedQuantity);
            Assert.AreEqual(timestamp, execution.TimestampUtc);
        }

        private static void AssertOrder(LimitOrder order, OrderStatus status,
            long filled, long remaining)
        {
            Assert.AreEqual(status, order.Status);
            Assert.AreEqual(filled, order.FilledQuantity);
            Assert.AreEqual(remaining, order.RemainingQuantity);
            Assert.AreEqual(order.Quantity,
                order.FilledQuantity + order.RemainingQuantity);
        }
    }
}
