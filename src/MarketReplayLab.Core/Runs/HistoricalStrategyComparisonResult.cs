using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;

namespace MarketReplayLab.Core.Runs
{
    public enum StrategyComparisonStatus { Completed, Faulted }

    /// <summary>
    /// Immutable candidate evidence, including its processed prefix on failure. No winner/rank.
    /// Performance includes open-position valuation, not just realized profit; failed candidates
    /// can have shorter histories and must not be mistaken for full-period completed comparisons.
    /// </summary>
    public sealed class HistoricalStrategyComparisonResult
    {
        internal HistoricalStrategyComparisonResult(HistoricalStrategyComparisonRequest request, string strategyId,
            IList<HistoricalBarStrategyStepResult> steps, IEnumerable<HistoricalBarOrderResult> orders,
            IEnumerable<PortfolioTransaction> transactions, PortfolioSnapshot portfolio, HistoricalPerformance performance,
            string failureStage, string errorMessage)
        {
            Request = request;
            StrategyId = strategyId;
            Steps = new List<HistoricalBarStrategyStepResult>(steps).AsReadOnly();
            Orders = new List<HistoricalBarOrderResult>(orders).AsReadOnly();
            Transactions = new List<PortfolioTransaction>(transactions).AsReadOnly();
            OrderCount = steps.Count(s => s.NewPendingOrder != null);
            Portfolio = portfolio;
            Performance = performance;
            FailureStage = failureStage;
            ErrorMessage = errorMessage;
            Status = errorMessage == null ? StrategyComparisonStatus.Completed : StrategyComparisonStatus.Faulted;
        }
        public HistoricalStrategyComparisonRequest Request { get; }
        public string StrategyId { get; }
        public StrategyComparisonStatus Status { get; }
        public IReadOnlyList<HistoricalBarStrategyStepResult> Steps { get; }
        public IReadOnlyList<HistoricalBarOrderResult> Orders { get; }
        public IReadOnlyList<PortfolioTransaction> Transactions { get; }
        /// <summary>Accepted pending orders, including unexecuted/faulted orders; not just fills.</summary>
        public int OrderCount { get; }
        /// <summary>Successfully booked executions only, not attempted executions on a booking failure.</summary>
        public int TransactionCount => Transactions.Count;
        public PortfolioSnapshot Portfolio { get; }
        /// <summary>Null only if performance calculation itself failed; never substitute invented zero metrics.</summary>
        public HistoricalPerformance Performance { get; }
        public string FailureStage { get; }
        public string ErrorMessage { get; }
    }
}
