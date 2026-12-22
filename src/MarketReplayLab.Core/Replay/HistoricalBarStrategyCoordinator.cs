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
    /// Completed OHLCV bars only; never invokes tick replay/matching. Exclusive, synchronous ownership
    /// of a fresh Portfolio and supplied strategy (Reset on construction). Do not mutate either externally.
    /// Full quantity executes at the next observed Bar Open regardless of volume; no liquidity model,
    /// cash reservation, execution deduplication, automatic liquidation or cross-component rollback.
    /// Execution costs are applied ONLY by the injected Portfolio's configured cost model.
    /// </summary>
    public sealed class HistoricalBarStrategyCoordinator
    {
        private readonly HistoricalBarStrategySettings settings;
        private readonly IStrategy strategy;
        private readonly LongOnlyPortfolio portfolio;
        private readonly string strategyId;
        private readonly List<HistoricalBarOrderResult> orderResults = new List<HistoricalBarOrderResult>();
        private Bar lastBar;
        private long orderSequence;
        private bool processing;

        public HistoricalBarStrategyCoordinator(HistoricalBarStrategySettings settings, IStrategy strategy, LongOnlyPortfolio portfolio)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (strategy == null) throw new ArgumentNullException(nameof(strategy));
            if (portfolio == null) throw new ArgumentNullException(nameof(portfolio));
            if (!StringComparer.Ordinal.Equals(settings.Symbol, strategy.Symbol))
                throw new ArgumentException("Strategy symbol does not match settings.", nameof(strategy));
            if (!StringComparer.Ordinal.Equals(settings.Symbol, portfolio.Symbol))
                throw new ArgumentException("Portfolio symbol does not match settings.", nameof(portfolio));
            if (string.IsNullOrWhiteSpace(strategy.Id) || strategy.Id != strategy.Id.Trim())
                throw new ArgumentException("Strategy needs a stable nonblank ID without outer whitespace.", nameof(strategy));
            if (portfolio.Transactions.Count != 0 || portfolio.Snapshot.LastMarketPrice.HasValue)
                throw new ArgumentException("Use a fresh Portfolio so this run owns the complete accounting timeline.", nameof(portfolio));
            this.settings = settings;
            this.strategy = strategy;
            this.portfolio = portfolio;
            strategyId = strategy.Id;
            OrderResults = orderResults.AsReadOnly();
            strategy.Reset();
        }

        public HistoricalBarPendingOrder PendingOrder { get; private set; }
        /// <summary>Read-only live history; every individual result is immutable.</summary>
        public IReadOnlyList<HistoricalBarOrderResult> OrderResults { get; }
        public long EventSequence { get; private set; }
        public bool IsCompleted { get; private set; }
        public bool IsFaulted => Failure != null;
        public Exception Failure { get; private set; }
        public HistoricalBarStrategyStepResult LastStepResult { get; private set; }

        public HistoricalBarStrategyStepResult ProcessBar(Bar bar)
        {
            EnsureAvailable();
            if (IsCompleted) throw new InvalidOperationException("This historical Bar run is completed.");
            // Validate before consuming a sequence, pending order, strategy state, or Portfolio input.
            if (bar == null) throw new ArgumentNullException(nameof(bar));
            if (!StringComparer.Ordinal.Equals(settings.Symbol, bar.Symbol))
                throw new ArgumentException("Bar symbol does not match settings.", nameof(bar));
            if (lastBar != null && bar.StartTimeUtc < lastBar.EndTimeUtc)
                throw new ArgumentException("Bars must be ordered, unique and non-overlapping.", nameof(bar));
            long sequence = checked(EventSequence + 1L);
            processing = true;
            EventSequence = sequence;
            lastBar = bar;
            string stage = "ExecuteOpen";
            HistoricalBarPendingOrder executing = PendingOrder;
            HistoricalBarOrderResult orderResult = null;
            OrderExecution execution = null;
            StrategyDecision decision = null;
            HistoricalBarPendingOrder newPending = null;
            try
            {
                if (executing != null)
                {
                    // Previous Bar End may equal this Start; sequence still strictly separates the events.
                    if (executing.CreatedEventSequence >= sequence)
                        throw new InvalidOperationException("An order cannot execute on its signal Bar.");
                    execution = new OrderExecution(executing.OrderId, executing.Symbol, executing.Side,
                        bar.Open, executing.Quantity, bar.StartTimeUtc);
                    stage = "BookExecution";
                    PortfolioTransaction transaction = portfolio.ApplyExecution(execution);
                    orderResult = new HistoricalBarOrderResult(executing, HistoricalBarOrderOutcome.Executed,
                        sequence, execution, transaction, null);
                    orderResults.Add(orderResult);
                    PendingOrder = null;
                }
                stage = "MarkToMarket";
                // Adapts price/time to the existing valuation input ONLY. No tick matching or Bar volume conversion.
                portfolio.MarkToMarket(new MarketTick(settings.Symbol, bar.EndTimeUtc, bar.Close, 0L));
                stage = "Strategy";
                decision = strategy.OnBarClosed(bar);
                ValidateDecision(decision, bar);
                stage = "QueueNextOpen";
                newPending = QueueDecision(decision, sequence);
                LastStepResult = Result(bar, orderResult, decision, newPending, null, null);
                return LastStepResult;
            }
            catch (Exception error)
            {
                Failure = error;
                if (executing != null && orderResult == null)
                {
                    orderResult = new HistoricalBarOrderResult(executing, HistoricalBarOrderOutcome.BookingFailed,
                        sequence, execution, null, error.Message);
                    orderResults.Add(orderResult);
                    // PendingOrder is retained as fault evidence, NEVER retried by this terminal run.
                }
                LastStepResult = Result(bar, orderResult, decision, newPending, stage, error.Message);
                throw new InvalidOperationException("Historical Bar strategy replay faulted at " + stage
                    + ". Successful bookings/marks and strategy state were NOT rolled back. Inspect LastStepResult; continuation is prohibited.", error);
            }
            finally { processing = false; }
        }

        /// <summary>
        /// Emits one terminal event, recording any final signal as unexecuted. No final strategy call,
        /// price update, forced liquidation, or fabricated next Bar. Repeated calls return the SAME result.
        /// </summary>
        public HistoricalBarStrategyStepResult Complete()
        {
            EnsureAvailable();
            if (IsCompleted) return LastStepResult;
            long sequence = checked(EventSequence + 1L);
            HistoricalBarOrderResult orderResult = PendingOrder == null ? null : new HistoricalBarOrderResult(
                PendingOrder, HistoricalBarOrderOutcome.UnexecutedNoNextBar, sequence, null, null,
                "Data ended without a next Bar Open.");
            if (orderResult != null) orderResults.Add(orderResult);
            PendingOrder = null;
            EventSequence = sequence;
            IsCompleted = true;
            LastStepResult = Result(null, orderResult, null, null, null, null);
            return LastStepResult;
        }

        private HistoricalBarPendingOrder QueueDecision(StrategyDecision decision, long sequence)
        {
            if (PendingOrder != null || decision.Kind == StrategyDecisionKind.Hold) return null;
            long position = portfolio.Snapshot.PositionQuantity;
            bool entering = decision.Kind == StrategyDecisionKind.EnterLong;
            if ((entering && position != 0L) || (!entering && position == 0L)) return null;
            long next = checked(orderSequence + 1L);
            var order = new HistoricalBarPendingOrder(strategyId + "-" + next.ToString(CultureInfo.InvariantCulture),
                entering ? OrderSide.Buy : OrderSide.Sell, entering ? settings.FixedOrderQuantity : position, decision, sequence);
            PendingOrder = order;
            orderSequence = next;
            return order;
        }
        private void ValidateDecision(StrategyDecision decision, Bar bar)
        {
            if (decision == null || !StringComparer.Ordinal.Equals(strategyId, decision.StrategyId)
                || !StringComparer.Ordinal.Equals(settings.Symbol, decision.Symbol)
                || decision.BarEndTimeUtc != bar.EndTimeUtc || decision.ReferencePrice != bar.Close
                || (decision.Kind != StrategyDecisionKind.Hold && decision.Kind != StrategyDecisionKind.EnterLong
                    && decision.Kind != StrategyDecisionKind.ExitLong))
                throw new InvalidOperationException("Strategy decision does not describe this completed Bar.");
        }
        private HistoricalBarStrategyStepResult Result(Bar bar, HistoricalBarOrderResult orderResult,
            StrategyDecision decision, HistoricalBarPendingOrder pending, string stage, string reason)
            => new HistoricalBarStrategyStepResult(bar, orderResult, decision, pending, portfolio.Snapshot,
                EventSequence, IsFaulted, IsCompleted, stage, reason);

        private void EnsureAvailable()
        {
            if (IsFaulted) throw new InvalidOperationException("Faulted historical Bar run cannot continue or complete.", Failure);
            if (processing) throw new InvalidOperationException("Concurrent/reentrant coordinator calls are unsupported.");
        }
    }
}
