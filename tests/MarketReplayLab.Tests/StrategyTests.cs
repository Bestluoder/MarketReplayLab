using System;
using System.Collections.Generic;
using System.Reflection;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class StrategyTests
    {
        private static readonly DateTimeOffset T =
            new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero);

        [TestMethod]
        public void BuyAndHold_FirstThenLaterAndReset_ProducesOneEntryPerHistory()
        {
            var strategy = new BuyAndHoldStrategy(" aapl ");
            Assert.AreEqual("buy-and-hold", strategy.Id);
            Assert.AreEqual("AAPL", strategy.Symbol);
            StrategyDecision first = strategy.OnBarClosed(B(0, 10m));
            AssertDecision(first, "buy-and-hold", T.AddMinutes(1), 10m, StrategyDecisionKind.EnterLong);
            AssertDecision(strategy.OnBarClosed(B(1, 9m)), "buy-and-hold", T.AddMinutes(2), 9m,
                StrategyDecisionKind.Hold);
            strategy.Reset();
            strategy.Reset();
            AssertDecision(strategy.OnBarClosed(B(0, 8m)), "buy-and-hold", T.AddMinutes(1), 8m,
                StrategyDecisionKind.EnterLong);
            AssertDecision(first, "buy-and-hold", T.AddMinutes(1), 10m, StrategyDecisionKind.EnterLong);
        }

        [TestMethod]
        public void Sma_DefaultFixedCloses_EnterOnFourthAndExitOnSixth()
        {
            var strategy = new SmaCrossoverStrategy("AAPL");
            Assert.AreEqual(2, strategy.FastPeriod);
            Assert.AreEqual(3, strategy.SlowPeriod);
            decimal[] closes = { 10m, 9m, 8m, 11m, 7m, 6m };
            StrategyDecisionKind[] expected = { StrategyDecisionKind.Hold, StrategyDecisionKind.Hold,
                StrategyDecisionKind.Hold, StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold,
                StrategyDecisionKind.ExitLong };
            for (int i = 0; i < closes.Length; i++)
                AssertDecision(strategy.OnBarClosed(B(i, closes[i])), "sma-crossover",
                    T.AddMinutes(i + 1), closes[i], expected[i]);
        }

        [TestMethod]
        public void Sma_FirstComputableBullishRelation_EstablishesBaselineWithoutTrading()
        {
            var strategy = new SmaCrossoverStrategy("AAPL");
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(0, 8m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 9m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(2, 10m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(3, 11m)).Kind);
        }

        [TestMethod]
        public void Sma_EqualityOnlyUpdatesBaseline_LeavingEqualityCanCrossEitherWay()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 2);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(0, 10m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 10m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(2, 11m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(3, 11m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, strategy.OnBarClosed(B(4, 10m)).Kind);
        }

        [TestMethod]
        public void Sma_DecimalCloses_AreNotTruncatedToIntegers()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 2);
            strategy.OnBarClosed(B(0, 1.1m));
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 1.1m)).Kind);
            AssertDecision(strategy.OnBarClosed(B(2, 1.2m)), "sma-crossover", T.AddMinutes(3),
                1.2m, StrategyDecisionKind.EnterLong);
        }

        [TestMethod]
        public void Sma_Reset_ClearsWindowComparisonAndTimeButPreservesParameters()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 2);
            strategy.OnBarClosed(B(0, 10m));
            strategy.OnBarClosed(B(1, 9m));
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(2, 11m)).Kind);
            strategy.Reset();
            Assert.AreEqual(1, strategy.FastPeriod);
            Assert.AreEqual(2, strategy.SlowPeriod);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(0, 10m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 9m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(2, 11m)).Kind);
        }

        [TestMethod]
        public void Sma_InvalidPeriods_AreRejected()
        {
            Reject<ArgumentOutOfRangeException>(() => new SmaCrossoverStrategy("AAPL", 0, 3));
            Reject<ArgumentOutOfRangeException>(() => new SmaCrossoverStrategy("AAPL", -1, 3));
            Reject<ArgumentOutOfRangeException>(() => new SmaCrossoverStrategy("AAPL", 2, 0));
            Reject<ArgumentOutOfRangeException>(() => new SmaCrossoverStrategy("AAPL", 2, -1));
            Reject<ArgumentException>(() => new SmaCrossoverStrategy("AAPL", 2, 2));
            Reject<ArgumentException>(() => new SmaCrossoverStrategy("AAPL", 3, 2));
        }

        [TestMethod]
        public void Strategies_InvalidSymbol_IsRejected()
        {
            Reject<ArgumentNullException>(() => new BuyAndHoldStrategy(null));
            Reject<ArgumentException>(() => new BuyAndHoldStrategy(" \t"));
            Reject<ArgumentNullException>(() => new SmaCrossoverStrategy(null));
            Reject<ArgumentException>(() => new SmaCrossoverStrategy(" \t"));
        }

        [TestMethod]
        public void BuyAndHold_InvalidBars_DoNotConsumeFirstEntryOrMoveTime()
        {
            var strategy = new BuyAndHoldStrategy("AAPL");
            Reject<ArgumentNullException>(() => strategy.OnBarClosed(null));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(100, 500m, "MSFT")));
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(1, 10m)).Kind);
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(1, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(0, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(100, 500m, "MSFT")));
            AssertDecision(strategy.OnBarClosed(B(2, 9m)), "buy-and-hold", T.AddMinutes(3), 9m,
                StrategyDecisionKind.Hold);
        }

        [TestMethod]
        public void Sma_InvalidBars_DoNotChangeWindowBaselineOrTime()
        {
            var strategy = new SmaCrossoverStrategy("AAPL");
            strategy.OnBarClosed(B(0, 10m));
            strategy.OnBarClosed(B(1, 9m));
            strategy.OnBarClosed(B(2, 8m));
            Reject<ArgumentNullException>(() => strategy.OnBarClosed(null));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(2, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(1, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(100, 500m, "MSFT")));
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(3, 11m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(4, 7m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, strategy.OnBarClosed(B(5, 6m)).Kind);
        }

        [TestMethod]
        public void Sma_ArithmeticOverflow_DoesNotCommitWindowOrTime()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 2);
            strategy.OnBarClosed(B(0, 40000000000000000000000000000m));
            Reject<OverflowException>(() => strategy.OnBarClosed(B(5, decimal.MaxValue)));
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 1m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, strategy.OnBarClosed(B(2, 2m)).Kind);
        }

        [TestMethod]
        public void Sma_Characterization_WarmupDoesNotSumUntilSlowWindowAndRejectedBarIsRetryable()
        {
            var strategy = new SmaCrossoverStrategy("AAPL");
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(0, 40000000000000000000000000000m)).Kind);
            // The existing strategy intentionally does no arithmetic in the incomplete slow window.
            Assert.AreEqual(StrategyDecisionKind.Hold, strategy.OnBarClosed(B(1, 40000000000000000000000000000m)).Kind);
            Reject<OverflowException>(() => strategy.OnBarClosed(B(2, 1m)));
            Reject<OverflowException>(() => strategy.OnBarClosed(B(2, 1m)));
            strategy.Reset();
            decimal[] closes = { 10m, 9m, 8m, 11m, 7m, 6m };
            var kinds = new[] { StrategyDecisionKind.Hold, StrategyDecisionKind.Hold, StrategyDecisionKind.Hold,
                StrategyDecisionKind.EnterLong, StrategyDecisionKind.Hold, StrategyDecisionKind.ExitLong };
            for (int i = 0; i < closes.Length; i++) Assert.AreEqual(kinds[i], strategy.OnBarClosed(B(i, closes[i])).Kind);
        }

        [TestMethod]
        public void Decisions_UseCloseNotOtherOhlcAndNormalizeEndToUtc()
        {
            var bar = new Bar("AAPL", T.ToOffset(TimeSpan.FromHours(8)),
                T.AddMinutes(1).ToOffset(TimeSpan.FromHours(8)), 10m, 12m, 8m, 9.5m, 100);
            AssertDecision(new BuyAndHoldStrategy("AAPL").OnBarClosed(bar), "buy-and-hold",
                T.AddMinutes(1), 9.5m, StrategyDecisionKind.EnterLong);
            AssertDecision(new SmaCrossoverStrategy("AAPL").OnBarClosed(bar), "sma-crossover",
                T.AddMinutes(1), 9.5m, StrategyDecisionKind.Hold);
        }

        [TestMethod]
        public void Registry_ListsStableReadOnlyDescriptorsAndRejectsNonExactIds()
        {
            var registry = new BuiltInStrategyRegistry();
            Assert.AreEqual(2, registry.Descriptors.Count);
            Assert.AreEqual("buy-and-hold", registry.Descriptors[0].Id);
            Assert.AreEqual("Strategy_BuyAndHold_Name", registry.Descriptors[0].NameKey);
            Assert.AreEqual("sma-crossover", registry.Descriptors[1].Id);
            Assert.AreEqual("Strategy_SmaCrossover_Name", registry.Descriptors[1].NameKey);
            var list = registry.Descriptors as IList<StrategyDescriptor>;
            Assert.IsNotNull(list);
            Reject<NotSupportedException>(() => list.Clear());
            Reject<NotSupportedException>(() => list.Add(registry.Descriptors[0]));
            foreach (string id in new[] { "unknown", "BUY-AND-HOLD", "SMA-CROSSOVER", "buy-and-hold ", "" })
                Reject<ArgumentException>(() => registry.Create(id, "AAPL"));
            Reject<ArgumentNullException>(() => registry.Create(null, "AAPL"));
            Assert.AreEqual(2, registry.Descriptors.Count);
        }

        [TestMethod]
        public void Registry_EachCreateHasIndependentHistoryAndReset()
        {
            var registry = new BuiltInStrategyRegistry();
            var left = registry.Create("buy-and-hold", "AAPL");
            var right = registry.Create("buy-and-hold", "AAPL");
            Assert.AreNotSame(left, right);
            left.OnBarClosed(B(0, 10m));
            Assert.AreEqual(StrategyDecisionKind.EnterLong, right.OnBarClosed(B(0, 10m)).Kind);
            left.Reset();
            Assert.AreEqual(StrategyDecisionKind.Hold, right.OnBarClosed(B(1, 9m)).Kind);
            var smaLeft = registry.Create("sma-crossover", "AAPL");
            var smaRight = registry.Create("sma-crossover", "AAPL");
            Assert.AreNotSame(smaLeft, smaRight);
            smaLeft.OnBarClosed(B(0, 10m)); smaLeft.OnBarClosed(B(1, 9m)); smaLeft.OnBarClosed(B(2, 8m));
            Assert.AreEqual(StrategyDecisionKind.Hold, smaRight.OnBarClosed(B(3, 11m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, smaLeft.OnBarClosed(B(3, 11m)).Kind);
        }

        [TestMethod]
        public void DecisionAndDescriptor_PublicDataAreImmutable()
        {
            foreach (Type type in new[] { typeof(StrategyDecision), typeof(StrategyDescriptor) })
            {
                Assert.IsTrue(type.IsSealed);
                Assert.AreEqual(0, type.GetFields(BindingFlags.Public | BindingFlags.Instance).Length);
                foreach (PropertyInfo property in type.GetProperties()) Assert.IsFalse(property.CanWrite);
            }
        }

        [TestMethod]
        public void BuyHoldEvidence_CapturesFirstBarPredicateAndResetWithoutInventedParameters()
        {
            var strategy = new BuiltInStrategyRegistry().Create("buy-and-hold", "AAPL");
            var first = strategy.OnBarClosed(B(0, 10m));
            var later = strategy.OnBarClosed(B(1, 9m));
            Assert.AreEqual("first-completed-bar", first.Evidence.RuleId);
            Assert.AreEqual(false, first.Evidence.BuyAndHold.HadPriorBar);
            Assert.AreEqual(true, first.Evidence.EnterLongConditionMet);
            Assert.IsNull(first.Evidence.ExitLongConditionMet);
            Assert.IsNull(first.Evidence.Sma);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, first.Kind);
            Assert.AreEqual("entry-already-signalled", later.Evidence.RuleId);
            Assert.AreEqual(true, later.Evidence.BuyAndHold.HadPriorBar);
            Assert.AreEqual(false, later.Evidence.EnterLongConditionMet);
            Assert.AreEqual(StrategyDecisionKind.Hold, later.Kind);
            strategy.Reset();
            Assert.AreEqual("first-completed-bar", strategy.OnBarClosed(B(0, 8m)).Evidence.RuleId);
            Assert.AreEqual(false, first.Evidence.BuyAndHold.HadPriorBar);
            Assert.AreEqual(true, later.Evidence.BuyAndHold.HadPriorBar);
        }

        [TestMethod]
        public void SmaEvidence_FixedWorksheetCapturesValuesAndConditionsForEveryDecision()
        {
            var strategy = new BuiltInStrategyRegistry().Create("sma-crossover", "AAPL");
            var decisions = new List<StrategyDecision>();
            decimal[] closes = { 10m, 9m, 8m, 11m, 7m, 6m };
            for (int i = 0; i < closes.Length; i++) decisions.Add(strategy.OnBarClosed(B(i, closes[i])));
            // Manual arithmetic: (9+8)/2=8.5; (9+8+11)/3=28/3; (11+7+6)/3=8.
            AssertSmaEvidence(decisions[0], "insufficient-history", 2, 3, 1, null, null, null, null, null, null);
            AssertSmaEvidence(decisions[1], "insufficient-history", 2, 3, 2, null, null, null, null, null, null);
            AssertSmaEvidence(decisions[2], "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);
            AssertSmaEvidence(decisions[3], "fast-crosses-above-slow", 2, 3, 3,
                9.5m, 9.333333333333333333333333333m, -1, 1, true, false);
            AssertSmaEvidence(decisions[4], "no-crossover", 2, 3, 3,
                9m, 8.666666666666666666666666667m, 1, 1, false, false);
            AssertSmaEvidence(decisions[5], "fast-crosses-below-slow", 2, 3, 3,
                6.5m, 8m, 1, -1, false, true);
            AssertDecision(decisions[3], "sma-crossover", T.AddMinutes(4), 11m, StrategyDecisionKind.EnterLong);
            AssertDecision(decisions[5], "sma-crossover", T.AddMinutes(6), 6m, StrategyDecisionKind.ExitLong);
            Assert.AreEqual(StrategyDecisionKind.Hold, decisions[2].Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, decisions[4].Kind);
        }

        [TestMethod]
        public void SmaEvidence_EqualityAndBothCrossingsRetainActualCustomParameters()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 2);
            strategy.OnBarClosed(B(0, 10m));
            AssertSmaEvidence(strategy.OnBarClosed(B(1, 10m)), "comparison-baseline", 1, 2, 2,
                10m, 10m, null, 0, null, null);
            var up = strategy.OnBarClosed(B(2, 11m));
            AssertSmaEvidence(up, "fast-crosses-above-slow", 1, 2, 2, 11m, 10.5m, 0, 1, true, false);
            var equal = strategy.OnBarClosed(B(3, 11m));
            AssertSmaEvidence(equal, "equal-averages", 1, 2, 2, 11m, 11m, 1, 0, false, false);
            var down = strategy.OnBarClosed(B(4, 10m));
            AssertSmaEvidence(down, "fast-crosses-below-slow", 1, 2, 2, 10m, 10.5m, 0, -1, false, true);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, up.Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, equal.Kind);
            Assert.AreEqual(StrategyDecisionKind.ExitLong, down.Kind);
        }

        [TestMethod]
        public void SmaEvidence_WarmupAndFirstBullishBaselineDoNotInventEvaluatedConditions()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 2, 4);
            strategy.OnBarClosed(B(0, 7m));
            AssertSmaEvidence(strategy.OnBarClosed(B(1, 8m)), "insufficient-history", 2, 4, 2,
                null, null, null, null, null, null);
            strategy.OnBarClosed(B(2, 9m));
            var baseline = strategy.OnBarClosed(B(3, 10m));
            AssertSmaEvidence(baseline, "comparison-baseline", 2, 4, 4, 9.5m, 8.5m, null, 1, null, null);
            Assert.AreEqual(StrategyDecisionKind.Hold, baseline.Kind);
            var following = strategy.OnBarClosed(B(4, 11m));
            AssertSmaEvidence(following, "no-crossover", 2, 4, 4, 10.5m, 9.5m, 1, 1, false, false);
            Assert.AreEqual(StrategyDecisionKind.Hold, following.Kind);
        }

        [TestMethod]
        public void Evidence_KnownPrefixIsIndependentOfFutureBarsAndReset()
        {
            var rising = new SmaCrossoverStrategy("AAPL");
            var falling = new SmaCrossoverStrategy("AAPL");
            foreach (IStrategy strategy in new IStrategy[] { rising, falling })
            { strategy.OnBarClosed(B(0, 10m)); strategy.OnBarClosed(B(1, 9m)); }
            var left = rising.OnBarClosed(B(2, 8m));
            var right = falling.OnBarClosed(B(2, 8m));
            // Audit the prefix before supplying either possible future.
            AssertSmaEvidence(left, "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);
            AssertSmaEvidence(right, "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, rising.OnBarClosed(B(3, 11m)).Kind);
            Assert.AreEqual(StrategyDecisionKind.Hold, falling.OnBarClosed(B(3, 1m)).Kind);
            rising.Reset(); falling.Reset();
            AssertSmaEvidence(left, "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);
            AssertSmaEvidence(right, "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);
            AssertSmaEvidence(rising.OnBarClosed(B(0, 20m)), "insufficient-history", 2, 3, 1,
                null, null, null, null, null, null);
        }

        [TestMethod]
        public void Evidence_RejectedInputsDoNotConsumeHistoryOrAlterPublishedContext()
        {
            var strategy = new SmaCrossoverStrategy("AAPL");
            strategy.OnBarClosed(B(0, 10m)); strategy.OnBarClosed(B(1, 9m));
            var baseline = strategy.OnBarClosed(B(2, 8m));
            Reject<ArgumentNullException>(() => strategy.OnBarClosed(null));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(2, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(1, 500m)));
            Reject<ArgumentException>(() => strategy.OnBarClosed(B(100, 500m, "MSFT")));
            AssertSmaEvidence(strategy.OnBarClosed(B(3, 11m)), "fast-crosses-above-slow", 2, 3, 3,
                9.5m, 9.333333333333333333333333333m, -1, 1, true, false);
            AssertSmaEvidence(baseline, "comparison-baseline", 2, 3, 3, 8.5m, 9m, null, -1, null, null);

            var buyHold = new BuyAndHoldStrategy("AAPL");
            Reject<ArgumentException>(() => buyHold.OnBarClosed(B(100, 500m, "MSFT")));
            Assert.AreEqual(false, buyHold.OnBarClosed(B(0, 10m)).Evidence.BuyAndHold.HadPriorBar);
        }

        [TestMethod]
        public void Evidence_DoesNotAddWarmupArithmeticAndOverflowRemainsAtomic()
        {
            var strategy = new SmaCrossoverStrategy("AAPL", 1, 3);
            strategy.OnBarClosed(B(0, 1m));
            var warmup = strategy.OnBarClosed(B(1, 2m));
            AssertSmaEvidence(warmup, "insufficient-history", 1, 3, 2,
                null, null, null, null, null, null);
            Reject<OverflowException>(() => strategy.OnBarClosed(B(5, decimal.MaxValue)));
            AssertSmaEvidence(strategy.OnBarClosed(B(2, 3m)), "comparison-baseline", 1, 3, 3,
                3m, 2m, null, 1, null, null);
            AssertSmaEvidence(warmup, "insufficient-history", 1, 3, 2,
                null, null, null, null, null, null);

            strategy.Reset();
            strategy.OnBarClosed(B(0, 40000000000000000000000000000m));
            var huge = strategy.OnBarClosed(B(1, 40000000000000000000000000000m));
            AssertSmaEvidence(huge, "insufficient-history", 1, 3, 2,
                null, null, null, null, null, null);
        }

        [TestMethod]
        public void Evidence_IsDeeplyImmutableAndLegacyDecisionDoesNotFabricateReasons()
        {
            foreach (Type type in new[] { typeof(StrategyDecisionEvidence),
                typeof(BuyAndHoldDecisionContext), typeof(SmaCrossoverDecisionContext) })
            {
                Assert.IsTrue(type.IsSealed);
                Assert.AreEqual(0, type.GetFields(BindingFlags.Public | BindingFlags.Instance).Length);
                foreach (PropertyInfo property in type.GetProperties()) Assert.IsFalse(property.CanWrite);
            }
            var legacy = new StrategyDecision("script", B(0, 10m), StrategyDecisionKind.EnterLong);
            Assert.IsNull(legacy.Evidence);
            Assert.AreEqual(StrategyDecisionKind.EnterLong, legacy.Kind);
            Assert.AreEqual(10m, legacy.ReferencePrice);
        }

        private static void AssertSmaEvidence(StrategyDecision decision, string rule,
            int fastPeriod, int slowPeriod, int windowCount, decimal? fast, decimal? slow,
            int? previous, int? current, bool? enter, bool? exit)
        {
            var evidence = decision.Evidence;
            Assert.IsNotNull(evidence);
            Assert.AreEqual(rule, evidence.RuleId);
            Assert.IsNull(evidence.BuyAndHold);
            Assert.IsNotNull(evidence.Sma);
            Assert.AreEqual(fastPeriod, evidence.Sma.FastPeriod);
            Assert.AreEqual(slowPeriod, evidence.Sma.SlowPeriod);
            Assert.AreEqual(windowCount, evidence.Sma.ObservedWindowCount);
            Assert.AreEqual(fast, evidence.Sma.FastSma);
            Assert.AreEqual(slow, evidence.Sma.SlowSma);
            Assert.AreEqual(previous, evidence.Sma.PreviousComparison);
            Assert.AreEqual(current, evidence.Sma.CurrentComparison);
            Assert.AreEqual(enter, evidence.EnterLongConditionMet);
            Assert.AreEqual(exit, evidence.ExitLongConditionMet);
        }

        private static Bar B(int minute, decimal close, string symbol = "AAPL")
        {
            return new Bar(symbol, T.AddMinutes(minute), T.AddMinutes(minute + 1),
                close, close, close, close, 1L);
        }

        private static void AssertDecision(StrategyDecision decision, string id,
            DateTimeOffset end, decimal reference, StrategyDecisionKind kind)
        {
            Assert.AreEqual(id, decision.StrategyId);
            Assert.AreEqual("AAPL", decision.Symbol);
            Assert.AreEqual(end, decision.BarEndTimeUtc);
            Assert.AreEqual(TimeSpan.Zero, decision.BarEndTimeUtc.Offset);
            Assert.AreEqual(reference, decision.ReferencePrice);
            Assert.AreEqual(kind, decision.Kind);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (Exception exception) { Assert.AreEqual(typeof(T), exception.GetType()); return; }
            Assert.Fail("Expected {0}.", typeof(T).Name);
        }
    }
}
