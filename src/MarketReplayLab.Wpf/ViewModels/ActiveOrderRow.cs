using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class ActiveOrderRow
    {
        internal ActiveOrderRow(LimitOrder order)
        {
            OrderId = order.OrderId;
            Symbol = order.Symbol;
            Side = order.Side;
            LimitPrice = order.LimitPrice;
            Quantity = order.Quantity;
            FilledQuantity = order.FilledQuantity;
            RemainingQuantity = order.RemainingQuantity;
            Status = order.Status;
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public decimal LimitPrice { get; }
        public long Quantity { get; }
        public long FilledQuantity { get; }
        public long RemainingQuantity { get; }
        public OrderStatus Status { get; }
    }
}
