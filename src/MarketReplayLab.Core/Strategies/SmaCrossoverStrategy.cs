using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Indicators;

namespace MarketReplayLab.Core.Strategies
{
    /// <summary>
    /// Decimal simple-moving-average signals using the last N observed closes, not
    /// elapsed minutes. Missing bars are not synthesized. The first full window only
    /// establishes a comparison baseline; equality emits Hold but becomes the baseline.
    /// Signals do not claim a position exists or an order was accepted/filled.
    /// Decimal arithmetic overflow rejects that input without changing history.
    /// </summary>
    public sealed class SmaCrossoverStrategy : IStrategy
    {
        internal const string StableId = "sma-crossover";
        public const int DefaultFastPeriod = 2;
        public const int DefaultSlowPeriod = 3;
        private readonly StrategyInputState input;
        private List<decimal> closes = new List<decimal>();
        private int? previousComparison;

        public SmaCrossoverStrategy(string symbol, int fastPeriod = DefaultFastPeriod, int slowPeriod = DefaultSlowPeriod)
        {
            input = new StrategyInputState(symbol);
            if (fastPeriod <= 0) throw new ArgumentOutOfRangeException(nameof(fastPeriod));
            if (slowPeriod <= 0) throw new ArgumentOutOfRangeException(nameof(slowPeriod));
            if (fastPeriod >= slowPeriod)
                throw new ArgumentException("Fast period must be less than slow period.", nameof(fastPeriod));
            FastPeriod = fastPeriod;
            SlowPeriod = slowPeriod;
        }

        public string Id { get { return StableId; } }
        public string Symbol { get { return input.Symbol; } }
        public int FastPeriod { get; }
        public int SlowPeriod { get; }

        public StrategyDecision OnBarClosed(Bar bar)
        {
            input.Validate(bar);
            // Stage the bounded window and calculation before committing any state.
            var candidate = new List<decimal>(closes);
            if (candidate.Count == SlowPeriod) candidate.RemoveAt(0);
            candidate.Add(bar.Close);
            int? comparison = previousComparison;
            decimal? fastValue = null, slowValue = null;
            bool? enter = null, exit = null;
            string ruleId = "insufficient-history";
            StrategyDecisionKind kind = StrategyDecisionKind.Hold;
            if (candidate.Count == SlowPeriod)
            {
                // Keep the existing slow-window warmup/atomic commit boundary unchanged.
                decimal slow = SimpleMovingAverage.Window(candidate, SlowPeriod).Value;
                decimal fast = SimpleMovingAverage.Window(candidate, FastPeriod).Value;
                fastValue = fast;
                slowValue = slow;
                comparison = decimal.Compare(fast, slow);
                ruleId = "comparison-baseline";
                if (previousComparison.HasValue)
                {
                    enter = previousComparison.Value <= 0 && comparison.Value > 0;
                    exit = previousComparison.Value >= 0 && comparison.Value < 0;
                    if (enter.Value)
                    {
                        kind = StrategyDecisionKind.EnterLong;
                        ruleId = "fast-crosses-above-slow";
                    }
                    else if (exit.Value)
                    {
                        kind = StrategyDecisionKind.ExitLong;
                        ruleId = "fast-crosses-below-slow";
                    }
                    else ruleId = comparison.Value == 0 ? "equal-averages" : "no-crossover";
                }
            }

            // Evidence uses the exact operands/predicates above, before history is committed.
            var context = new SmaCrossoverDecisionContext(FastPeriod, SlowPeriod, candidate.Count,
                fastValue, slowValue, previousComparison, comparison);
            var evidence = new StrategyDecisionEvidence(ruleId, enter, exit, null, context);
            var decision = new StrategyDecision(Id, bar, kind, evidence);
            closes = candidate;
            previousComparison = comparison;
            input.Commit(bar);
            return decision;
        }

        public void Reset()
        {
            closes.Clear();
            previousComparison = null;
            input.Reset();
        }
    }
}
