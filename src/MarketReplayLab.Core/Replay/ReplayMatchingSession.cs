using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>
    /// Owns order membership and acceptance order, retaining the supplied aggregates
    /// as before. Calls and aggregate mutations must be serialized by the caller;
    /// concurrent/reentrant modification during Advance/TryAdvance is unsupported.
    /// </summary>
    public sealed class ReplayMatchingSession
    {
        private readonly ReplayEngine engine;
        private readonly LimitOrderMatcher matcher;
        private readonly List<LimitOrder> acceptedOrders;

        public ReplayMatchingSession(IReadOnlyList<MarketTick> ticks,
            IReadOnlyList<LimitOrder> orders)
        {
            engine = new ReplayEngine(ticks);
            if (orders == null)
            {
                throw new ArgumentNullException(nameof(orders));
            }

            int count = orders.Count;
            acceptedOrders = new List<LimitOrder>(count);
            for (int index = 0; index < count; index++)
            {
                acceptedOrders.Add(orders[index]);
            }

            foreach (LimitOrder order in acceptedOrders)
            {
                if (order == null)
                {
                    throw new ArgumentException("Orders cannot contain null elements.",
                        nameof(orders));
                }
            }

            var orderIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (LimitOrder order in acceptedOrders)
            {
                if (!orderIds.Add(order.OrderId))
                {
                    throw new ArgumentException("Orders cannot contain duplicate IDs.",
                        nameof(orders));
                }
            }
            matcher = new LimitOrderMatcher();
        }

        public ReplayState State { get { return engine.State; } }
        public int TotalCount { get { return engine.TotalCount; } }
        public int EmittedCount { get { return engine.EmittedCount; } }
        public int RemainingCount { get { return engine.RemainingCount; } }
        public MarketTick Current { get { return engine.Current; } }
        public decimal SpeedMultiplier { get { return engine.SpeedMultiplier; } }
        public DateTimeOffset? VirtualTimeUtc { get { return engine.VirtualTimeUtc; } }

        public void Play() { engine.Play(); }
        public void Pause() { engine.Pause(); }
        public void SetSpeed(decimal speedMultiplier) { engine.SetSpeed(speedMultiplier); }

        /// <summary>
        /// Accepts a matchable Submitted order at the tail, without consuming ticks
        /// or filling it. IDs remain reserved for the entire session, even after
        /// fill/cancellation. Validation failures leave membership unchanged.
        /// Only Ready, Playing and Paused sessions accept submissions.
        ///
        /// Call only between public operations. The order can match only ticks not
        /// yet consumed by the engine, including a later input with the same timestamp.
        /// Advance processes its whole batch before returning: use TryAdvance when
        /// submissions must occur between individual ticks. Never replay an earlier
        /// batch to fill an order derived from that batch or a completed bar.
        /// </summary>
        public void SubmitLimitOrder(LimitOrder order)
        {
            if (order == null) throw new ArgumentNullException(nameof(order));
            if (State != ReplayState.Ready && State != ReplayState.Playing
                && State != ReplayState.Paused)
                throw new InvalidOperationException("Completed sessions cannot accept orders.");
            if (order.Status != OrderStatus.Submitted || order.RemainingQuantity <= 0L)
                throw new ArgumentException("Order must be a matchable Submitted limit order.",
                    nameof(order));
            foreach (LimitOrder accepted in acceptedOrders)
            {
                if (StringComparer.Ordinal.Equals(accepted.OrderId, order.OrderId))
                    throw new ArgumentException("Order ID is already accepted in this session.",
                        nameof(order));
            }

            acceptedOrders.Add(order);
        }

        public void CancelOrder(string orderId)
        {
            if (orderId == null)
            {
                throw new ArgumentNullException(nameof(orderId));
            }
            if (string.IsNullOrWhiteSpace(orderId))
            {
                throw new ArgumentException("Order ID cannot be empty or whitespace.",
                    nameof(orderId));
            }

            foreach (LimitOrder order in acceptedOrders)
            {
                if (StringComparer.Ordinal.Equals(order.OrderId, orderId))
                {
                    order.Cancel();
                    return;
                }
            }

            throw new ArgumentException("Order ID was not found.", nameof(orderId));
        }

        public ReplayMatchBatch Advance(TimeSpan elapsed)
        {
            IReadOnlyList<MarketTick> dueTicks = engine.Advance(elapsed);
            var executions = new List<OrderExecution>();
            foreach (MarketTick tick in dueTicks)
            {
                foreach (OrderExecution execution in matcher.Match(tick, acceptedOrders))
                {
                    executions.Add(execution);
                }
            }
            return new ReplayMatchBatch(dueTicks, executions);
        }

        public bool TryAdvance(out ReplayMatchBatch batch)
        {
            MarketTick tick;
            if (!engine.TryAdvance(out tick))
            {
                batch = null;
                return false;
            }

            batch = new ReplayMatchBatch(new[] { tick }, matcher.Match(tick, acceptedOrders));
            return true;
        }
    }
}
