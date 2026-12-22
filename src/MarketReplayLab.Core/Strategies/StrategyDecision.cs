using System;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Strategies
{
    public enum StrategyDecisionKind
    {
        Hold,
        EnterLong,
        ExitLong
    }

    /// <summary>Immutable signal context. ReferencePrice is the bar close, never a fill price.</summary>
    public sealed class StrategyDecision
    {
        internal StrategyDecision(string strategyId, Bar bar, StrategyDecisionKind kind)
            : this(strategyId, bar, kind, null)
        {
        }

        internal StrategyDecision(string strategyId, Bar bar, StrategyDecisionKind kind,
            StrategyDecisionEvidence evidence)
        {
            StrategyId = strategyId;
            Symbol = bar.Symbol;
            BarEndTimeUtc = bar.EndTimeUtc;
            ReferencePrice = bar.Close;
            Kind = kind;
            Evidence = evidence;
        }

        public string StrategyId { get; }
        public string Symbol { get; }
        public DateTimeOffset BarEndTimeUtc { get; }
        public decimal ReferencePrice { get; }
        public StrategyDecisionKind Kind { get; }
        /// <summary>
        /// Captured by built-in strategies before state commit. Null for legacy/scripted
        /// decisions without supplied evidence; consumers must not fabricate a reason.
        /// BarEndTimeUtc and ReferencePrice above identify its completed-Bar context.
        /// </summary>
        public StrategyDecisionEvidence Evidence { get; }
    }
}
