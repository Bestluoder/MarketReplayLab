using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class StagedLimitOrder
    {
        internal StagedLimitOrder(LimitOrder validatedOrder)
        {
            OrderId = validatedOrder.OrderId;
            Symbol = validatedOrder.Symbol;
            Side = validatedOrder.Side;
            LimitPrice = validatedOrder.LimitPrice;
            Quantity = validatedOrder.Quantity;
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public decimal LimitPrice { get; }
        public long Quantity { get; }

        internal LimitOrder CreateRuntimeOrder()
        {
            return new LimitOrder(OrderId, Symbol, Side, LimitPrice, Quantity);
        }
    }
}
