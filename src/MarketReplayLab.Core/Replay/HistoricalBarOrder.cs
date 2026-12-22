using System;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>Immutable next-observed-Bar-open intent, not a limit order or an execution.</summary>
    public sealed class HistoricalBarPendingOrder
    {
        internal HistoricalBarPendingOrder(string orderId, OrderSide side, long quantity,
            StrategyDecision decision, long createdEventSequence)
        {
            OrderId = orderId;
            Symbol = decision.Symbol;
            Side = side;
            Quantity = quantity;
            StrategyId = decision.StrategyId;
            ReferencePrice = decision.ReferencePrice;
            CreatedTimeUtc = decision.BarEndTimeUtc;
            CreatedEventSequence = createdEventSequence;
        }
        public string OrderId { get; }
        public string StrategyId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public long Quantity { get; }
        /// <summary>Signal audit only; execution uses the next Bar Open, not this price.</summary>
        public decimal ReferencePrice { get; }
        public DateTimeOffset CreatedTimeUtc { get; }
        public long CreatedEventSequence { get; }
    }

    public enum HistoricalBarOrderOutcome
    {
        Executed,
        UnexecutedNoNextBar,
        BookingFailed
    }

    /// <summary>BookingFailed retains an attempted execution but no Portfolio transaction.</summary>
    public sealed class HistoricalBarOrderResult
    {
        internal HistoricalBarOrderResult(HistoricalBarPendingOrder order, HistoricalBarOrderOutcome outcome,
            long eventSequence, OrderExecution execution, PortfolioTransaction transaction, string reason)
        {
            Order = order;
            Outcome = outcome;
            EventSequence = eventSequence;
            Execution = execution;
            Transaction = transaction;
            Reason = reason;
        }
        public HistoricalBarPendingOrder Order { get; }
        public HistoricalBarOrderOutcome Outcome { get; }
        public long EventSequence { get; }
        public OrderExecution Execution { get; }
        public PortfolioTransaction Transaction { get; }
        public string Reason { get; }
    }
}
