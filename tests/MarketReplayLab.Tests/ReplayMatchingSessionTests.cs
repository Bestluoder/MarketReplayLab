using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Replay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class ReplayMatchingSessionTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenValidTicksAndOrders_WhenConstructed_ThenReplayPropertiesBeginReadyWithoutFills()
        {
            MarketTick first = Tick(T, volume: 1L);
            MarketTick second = Tick(T.AddTicks(1), symbol: "BTC-USD", volume: 2L);
            var order = Order("one");
            var session = NewSession(new[] { first, second }, new[] { order });
            Assert.AreEqual(ReplayState.Ready, session.State);
            Assert.AreEqual(2, session.TotalCount);
            Assert.AreEqual(0, session.EmittedCount);
            Assert.AreEqual(2, session.RemainingCount);
            Assert.IsNull(session.Current);
            Assert.AreEqual(1m, session.SpeedMultiplier);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
        }

        [TestMethod]
        public void GivenInvalidTicksAndOrders_WhenConstructed_ThenTickValidationPrecedesOrders()
        {
            Assert.AreEqual("ticks", Capture<ArgumentNullException>(
                () => NewSession(null, null)).ParamName);
            var order = Order("one");
            Assert.AreEqual("ticks", Capture<ArgumentException>(
                () => NewSession(new MarketTick[] { Tick(T), null }, null)).ParamName);
            Assert.AreEqual("ticks", Capture<ArgumentException>(
                () => NewSession(new[] { Tick(T.AddTicks(1)), Tick(T) },
                    new[] { order })).ParamName);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
        }

        [TestMethod]
        public void GivenEmptyEqualDuplicateOrMixedTicks_WhenConstructed_ThenEngineRulesRemainValid()
        {
            var empty = NewSession(new MarketTick[0], new LimitOrder[0]);
            Assert.AreEqual(0, empty.TotalCount);
            Assert.IsNull(empty.VirtualTimeUtc);
            empty.Play();
            Assert.AreEqual(ReplayState.Completed, empty.State);
            AssertBatch(empty.Advance(TimeSpan.Zero), 0, 0);

            MarketTick same = Tick(T);
            var mixed = NewSession(new[] { same, same, Tick(T, symbol: "2330") },
                new[] { Order("one") });
            Assert.AreEqual(3, mixed.TotalCount);
            Assert.AreEqual(T, mixed.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenNullDuplicateOrSameReferenceOrders_WhenConstructed_ThenOrdersAreRejectedWithoutMutation()
        {
            var first = Order("dup");
            var second = Order("dup");
            Assert.AreEqual("orders", Capture<ArgumentNullException>(
                () => NewSession(new[] { Tick(T) }, null)).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => NewSession(new[] { Tick(T) }, new LimitOrder[] { first, null })).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => NewSession(new[] { Tick(T) }, new[] { first, second })).ParamName);
            Assert.AreEqual("orders", Capture<ArgumentException>(
                () => NewSession(new[] { Tick(T) }, new[] { first, first })).ParamName);
            AssertOrder(first, OrderStatus.Submitted, 0L, 2L);
            AssertOrder(second, OrderStatus.Submitted, 0L, 2L);
        }

        [TestMethod]
        public void GivenOrdinalDistinctOrderIds_WhenConstructedAndMatched_ThenCaseDifferenceIsAllowed()
        {
            var lower = Order("abc", quantity: 1L);
            var upper = Order("ABC", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 2L) },
                new[] { lower, upper });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 2);
            Assert.AreEqual("abc", batch.Executions[0].OrderId);
            Assert.AreEqual("ABC", batch.Executions[1].OrderId);
            AssertOrder(lower, OrderStatus.Filled, 1L, 0L);
            AssertOrder(upper, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenOrdersSourceAddedRemovedClearedAndReplaced_WhenMatched_ThenOriginalReferencesKeepPriority()
        {
            var first = Order("first", quantity: 1L);
            var second = Order("second", quantity: 1L);
            var replacement = Order("replacement", quantity: 1L);
            var source = new List<LimitOrder> { first, second };
            var session = NewSession(new[] { Tick(T, volume: 2L) }, source);
            source.Add(replacement);
            source[0] = replacement;
            source.RemoveAt(1);
            source.Clear();
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 2);
            Assert.AreEqual("first", batch.Executions[0].OrderId);
            Assert.AreEqual("second", batch.Executions[1].OrderId);
            AssertOrder(first, OrderStatus.Filled, 1L, 0L);
            AssertOrder(second, OrderStatus.Filled, 1L, 0L);
            AssertOrder(replacement, OrderStatus.Submitted, 0L, 1L);
        }

        [TestMethod]
        public void GivenReplayControls_WhenPlayedPausedAndSpeedChanged_ThenOnlyEngineProgressIsObserved()
        {
            var order = Order("one");
            var session = NewSession(new[] { Tick(T), Tick(T.AddTicks(2)) },
                new[] { order });
            session.SetSpeed(0.5m);
            Assert.AreEqual(0.5m, session.SpeedMultiplier);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            Assert.AreEqual("speedMultiplier", Capture<ArgumentOutOfRangeException>(
                () => session.SetSpeed(0m)).ParamName);
            Assert.AreEqual(0.5m, session.SpeedMultiplier);
            session.Play();
            Assert.AreEqual(ReplayState.Playing, session.State);
            session.Pause();
            Assert.AreEqual(ReplayState.Paused, session.State);
            AssertBatch(session.Advance(TimeSpan.FromTicks(4)), 0, 0);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            session.Play();
            Assert.AreEqual(ReplayState.Playing, session.State);
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 1);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(1, session.RemainingCount);
            Assert.AreEqual(session.Current, Tick(T));
        }

        [TestMethod]
        public void GivenReadyPausedOrCompleted_WhenAdvanced_ThenNoTickIsMatched()
        {
            var order = Order("one", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 1L) }, new[] { order });
            AssertBatch(session.Advance(TimeSpan.Zero), 0, 0);
            session.Play();
            session.Pause();
            AssertBatch(session.Advance(TimeSpan.FromTicks(1)), 0, 0);
            AssertOrder(order, OrderStatus.Submitted, 0L, 1L);
            session.Play();
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 1);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            AssertBatch(session.Advance(TimeSpan.FromTicks(100)), 0, 0);
            AssertOrder(order, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenOneDueTick_WhenAdvanced_ThenItsExecutionUpdatesOriginalOrder()
        {
            var order = Order("one", quantity: 2L);
            MarketTick tick = Tick(T, price: 9.125m, volume: 1L);
            var session = NewSession(new[] { tick }, new[] { order });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 1);
            Assert.AreSame(tick, batch.MarketTicks[0]);
            Assert.AreEqual("one", batch.Executions[0].OrderId);
            Assert.AreEqual(9.125m, batch.Executions[0].ExecutionPrice);
            Assert.AreEqual(T, batch.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.PartiallyFilled, 1L, 1L);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreSame(tick, session.Current);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
        }

        [TestMethod]
        public void GivenDueTickWithoutEligibleOrder_WhenAdvanced_ThenTickEmitsWithoutExecution()
        {
            var wrongSymbol = Order("wrong", symbol: "BTC-USD");
            var session = NewSession(new[] { Tick(T, symbol: "AAPL", volume: 1L) },
                new[] { wrongSymbol });
            session.Play();
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 0);
            AssertOrder(wrongSymbol, OrderStatus.Submitted, 0L, 2L);
        }

        [TestMethod]
        public void GivenTwoTimedTicks_WhenAdvancedTogether_ThenEachVolumeAndEarlierFillAffectLaterMatch()
        {
            var order = Order("one", quantity: 3L);
            MarketTick first = Tick(T, volume: 2L);
            MarketTick second = Tick(T.AddTicks(1), volume: 2L);
            var session = NewSession(new[] { first, second }, new[] { order });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.FromTicks(1));
            AssertBatch(batch, 2, 2);
            Assert.AreSame(first, batch.MarketTicks[0]);
            Assert.AreSame(second, batch.MarketTicks[1]);
            Assert.AreEqual(2L, batch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(1L, batch.Executions[1].ExecutedQuantity);
            Assert.AreEqual(T, batch.Executions[0].TimestampUtc);
            Assert.AreEqual(T.AddTicks(1), batch.Executions[1].TimestampUtc);
            AssertOrder(order, OrderStatus.Filled, 3L, 0L);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T.AddTicks(1), session.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenFirstTickFillsOrder_WhenSecondTickEmits_ThenCompletedOrderIsIgnored()
        {
            var order = Order("one", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 1L),
                Tick(T.AddTicks(1), volume: 1L) }, new[] { order });
            session.Play();
            AssertBatch(session.Advance(TimeSpan.FromTicks(1)), 2, 1);
            AssertOrder(order, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenMixedSymbolsAndBothSides_WhenTimedTicksMatch_ThenExecutionsUseTickThenOrderOrder()
        {
            var sell = Order("sell", side: OrderSide.Sell, limitPrice: 10m, quantity: 2L);
            var buy = Order("buy", side: OrderSide.Buy, limitPrice: 10m, quantity: 3L);
            var other = Order("other", symbol: "BTC-USD", quantity: 1L);
            var session = NewSession(new[] { Tick(T, symbol: "AAPL", volume: 3L),
                Tick(T.AddTicks(1), symbol: "BTC-USD", volume: 1L),
                Tick(T.AddTicks(2), symbol: "AAPL", volume: 2L) },
                new[] { sell, buy, other });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.FromTicks(2));
            AssertBatch(batch, 3, 4);
            Assert.AreEqual("sell", batch.Executions[0].OrderId);
            Assert.AreEqual("buy", batch.Executions[1].OrderId);
            Assert.AreEqual(T, batch.Executions[0].TimestampUtc);
            Assert.AreEqual(T, batch.Executions[1].TimestampUtc);
            Assert.AreEqual("other", batch.Executions[2].OrderId);
            Assert.AreEqual(T.AddTicks(1), batch.Executions[2].TimestampUtc);
            Assert.AreEqual("buy", batch.Executions[3].OrderId);
            Assert.AreEqual(T.AddTicks(2), batch.Executions[3].TimestampUtc);
            AssertOrder(sell, OrderStatus.Filled, 2L, 0L);
            AssertOrder(buy, OrderStatus.Filled, 3L, 0L);
            AssertOrder(other, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenEqualTimestampDuplicateTicks_WhenAdvanceZero_ThenEachTickMatchesSeparately()
        {
            MarketTick duplicate = Tick(T, volume: 1L);
            var order = Order("one", quantity: 2L);
            var session = NewSession(new[] { duplicate, duplicate }, new[] { order });
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 2, 2);
            Assert.AreSame(duplicate, batch.MarketTicks[0]);
            Assert.AreSame(duplicate, batch.MarketTicks[1]);
            Assert.AreNotSame(batch.Executions[0], batch.Executions[1]);
            Assert.AreEqual(1L, batch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(1L, batch.Executions[1].ExecutedQuantity);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T, session.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenNegativeOrOverflowElapsed_WhenAdvanced_ThenReplayExceptionAndOrdersRemainUntouched()
        {
            var order = Order("one");
            var session = NewSession(new[] { Tick(T, volume: 1L) }, new[] { order });
            session.Play();
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => session.Advance(TimeSpan.FromTicks(-1))).ParamName);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            Assert.AreEqual(0, session.EmittedCount);
            Assert.IsNull(session.Current);

            DateTimeOffset nearMaximum = DateTimeOffset.MaxValue.AddTicks(-1);
            var overflowOrder = Order("overflow");
            var overflow = NewSession(new[] { Tick(nearMaximum, volume: 1L) },
                new[] { overflowOrder });
            overflow.Play();
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => overflow.Advance(TimeSpan.FromTicks(2))).ParamName);
            AssertOrder(overflowOrder, OrderStatus.Submitted, 0L, 2L);
            Assert.AreEqual(ReplayState.Playing, overflow.State);
            Assert.AreEqual(nearMaximum, overflow.VirtualTimeUtc);
            Assert.AreEqual(0, overflow.EmittedCount);
            Assert.IsNull(overflow.Current);
        }

        [TestMethod]
        public void GivenSameTicksAndPartitionedElapsed_WhenAdvanced_ThenSequenceStatesAndTerminalTimeAgree()
        {
            MarketTick[] ticks = { Tick(T, volume: 1L), Tick(T.AddTicks(1), volume: 1L),
                Tick(T.AddTicks(2), volume: 1L) };
            var wholeOrder = Order("one", quantity: 3L);
            var splitOrder = Order("one", quantity: 3L);
            var whole = NewSession(ticks, new[] { wholeOrder });
            var split = NewSession(ticks, new[] { splitOrder });
            whole.SetSpeed(0.5m);
            split.SetSpeed(0.5m);
            whole.Play();
            split.Play();
            ReplayMatchBatch one = whole.Advance(TimeSpan.FromTicks(4));
            ReplayMatchBatch firstPart = split.Advance(TimeSpan.FromTicks(2));
            ReplayMatchBatch secondPart = split.Advance(TimeSpan.FromTicks(2));
            AssertBatch(one, 3, 3);
            Assert.AreEqual(3, firstPart.MarketTicks.Count + secondPart.MarketTicks.Count);
            Assert.AreEqual(3, firstPart.Executions.Count + secondPart.Executions.Count);
            Assert.AreEqual(one.Executions[0].TimestampUtc, firstPart.Executions[0].TimestampUtc);
            Assert.AreEqual(one.Executions[1].TimestampUtc, firstPart.Executions[1].TimestampUtc);
            Assert.AreEqual(one.Executions[2].TimestampUtc, secondPart.Executions[0].TimestampUtc);
            Assert.AreEqual(whole.State, split.State);
            Assert.AreEqual(whole.VirtualTimeUtc, split.VirtualTimeUtc);
            Assert.AreEqual(whole.Current, split.Current);
            Assert.AreEqual(whole.EmittedCount, split.EmittedCount);
            Assert.AreEqual(whole.RemainingCount, split.RemainingCount);
            AssertOrder(wholeOrder, OrderStatus.Filled, 3L, 0L);
            AssertOrder(splitOrder, OrderStatus.Filled, 3L, 0L);
        }

        [TestMethod]
        public void GivenReadyPausedOrCompleted_WhenTryAdvance_ThenFalseHasNullBatchAndNoFill()
        {
            var order = Order("one", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 1L) }, new[] { order });
            ReplayMatchBatch batch;
            Assert.IsFalse(session.TryAdvance(out batch));
            Assert.IsNull(batch);
            session.Play();
            session.Pause();
            Assert.IsFalse(session.TryAdvance(out batch));
            Assert.IsNull(batch);
            AssertOrder(order, OrderStatus.Submitted, 0L, 1L);
            session.Play();
            Assert.IsTrue(session.TryAdvance(out batch));
            AssertBatch(batch, 1, 1);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.IsFalse(session.TryAdvance(out batch));
            Assert.IsNull(batch);
            AssertOrder(order, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenPlayingSession_WhenTryAdvancedRepeatedly_ThenOneTickAndMatchingPerCall()
        {
            var order = Order("one", quantity: 1L);
            MarketTick first = Tick(T, volume: 1L);
            MarketTick second = Tick(T.AddTicks(1), volume: 1L);
            var session = NewSession(new[] { first, second }, new[] { order });
            session.Play();
            ReplayMatchBatch batch;
            Assert.IsTrue(session.TryAdvance(out batch));
            AssertBatch(batch, 1, 1);
            Assert.AreSame(first, batch.MarketTicks[0]);
            Assert.AreSame(first, session.Current);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(1, session.RemainingCount);
            Assert.IsTrue(session.TryAdvance(out batch));
            AssertBatch(batch, 1, 0);
            Assert.AreSame(second, batch.MarketTicks[0]);
            Assert.AreSame(second, session.Current);
            Assert.AreEqual(2, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T.AddTicks(1), session.VirtualTimeUtc);
            AssertOrder(order, OrderStatus.Filled, 1L, 0L);
        }

        [TestMethod]
        public void GivenBatches_WhenCallerMutatesListsOrLaterOrdersFill_ThenEarlierBatchStaysImmutable()
        {
            var order = Order("one", quantity: 2L);
            var session = NewSession(new[] { Tick(T, volume: 1L),
                Tick(T.AddTicks(1), volume: 1L) }, new[] { order });
            session.Play();
            ReplayMatchBatch first = session.Advance(TimeSpan.Zero);
            ReplayMatchBatch empty = session.Advance(TimeSpan.Zero);
            ReplayMatchBatch second = session.Advance(TimeSpan.FromTicks(1));
            AssertBatch(first, 1, 1);
            AssertBatch(empty, 0, 0);
            AssertBatch(second, 1, 1);
            Assert.AreNotSame(first, empty);
            Assert.AreNotSame(first, second);
            Assert.AreNotSame(first.MarketTicks, second.MarketTicks);
            Assert.AreNotSame(first.Executions, second.Executions);
            AssertReadOnly(first.MarketTicks, first.MarketTicks[0]);
            AssertReadOnly(first.Executions, first.Executions[0]);
            AssertReadOnly(empty.MarketTicks, first.MarketTicks[0]);
            AssertReadOnly(empty.Executions, first.Executions[0]);
            Assert.AreEqual(1L, first.Executions[0].ExecutedQuantity);
            Assert.AreEqual(T, first.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
        }

        [TestMethod]
        public void GivenSameInputsAndCalls_WhenTwoSessionsRun_ThenTicksExecutionsOrdersAndTimeAgree()
        {
            MarketTick[] ticks = { Tick(T, volume: 1L), Tick(T.AddTicks(1), volume: 1L) };
            var leftOrder = Order("one", quantity: 2L);
            var rightOrder = Order("one", quantity: 2L);
            var left = NewSession(ticks, new[] { leftOrder });
            var right = NewSession(ticks, new[] { rightOrder });
            left.SetSpeed(1.25m);
            right.SetSpeed(1.25m);
            left.Play();
            right.Play();
            left.Pause();
            right.Pause();
            left.Play();
            right.Play();
            ReplayMatchBatch a = left.Advance(TimeSpan.FromTicks(1));
            ReplayMatchBatch b = right.Advance(TimeSpan.FromTicks(1));
            AssertBatch(a, 2, 2);
            AssertBatch(b, 2, 2);
            for (int index = 0; index < 2; index++)
            {
                Assert.AreSame(a.MarketTicks[index], b.MarketTicks[index]);
                Assert.AreEqual(a.Executions[index].OrderId, b.Executions[index].OrderId);
                Assert.AreEqual(a.Executions[index].ExecutionPrice,
                    b.Executions[index].ExecutionPrice);
                Assert.AreEqual(a.Executions[index].ExecutedQuantity,
                    b.Executions[index].ExecutedQuantity);
                Assert.AreEqual(a.Executions[index].TimestampUtc,
                    b.Executions[index].TimestampUtc);
            }
            Assert.AreEqual(left.State, right.State);
            Assert.AreEqual(left.VirtualTimeUtc, right.VirtualTimeUtc);
            Assert.AreEqual(left.EmittedCount, right.EmittedCount);
            Assert.AreEqual(left.RemainingCount, right.RemainingCount);
            AssertOrder(leftOrder, OrderStatus.Filled, 2L, 0L);
            AssertOrder(rightOrder, OrderStatus.Filled, 2L, 0L);
        }

        [TestMethod]
        public void GivenFixedPastFutureTicksAndForeignCulture_WhenReplayed_ThenNoClockOrCultureChangesMatching()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("tr-TR");
                MarketTick past = Tick(new DateTimeOffset(2000, 1, 1, 0, 0, 0,
                    TimeSpan.Zero), symbol: "i", volume: 1L);
                MarketTick future = Tick(new DateTimeOffset(2090, 1, 1, 0, 0, 0,
                    TimeSpan.Zero), symbol: "i", volume: 1L);
                var order = Order("one", symbol: "i", quantity: 2L);
                var session = NewSession(new[] { past, future }, new[] { order });
                session.Play();
                ReplayMatchBatch batch;
                Assert.IsTrue(session.TryAdvance(out batch));
                AssertBatch(batch, 1, 1);
                Assert.IsTrue(session.TryAdvance(out batch));
                AssertBatch(batch, 1, 1);
                AssertOrder(order, OrderStatus.Filled, 2L, 0L);
                Assert.AreEqual(future.TimestampUtc, session.VirtualTimeUtc);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

        [TestMethod]
        public void GivenOneSession_WhenAdvanceTryAdvanceAndAdvanceInterleave_ThenEachTickAndExecutionOccursOnce()
        {
            MarketTick first = Tick(T, volume: 1L);
            MarketTick second = Tick(T.AddTicks(1), volume: 1L);
            MarketTick third = Tick(T.AddTicks(2), volume: 1L);
            var order = Order("one", quantity: 3L);
            var session = NewSession(new[] { first, second, third }, new[] { order });

            session.Play();
            ReplayMatchBatch firstBatch = session.Advance(TimeSpan.Zero);
            AssertBatch(firstBatch, 1, 1);
            Assert.AreSame(first, firstBatch.MarketTicks[0]);
            Assert.AreEqual(T, firstBatch.Executions[0].TimestampUtc);
            Assert.AreEqual(1L, firstBatch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(2, session.RemainingCount);

            ReplayMatchBatch secondBatch;
            Assert.IsTrue(session.TryAdvance(out secondBatch));
            AssertBatch(secondBatch, 1, 1);
            Assert.AreSame(second, secondBatch.MarketTicks[0]);
            Assert.AreEqual(T.AddTicks(1), secondBatch.Executions[0].TimestampUtc);
            Assert.AreEqual(1L, secondBatch.Executions[0].ExecutedQuantity);
            Assert.AreSame(second, session.Current);
            Assert.AreEqual(2, session.EmittedCount);
            Assert.AreEqual(1, session.RemainingCount);
            Assert.AreEqual(T.AddTicks(1), session.VirtualTimeUtc);

            ReplayMatchBatch thirdBatch = session.Advance(TimeSpan.FromTicks(1));
            AssertBatch(thirdBatch, 1, 1);
            Assert.AreSame(third, thirdBatch.MarketTicks[0]);
            Assert.AreEqual(T.AddTicks(2), thirdBatch.Executions[0].TimestampUtc);
            Assert.AreEqual(1L, thirdBatch.Executions[0].ExecutedQuantity);
            Assert.AreEqual("one", firstBatch.Executions[0].OrderId);
            Assert.AreEqual("one", secondBatch.Executions[0].OrderId);
            Assert.AreEqual("one", thirdBatch.Executions[0].OrderId);
            Assert.AreEqual(3, session.TotalCount);
            Assert.AreEqual(3, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
            Assert.AreSame(third, session.Current);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T.AddTicks(2), session.VirtualTimeUtc);
            AssertOrder(order, OrderStatus.Filled, 3L, 0L);

            Assert.AreNotSame(firstBatch, secondBatch);
            Assert.AreNotSame(firstBatch, thirdBatch);
            Assert.AreNotSame(secondBatch, thirdBatch);
            Assert.AreNotSame(firstBatch.MarketTicks, secondBatch.MarketTicks);
            Assert.AreNotSame(firstBatch.MarketTicks, thirdBatch.MarketTicks);
            Assert.AreNotSame(secondBatch.MarketTicks, thirdBatch.MarketTicks);
            Assert.AreNotSame(firstBatch.Executions, secondBatch.Executions);
            Assert.AreNotSame(firstBatch.Executions, thirdBatch.Executions);
            Assert.AreNotSame(secondBatch.Executions, thirdBatch.Executions);
            AssertBatch(firstBatch, 1, 1);
            AssertBatch(secondBatch, 1, 1);
            Assert.AreSame(first, firstBatch.MarketTicks[0]);
            Assert.AreSame(second, secondBatch.MarketTicks[0]);
            Assert.AreEqual(T, firstBatch.Executions[0].TimestampUtc);
            Assert.AreEqual(T.AddTicks(1), secondBatch.Executions[0].TimestampUtc);
        }

        [TestMethod]
        public void GivenSourceTicksChangedAfterConstruction_WhenReplayed_ThenOriginalReferencesOrderAndClockRemain()
        {
            MarketTick first = Tick(T, volume: 1L);
            MarketTick second = Tick(T.AddTicks(1), volume: 1L);
            MarketTick added = Tick(T.AddTicks(2), volume: 1L);
            MarketTick replacement = Tick(T.AddTicks(3), volume: 1L);
            var source = new List<MarketTick> { first, second };
            var order = Order("one", quantity: 2L);
            var session = NewSession(source, new[] { order });

            source.Add(added);
            source[0] = replacement;
            source.RemoveAt(1);
            source.Clear();
            source.Add(added);
            Assert.AreEqual(1, source.Count);
            Assert.AreSame(added, source[0]);
            Assert.AreEqual(2, session.TotalCount);
            Assert.AreEqual(T, session.VirtualTimeUtc);

            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.FromTicks(1));
            AssertBatch(batch, 2, 2);
            Assert.AreSame(first, batch.MarketTicks[0]);
            Assert.AreSame(second, batch.MarketTicks[1]);
            Assert.AreNotSame(added, batch.MarketTicks[0]);
            Assert.AreNotSame(added, batch.MarketTicks[1]);
            Assert.AreNotSame(replacement, batch.MarketTicks[0]);
            Assert.AreNotSame(replacement, batch.MarketTicks[1]);
            Assert.AreEqual(T, batch.Executions[0].TimestampUtc);
            Assert.AreEqual(T.AddTicks(1), batch.Executions[1].TimestampUtc);
            Assert.AreEqual(1L, batch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(1L, batch.Executions[1].ExecutedQuantity);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
            Assert.AreEqual(2, session.TotalCount);
            Assert.AreEqual(2, session.EmittedCount);
            Assert.AreEqual(0, session.RemainingCount);
            Assert.AreSame(second, session.Current);
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(T.AddTicks(1), session.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenEmptyOrdersInReady_WhenSubmitted_ThenOnlyPlayAndNextTickCanFill()
        {
            var session = NewSession(new[] { Tick(T, volume: 2L) }, new LimitOrder[0]);
            var order = Order("dynamic");
            session.SubmitLimitOrder(order);
            Assert.AreEqual(ReplayState.Ready, session.State);
            Assert.AreEqual(0, session.EmittedCount);
            AssertBatch(session.Advance(TimeSpan.Zero), 0, 0);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 1);
            Assert.AreEqual("dynamic", batch.Executions[0].OrderId);
            Assert.AreEqual(2L, batch.Executions[0].ExecutedQuantity);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
        }

        [TestMethod]
        public void GivenProcessedTick_WhenSubmittedWhilePlaying_ThenOnlyNextUnprocessedTickFills()
        {
            var session = NewSession(new[] { Tick(T, price: 9m, volume: 10L),
                Tick(T.AddSeconds(1), price: 8m, volume: 2L) }, new LimitOrder[0]);
            session.Play();
            ReplayMatchBatch first = session.Advance(TimeSpan.Zero);
            AssertBatch(first, 1, 0);
            var order = Order("later");
            session.SubmitLimitOrder(order);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            Assert.AreEqual(ReplayState.Playing, session.State);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            AssertBatch(session.Advance(TimeSpan.Zero), 0, 0);
            ReplayMatchBatch next = session.Advance(TimeSpan.FromSeconds(1));
            AssertBatch(next, 1, 1);
            Assert.AreEqual("later", next.Executions[0].OrderId);
            Assert.AreEqual(8m, next.Executions[0].ExecutionPrice);
            Assert.AreEqual(2L, next.Executions[0].ExecutedQuantity);
            Assert.AreEqual(T.AddSeconds(1), next.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
            AssertBatch(first, 1, 0);
        }

        [TestMethod]
        public void GivenPausedSession_WhenSubmitted_ThenResumeMatchesOnlyRemainingTick()
        {
            var session = NewSession(new[] { Tick(T, volume: 10L),
                Tick(T.AddSeconds(1), volume: 2L) }, new LimitOrder[0]);
            session.Play();
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 0);
            session.Pause();
            var order = Order("paused");
            session.SubmitLimitOrder(order);
            Assert.AreEqual(ReplayState.Paused, session.State);
            AssertBatch(session.Advance(TimeSpan.FromSeconds(1)), 0, 0);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            ReplayMatchBatch batch;
            Assert.IsFalse(session.TryAdvance(out batch));
            Assert.IsNull(batch);
            session.Play();
            Assert.IsTrue(session.TryAdvance(out batch));
            AssertBatch(batch, 1, 1);
            Assert.AreEqual(T.AddSeconds(1), batch.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
        }

        [TestMethod]
        public void GivenSameTimeTicks_WhenSubmittedBetweenSteps_ThenOnlyUnprocessedInputCanFill()
        {
            var session = NewSession(new[] { Tick(T, price: 9m, volume: 10L),
                Tick(T, price: 8m, volume: 2L) }, new LimitOrder[0]);
            session.Play();
            ReplayMatchBatch first;
            Assert.IsTrue(session.TryAdvance(out first));
            AssertBatch(first, 1, 0);
            var order = Order("same-time");
            session.SubmitLimitOrder(order);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            ReplayMatchBatch second;
            Assert.IsTrue(session.TryAdvance(out second));
            AssertBatch(second, 1, 1);
            Assert.AreEqual(8m, second.Executions[0].ExecutionPrice);
            Assert.AreEqual(2L, second.Executions[0].ExecutedQuantity);
            Assert.AreEqual(T, second.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.Filled, 2L, 0L);
            AssertBatch(first, 1, 0);
        }

        [TestMethod]
        public void GivenCompletedBatch_WhenSubmitted_ThenNoTickWithinEarlierBatchIsReused()
        {
            var session = NewSession(new[] { Tick(T, volume: 10L),
                Tick(T.AddSeconds(1), volume: 10L), Tick(T.AddSeconds(2), volume: 1L) },
                new LimitOrder[0]);
            session.Play();
            ReplayMatchBatch earlier = session.Advance(TimeSpan.FromSeconds(1));
            AssertBatch(earlier, 2, 0);
            var order = Order("after-batch");
            session.SubmitLimitOrder(order);
            AssertOrder(order, OrderStatus.Submitted, 0L, 2L);
            ReplayMatchBatch next = session.Advance(TimeSpan.FromSeconds(1));
            AssertBatch(next, 1, 1);
            Assert.AreEqual(1L, next.Executions[0].ExecutedQuantity);
            Assert.AreEqual(T.AddSeconds(2), next.Executions[0].TimestampUtc);
            AssertOrder(order, OrderStatus.PartiallyFilled, 1L, 1L);
            AssertBatch(earlier, 2, 0);
        }

        [TestMethod]
        public void GivenDynamicOrder_WhenPartiallyFilledAndCancelled_ThenLaterLiquidityIsUnused()
        {
            var session = NewSession(new[] { Tick(T, price: 100m, volume: 10L),
                Tick(T.AddSeconds(1), price: 100m, volume: 4L),
                Tick(T.AddSeconds(2), price: 99m, volume: 6L) }, new LimitOrder[0]);
            session.Play();
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 0);
            var order = Order("dynamic-cancel", limitPrice: 100m, quantity: 10L);
            session.SubmitLimitOrder(order);
            ReplayMatchBatch fill = session.Advance(TimeSpan.FromSeconds(1));
            AssertBatch(fill, 1, 1);
            Assert.AreEqual(100m, fill.Executions[0].ExecutionPrice);
            Assert.AreEqual(4L, fill.Executions[0].ExecutedQuantity);
            AssertOrder(order, OrderStatus.PartiallyFilled, 4L, 6L);
            session.CancelOrder("dynamic-cancel");
            session.CancelOrder("dynamic-cancel");
            AssertOrder(order, OrderStatus.Cancelled, 4L, 6L);
            AssertBatch(session.Advance(TimeSpan.FromSeconds(1)), 1, 0);
            AssertOrder(order, OrderStatus.Cancelled, 4L, 6L);
        }

        [TestMethod]
        public void GivenInitialAndDynamicOrders_WhenSourceChanges_ThenAcceptedPriorityIsPreserved()
        {
            var initial = Order("initial", quantity: 2L);
            var source = new List<LimitOrder> { initial };
            var session = NewSession(new[] { Tick(T, volume: 5L),
                Tick(T.AddSeconds(1), volume: 1L) }, source);
            var first = Order("first", quantity: 2L);
            var second = Order("second", quantity: 2L);
            session.SubmitLimitOrder(first);
            source.Clear();
            var external = Order("external");
            source.Add(external);
            session.SubmitLimitOrder(second);
            Assert.AreEqual(1, source.Count);
            Assert.AreSame(external, source[0]);
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 3);
            Assert.AreEqual("initial", batch.Executions[0].OrderId);
            Assert.AreEqual("first", batch.Executions[1].OrderId);
            Assert.AreEqual("second", batch.Executions[2].OrderId);
            Assert.AreEqual(2L, batch.Executions[0].ExecutedQuantity);
            Assert.AreEqual(2L, batch.Executions[1].ExecutedQuantity);
            Assert.AreEqual(1L, batch.Executions[2].ExecutedQuantity);
            AssertOrder(initial, OrderStatus.Filled, 2L, 0L);
            AssertOrder(first, OrderStatus.Filled, 2L, 0L);
            AssertOrder(second, OrderStatus.PartiallyFilled, 1L, 1L);
            AssertOrder(external, OrderStatus.Submitted, 0L, 2L);
            Capture<ArgumentException>(() => session.CancelOrder("external"));
            session.CancelOrder("second");
            AssertBatch(session.Advance(TimeSpan.FromSeconds(1)), 1, 0);
        }

        [TestMethod]
        public void GivenDuplicateIds_WhenSubmitted_ThenOrdinalUniquenessAndOriginalMembershipRemain()
        {
            var initial = Order("id", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 10L),
                Tick(T.AddSeconds(1), volume: 10L) }, new[] { initial });
            var duplicateInitial = Order("id");
            Assert.AreEqual("order", Capture<ArgumentException>(
                () => session.SubmitLimitOrder(duplicateInitial)).ParamName);
            var dynamic = Order("ID", quantity: 1L);
            session.SubmitLimitOrder(dynamic);
            var duplicateDynamic = Order("ID");
            Capture<ArgumentException>(() => session.SubmitLimitOrder(duplicateDynamic));
            Capture<ArgumentException>(() => session.SubmitLimitOrder(dynamic));
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 2);
            Assert.AreEqual("id", batch.Executions[0].OrderId);
            Assert.AreEqual("ID", batch.Executions[1].OrderId);
            AssertOrder(duplicateInitial, OrderStatus.Submitted, 0L, 2L);
            AssertOrder(duplicateDynamic, OrderStatus.Submitted, 0L, 2L);
            Capture<ArgumentException>(() => session.SubmitLimitOrder(Order("id")));
            var cancelled = Order("cancelled");
            session.SubmitLimitOrder(cancelled);
            session.CancelOrder("cancelled");
            Capture<ArgumentException>(() => session.SubmitLimitOrder(Order("cancelled")));
            AssertBatch(session.Advance(TimeSpan.FromSeconds(1)), 1, 0);
        }

        [TestMethod]
        public void GivenInvalidDynamicOrder_WhenSubmitted_ThenNoMembershipOrProgressChange()
        {
            var initial = Order("initial", quantity: 1L);
            var session = NewSession(new[] { Tick(T, volume: 10L) }, new[] { initial });
            Assert.AreEqual("order", Capture<ArgumentNullException>(
                () => session.SubmitLimitOrder(null)).ParamName);
            var partial = Order("partial"); partial.ApplyFill(1L);
            var filled = Order("filled"); filled.ApplyFill(2L);
            var cancelled = Order("cancelled"); cancelled.Cancel();
            foreach (LimitOrder invalid in new[] { partial, filled, cancelled })
            {
                Assert.AreEqual("order", Capture<ArgumentException>(
                    () => session.SubmitLimitOrder(invalid)).ParamName);
                Capture<ArgumentException>(() => session.CancelOrder(invalid.OrderId));
            }
            AssertOrder(partial, OrderStatus.PartiallyFilled, 1L, 1L);
            AssertOrder(filled, OrderStatus.Filled, 2L, 0L);
            AssertOrder(cancelled, OrderStatus.Cancelled, 0L, 2L);
            Assert.AreEqual(ReplayState.Ready, session.State);
            Assert.AreEqual(0, session.EmittedCount);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            // Rejected IDs must not be reserved.
            session.SubmitLimitOrder(Order("partial", quantity: 1L));
            session.Play();
            ReplayMatchBatch batch = session.Advance(TimeSpan.Zero);
            AssertBatch(batch, 1, 2);
            Assert.AreEqual("initial", batch.Executions[0].OrderId);
            Assert.AreEqual("partial", batch.Executions[1].OrderId);
        }

        [TestMethod]
        public void GivenCompletedSession_WhenSubmitted_ThenRejectedOrderIsNotRegistered()
        {
            var initial = Order("initial");
            var session = NewSession(new[] { Tick(T, volume: 1L) }, new[] { initial });
            session.Play();
            AssertBatch(session.Advance(TimeSpan.Zero), 1, 1);
            var rejected = Order("too-late");
            Capture<InvalidOperationException>(() => session.SubmitLimitOrder(rejected));
            Capture<ArgumentException>(() => session.CancelOrder("too-late"));
            Assert.AreEqual(ReplayState.Completed, session.State);
            Assert.AreEqual(1, session.EmittedCount);
            Assert.AreEqual(T, session.VirtualTimeUtc);
            AssertOrder(rejected, OrderStatus.Submitted, 0L, 2L);
            session.CancelOrder("initial");
            AssertOrder(initial, OrderStatus.Cancelled, 1L, 1L);
            AssertBatch(session.Advance(TimeSpan.Zero), 0, 0);
            var empty = NewSession(new MarketTick[0], new LimitOrder[0]);
            empty.Play();
            Capture<InvalidOperationException>(() => empty.SubmitLimitOrder(rejected));
            Capture<ArgumentException>(() => empty.CancelOrder("too-late"));
        }

        [TestMethod]
        public void GivenPublicTypes_WhenInspected_ThenBatchAndSessionExposeOnlySpecifiedGetterOnlyApi()
        {
            Type batchType = typeof(ReplayMatchBatch);
            Type sessionType = typeof(ReplayMatchingSession);
            Assert.IsTrue(batchType.IsSealed);
            Assert.IsTrue(sessionType.IsSealed);
            Assert.AreEqual(0, batchType.GetConstructors().Length);
            Assert.AreEqual(2, batchType.GetProperties().Length);
            Assert.AreEqual(7, sessionType.GetProperties().Length);
            Assert.IsNull(sessionType.GetProperty("Orders"));
            Assert.IsNull(sessionType.GetProperty("ReplayEngine"));
            Assert.IsNull(sessionType.GetProperty("Matcher"));
            foreach (PropertyInfo property in batchType.GetProperties())
            {
                Assert.IsNotNull(property.GetGetMethod());
                Assert.IsNull(property.GetSetMethod());
            }
            foreach (PropertyInfo property in sessionType.GetProperties())
            {
                Assert.IsNotNull(property.GetGetMethod());
                Assert.IsNull(property.GetSetMethod());
            }
            int domainMethodCount = 0;
            foreach (MethodInfo method in sessionType.GetMethods(BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.DeclaredOnly))
            {
                if (method.IsSpecialName)
                {
                    continue;
                }
                Assert.IsTrue(method.Name == "Play" || method.Name == "Pause"
                    || method.Name == "SetSpeed" || method.Name == "Advance"
                    || method.Name == "TryAdvance" || method.Name == "CancelOrder"
                    || method.Name == "SubmitLimitOrder");
                domainMethodCount++;
            }
            Assert.AreEqual(7, domainMethodCount);
            MethodInfo submit = sessionType.GetMethod("SubmitLimitOrder");
            Assert.IsNotNull(submit);
            Assert.AreEqual(typeof(void), submit.ReturnType);
            Assert.AreEqual(1, submit.GetParameters().Length);
            Assert.AreEqual(typeof(LimitOrder), submit.GetParameters()[0].ParameterType);
            Assert.IsNull(sessionType.GetMethod("Reset"));
            Assert.IsNull(sessionType.GetMethod("Restart"));
        }

        private static ReplayMatchingSession NewSession(IReadOnlyList<MarketTick> ticks,
            IReadOnlyList<LimitOrder> orders)
        {
            return new ReplayMatchingSession(ticks, orders);
        }

        private static MarketTick Tick(DateTimeOffset timestamp, string symbol = "AAPL",
            decimal price = 10m, long volume = 1L)
        {
            return new MarketTick(symbol, timestamp, price, volume);
        }

        private static LimitOrder Order(string id, string symbol = "AAPL",
            OrderSide side = OrderSide.Buy, decimal limitPrice = 10m, long quantity = 2L)
        {
            return new LimitOrder(id, symbol, side, limitPrice, quantity);
        }

        private static void AssertBatch(ReplayMatchBatch batch, int ticks, int executions)
        {
            Assert.IsNotNull(batch);
            Assert.AreEqual(ticks, batch.MarketTicks.Count);
            Assert.AreEqual(executions, batch.Executions.Count);
        }

        private static void AssertOrder(LimitOrder order, OrderStatus status,
            long filled, long remaining)
        {
            Assert.AreEqual(status, order.Status);
            Assert.AreEqual(filled, order.FilledQuantity);
            Assert.AreEqual(remaining, order.RemainingQuantity);
            Assert.AreEqual(order.Quantity, filled + remaining);
        }

        private static void AssertReadOnly<TItem>(IReadOnlyList<TItem> values, TItem sample)
        {
            IList<TItem> list = values as IList<TItem>;
            Assert.IsNotNull(list);
            Capture<NotSupportedException>(() => list.Add(sample));
            Capture<NotSupportedException>(() => list.Remove(sample));
            Capture<NotSupportedException>(list.Clear);
        }

        private static TException Capture<TException>(Action action)
            where TException : Exception
        {
            try { action(); }
            catch (Exception error)
            {
                Assert.AreEqual(typeof(TException), error.GetType());
                return (TException)error;
            }
            Assert.Fail("Expected " + typeof(TException).Name);
            return null;
        }
    }
}
