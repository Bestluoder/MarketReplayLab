using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>
    /// Immutable audit of one input Bar or the single completion event (Bar is null on completion).
    /// Nullable stage values mean that stage produced nothing or was not reached; inspect FailureStage.
    /// A Faulted result can contain a successfully booked transaction: component work is not rolled back.
    /// </summary>
    public sealed class HistoricalBarStrategyStepResult
    {
        internal HistoricalBarStrategyStepResult(Bar bar, HistoricalBarOrderResult orderResult,
            StrategyDecision decision, HistoricalBarPendingOrder newPendingOrder, PortfolioSnapshot portfolio,
            long eventSequence, bool isFaulted, bool isCompleted, string failureStage, string failureReason)
        {
            Bar = bar;
            OrderResult = orderResult;
            Decision = decision;
            NewPendingOrder = newPendingOrder;
            Portfolio = portfolio;
            EventSequence = eventSequence;
            IsFaulted = isFaulted;
            IsCompleted = isCompleted;
            FailureStage = failureStage;
            FailureReason = failureReason;
        }
        public Bar Bar { get; }
        public HistoricalBarOrderResult OrderResult { get; }
        public OrderExecution Execution => OrderResult?.Execution;
        public PortfolioTransaction Transaction => OrderResult?.Transaction;
        public StrategyDecision Decision { get; }
        public HistoricalBarPendingOrder NewPendingOrder { get; }
        public PortfolioSnapshot Portfolio { get; }
        /// <summary>One increasing sequence per valid input Bar, then one for Complete; rejected input consumes none.</summary>
        public long EventSequence { get; }
        public bool IsFaulted { get; }
        public bool IsCompleted { get; }
        public string FailureStage { get; }
        public string FailureReason { get; }
    }
}
