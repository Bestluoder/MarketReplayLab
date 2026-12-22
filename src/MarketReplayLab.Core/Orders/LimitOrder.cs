using System;

namespace MarketReplayLab.Core.Orders
{
    public sealed class LimitOrder
    {
        public LimitOrder(string orderId, string symbol, OrderSide side,
            decimal limitPrice, long quantity)
        {
            if (orderId == null)
            {
                throw new ArgumentNullException(nameof(orderId));
            }
            string normalizedOrderId = orderId.Trim();
            if (normalizedOrderId.Length == 0)
            {
                throw new ArgumentException("Order ID cannot be empty or whitespace.", nameof(orderId));
            }

            if (symbol == null)
            {
                throw new ArgumentNullException(nameof(symbol));
            }
            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0)
            {
                throw new ArgumentException("Symbol cannot be empty or whitespace.", nameof(symbol));
            }

            if (side != OrderSide.Buy && side != OrderSide.Sell)
            {
                throw new ArgumentOutOfRangeException(nameof(side));
            }
            if (limitPrice <= 0m)
            {
                throw new ArgumentOutOfRangeException(nameof(limitPrice));
            }
            if (quantity <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(quantity));
            }

            OrderId = normalizedOrderId;
            Symbol = normalizedSymbol.ToUpperInvariant();
            Side = side;
            LimitPrice = limitPrice;
            Quantity = quantity;
            RemainingQuantity = quantity;
            Status = OrderStatus.Submitted;
        }

        public string OrderId { get; }
        public string Symbol { get; }
        public OrderSide Side { get; }
        public decimal LimitPrice { get; }
        public long Quantity { get; }
        public long FilledQuantity { get; private set; }
        public long RemainingQuantity { get; private set; }
        public OrderStatus Status { get; private set; }

        public void ApplyFill(long fillQuantity)
        {
            if (fillQuantity <= 0L)
            {
                throw new ArgumentOutOfRangeException(nameof(fillQuantity));
            }
            if (Status == OrderStatus.Filled || Status == OrderStatus.Cancelled)
            {
                throw new InvalidOperationException("Terminal orders cannot be filled.");
            }
            if (fillQuantity > RemainingQuantity)
            {
                throw new ArgumentOutOfRangeException(nameof(fillQuantity));
            }

            FilledQuantity += fillQuantity;
            RemainingQuantity -= fillQuantity;
            Status = RemainingQuantity == 0L
                ? OrderStatus.Filled : OrderStatus.PartiallyFilled;
        }

        public void Cancel()
        {
            if (Status == OrderStatus.Filled)
            {
                throw new InvalidOperationException("Filled orders cannot be cancelled.");
            }
            if (Status == OrderStatus.Cancelled)
            {
                return;
            }

            Status = OrderStatus.Cancelled;
        }
    }
}
