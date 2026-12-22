using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class ReplayEngineTests
    {
        [TestMethod]
        public void GivenNullTicks_WhenConstructed_ThenArgumentNullExceptionNamesTicks()
        {
            ArgumentNullException exception = CaptureException<ArgumentNullException>(
                () => new ReplayEngine(null));

            Assert.AreEqual("ticks", exception.ParamName);
        }

        [TestMethod]
        public void GivenNullElement_WhenConstructed_ThenArgumentExceptionNamesTicks()
        {
            var withNull = new List<MarketTick> { Tick(0), null, Tick(1) };

            ArgumentException exception = CaptureException<ArgumentException>(
                () => new ReplayEngine(withNull));

            Assert.AreEqual("ticks", exception.ParamName);
        }

        [TestMethod]
        public void GivenTimestampRegression_WhenConstructed_ThenArgumentExceptionNamesTicks()
        {
            var regressing = new List<MarketTick> { Tick(1), Tick(0) };

            ArgumentException exception = CaptureException<ArgumentException>(
                () => new ReplayEngine(regressing));

            Assert.AreEqual("ticks", exception.ParamName);
        }

        [TestMethod]
        public void GivenValidEmptySingleAndMixedSnapshots_WhenConstructed_ThenSourceShapeIsAccepted()
        {
            var empty = new ReplayEngine(new MarketTick[0]);
            var single = new ReplayEngine(new[] { Tick(0) });
            var mixed = new ReplayEngine(new[]
            {
                Tick(0, "AAPL", 1m),
                Tick(1, "2330", 2m),
                Tick(2, "BTC-USD", 3m)
            });

            Assert.AreEqual(0, empty.TotalCount);
            Assert.AreEqual(1, single.TotalCount);
            Assert.AreEqual(3, mixed.TotalCount);
        }

        [TestMethod]
        public void GivenEqualUtcInstantsMixedSymbolsAndDuplicates_WhenReplayed_ThenOrderAndDuplicatesArePreserved()
        {
            var first = new MarketTick(
                "AAPL",
                new DateTimeOffset(2026, 9, 14, 9, 30, 0, TimeSpan.FromHours(8)),
                1m,
                1L);
            var second = new MarketTick(
                "MSFT",
                new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero),
                2m,
                2L);
            var duplicate = new MarketTick(
                "MSFT",
                new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero),
                2m,
                2L);

            MarketTick[] replayed = ReplayAll(new ReplayEngine(new[] { first, second, duplicate }));

            CollectionAssert.AreEqual(new[] { first, second, duplicate }, replayed);
            Assert.AreSame(first, replayed[0]);
            Assert.AreSame(second, replayed[1]);
            Assert.AreSame(duplicate, replayed[2]);
        }

        [TestMethod]
        public void GivenCallerMutatesOriginalCollection_WhenReplayed_ThenDefensiveSnapshotIsUnchanged()
        {
            MarketTick first = Tick(0, "AAPL", 1m);
            MarketTick second = Tick(1, "MSFT", 2m);

            var appendedSource = new List<MarketTick> { first };
            var appendedEngine = new ReplayEngine(appendedSource);
            appendedSource.Add(second);

            var clearedSource = new List<MarketTick> { first, second };
            var clearedEngine = new ReplayEngine(clearedSource);
            clearedSource.RemoveAt(0);
            clearedSource.Clear();

            var replacedSource = new List<MarketTick> { first, second };
            var replacedEngine = new ReplayEngine(replacedSource);
            replacedSource[0] = Tick(0, "REPLACED", 9m);

            CollectionAssert.AreEqual(new[] { first }, ReplayAll(appendedEngine));
            CollectionAssert.AreEqual(new[] { first, second }, ReplayAll(clearedEngine));
            CollectionAssert.AreEqual(new[] { first, second }, ReplayAll(replacedEngine));
        }

        [TestMethod]
        public void GivenNewEngine_WhenInspected_ThenInitialStateAndCountsAreReady()
        {
            var populated = new ReplayEngine(new[] { Tick(0), Tick(1) });
            var empty = new ReplayEngine(new MarketTick[0]);

            AssertState(populated, ReplayState.Ready, 2, 0, 2, null);
            AssertState(empty, ReplayState.Ready, 0, 0, 0, null);
        }

        [TestMethod]
        public void GivenReadyPausedOrPlayingEngine_WhenPlayIsCalled_ThenTransitionIsIdempotentAndDoesNotEmit()
        {
            MarketTick first = Tick(0);
            var engine = new ReplayEngine(new[] { first, Tick(1) });

            engine.Play();
            AssertState(engine, ReplayState.Playing, 2, 0, 2, null);

            engine.Play();
            AssertState(engine, ReplayState.Playing, 2, 0, 2, null);

            Assert.IsTrue(engine.TryAdvance(out MarketTick emitted));
            Assert.AreSame(first, emitted);
            engine.Pause();
            engine.Play();

            AssertState(engine, ReplayState.Playing, 2, 1, 1, first);
        }

        [TestMethod]
        public void GivenEmptyOrCompletedEngine_WhenPlayIsCalled_ThenItRemainsCompletedWithoutOutput()
        {
            var empty = new ReplayEngine(new MarketTick[0]);
            empty.Play();
            AssertState(empty, ReplayState.Completed, 0, 0, 0, null);

            MarketTick only = Tick(0);
            var completed = new ReplayEngine(new[] { only });
            completed.Play();
            Assert.IsTrue(completed.TryAdvance(out MarketTick emitted));
            Assert.AreSame(only, emitted);

            completed.Play();
            AssertState(completed, ReplayState.Completed, 1, 1, 0, only);
            Assert.IsFalse(completed.TryAdvance(out MarketTick afterCompletion));
            Assert.IsNull(afterCompletion);
        }

        [TestMethod]
        public void GivenAnyState_WhenPauseIsCalled_ThenOnlyPlayingTransitionsAndNoTickIsEmitted()
        {
            var ready = new ReplayEngine(new[] { Tick(0) });
            ready.Pause();
            AssertState(ready, ReplayState.Ready, 1, 0, 1, null);

            var playing = new ReplayEngine(new[] { Tick(0), Tick(1) });
            playing.Play();
            Assert.IsTrue(playing.TryAdvance(out MarketTick current));
            playing.Pause();
            AssertState(playing, ReplayState.Paused, 2, 1, 1, current);

            playing.Pause();
            AssertState(playing, ReplayState.Paused, 2, 1, 1, current);

            var completed = new ReplayEngine(new MarketTick[0]);
            completed.Play();
            completed.Pause();
            AssertState(completed, ReplayState.Completed, 0, 0, 0, null);
        }

        [TestMethod]
        public void GivenReadyOrPausedEngine_WhenTryAdvanceIsCalled_ThenItReturnsFalseWithoutMoving()
        {
            MarketTick first = Tick(0);
            MarketTick second = Tick(1);
            var ready = new ReplayEngine(new[] { first });

            Assert.IsFalse(ready.TryAdvance(out MarketTick readyTick));
            Assert.IsNull(readyTick);
            AssertState(ready, ReplayState.Ready, 1, 0, 1, null);
            ready.Play();
            Assert.IsTrue(ready.TryAdvance(out MarketTick firstAfterFalse));
            Assert.AreSame(first, firstAfterFalse);

            var paused = new ReplayEngine(new[] { first, second });
            paused.Play();
            Assert.IsTrue(paused.TryAdvance(out MarketTick pausedCurrent));
            paused.Pause();

            Assert.IsFalse(paused.TryAdvance(out MarketTick pausedTick));
            Assert.IsNull(pausedTick);
            AssertState(paused, ReplayState.Paused, 2, 1, 1, pausedCurrent);
            paused.Play();
            Assert.IsTrue(paused.TryAdvance(out MarketTick nextAfterFalse));
            Assert.AreSame(second, nextAfterFalse);
        }

        [TestMethod]
        public void GivenPlayingEngine_WhenAdvanced_ThenExactlyOneTickAndCountsChangePerCall()
        {
            MarketTick first = Tick(0, "AAPL", 1m);
            MarketTick second = Tick(1, "MSFT", 2m);
            MarketTick third = Tick(2, "2330", 3m);
            var engine = new ReplayEngine(new[] { first, second, third });
            engine.Play();

            Assert.IsTrue(engine.TryAdvance(out MarketTick firstOutput));
            Assert.AreSame(first, firstOutput);
            AssertState(engine, ReplayState.Playing, 3, 1, 2, first);

            Assert.IsTrue(engine.TryAdvance(out MarketTick secondOutput));
            Assert.AreSame(second, secondOutput);
            AssertState(engine, ReplayState.Playing, 3, 2, 1, second);

            Assert.IsTrue(engine.TryAdvance(out MarketTick thirdOutput));
            Assert.AreSame(third, thirdOutput);
            AssertState(engine, ReplayState.Completed, 3, 3, 0, third);
        }

        [TestMethod]
        public void GivenLastTickWasEmitted_WhenAdvancedAgain_ThenFalsePreservesLastTickAndCounts()
        {
            MarketTick only = Tick(0);
            var engine = new ReplayEngine(new[] { only });
            engine.Play();

            Assert.IsTrue(engine.TryAdvance(out MarketTick finalOutput));
            Assert.AreSame(only, finalOutput);
            AssertState(engine, ReplayState.Completed, 1, 1, 0, only);

            Assert.IsFalse(engine.TryAdvance(out MarketTick noOutput));
            Assert.IsNull(noOutput);
            AssertState(engine, ReplayState.Completed, 1, 1, 0, only);
        }

        [TestMethod]
        public void GivenReadyPlayingPausedOrCompletedEngine_WhenReset_ThenReadyStateIsFullyRestored()
        {
            MarketTick first = Tick(0);
            MarketTick second = Tick(1);

            var ready = new ReplayEngine(new[] { first, second });
            ready.Reset();
            ready.Reset();
            AssertState(ready, ReplayState.Ready, 2, 0, 2, null);

            var playing = new ReplayEngine(new[] { first, second });
            playing.Play();
            playing.Reset();
            AssertState(playing, ReplayState.Ready, 2, 0, 2, null);

            var paused = new ReplayEngine(new[] { first, second });
            paused.Play();
            Assert.IsTrue(paused.TryAdvance(out MarketTick ignored));
            paused.Pause();
            paused.Reset();
            AssertState(paused, ReplayState.Ready, 2, 0, 2, null);

            var completed = new ReplayEngine(new[] { first, second });
            MarketTick[] firstReplay = ReplayAll(completed);
            completed.Reset();
            AssertState(completed, ReplayState.Ready, 2, 0, 2, null);
            MarketTick[] secondReplay = ReplayAll(completed);

            CollectionAssert.AreEqual(firstReplay, secondReplay);
            CollectionAssert.AreEqual(new[] { first, second }, secondReplay);
        }

        [TestMethod]
        public void GivenTwoEnginesAndSameCalls_WhenObserved_ThenAllResultsRemainDeterministic()
        {
            MarketTick[] ticks = { Tick(0), Tick(1) };
            var first = new ReplayEngine(ticks);
            var second = new ReplayEngine(ticks);

            first.Pause();
            second.Pause();
            AssertEquivalent(first, second);

            Assert.AreEqual(first.TryAdvance(out MarketTick firstReady), second.TryAdvance(out MarketTick secondReady));
            Assert.AreEqual(firstReady, secondReady);
            AssertEquivalent(first, second);

            first.Play();
            second.Play();
            Assert.AreEqual(first.TryAdvance(out MarketTick firstTick), second.TryAdvance(out MarketTick secondTick));
            Assert.AreEqual(firstTick, secondTick);
            AssertEquivalent(first, second);

            first.Pause();
            second.Pause();
            first.Play();
            second.Play();
            Assert.AreEqual(first.TryAdvance(out MarketTick firstFinal), second.TryAdvance(out MarketTick secondFinal));
            Assert.AreEqual(firstFinal, secondFinal);
            AssertEquivalent(first, second);

            first.Reset();
            second.Reset();
            AssertEquivalent(first, second);
        }

        [TestMethod]
        public void GivenDifferentCulture_WhenReplayed_ThenStateAndSequenceAreUnchanged()
        {
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                MarketTick[] ticks = { Tick(0, "AAPL", 1234.56m), Tick(1, "2330", 1250.5m) };

                CollectionAssert.AreEqual(ticks, ReplayAll(new ReplayEngine(ticks)));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void GivenPastAndFutureTimestamps_WhenAdvanced_ThenSystemTimeDoesNotAffectReplay()
        {
            var past = new MarketTick(
                "PAST",
                new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero),
                1m,
                0L);
            var future = new MarketTick(
                "FUTURE",
                new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero),
                2m,
                0L);

            CollectionAssert.AreEqual(
                new[] { past, future },
                ReplayAll(new ReplayEngine(new[] { past, future })));
        }

        private static MarketTick Tick(int seconds, string symbol = "AAPL", decimal price = 1m)
        {
            return new MarketTick(
                symbol,
                new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero).AddSeconds(seconds),
                price,
                seconds);
        }

        private static MarketTick[] ReplayAll(ReplayEngine engine)
        {
            var ticks = new List<MarketTick>();
            engine.Play();

            MarketTick tick;
            while (engine.TryAdvance(out tick))
            {
                ticks.Add(tick);
            }

            return ticks.ToArray();
        }

        private static void AssertState(
            ReplayEngine engine,
            ReplayState expectedState,
            int total,
            int emitted,
            int remaining,
            MarketTick current)
        {
            Assert.AreEqual(expectedState, engine.State);
            Assert.AreEqual(total, engine.TotalCount);
            Assert.AreEqual(emitted, engine.EmittedCount);
            Assert.AreEqual(remaining, engine.RemainingCount);
            Assert.AreSame(current, engine.Current);
        }

        private static void AssertEquivalent(ReplayEngine first, ReplayEngine second)
        {
            Assert.AreEqual(first.State, second.State);
            Assert.AreEqual(first.TotalCount, second.TotalCount);
            Assert.AreEqual(first.EmittedCount, second.EmittedCount);
            Assert.AreEqual(first.RemainingCount, second.RemainingCount);
            Assert.AreEqual(first.Current, second.Current);
        }

        private static TException CaptureException<TException>(Action action)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Assert.AreEqual(typeof(TException), exception.GetType());
                return (TException)exception;
            }

            Assert.Fail("Expected exception of type {0}.", typeof(TException).FullName);
            return null;
        }
    }
}
