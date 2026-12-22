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
    public class ReplayTimingTests
    {
        private static readonly DateTimeOffset Start =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void GivenNewEngine_WhenInspected_ThenSpeedAndVirtualTimeHaveDeterministicDefaults()
        {
            var populated = new ReplayEngine(new[] { Tick(0) });
            var empty = new ReplayEngine(new MarketTick[0]);

            Assert.AreEqual(1m, populated.SpeedMultiplier);
            Assert.AreEqual(Start, populated.VirtualTimeUtc);
            Assert.AreEqual(1m, empty.SpeedMultiplier);
            Assert.IsFalse(empty.VirtualTimeUtc.HasValue);
            empty.Play();
            Assert.AreEqual(ReplayState.Completed, empty.State);
            Assert.AreEqual(0, empty.Advance(TimeSpan.FromHours(1)).Count);
        }

        [TestMethod]
        public void GivenSpeedChange_WhenSet_ThenOnlyFutureElapsedIsScaled()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(10), Tick(20) });
            engine.SetSpeed(0.5m);
            Assert.AreEqual(0.5m, engine.SpeedMultiplier);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(0, engine.EmittedCount);
            engine.Play();
            CollectionAssert.AreEqual(new[] { Tick(0) }, ToArray(engine.Advance(TimeSpan.Zero)));
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromTicks(10)).Count);
            Assert.AreEqual(Start.AddTicks(5), engine.VirtualTimeUtc);
            engine.SetSpeed(2m);
            Assert.AreEqual(Start.AddTicks(5), engine.VirtualTimeUtc);
            CollectionAssert.AreEqual(new[] { Tick(10) }, ToArray(engine.Advance(TimeSpan.FromTicks(3))));
            Assert.AreEqual(Start.AddTicks(11), engine.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenZeroOrNegativeSpeed_WhenSet_ThenArgumentAndStateAreUnchanged()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(10) });
            engine.Play();
            engine.Advance(TimeSpan.Zero);
            Assert.AreEqual("speedMultiplier", Capture<ArgumentOutOfRangeException>(
                () => engine.SetSpeed(0m)).ParamName);
            Assert.AreEqual("speedMultiplier", Capture<ArgumentOutOfRangeException>(
                () => engine.SetSpeed(-1m)).ParamName);
            Assert.AreEqual(1m, engine.SpeedMultiplier);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(1, engine.EmittedCount);
            Assert.AreEqual(ReplayState.Playing, engine.State);
        }

        [TestMethod]
        public void GivenPlayingEngine_WhenAdvancedToInclusiveBoundary_ThenAllDueTicksKeepSourceOrder()
        {
            MarketTick first = Tick(0, "AAPL");
            MarketTick sameTime = Tick(0, "2330");
            MarketTick later = Tick(10, "BTC-USD");
            MarketTick duplicate = Tick(10, "BTC-USD");
            var engine = new ReplayEngine(new[] { first, sameTime, later, duplicate });
            engine.Play();

            CollectionAssert.AreEqual(new[] { first, sameTime }, ToArray(engine.Advance(TimeSpan.Zero)));
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.AreSame(sameTime, engine.Current);
            Assert.AreEqual(2, engine.EmittedCount);
            Assert.AreEqual(2, engine.RemainingCount);
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromTicks(9)).Count);
            CollectionAssert.AreEqual(new[] { later, duplicate }, ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(ReplayState.Completed, engine.State);
            Assert.AreSame(duplicate, engine.Current);
            Assert.AreEqual(4, engine.EmittedCount);
            Assert.AreEqual(0, engine.RemainingCount);
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromHours(1)).Count);
        }

        [TestMethod]
        public void GivenMultipleFutureTicks_WhenAdvancedOnce_ThenEachDueTickIsEmitted()
        {
            MarketTick[] ticks = { Tick(0), Tick(5), Tick(10), Tick(20) };
            var engine = new ReplayEngine(ticks);
            engine.Play();
            CollectionAssert.AreEqual(new[] { ticks[0], ticks[1], ticks[2] },
                ToArray(engine.Advance(TimeSpan.FromTicks(10))));
            Assert.AreEqual(Start.AddTicks(10), engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.AreEqual(3, engine.EmittedCount);
            Assert.AreEqual(1, engine.RemainingCount);
        }

        [TestMethod]
        public void GivenReadyPausedOrCompleted_WhenAdvanced_ThenNoTimeOrProgressChanges()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(10) });
            AssertReadOnly(engine.Advance(TimeSpan.FromHours(1)));
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Ready, engine.State);
            engine.Play();
            engine.Advance(TimeSpan.Zero);
            engine.Pause();
            AssertReadOnly(engine.Advance(TimeSpan.FromHours(1)));
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(1, engine.EmittedCount);
            engine.Play();
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromTicks(9)).Count);
            CollectionAssert.AreEqual(new[] { Tick(10) }, ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(ReplayState.Completed, engine.State);
            AssertReadOnly(engine.Advance(TimeSpan.FromHours(1)));
            Assert.AreEqual(Start.AddTicks(10), engine.VirtualTimeUtc);
            Assert.AreEqual(2, engine.EmittedCount);
        }

        [TestMethod]
        public void GivenNegativeElapsed_WhenAdvanced_ThenArgumentAndAllReplayProgressAreUnchanged()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(10) });
            engine.SetSpeed(0.25m);
            engine.Play();
            engine.Advance(TimeSpan.FromTicks(1));
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => engine.Advance(TimeSpan.FromTicks(-1))).ParamName);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.AreEqual(1, engine.EmittedCount);
            Assert.AreEqual(1, engine.RemainingCount);
            Assert.AreEqual(Start, engine.Current.TimestampUtc);
            engine.Advance(TimeSpan.FromTicks(3));
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenFractionalSpeed_WhenElapsedIsPartitioned_ThenRemainderAndSequenceAgree()
        {
            MarketTick[] ticks = { Tick(0), Tick(1), Tick(2), Tick(10) };
            var whole = new ReplayEngine(ticks);
            var split = new ReplayEngine(ticks);
            whole.SetSpeed(0.25m);
            split.SetSpeed(0.25m);
            whole.Play();
            split.Play();
            MarketTick[] wholeOutput = ToArray(whole.Advance(TimeSpan.FromTicks(8)));
            var splitOutput = new List<MarketTick>();
            for (int index = 0; index < 8; index++)
            {
                splitOutput.AddRange(split.Advance(TimeSpan.FromTicks(1)));
            }

            CollectionAssert.AreEqual(wholeOutput, splitOutput.ToArray());
            CollectionAssert.AreEqual(new[] { ticks[0], ticks[1], ticks[2] }, wholeOutput);
            Assert.AreEqual(Start.AddTicks(2), whole.VirtualTimeUtc);
            AssertEquivalent(whole, split);
            CollectionAssert.AreEqual(ToArray(whole.Advance(TimeSpan.FromTicks(4))),
                ToArray(split.Advance(TimeSpan.FromTicks(4))));
            AssertEquivalent(whole, split);
        }

        [TestMethod]
        public void GivenNonIntegerSpeed_WhenElapsedIsPartitioned_ThenFractionalTicksAreNotLost()
        {
            MarketTick[] ticks = { Tick(0), Tick(5), Tick(20) };
            var whole = new ReplayEngine(ticks);
            var split = new ReplayEngine(ticks);
            whole.SetSpeed(1.25m);
            split.SetSpeed(1.25m);
            whole.Play();
            split.Play();
            MarketTick[] once = ToArray(whole.Advance(TimeSpan.FromTicks(4)));
            var pieces = new List<MarketTick>();
            for (int index = 0; index < 4; index++)
            {
                pieces.AddRange(split.Advance(TimeSpan.FromTicks(1)));
            }
            CollectionAssert.AreEqual(once, pieces.ToArray());
            AssertEquivalent(whole, split);
            Assert.AreEqual(Start.AddTicks(5), split.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenManualAdvance_WhenTimingAdvances_ThenClockNeverRegressesAndSameTimeTicksRemainDue()
        {
            MarketTick[] ticks = { Tick(0), Tick(10), Tick(10), Tick(20) };
            var engine = new ReplayEngine(ticks);
            engine.Play();
            Assert.IsTrue(engine.TryAdvance(out MarketTick first));
            Assert.AreSame(ticks[0], first);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.IsTrue(engine.TryAdvance(out MarketTick second));
            Assert.AreSame(ticks[1], second);
            Assert.AreEqual(Start.AddTicks(10), engine.VirtualTimeUtc);
            CollectionAssert.AreEqual(new[] { ticks[2] }, ToArray(engine.Advance(TimeSpan.Zero)));
            Assert.AreEqual(Start.AddTicks(10), engine.VirtualTimeUtc);
            Assert.AreEqual(3, engine.EmittedCount);
            CollectionAssert.AreEqual(new[] { ticks[3] }, ToArray(engine.Advance(TimeSpan.FromTicks(10))));
        }

        [TestMethod]
        public void GivenResetAfterFractionalProgress_WhenReplayed_ThenClockAndRemainderRestartButSpeedRemains()
        {
            MarketTick[] ticks = { Tick(0), Tick(1), Tick(2) };
            var engine = new ReplayEngine(ticks);
            engine.SetSpeed(0.25m);
            engine.Play();
            MarketTick[] first = ToArray(engine.Advance(TimeSpan.FromTicks(7)));
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
            engine.Reset();
            Assert.AreEqual(ReplayState.Ready, engine.State);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(0.25m, engine.SpeedMultiplier);
            Assert.IsNull(engine.Current);
            Assert.AreEqual(0, engine.EmittedCount);
            Assert.AreEqual(3, engine.RemainingCount);
            engine.Play();
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(Start, engine.Advance(TimeSpan.FromTicks(1))[0].TimestampUtc);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            engine.Reset();
            engine.Play();
            CollectionAssert.AreEqual(first, ToArray(engine.Advance(TimeSpan.FromTicks(7))));
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenOverflow_WhenAdvanced_ThenElapsedExceptionPreventsPartialStateMutation()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(10) });
            engine.SetSpeed(decimal.MaxValue);
            engine.Play();
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => engine.Advance(TimeSpan.MaxValue)).ParamName);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.AreEqual(0, engine.EmittedCount);
            Assert.IsNull(engine.Current);

            var nearMax = new ReplayEngine(new[]
            {
                new MarketTick("END", DateTimeOffset.MaxValue, 1m, 0L)
            });
            nearMax.Play();
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => nearMax.Advance(TimeSpan.FromTicks(1))).ParamName);
            Assert.AreEqual(DateTimeOffset.MaxValue, nearMax.VirtualTimeUtc);
            Assert.AreEqual(0, nearMax.EmittedCount);
            Assert.AreEqual(ReplayState.Playing, nearMax.State);
            Assert.IsNull(nearMax.Current);
            Assert.AreEqual(1, nearMax.Advance(TimeSpan.Zero).Count);

            var fractional = new ReplayEngine(new[] { Tick(0), Tick(10) });
            fractional.SetSpeed(0.25m);
            fractional.Play();
            fractional.Advance(TimeSpan.FromTicks(1));
            fractional.SetSpeed(decimal.MaxValue);
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => fractional.Advance(TimeSpan.FromTicks(1))).ParamName);
            Assert.AreEqual(Start, fractional.VirtualTimeUtc);
            Assert.AreEqual(1, fractional.EmittedCount);
            Assert.AreEqual(ReplayState.Playing, fractional.State);
            fractional.SetSpeed(0.25m);
            fractional.Advance(TimeSpan.FromTicks(3));
            Assert.AreEqual(Start.AddTicks(1), fractional.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenSuccessfulOrEmptyAdvance_WhenCallerMutatesResult_ThenAllBatchesRemainReadOnlyAndIndependent()
        {
            var engine = new ReplayEngine(new[] { Tick(0), Tick(1), Tick(2) });
            IReadOnlyList<MarketTick> empty = engine.Advance(TimeSpan.Zero);
            AssertReadOnly(empty);
            engine.Play();
            IReadOnlyList<MarketTick> first = engine.Advance(TimeSpan.Zero);
            AssertReadOnly(first);
            IReadOnlyList<MarketTick> second = engine.Advance(TimeSpan.FromTicks(1));
            AssertReadOnly(second);
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(1, second.Count);
            Assert.AreEqual(Start, first[0].TimestampUtc);
            Assert.AreEqual(Start.AddTicks(1), second[0].TimestampUtc);
            engine.Reset();
            Assert.AreEqual(1, first.Count);
            Assert.AreEqual(1, second.Count);
        }

        [TestMethod]
        public void GivenForeignCultureAndFixedPastFutureTicks_WhenAdvanced_ThenTimingIsCultureAndClockIndependent()
        {
            CultureInfo original = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                DateTimeOffset fixedPast = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
                MarketTick first = new MarketTick("PAST", fixedPast, 1m, 0L);
                MarketTick second = new MarketTick("FUTURE", fixedPast.AddTicks(5), 2m, 0L);
                var engine = new ReplayEngine(new[] { first, second });
                engine.SetSpeed(0.5m);
                engine.Play();
                CollectionAssert.AreEqual(new[] { first, second },
                    ToArray(engine.Advance(TimeSpan.FromTicks(10))));
                Assert.AreEqual(fixedPast.AddTicks(5), engine.VirtualTimeUtc);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = original;
            }
        }

        [TestMethod]
        public void GivenMaximumPrecisionSpeed_WhenFourTicksArePartitioned_ThenClockOutputsAndLaterBoundaryAgree()
        {
            MarketTick[] ticks = { Tick(0), Tick(8), Tick(9) };
            decimal speed = 1.9999999999999999999999999999m;
            var once = new ReplayEngine(ticks);
            var split = new ReplayEngine(ticks);
            once.SetSpeed(speed);
            split.SetSpeed(speed);
            once.Play();
            split.Play();

            MarketTick[] onceOutput = ToArray(once.Advance(TimeSpan.FromTicks(4)));
            var splitOutput = new List<MarketTick>();
            for (int index = 0; index < 4; index++)
            {
                splitOutput.AddRange(split.Advance(TimeSpan.FromTicks(1)));
            }

            CollectionAssert.AreEqual(new[] { ticks[0] }, onceOutput);
            CollectionAssert.AreEqual(onceOutput, splitOutput.ToArray());
            Assert.AreEqual(Start.AddTicks(7), once.VirtualTimeUtc);
            AssertEquivalent(once, split);
            Assert.AreEqual(ReplayState.Playing, once.State);
            Assert.AreSame(ticks[0], once.Current);
            Assert.AreEqual(1, once.EmittedCount);
            Assert.AreEqual(2, once.RemainingCount);

            MarketTick[] laterOnce = ToArray(once.Advance(TimeSpan.FromTicks(1)));
            MarketTick[] laterSplit = ToArray(split.Advance(TimeSpan.FromTicks(1)));
            CollectionAssert.AreEqual(new[] { ticks[1], ticks[2] }, laterOnce);
            CollectionAssert.AreEqual(laterOnce, laterSplit);
            Assert.AreEqual(Start.AddTicks(9), once.VirtualTimeUtc);
            AssertEquivalent(once, split);
            Assert.AreEqual(ReplayState.Completed, once.State);
            Assert.AreSame(ticks[2], once.Current);
            Assert.AreEqual(3, once.EmittedCount);
            Assert.AreEqual(0, once.RemainingCount);
        }

        [TestMethod]
        public void GivenSeveralExactDecimalSpeeds_WhenElapsedIsPartitioned_ThenAllProgressAndLaterRemainderAgree()
        {
            decimal[] speeds =
            {
                0.1m, 0.5m, 1.25m, 1.9999999999999999999999999999m
            };
            MarketTick[] ticks = { Tick(0), Tick(1), Tick(7), Tick(13), Tick(20) };
            foreach (decimal speed in speeds)
            {
                var once = new ReplayEngine(ticks);
                var split = new ReplayEngine(ticks);
                once.SetSpeed(speed);
                split.SetSpeed(speed);
                once.Play();
                split.Play();
                MarketTick[] onceOutput = ToArray(once.Advance(TimeSpan.FromTicks(7)));
                var splitOutput = new List<MarketTick>();
                for (int index = 0; index < 7; index++)
                {
                    splitOutput.AddRange(split.Advance(TimeSpan.FromTicks(1)));
                }

                CollectionAssert.AreEqual(onceOutput, splitOutput.ToArray());
                AssertEquivalent(once, split);
                CollectionAssert.AreEqual(
                    ToArray(once.Advance(TimeSpan.FromTicks(3))),
                    ToArray(split.Advance(TimeSpan.FromTicks(3))));
                AssertEquivalent(once, split);
            }
        }

        [TestMethod]
        public void GivenPreciseRemainder_WhenSpeedChangesOrReset_ThenItIsCarriedOrClearedExactly()
        {
            MarketTick[] ticks = { Tick(0), Tick(1), Tick(2), Tick(3) };
            var engine = new ReplayEngine(ticks);
            engine.SetSpeed(0.1m);
            engine.Play();
            CollectionAssert.AreEqual(new[] { ticks[0] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            engine.SetSpeed(1.9999999999999999999999999999m);
            CollectionAssert.AreEqual(new[] { ticks[1], ticks[2] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start.AddTicks(2), engine.VirtualTimeUtc);
            Assert.AreEqual(3, engine.EmittedCount);

            engine.Reset();
            Assert.AreEqual(1.9999999999999999999999999999m, engine.SpeedMultiplier);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(0, engine.EmittedCount);
            engine.Play();
            CollectionAssert.AreEqual(new[] { ticks[0], ticks[1] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
            Assert.AreEqual(2, engine.EmittedCount);
        }

        [TestMethod]
        public void GivenPreciseScalingBeyondDecimalIntermediate_WhenUtcRangeFails_ThenNoPartialProgressOccurs()
        {
            DateTimeOffset nearEnd = DateTimeOffset.MaxValue.AddTicks(-1);
            MarketTick[] ticks =
            {
                new MarketTick("END", nearEnd, 1m, 0L),
                new MarketTick("END", DateTimeOffset.MaxValue, 1m, 0L)
            };
            var engine = new ReplayEngine(ticks);
            engine.SetSpeed(1.9999999999999999999999999999m);
            engine.Play();
            Assert.AreEqual("elapsed", Capture<ArgumentOutOfRangeException>(
                () => engine.Advance(TimeSpan.FromTicks(2))).ParamName);
            Assert.AreEqual(nearEnd, engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.IsNull(engine.Current);
            Assert.AreEqual(0, engine.EmittedCount);
            Assert.AreEqual(2, engine.RemainingCount);
            CollectionAssert.AreEqual(new[] { ticks[0] },
                ToArray(engine.Advance(TimeSpan.Zero)));
            Assert.AreEqual(nearEnd, engine.VirtualTimeUtc);
            Assert.AreEqual(1, engine.EmittedCount);
        }

        [TestMethod]
        public void GivenUnsignedNinetySixBitDecimalCoefficient_WhenAdvanced_ThenHighBitIsNotTreatedAsNegative()
        {
            decimal speed = new decimal(-1, -1, -1, false, 28);
            MarketTick[] ticks = { Tick(0), Tick(7), Tick(15), Tick(16) };
            var engine = new ReplayEngine(ticks);
            engine.SetSpeed(speed);
            engine.Play();

            CollectionAssert.AreEqual(new[] { ticks[0], ticks[1] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start.AddTicks(7), engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Playing, engine.State);
            Assert.AreEqual(2, engine.EmittedCount);
            CollectionAssert.AreEqual(new[] { ticks[2] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start.AddTicks(15), engine.VirtualTimeUtc);
            Assert.AreEqual(3, engine.EmittedCount);
        }

        [TestMethod]
        public void GivenCompletedBoundary_WhenElapsedIsPartitioned_ThenTerminalTimeSequenceAndProgressAgree()
        {
            MarketTick[] ticks = { Tick(0), Tick(1) };
            var once = new ReplayEngine(ticks);
            var split = new ReplayEngine(ticks);
            once.Play();
            split.Play();

            MarketTick[] onceOutput = ToArray(once.Advance(TimeSpan.FromTicks(2)));
            var splitOutput = new List<MarketTick>();
            splitOutput.AddRange(split.Advance(TimeSpan.FromTicks(1)));
            splitOutput.AddRange(split.Advance(TimeSpan.FromTicks(1)));

            CollectionAssert.AreEqual(ticks, onceOutput);
            CollectionAssert.AreEqual(onceOutput, splitOutput.ToArray());
            AssertEquivalent(once, split);
            Assert.AreEqual(Start.AddTicks(1), once.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Completed, once.State);
            Assert.AreSame(ticks[1], once.Current);
            Assert.AreEqual(2, once.EmittedCount);
            Assert.AreEqual(0, once.RemainingCount);

            Assert.AreEqual(0, once.Advance(TimeSpan.FromDays(1)).Count);
            Assert.AreEqual(0, split.Advance(TimeSpan.FromDays(1)).Count);
            AssertEquivalent(once, split);
            Assert.AreEqual(Start.AddTicks(1), once.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenExactOrOvershotFinalBoundary_WhenAdvancedAtSeveralSpeeds_ThenTimeClampsToLastTick()
        {
            decimal[] speeds = { 1m, 2m, 0.5m, 1.25m };
            long[] elapsedTicks = { 5L, 4L, 20L, 8L };
            MarketTick[] ticks = { Tick(0), Tick(5) };
            for (int index = 0; index < speeds.Length; index++)
            {
                var engine = new ReplayEngine(ticks);
                engine.SetSpeed(speeds[index]);
                engine.Play();

                CollectionAssert.AreEqual(ticks,
                    ToArray(engine.Advance(TimeSpan.FromTicks(elapsedTicks[index]))));
                Assert.AreEqual(Start.AddTicks(5), engine.VirtualTimeUtc);
                Assert.AreEqual(ReplayState.Completed, engine.State);
                Assert.AreSame(ticks[1], engine.Current);
                Assert.AreEqual(2, engine.EmittedCount);
                Assert.AreEqual(0, engine.RemainingCount);
                Assert.AreEqual(0, engine.Advance(TimeSpan.FromTicks(100)).Count);
                Assert.AreEqual(Start.AddTicks(5), engine.VirtualTimeUtc);
            }
        }

        [TestMethod]
        public void GivenFinalTimestampGroupOrAllEqualTicks_WhenAdvanced_ThenAllAreEmittedAtTerminalTime()
        {
            MarketTick[] grouped = { Tick(0), Tick(5, "AAPL"), Tick(5, "2330"), Tick(5, "2330") };
            var laterGroup = new ReplayEngine(grouped);
            laterGroup.Play();
            IReadOnlyList<MarketTick> batch = laterGroup.Advance(TimeSpan.FromTicks(10));
            CollectionAssert.AreEqual(grouped, ToArray(batch));
            AssertReadOnly(batch);
            Assert.AreEqual(Start.AddTicks(5), laterGroup.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Completed, laterGroup.State);
            Assert.AreSame(grouped[3], laterGroup.Current);
            Assert.AreEqual(4, laterGroup.EmittedCount);

            MarketTick[] equal = { Tick(0, "AAPL"), Tick(0, "2330"), Tick(0, "2330") };
            var firstGroup = new ReplayEngine(equal);
            firstGroup.Play();
            CollectionAssert.AreEqual(equal, ToArray(firstGroup.Advance(TimeSpan.Zero)));
            Assert.AreEqual(Start, firstGroup.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Completed, firstGroup.State);
            Assert.AreSame(equal[2], firstGroup.Current);
            Assert.AreEqual(3, firstGroup.EmittedCount);
            Assert.AreEqual(0, firstGroup.Advance(TimeSpan.FromHours(1)).Count);
            Assert.AreEqual(Start, firstGroup.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenFinalTickIsManuallyAdvanced_WhenCompletedAndReset_ThenTerminalTimeAndSpeedArePreserved()
        {
            MarketTick[] ticks = { Tick(0), Tick(1) };
            var engine = new ReplayEngine(ticks);
            engine.SetSpeed(0.5m);
            engine.Play();
            CollectionAssert.AreEqual(new[] { ticks[0] },
                ToArray(engine.Advance(TimeSpan.FromTicks(1))));
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.IsTrue(engine.TryAdvance(out MarketTick last));
            Assert.AreSame(ticks[1], last);
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
            Assert.AreEqual(ReplayState.Completed, engine.State);
            Assert.AreSame(last, engine.Current);
            Assert.AreEqual(2, engine.EmittedCount);
            Assert.AreEqual(0, engine.RemainingCount);
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromTicks(100)).Count);
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);

            engine.Reset();
            Assert.AreEqual(ReplayState.Ready, engine.State);
            Assert.AreEqual(Start, engine.VirtualTimeUtc);
            Assert.AreEqual(0.5m, engine.SpeedMultiplier);
            Assert.IsNull(engine.Current);
            Assert.AreEqual(0, engine.EmittedCount);
            Assert.AreEqual(2, engine.RemainingCount);
            engine.Play();
            CollectionAssert.AreEqual(ticks, ToArray(engine.Advance(TimeSpan.FromTicks(2))));
            Assert.AreEqual(Start.AddTicks(1), engine.VirtualTimeUtc);
        }

        [TestMethod]
        public void GivenEmptySnapshot_WhenPlayedAndAdvanced_ThenCompletedHasNoTerminalTime()
        {
            var engine = new ReplayEngine(new MarketTick[0]);
            Assert.IsFalse(engine.VirtualTimeUtc.HasValue);
            engine.Play();
            Assert.AreEqual(ReplayState.Completed, engine.State);
            Assert.AreEqual(0, engine.Advance(TimeSpan.FromHours(1)).Count);
            Assert.IsFalse(engine.VirtualTimeUtc.HasValue);
            engine.Reset();
            Assert.AreEqual(ReplayState.Ready, engine.State);
            Assert.IsFalse(engine.VirtualTimeUtc.HasValue);
        }

        private static MarketTick Tick(long ticks, string symbol = "AAPL")
        {
            return new MarketTick(symbol, Start.AddTicks(ticks), 1m, 0L);
        }

        private static MarketTick[] ToArray(IReadOnlyList<MarketTick> ticks)
        {
            var result = new MarketTick[ticks.Count];
            for (int index = 0; index < ticks.Count; index++) result[index] = ticks[index];
            return result;
        }

        private static void AssertEquivalent(ReplayEngine first, ReplayEngine second)
        {
            Assert.AreEqual(first.State, second.State);
            Assert.AreEqual(first.VirtualTimeUtc, second.VirtualTimeUtc);
            Assert.AreEqual(first.Current, second.Current);
            Assert.AreEqual(first.EmittedCount, second.EmittedCount);
            Assert.AreEqual(first.RemainingCount, second.RemainingCount);
        }

        private static void AssertReadOnly(IReadOnlyList<MarketTick> ticks)
        {
            var collection = (ICollection<MarketTick>)ticks;
            Assert.IsTrue(collection.IsReadOnly);
            Capture<NotSupportedException>(() => collection.Add(Tick(0)));
            Capture<NotSupportedException>(() => collection.Remove(Tick(0)));
            Capture<NotSupportedException>(() => collection.Clear());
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
