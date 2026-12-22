using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class LimitOrderMatcherTests
    {
        private static readonly DateTimeOffset FixedTimestamp =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenNullTickOrOrders_WhenMatched_ThenArgumentNamesInputAndNoOrderChanges()
        {
            var order = NewOrder("one");
            var matcher = new LimitOrderMatcher();
            Assert.AreEqual("tick", Capture<ArgumentNullException>(
                () => matcher.Match(null, new[] { order })).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentNullException>(
                () => matcher.Match(NewTick(), null)).ParamName);
            AssertState(order, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenNullElementOrDuplicateId_WhenMatched_ThenValidationFailsBeforeAnyFill()
        {
            var first = NewOrder("dup");
            var duplicate = NewOrder("dup");
            var matcher = new LimitOrderMatcher();
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => matcher.Match(NewTick(), new LimitOrder[] { first, null })).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => matcher.Match(NewTick(), new[] { first, duplicate })).ParamName);
            AssertState(first, OrderStatus.Submitted, 0L, 5L);
            AssertState(duplicate, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenSameReferenceTwiceOrOrdinalDistinctIds_WhenMatched_ThenOnlyTrueDuplicatesFail()
        {
            var matcher = new LimitOrderMatcher();
            var repeated = NewOrder("abc");
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => matcher.Match(NewTick(), new[] { repeated, repeated })).ParamName);
            AssertState(repeated, OrderStatus.Submitted, 0L, 5L);

            var upper = NewOrder("ABC");
            IReadOnlyList<OrderExecution> executions = matcher.Match(
                NewTick(volume: 2L), new[] { repeated, upper });
            Assert.AreEqual(1, executions.Count);
            Assert.AreEqual("abc", executions[0].OrderId);
            AssertState(repeated, OrderStatus.PartiallyFilled, 2L, 3L);
            AssertState(upper, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenBuyLimits_WhenTickPriceCrossesOrEquals_ThenOnlyEligibleOrdersFill()
        {
            var below = NewOrder("below", limitPrice: 11m);
            var equal = NewOrder("equal", limitPrice: 10m);
            var above = NewOrder("above", limitPrice: 9m);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(price: 10m, volume: 12L), new[] { below, equal, above });
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("below", result[0].OrderId);
            Assert.AreEqual("equal", result[1].OrderId);
            AssertState(below, OrderStatus.Filled, 5L, 0L);
            AssertState(equal, OrderStatus.Filled, 5L, 0L);
            AssertState(above, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenSellLimits_WhenTickPriceCrossesOrEquals_ThenOnlyEligibleOrdersFill()
        {
            var above = NewOrder("above", side: OrderSide.Sell, limitPrice: 9m);
            var equal = NewOrder("equal", side: OrderSide.Sell, limitPrice: 10m);
            var below = NewOrder("below", side: OrderSide.Sell, limitPrice: 11m);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(price: 10m, volume: 12L), new[] { above, equal, below });
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("above", result[0].OrderId);
            Assert.AreEqual("equal", result[1].OrderId);
            AssertState(above, OrderStatus.Filled, 5L, 0L);
            AssertState(equal, OrderStatus.Filled, 5L, 0L);
            AssertState(below, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenOrdinalDifferentSymbolsAndTerminalOrders_WhenMatched_ThenTheyDoNotConsumeVolume()
        {
            var other = NewOrder("other", symbol: "OTHER");
            var cancelled = NewOrder("cancelled");
            cancelled.Cancel();
            var filled = NewOrder("filled", quantity: 1L);
            filled.ApplyFill(1L);
            var eligible = NewOrder("eligible", symbol: "aapl");
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(symbol: "AAPL", volume: 3L),
                new[] { other, cancelled, filled, eligible });
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("eligible", result[0].OrderId);
            Assert.AreEqual(3L, result[0].ExecutedQuantity);
            AssertState(other, OrderStatus.Submitted, 0L, 5L);
            AssertState(cancelled, OrderStatus.Cancelled, 0L, 5L);
            AssertState(filled, OrderStatus.Filled, 1L, 0L);

            var dottedI = NewOrder("dotted", symbol: "İ");
            var plainI = NewOrder("plain", symbol: "I");
            result = new LimitOrderMatcher().Match(NewTick(symbol: "I", volume: 1L),
                new[] { dottedI, plainI });
            Assert.AreEqual("plain", result[0].OrderId);
            AssertState(dottedI, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenSpecialCharacterSymbol_WhenMatched_ThenNormalizedOrdinalSymbolIsEligible()
        {
            var order = NewOrder("special", symbol: "  a@b  ");
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(symbol: "A@B", volume: 1L), new[] { order });
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("A@B", result[0].Symbol);
            AssertState(order, OrderStatus.PartiallyFilled, 1L, 4L);
        }

        [TestMethod]
        public void GivenZeroTickVolume_WhenMatched_ThenNoExecutionOrOrderMutationOccurs()
        {
            var order = NewOrder("one");
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 0L), new[] { order });
            Assert.AreEqual(0, result.Count);
            AssertState(order, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenOneOrder_WhenVolumeIsBelowEqualOrAboveRemaining_ThenAllocatedFillIsCapped()
        {
            foreach (long volume in new[] { 2L, 5L, 8L })
            {
                var order = NewOrder("one");
                IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                    NewTick(volume: volume), new[] { order });
                long expected = Math.Min(volume, 5L);
                Assert.AreEqual(1, result.Count);
                Assert.AreEqual(expected, result[0].ExecutedQuantity);
                AssertState(order, expected == 5L ? OrderStatus.Filled : OrderStatus.PartiallyFilled,
                    expected, 5L - expected);
            }
        }

        [TestMethod]
        public void GivenCallerOrder_WhenVolumeRunsOutInSecondOrder_ThenLaterOrdersAreUntouched()
        {
            var first = NewOrder("z-first", limitPrice: 20m, quantity: 3L);
            var second = NewOrder("a-second", limitPrice: 12m, quantity: 4L);
            var third = NewOrder("m-third", limitPrice: 100m, quantity: 5L);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 5L), new[] { first, second, third });
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("z-first", result[0].OrderId);
            Assert.AreEqual(3L, result[0].ExecutedQuantity);
            Assert.AreEqual("a-second", result[1].OrderId);
            Assert.AreEqual(2L, result[1].ExecutedQuantity);
            AssertState(first, OrderStatus.Filled, 3L, 0L);
            AssertState(second, OrderStatus.PartiallyFilled, 2L, 2L);
            AssertState(third, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenIneligibleOrdersBeforeEligibleOnes_WhenMatched_ThenOnlyEligibleOrdersUseLiquidity()
        {
            var wrongSymbol = NewOrder("wrong-symbol", symbol: "BTC-USD");
            var badBuyPrice = NewOrder("bad-buy", limitPrice: 9m);
            var badSellPrice = NewOrder("bad-sell", side: OrderSide.Sell, limitPrice: 11m);
            var eligible = NewOrder("eligible", quantity: 4L);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 4L),
                new[] { wrongSymbol, badBuyPrice, badSellPrice, eligible });
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("eligible", result[0].OrderId);
            AssertState(eligible, OrderStatus.Filled, 4L, 0L);
            AssertState(wrongSymbol, OrderStatus.Submitted, 0L, 5L);
            AssertState(badBuyPrice, OrderStatus.Submitted, 0L, 5L);
            AssertState(badSellPrice, OrderStatus.Submitted, 0L, 5L);
        }

        [TestMethod]
        public void GivenBuyAndSellTogether_WhenMatched_ThenBothShareOneTickVolumeInInputOrder()
        {
            var sell = NewOrder("sell", side: OrderSide.Sell, limitPrice: 10m, quantity: 4L);
            var buy = NewOrder("buy", side: OrderSide.Buy, limitPrice: 10m, quantity: 4L);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 6L), new[] { sell, buy });
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("sell", result[0].OrderId);
            Assert.AreEqual("buy", result[1].OrderId);
            Assert.AreEqual(4L, result[0].ExecutedQuantity);
            Assert.AreEqual(2L, result[1].ExecutedQuantity);
            AssertState(sell, OrderStatus.Filled, 4L, 0L);
            AssertState(buy, OrderStatus.PartiallyFilled, 2L, 2L);
        }

        [TestMethod]
        public void GivenLongMaximumLiquidityAndQuantities_WhenMatched_ThenAllocationCannotOverflow()
        {
            var first = NewOrder("first", quantity: long.MaxValue - 1L);
            var second = NewOrder("second", quantity: long.MaxValue);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: long.MaxValue), new[] { first, second });
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual(long.MaxValue - 1L, result[0].ExecutedQuantity);
            Assert.AreEqual(1L, result[1].ExecutedQuantity);
            AssertState(first, OrderStatus.Filled, long.MaxValue - 1L, 0L);
            AssertState(second, OrderStatus.PartiallyFilled, 1L, long.MaxValue - 1L);
        }

        [TestMethod]
        public void GivenOneEligibleOrder_WhenMatched_ThenExecutionUsesOrderIdentityAndTickTradeData()
        {
            var order = NewOrder("  Mixed-ID  ", symbol: "  a@b ",
                side: OrderSide.Sell, limitPrice: 8m, quantity: 2L);
            MarketTick tick = NewTick(symbol: "a@b", price: 9.125m, volume: 1L);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(tick,
                new[] { order });
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("Mixed-ID", result[0].OrderId);
            Assert.AreEqual("A@B", result[0].Symbol);
            Assert.AreEqual(OrderSide.Sell, result[0].Side);
            Assert.AreEqual(9.125m, result[0].ExecutionPrice);
            Assert.AreEqual(1L, result[0].ExecutedQuantity);
            Assert.AreEqual(FixedTimestamp, result[0].TimestampUtc);
            AssertState(order, OrderStatus.PartiallyFilled, 1L, 1L);
        }

        [TestMethod]
        public void GivenEmptyOrNonEmptyResult_WhenCallerMutatesCollection_ThenAllChangesAreRejected()
        {
            var matcher = new LimitOrderMatcher();
            IReadOnlyList<OrderExecution> empty = matcher.Match(NewTick(volume: 0L),
                new[] { NewOrder("empty") });
            var order = NewOrder("one");
            IReadOnlyList<OrderExecution> nonempty = matcher.Match(NewTick(volume: 1L),
                new[] { order });
            foreach (IReadOnlyList<OrderExecution> result in new[] { empty, nonempty })
            {
                IList<OrderExecution> list = result as IList<OrderExecution>;
                Assert.IsNotNull(list);
                Capture<NotSupportedException>(() => list.Add(nonempty[0]));
                Capture<NotSupportedException>(() => list.Remove(nonempty[0]));
                Capture<NotSupportedException>(list.Clear);
            }
            Assert.AreEqual(0, empty.Count);
            Assert.AreEqual(1, nonempty.Count);
        }

        [TestMethod]
        public void GivenSeveralMatches_WhenLaterOrdersChange_ThenEarlierExecutionSnapshotsStayIndependent()
        {
            var matcher = new LimitOrderMatcher();
            var order = NewOrder("one");
            IReadOnlyList<OrderExecution> first = matcher.Match(NewTick(volume: 2L),
                new[] { order });
            IReadOnlyList<OrderExecution> second = matcher.Match(NewTick(volume: 1L),
                new[] { order });
            Assert.AreNotSame(first, second);
            Assert.AreNotSame(first[0], second[0]);
            Assert.AreEqual(2L, first[0].ExecutedQuantity);
            Assert.AreEqual(1L, second[0].ExecutedQuantity);
            AssertState(order, OrderStatus.PartiallyFilled, 3L, 2L);
        }

        [TestMethod]
        public void GivenSourceCollectionReplacedAfterLastSnapshotRead_WhenMatched_ThenCopiedReferenceOrderWins()
        {
            var first = NewOrder("first", quantity: 1L);
            var second = NewOrder("second", quantity: 1L);
            var replacement = NewOrder("replacement", quantity: 1L);
            var source = new SwapAfterLastReadCollection(first, second, replacement);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 2L), source);
            Assert.IsTrue(source.WasReplaced);
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("first", result[0].OrderId);
            Assert.AreEqual("second", result[1].OrderId);
            AssertState(first, OrderStatus.Filled, 1L, 0L);
            AssertState(second, OrderStatus.Filled, 1L, 0L);
            AssertState(replacement, OrderStatus.Submitted, 0L, 1L);
        }

        [TestMethod]
        public void GivenAlreadyPartiallyFilledOrder_WhenMatched_ThenOnlyCurrentRemainingCanFill()
        {
            var order = NewOrder("one", quantity: 5L);
            order.ApplyFill(2L);
            IReadOnlyList<OrderExecution> result = new LimitOrderMatcher().Match(
                NewTick(volume: 10L), new[] { order });
            Assert.AreEqual(3L, result[0].ExecutedQuantity);
            AssertState(order, OrderStatus.Filled, 5L, 0L);
        }

        [TestMethod]
        public void GivenSameTickIsSubmittedTwice_WhenMatched_ThenRemainingFillsAgainWithoutRegistry()
        {
            var matcher = new LimitOrderMatcher();
            var order = NewOrder("one", quantity: 5L);
            MarketTick tick = NewTick(volume: 2L);
            Assert.AreEqual(2L, matcher.Match(tick, new[] { order })[0].ExecutedQuantity);
            Assert.AreEqual(2L, matcher.Match(tick, new[] { order })[0].ExecutedQuantity);
            AssertState(order, OrderStatus.PartiallyFilled, 4L, 1L);
            Assert.AreEqual(1L, matcher.Match(tick, new[] { order })[0].ExecutedQuantity);
            AssertState(order, OrderStatus.Filled, 5L, 0L);
        }

        [TestMethod]
        public void GivenSameInitialOrdersAndCalls_WhenMatched_ThenExecutionAndFinalStatesAreDeterministic()
        {
            var left = new[] { NewOrder("sell", side: OrderSide.Sell, quantity: 3L),
                NewOrder("buy", quantity: 5L) };
            var right = new[] { NewOrder("sell", side: OrderSide.Sell, quantity: 3L),
                NewOrder("buy", quantity: 5L) };
            var matcher = new LimitOrderMatcher();
            MarketTick tick = NewTick(volume: 4L);
            for (int call = 0; call < 2; call++)
            {
                IReadOnlyList<OrderExecution> a = matcher.Match(tick, left);
                IReadOnlyList<OrderExecution> b = matcher.Match(tick, right);
                Assert.AreEqual(a.Count, b.Count);
                for (int index = 0; index < a.Count; index++)
                {
                    Assert.AreEqual(a[index].OrderId, b[index].OrderId);
                    Assert.AreEqual(a[index].Side, b[index].Side);
                    Assert.AreEqual(a[index].ExecutionPrice, b[index].ExecutionPrice);
                    Assert.AreEqual(a[index].ExecutedQuantity, b[index].ExecutedQuantity);
                    Assert.AreEqual(a[index].TimestampUtc, b[index].TimestampUtc);
                }
            }
            for (int index = 0; index < left.Length; index++)
            {
                Assert.AreEqual(left[index].Status, right[index].Status);
                Assert.AreEqual(left[index].FilledQuantity, right[index].FilledQuantity);
                Assert.AreEqual(left[index].RemainingQuantity, right[index].RemainingQuantity);
            }
        }

        [TestMethod]
        public void GivenForeignCultureAndFixedPastFutureTicks_WhenMatched_ThenNoCultureOrClockControlsFills()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                var order = NewOrder("one", symbol: "i", quantity: 2L);
                MarketTick past = new MarketTick("i", new DateTimeOffset(
                    2000, 1, 1, 0, 0, 0, TimeSpan.Zero), 10m, 1L);
                MarketTick future = new MarketTick("i", new DateTimeOffset(
                    2090, 1, 1, 0, 0, 0, TimeSpan.Zero), 10m, 1L);
                var matcher = new LimitOrderMatcher();
                Assert.AreEqual(1, matcher.Match(past, new[] { order }).Count);
                Assert.AreEqual(1, matcher.Match(future, new[] { order }).Count);
                AssertState(order, OrderStatus.Filled, 2L, 0L);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

        [TestMethod]
        public void GivenMatchingTypes_WhenInspected_ThenOnlyExactImmutablePublicApiIsExposed()
        {
            Type execution = typeof(OrderExecution);
            Type matcher = typeof(LimitOrderMatcher);
            Assert.IsTrue(execution.IsSealed);
            Assert.IsTrue(matcher.IsSealed);
            Assert.AreEqual(0, execution.GetConstructors().Length);
            Assert.AreEqual(6, execution.GetProperties().Length);
            foreach (PropertyInfo property in execution.GetProperties())
            {
                Assert.IsNotNull(property.GetGetMethod());
                Assert.IsNull(property.GetSetMethod());
            }
            Assert.AreEqual(typeof(decimal), execution.GetProperty("ExecutionPrice").PropertyType);
            Assert.AreEqual(typeof(long), execution.GetProperty("ExecutedQuantity").PropertyType);
            Assert.AreEqual(typeof(DateTimeOffset), execution.GetProperty("TimestampUtc").PropertyType);
            Assert.IsFalse(typeof(IEquatable<OrderExecution>).IsAssignableFrom(execution));
            Assert.AreEqual(0, matcher.GetProperties().Length);
            int publicDomainMethods = 0;
            foreach (MethodInfo method in matcher.GetMethods(BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (!method.IsSpecialName)
                {
                    Assert.AreEqual("Match", method.Name);
                    publicDomainMethods++;
                }
            }
            Assert.AreEqual(1, publicDomainMethods);
        }

        private static MarketTick NewTick(string symbol = "AAPL", decimal price = 10m,
            long volume = 5L)
        {
            return new MarketTick(symbol, FixedTimestamp, price, volume);
        }

        private static LimitOrder NewOrder(string orderId, string symbol = "AAPL",
            OrderSide side = OrderSide.Buy, decimal limitPrice = 10m, long quantity = 5L)
        {
            return new LimitOrder(orderId, symbol, side, limitPrice, quantity);
        }

        private static void AssertState(LimitOrder order, OrderStatus status,
            long filled, long remaining)
        {
            Assert.AreEqual(status, order.Status);
            Assert.AreEqual(filled, order.FilledQuantity);
            Assert.AreEqual(remaining, order.RemainingQuantity);
            Assert.IsTrue(filled >= 0L && filled <= order.Quantity);
            Assert.IsTrue(remaining >= 0L && remaining <= order.Quantity);
            Assert.AreEqual(order.Quantity, filled + remaining);
        }

        private static T Capture<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception error)
            {
                Assert.AreEqual(typeof(T), error.GetType());
                return (T)error;
            }
            Assert.Fail("Expected " + typeof(T).Name);
            return null;
        }

        private sealed class SwapAfterLastReadCollection : IReadOnlyList<LimitOrder>
        {
            private readonly List<LimitOrder> items;
            private readonly LimitOrder replacement;

            public SwapAfterLastReadCollection(LimitOrder first, LimitOrder second,
                LimitOrder replacementOrder)
            {
                items = new List<LimitOrder> { first, second };
                replacement = replacementOrder;
            }

            public bool WasReplaced { get; private set; }
            public int Count { get { return items.Count; } }

            public LimitOrder this[int index]
            {
                get
                {
                    LimitOrder result = items[index];
                    if (index == 1 && !WasReplaced)
                    {
                        items.Clear();
                        items.Add(replacement);
                        WasReplaced = true;
                    }
                    return result;
                }
            }

            public IEnumerator<LimitOrder> GetEnumerator()
            {
                int originalCount = items.Count;
                for (int index = 0; index < originalCount; index++)
                {
                    yield return this[index];
                }
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
}
