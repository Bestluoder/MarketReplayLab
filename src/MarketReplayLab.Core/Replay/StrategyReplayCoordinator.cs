using System;
using System.Collections.Generic;
using System.Globalization;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>
    /// Manual single-tick orchestration. Owns a private, initially empty session and a fresh aggregator.
    /// Takes exclusive use of the supplied strategy (Reset once on construction) and portfolio;
    /// callers must not mutate them or call concurrently/reentrantly during this run.
    /// No cash reservation, execution deduplication, automatic liquidation, or rollback across components.
    /// Faults are terminal: inspect Failure/LastStepResult, then create a new run rather than retrying a tick.
    /// </summary>
    public sealed class StrategyReplayCoordinator
    {
        private readonly ReplayMatchingSession session;
        private readonly FixedTimeBarAggregator aggregator;
        private readonly IStrategy strategy;
        private readonly LongOnlyPortfolio portfolio;
        private readonly StrategyReplaySettings settings;
        private readonly string strategyId;
        private LimitOrder activeOrder;
        private long orderSequence;
        private bool flushed;
        private bool stepping;

        public StrategyReplayCoordinator(IReadOnlyList<MarketTick> ticks, StrategyReplaySettings settings,
            IStrategy strategy, LongOnlyPortfolio portfolio)
        {
            if (ticks == null) throw new ArgumentNullException(nameof(ticks));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (strategy == null) throw new ArgumentNullException(nameof(strategy));
            if (portfolio == null) throw new ArgumentNullException(nameof(portfolio));
            if (!StringComparer.Ordinal.Equals(settings.Symbol, strategy.Symbol))
                throw new ArgumentException("Strategy symbol does not match settings.", nameof(strategy));
            if (!StringComparer.Ordinal.Equals(settings.Symbol, portfolio.Symbol))
                throw new ArgumentException("Portfolio symbol does not match settings.", nameof(portfolio));
            strategyId = strategy.Id;
            if (string.IsNullOrWhiteSpace(strategyId) || strategyId != strategyId.Trim())
                throw new ArgumentException("Strategy must have a stable nonblank ID without outer whitespace.", nameof(strategy));
            var ownedTicks = new List<MarketTick>(ticks);
            foreach (MarketTick tick in ownedTicks)
            {
                if (tick == null || !StringComparer.Ordinal.Equals(settings.Symbol, tick.Symbol))
                    throw new ArgumentException("All ticks must belong to the configured symbol.", nameof(ticks));
            }
            session = new ReplayMatchingSession(ownedTicks, new LimitOrder[0]);
            aggregator = new FixedTimeBarAggregator(settings.Symbol, settings.BarPeriod);
            this.strategy = strategy;
            this.portfolio = portfolio;
            this.settings = settings;
            strategy.Reset();
        }

        public bool IsCompleted { get { return session.State == ReplayState.Completed; } }
        public bool IsFaulted { get { return Failure != null; } }
        public Exception Failure { get; private set; }
        public StrategyReplayStepResult LastStepResult { get; private set; }

        /// <summary>Enables manual stepping; starts no timer and consumes no tick.</summary>
        public void Start()
        {
            EnsureAvailable();
            session.Play();
        }

        /// <summary>
        /// Processes at most one tick, exclusively using Session.TryAdvance. New orders are submitted
        /// after matching, so even a later input with equal timestamp is eligible but this input is not.
        /// Returns false before Start or after exhaustion. Faults throw and retain the partial audit.
        /// </summary>
        public bool TryStep(out StrategyReplayStepResult result)
        {
            result = null;
            EnsureAvailable();
            stepping = true;
            ReplayMatchBatch batch = null;
            MarketTick tick = null;
            var booked = new List<PortfolioTransaction>();
            var bars = new List<Bar>();
            var decisions = new List<StrategyDecision>();
            var submitted = new List<StrategyReplayOrder>();
            string stage = "Match";
            int previouslyEmitted = session.EmittedCount;
            try
            {
                if (!session.TryAdvance(out batch))
                {
                    // Empty input has no last tick on which to flush; no bar can exist here.
                    if (IsCompleted && !flushed)
                    {
                        aggregator.Flush();
                        flushed = true;
                    }
                    return false;
                }
                tick = batch.MarketTicks[0];
                stage = "BookExecutions";
                foreach (OrderExecution execution in batch.Executions)
                    booked.Add(portfolio.ApplyExecution(execution));
                stage = "MarkToMarket";
                portfolio.MarkToMarket(tick);
                stage = "Aggregate";
                ProcessBar(aggregator.Add(tick), tick, bars, decisions, submitted, ref stage);
                if (IsCompleted && !flushed)
                {
                    stage = "Flush";
                    Bar finalBar = aggregator.Flush();
                    flushed = true;
                    ProcessBar(finalBar, tick, bars, decisions, submitted, ref stage);
                }
                result = new StrategyReplayStepResult(tick, batch.Executions, booked, bars, decisions,
                    submitted, portfolio.Snapshot, IsCompleted, null);
                LastStepResult = result;
                return true;
            }
            catch (Exception error)
            {
                Failure = error;
                if (tick == null && session.EmittedCount > previouslyEmitted) tick = session.Current;
                LastStepResult = new StrategyReplayStepResult(tick,
                    batch == null ? (IEnumerable<OrderExecution>)new OrderExecution[0] : batch.Executions,
                    booked, bars, decisions, submitted, portfolio.Snapshot, IsCompleted, stage);
                throw new InvalidOperationException("Strategy replay stopped at " + stage
                    + ". The consumed tick, matched orders and successful bookings were NOT rolled back."
                    + " Inspect LastStepResult; this coordinator cannot continue.", error);
            }
            finally
            {
                stepping = false;
            }
        }

        private void ProcessBar(Bar bar, MarketTick tick, List<Bar> bars, List<StrategyDecision> decisions,
            List<StrategyReplayOrder> submitted, ref string stage)
        {
            if (bar == null) return;
            bars.Add(bar);
            stage = "Strategy";
            StrategyDecision decision = strategy.OnBarClosed(bar);
            if (decision == null) throw new InvalidOperationException("Strategy returned no decision.");
            decisions.Add(decision);
            if (!StringComparer.Ordinal.Equals(strategyId, decision.StrategyId)
                || !StringComparer.Ordinal.Equals(settings.Symbol, decision.Symbol)
                || decision.BarEndTimeUtc != bar.EndTimeUtc || decision.ReferencePrice != bar.Close
                || (decision.Kind != StrategyDecisionKind.Hold && decision.Kind != StrategyDecisionKind.EnterLong
                    && decision.Kind != StrategyDecisionKind.ExitLong))
                throw new InvalidOperationException("Strategy decision does not describe the completed bar.");

            // Suppress ALL signals from the last tick (including boundary completion and EOF flush).
            if (IsCompleted || decision.Kind == StrategyDecisionKind.Hold) return;
            if (activeOrder != null && (activeOrder.Status == OrderStatus.Submitted
                || activeOrder.Status == OrderStatus.PartiallyFilled)) return;

            long position = portfolio.Snapshot.PositionQuantity;
            if (decision.Kind == StrategyDecisionKind.EnterLong && position != 0L) return;
            if (decision.Kind == StrategyDecisionKind.ExitLong && position == 0L) return;
            stage = "SubmitOrder";
            bool entering = decision.Kind == StrategyDecisionKind.EnterLong;
            decimal limit = entering
                ? checked(decision.ReferencePrice + settings.BuyLimitOffset)
                : checked(decision.ReferencePrice - settings.SellLimitOffset);
            if (limit <= 0m) throw new InvalidOperationException("Strategy limit price must be positive.");
            long nextSequence = checked(orderSequence + 1L);
            string id = strategyId + "-" + nextSequence.ToString(CultureInfo.InvariantCulture);
            var order = new LimitOrder(id, settings.Symbol, entering ? OrderSide.Buy : OrderSide.Sell,
                limit, entering ? settings.EntryQuantity : position);
            session.SubmitLimitOrder(order);
            activeOrder = order;
            orderSequence = nextSequence;
            submitted.Add(new StrategyReplayOrder(order, tick.TimestampUtc));
        }

        private void EnsureAvailable()
        {
            if (IsFaulted) throw new InvalidOperationException("This coordinator is faulted and cannot continue.", Failure);
            if (stepping) throw new InvalidOperationException("Reentrant replay calls are not supported.");
        }
    }
}
