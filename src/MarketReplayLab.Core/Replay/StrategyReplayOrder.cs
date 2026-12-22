using System;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>Immutable submission-time audit, not the session's mutable order aggregate.</summary>
    public sealed class StrategyReplayOrder
    {
        internal StrategyReplayOrder(LimitOrder order, DateTimeOffset submittedTimeUtc)
        {
            OrderId = order.OrderId;
            Symbol = order.Symbol;
            Side = order.Side;
            LimitPrice = order.LimitPrice;
            Quantity = order.Quantity;
            Status = order.Status;
            SubmittedTimeUtc = submittedTimeUtc.ToUniversalTime();
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public decimal LimitPrice { get; }
        public long Quantity { get; }
        public OrderStatus Status { get; }
        public DateTimeOffset SubmittedTimeUtc { get; }
    }
}
