using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>
    /// Historical step snapshot. Executions records matching; BookedTransactions records only
    /// successfully booked executions. They can differ on failure. Lists and their values are immutable.
    /// The final step can contain both a boundary-completed bar and the EOF-flushed last bar, in that order.
    /// </summary>
    public sealed class StrategyReplayStepResult
    {
        internal StrategyReplayStepResult(MarketTick tick, IEnumerable<OrderExecution> executions,
            IEnumerable<PortfolioTransaction> bookedTransactions, IEnumerable<Bar> bars,
            IEnumerable<StrategyDecision> decisions, IEnumerable<StrategyReplayOrder> submittedOrders,
            PortfolioSnapshot portfolio, bool isSessionCompleted, string failureStage)
        {
            Tick = tick;
            Executions = new List<OrderExecution>(executions).AsReadOnly();
            BookedTransactions = new List<PortfolioTransaction>(bookedTransactions).AsReadOnly();
            CompletedBars = new List<Bar>(bars).AsReadOnly();
            Decisions = new List<StrategyDecision>(decisions).AsReadOnly();
            SubmittedOrders = new List<StrategyReplayOrder>(submittedOrders).AsReadOnly();
            Portfolio = portfolio;
            IsSessionCompleted = isSessionCompleted;
            FailureStage = failureStage;
        }

        /// <summary>Null only if a failure occurs before a tick has been consumed.</summary>
        public MarketTick Tick { get; }
        public IReadOnlyList<OrderExecution> Executions { get; }
        public IReadOnlyList<PortfolioTransaction> BookedTransactions { get; }
        public IReadOnlyList<Bar> CompletedBars { get; }
        public IReadOnlyList<StrategyDecision> Decisions { get; }
        public IReadOnlyList<StrategyReplayOrder> SubmittedOrders { get; }
        public PortfolioSnapshot Portfolio { get; }
        /// <summary>Session exhaustion, not proof that accounting or strategy processing succeeded.</summary>
        public bool IsSessionCompleted { get; }
        /// <summary>Null on success; otherwise the stage that stopped this run.</summary>
        public string FailureStage { get; }
    }
}
