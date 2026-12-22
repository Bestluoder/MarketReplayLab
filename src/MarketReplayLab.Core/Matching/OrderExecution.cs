using System;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Matching
{
    public sealed class OrderExecution
    {
        internal OrderExecution(string orderId, string symbol, OrderSide side,
            decimal executionPrice, long executedQuantity, DateTimeOffset timestampUtc)
        {
            OrderId = orderId;
            Symbol = symbol;
            Side = side;
            ExecutionPrice = executionPrice;
            ExecutedQuantity = executedQuantity;
            TimestampUtc = timestampUtc;
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public decimal ExecutionPrice { get; }
        public long ExecutedQuantity { get; }
        public DateTimeOffset TimestampUtc { get; }
    }
}
