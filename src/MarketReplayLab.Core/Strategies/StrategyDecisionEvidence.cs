namespace MarketReplayLab.Core.Strategies
{
    /// <summary>
    /// Contemporaneous strategy evidence, not an order, execution or failure reason.
    /// RuleId is a stable machine-readable key; presentation belongs outside Core.
    /// Built-ins populate exactly one typed context. No mutable history is retained.
    /// Null condition means not evaluated (warmup/first comparison), or not applicable
    /// (Buy and Hold has no exit rule), rather than a failed trading condition.
    /// </summary>
    public sealed class StrategyDecisionEvidence
    {
        internal StrategyDecisionEvidence(string ruleId, bool? enterLongConditionMet,
            bool? exitLongConditionMet, BuyAndHoldDecisionContext buyAndHold,
            SmaCrossoverDecisionContext sma)
        {
            RuleId = ruleId;
            EnterLongConditionMet = enterLongConditionMet;
            ExitLongConditionMet = exitLongConditionMet;
            BuyAndHold = buyAndHold;
            Sma = sma;
        }

        public string RuleId { get; }
        public bool? EnterLongConditionMet { get; }
        public bool? ExitLongConditionMet { get; }
        public BuyAndHoldDecisionContext BuyAndHold { get; }
        public SmaCrossoverDecisionContext Sma { get; }
    }

    /// <summary>
    /// Buy and Hold has no numeric parameters. The entry predicate is !HadPriorBar,
    /// measured before committing this completed Bar, not inferred from account state.
    /// </summary>
    public sealed class BuyAndHoldDecisionContext
    {
        internal BuyAndHoldDecisionContext(bool hadPriorBar) { HadPriorBar = hadPriorBar; }
        public bool HadPriorBar { get; }
    }

    /// <summary>
    /// Actual parameters and decimal operands used by SMA at this Bar close.
    /// ObservedWindowCount is the bounded window size, not total lifetime bars.
    /// Averages/current comparison are null until the slow window is full; no extra
    /// arithmetic is performed just for evidence. Comparisons are -1, 0 or +1.
    /// Entry: previous &lt;= 0 and current &gt; 0. Exit: previous &gt;= 0 and current &lt; 0.
    /// PreviousComparison is null until a prior full-window comparison exists.
    /// Values stay fixed after later Bars or Reset; they are never lazily recomputed.
    /// </summary>
    public sealed class SmaCrossoverDecisionContext
    {
        internal SmaCrossoverDecisionContext(int fastPeriod, int slowPeriod, int observedWindowCount,
            decimal? fastSma, decimal? slowSma, int? previousComparison, int? currentComparison)
        {
            FastPeriod = fastPeriod;
            SlowPeriod = slowPeriod;
            ObservedWindowCount = observedWindowCount;
            FastSma = fastSma;
            SlowSma = slowSma;
            PreviousComparison = previousComparison;
            CurrentComparison = currentComparison;
        }

        public int FastPeriod { get; }
        public int SlowPeriod { get; }
        public int ObservedWindowCount { get; }
        public decimal? FastSma { get; }
        public decimal? SlowSma { get; }
        public int? PreviousComparison { get; }
        public int? CurrentComparison { get; }
    }
}
