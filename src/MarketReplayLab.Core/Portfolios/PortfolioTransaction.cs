using System;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Portfolios
{
    public sealed class PortfolioTransaction
    {
        internal PortfolioTransaction(OrderExecution execution, ExecutionCost cost,
            decimal cashAfter, long positionAfter, decimal realizedPnlGross)
        {
            OrderId = execution.OrderId;
            Symbol = execution.Symbol;
            Side = execution.Side;
            Quantity = execution.ExecutedQuantity;
            ExecutionPrice = execution.ExecutionPrice;
            EffectivePrice = cost.EffectivePrice;
            Fee = cost.Fee;
            ExecutionTimeUtc = execution.TimestampUtc.ToUniversalTime();
            CashAfter = cashAfter;
            PositionAfter = positionAfter;
            RealizedPnlGross = realizedPnlGross;
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public long Quantity { get; }
        public decimal ExecutionPrice { get; }
        public decimal EffectivePrice { get; }
        public decimal Fee { get; }
        public DateTimeOffset ExecutionTimeUtc { get; }
        public decimal CashAfter { get; }
        public long PositionAfter { get; }
        /// <summary>This execution's realized gross P&amp;L; not the cumulative amount.</summary>
        public decimal RealizedPnlGross { get; }
    }
}
