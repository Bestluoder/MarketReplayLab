using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Matching
{
    public sealed class LimitOrderMatcher
    {
        public IReadOnlyList<OrderExecution> Match(MarketTick tick,
            IReadOnlyList<LimitOrder> orders)
        {
            if (tick == null)
            {
                throw new ArgumentNullException(nameof(tick));
            }
            if (orders == null)
            {
                throw new ArgumentNullException(nameof(orders));
            }

            int count = orders.Count;
            var snapshot = new LimitOrder[count];
            for (int index = 0; index < count; index++)
            {
                snapshot[index] = orders[index];
            }

            var orderIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (LimitOrder order in snapshot)
            {
                if (order == null)
                {
                    throw new ArgumentException("Orders cannot contain null elements.", nameof(orders));
                }
                if (!orderIds.Add(order.OrderId))
                {
                    throw new ArgumentException("Orders cannot contain duplicate IDs.", nameof(orders));
                }
            }

            var plannedQuantities = new long[count];
            var executions = new List<OrderExecution>();
            long available = tick.Volume;
            for (int index = 0; index < count && available > 0L; index++)
            {
                LimitOrder order = snapshot[index];
                if (!StringComparer.Ordinal.Equals(order.Symbol, tick.Symbol)
                    || (order.Status != OrderStatus.Submitted
                        && order.Status != OrderStatus.PartiallyFilled))
                {
                    continue;
                }

                bool priceCrosses = order.Side == OrderSide.Buy
                    ? tick.Price <= order.LimitPrice
                    : tick.Price >= order.LimitPrice;
                if (!priceCrosses)
                {
                    continue;
                }

                long quantity = Math.Min(order.RemainingQuantity, available);
                if (quantity == 0L)
                {
                    continue;
                }
                plannedQuantities[index] = quantity;
                available -= quantity;
                executions.Add(new OrderExecution(order.OrderId, order.Symbol, order.Side,
                    tick.Price, quantity, tick.TimestampUtc));
            }

            for (int index = 0; index < count; index++)
            {
                if (plannedQuantities[index] > 0L)
                {
                    snapshot[index].ApplyFill(plannedQuantities[index]);
                }
            }
            return executions.AsReadOnly();
        }
    }
}
