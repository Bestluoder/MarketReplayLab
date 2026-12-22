using System;
using System.Globalization;
using System.Reflection;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class LimitOrderTests
    {
        private static readonly DateTimeOffset FixedTimestamp =
            new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenValidBuyAndSellOrders_WhenConstructed_ThenIdentityValuesAndSubmittedCountsAreCorrect()
        {
            var buy = NewOrder(orderId: "  Buy-01  ", side: OrderSide.Buy, quantity: 10L);
            var sell = NewOrder(orderId: "sell-01", side: OrderSide.Sell, quantity: 3L);

            Assert.AreEqual("Buy-01", buy.OrderId);
            Assert.AreEqual("sell-01", sell.OrderId);
            Assert.AreEqual("AAPL", buy.Symbol);
            Assert.AreEqual(OrderSide.Buy, buy.Side);
            Assert.AreEqual(OrderSide.Sell, sell.Side);
            Assert.AreEqual(25.125m, buy.LimitPrice);
            Assert.AreEqual(10L, buy.Quantity);
            AssertState(buy, OrderStatus.Submitted, 0L, 10L);
            AssertState(sell, OrderStatus.Submitted, 0L, 3L);
        }

        [TestMethod]
        public void GivenSupportedSymbols_WhenConstructed_ThenNormalizationMatchesMarketTickWithoutFormatOrLengthLimits()
        {
            string[] symbols =
            {
                "  aapl  ", "2330", "BRK.B", "BTC-USD", "  a@b  ",
                new string('a', 1000)
            };

            foreach (string symbol in symbols)
            {
                string expected = new MarketTick(symbol, FixedTimestamp, 1m, 0L).Symbol;
                var order = NewOrder(symbol: symbol);
                Assert.AreEqual(expected, order.Symbol);
            }

            Assert.AreEqual("A@B", NewOrder(symbol: "a@b").Symbol);
            Assert.AreEqual(1000, NewOrder(symbol: new string('a', 1000)).Symbol.Length);
        }

        [TestMethod]
        public void GivenNullOrderId_WhenConstructed_ThenArgumentNullExceptionNamesOrderId()
        {
            Assert.AreEqual("orderId",
                Capture<ArgumentNullException>(() => NewOrder(orderId: null)).ParamName);
        }

        [TestMethod]
        public void GivenEmptyOrWhitespaceOrderId_WhenConstructed_ThenArgumentExceptionNamesOrderId()
        {
            foreach (string orderId in new[] { string.Empty, " ", "\t\r\n" })
            {
                Assert.AreEqual("orderId",
                    Capture<ArgumentException>(() => NewOrder(orderId: orderId)).ParamName);
            }
        }

        [TestMethod]
        public void GivenNullSymbol_WhenConstructed_ThenArgumentNullExceptionNamesSymbol()
        {
            Assert.AreEqual("symbol",
                Capture<ArgumentNullException>(() => NewOrder(symbol: null)).ParamName);
        }

        [TestMethod]
        public void GivenEmptyOrWhitespaceSymbol_WhenConstructed_ThenArgumentExceptionNamesSymbol()
        {
            foreach (string symbol in new[] { string.Empty, " ", "\t\r\n" })
            {
                Assert.AreEqual("symbol",
                    Capture<ArgumentException>(() => NewOrder(symbol: symbol)).ParamName);
            }
        }

        [TestMethod]
        public void GivenUndefinedSide_WhenConstructed_ThenArgumentOutOfRangeExceptionNamesSide()
        {
            Assert.AreEqual("side", Capture<ArgumentOutOfRangeException>(
                () => NewOrder(side: (OrderSide)99)).ParamName);
        }

        [TestMethod]
        public void GivenZeroOrNegativeLimitPrice_WhenConstructed_ThenArgumentOutOfRangeExceptionNamesLimitPrice()
        {
            foreach (decimal price in new[] { 0m, -0.01m, decimal.MinValue })
            {
                Assert.AreEqual("limitPrice", Capture<ArgumentOutOfRangeException>(
                    () => NewOrder(limitPrice: price)).ParamName);
            }
        }

        [TestMethod]
        public void GivenZeroOrNegativeQuantity_WhenConstructed_ThenArgumentOutOfRangeExceptionNamesQuantity()
        {
            foreach (long quantity in new[] { 0L, -1L, long.MinValue })
            {
                Assert.AreEqual("quantity", Capture<ArgumentOutOfRangeException>(
                    () => NewOrder(quantity: quantity)).ParamName);
            }
        }

        [TestMethod]
        public void GivenSubmittedOrder_WhenPartiallyFilled_ThenFilledRemainingAndStatusAreConsistent()
        {
            var order = NewOrder(quantity: 10L);
            order.ApplyFill(4L);
            AssertState(order, OrderStatus.PartiallyFilled, 4L, 6L);
        }

        [TestMethod]
        public void GivenSubmittedOrder_WhenExactlyFilled_ThenItBecomesTerminalFilled()
        {
            var order = NewOrder(quantity: 10L);
            order.ApplyFill(10L);
            AssertState(order, OrderStatus.Filled, 10L, 0L);
        }

        [TestMethod]
        public void GivenSeveralPartialFills_WhenFinalFillApplied_ThenEveryTransitionPreservesQuantityInvariant()
        {
            var order = NewOrder(quantity: 10L);
            order.ApplyFill(2L);
            AssertState(order, OrderStatus.PartiallyFilled, 2L, 8L);
            order.ApplyFill(3L);
            AssertState(order, OrderStatus.PartiallyFilled, 5L, 5L);
            order.ApplyFill(5L);
            AssertState(order, OrderStatus.Filled, 10L, 0L);
        }

        [TestMethod]
        public void GivenSubmittedOrPartiallyFilledOrder_WhenFillQuantityIsNonPositive_ThenArgumentPrecedesMutation()
        {
            var order = NewOrder(quantity: 10L);
            foreach (long fill in new[] { 0L, -1L, long.MinValue })
            {
                Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                    order, () => order.ApplyFill(fill)).ParamName);
            }
            order.ApplyFill(2L);
            AssertState(order, OrderStatus.PartiallyFilled, 2L, 8L);
            Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                order, () => order.ApplyFill(0L)).ParamName);
        }

        [TestMethod]
        public void GivenSubmittedOrPartiallyFilledOrder_WhenOverfilled_ThenNoQuantityIsTruncatedOrMutated()
        {
            var order = NewOrder(quantity: 10L);
            Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                order, () => order.ApplyFill(11L)).ParamName);
            AssertState(order, OrderStatus.Submitted, 0L, 10L);
            order.ApplyFill(4L);
            Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                order, () => order.ApplyFill(7L)).ParamName);
            AssertState(order, OrderStatus.PartiallyFilled, 4L, 6L);
        }

        [TestMethod]
        public void GivenFilledOrCancelledOrder_WhenFilledAgain_ThenTerminalProtectionAndQuantityPrecedenceHold()
        {
            var filled = NewOrder(quantity: 3L);
            filled.ApplyFill(3L);
            var cancelled = NewOrder(quantity: 3L);
            cancelled.ApplyFill(1L);
            cancelled.Cancel();

            foreach (LimitOrder order in new[] { filled, cancelled })
            {
                Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                    order, () => order.ApplyFill(0L)).ParamName);
                AssertFailureLeavesOrderUnchanged<InvalidOperationException>(
                    order, () => order.ApplyFill(1L));
            }
            AssertState(filled, OrderStatus.Filled, 3L, 0L);
            AssertState(cancelled, OrderStatus.Cancelled, 1L, 2L);
        }

        [TestMethod]
        public void GivenSubmittedOrPartiallyFilledOrder_WhenCancelled_ThenCountsRemainAndRepeatCancelIsNoOp()
        {
            var submitted = NewOrder(quantity: 10L);
            submitted.Cancel();
            AssertState(submitted, OrderStatus.Cancelled, 0L, 10L);
            submitted.Cancel();
            AssertState(submitted, OrderStatus.Cancelled, 0L, 10L);

            var partiallyFilled = NewOrder(quantity: 10L);
            partiallyFilled.ApplyFill(4L);
            partiallyFilled.Cancel();
            AssertState(partiallyFilled, OrderStatus.Cancelled, 4L, 6L);
            partiallyFilled.Cancel();
            AssertState(partiallyFilled, OrderStatus.Cancelled, 4L, 6L);
        }

        [TestMethod]
        public void GivenFilledOrder_WhenCancelled_ThenFailureLeavesEveryPropertyUnchanged()
        {
            var order = NewOrder(quantity: 10L);
            order.ApplyFill(10L);
            AssertFailureLeavesOrderUnchanged<InvalidOperationException>(order, order.Cancel);
            AssertState(order, OrderStatus.Filled, 10L, 0L);
        }

        [TestMethod]
        public void GivenLongMaximumQuantity_WhenPartiallyOrFinallyFilled_ThenOverfillCheckCannotOverflow()
        {
            var order = NewOrder(quantity: long.MaxValue);
            order.ApplyFill(long.MaxValue - 1L);
            AssertState(order, OrderStatus.PartiallyFilled, long.MaxValue - 1L, 1L);
            Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                order, () => order.ApplyFill(long.MaxValue)).ParamName);
            order.ApplyFill(1L);
            AssertState(order, OrderStatus.Filled, long.MaxValue, 0L);

            var exact = NewOrder(quantity: long.MaxValue);
            exact.ApplyFill(long.MaxValue);
            AssertState(exact, OrderStatus.Filled, long.MaxValue, 0L);
        }

        [TestMethod]
        public void GivenSameInputsAndOperations_WhenRepeated_ThenStatusCountsAndFailureContractsAreDeterministic()
        {
            var first = NewOrder(quantity: 10L);
            var second = NewOrder(quantity: 10L);
            foreach (LimitOrder order in new[] { first, second })
            {
                order.ApplyFill(2L);
                Assert.AreEqual("fillQuantity", AssertFailureLeavesOrderUnchanged<ArgumentOutOfRangeException>(
                    order, () => order.ApplyFill(9L)).ParamName);
                order.ApplyFill(3L);
                order.Cancel();
                AssertFailureLeavesOrderUnchanged<InvalidOperationException>(
                    order, () => order.ApplyFill(1L));
            }

            AssertState(first, OrderStatus.Cancelled, 5L, 5L);
            AssertState(second, OrderStatus.Cancelled, 5L, 5L);
            Assert.AreNotSame(first, second);
            Assert.IsFalse(first.Equals(second));
        }

        [TestMethod]
        public void GivenTurkishCultureAndFixedInputs_WhenConstructedAndFilled_ThenSymbolAndStateAreCultureIndependent()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                string symbol = "  aapli@x  ";
                var order = NewOrder(symbol: symbol, quantity: 5L);
                var tick = new MarketTick(symbol, FixedTimestamp, 1m, 0L);
                Assert.AreEqual(tick.Symbol, order.Symbol);
                Assert.AreEqual("AAPLI@X", order.Symbol);
                order.ApplyFill(2L);
                AssertState(order, OrderStatus.PartiallyFilled, 2L, 3L);
                order.Cancel();
                AssertState(order, OrderStatus.Cancelled, 2L, 3L);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

        [TestMethod]
        public void GivenLimitOrderType_WhenInspected_ThenOnlySpecifiedGetterOnlyApiAndReferenceIdentityExist()
        {
            Type type = typeof(LimitOrder);
            string[] names =
            {
                "OrderId", "Symbol", "Side", "LimitPrice", "Quantity",
                "FilledQuantity", "RemainingQuantity", "Status"
            };
            Assert.IsTrue(type.IsSealed);
            Assert.AreEqual(0, type.GetFields(BindingFlags.Instance | BindingFlags.Public).Length);
            Assert.AreEqual(names.Length, type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Length);
            foreach (string name in names)
            {
                PropertyInfo property = type.GetProperty(name);
                Assert.IsNotNull(property, name);
                Assert.IsNotNull(property.GetGetMethod(), name);
                Assert.IsNull(property.GetSetMethod(), name);
            }
            Assert.AreEqual(typeof(decimal), type.GetProperty("LimitPrice").PropertyType);
            Assert.AreEqual(typeof(long), type.GetProperty("Quantity").PropertyType);
            Assert.AreEqual(typeof(long), type.GetProperty("FilledQuantity").PropertyType);
            Assert.AreEqual(typeof(long), type.GetProperty("RemainingQuantity").PropertyType);
            int domainMethodCount = 0;
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName)
                {
                    continue;
                }

                Assert.IsTrue(method.Name == "ApplyFill" || method.Name == "Cancel");
                domainMethodCount++;
            }
            Assert.AreEqual(2, domainMethodCount);
            Assert.IsFalse(typeof(IEquatable<LimitOrder>).IsAssignableFrom(type));
        }

        private static LimitOrder NewOrder(
            string orderId = "Order-01", string symbol = "AAPL",
            OrderSide side = OrderSide.Buy, decimal limitPrice = 25.125m,
            long quantity = 10L)
        {
            return new LimitOrder(orderId, symbol, side, limitPrice, quantity);
        }

        private static void AssertState(LimitOrder order, OrderStatus expectedStatus,
            long expectedFilled, long expectedRemaining)
        {
            Assert.AreEqual(expectedStatus, order.Status);
            Assert.AreEqual(expectedFilled, order.FilledQuantity);
            Assert.AreEqual(expectedRemaining, order.RemainingQuantity);
            Assert.IsTrue(order.FilledQuantity >= 0L);
            Assert.IsTrue(order.RemainingQuantity >= 0L);
            Assert.IsTrue(order.FilledQuantity <= order.Quantity);
            Assert.IsTrue(order.RemainingQuantity <= order.Quantity);
            Assert.AreEqual(order.Quantity, order.FilledQuantity + order.RemainingQuantity);
        }

        private static T AssertFailureLeavesOrderUnchanged<T>(LimitOrder order, Action action)
            where T : Exception
        {
            string orderId = order.OrderId;
            string symbol = order.Symbol;
            OrderSide side = order.Side;
            decimal limitPrice = order.LimitPrice;
            long quantity = order.Quantity;
            long filled = order.FilledQuantity;
            long remaining = order.RemainingQuantity;
            OrderStatus status = order.Status;
            T exception = Capture<T>(action);
            Assert.AreEqual(orderId, order.OrderId);
            Assert.AreEqual(symbol, order.Symbol);
            Assert.AreEqual(side, order.Side);
            Assert.AreEqual(limitPrice, order.LimitPrice);
            Assert.AreEqual(quantity, order.Quantity);
            Assert.AreEqual(filled, order.FilledQuantity);
            Assert.AreEqual(remaining, order.RemainingQuantity);
            Assert.AreEqual(status, order.Status);
            AssertState(order, status, filled, remaining);
            return exception;
        }

        private static T Capture<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception exception)
            {
                Assert.AreEqual(typeof(T), exception.GetType());
                return (T)exception;
            }
            Assert.Fail("Expected " + typeof(T).Name);
            return null;
        }
    }
}
