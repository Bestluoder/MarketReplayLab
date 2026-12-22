using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Portfolios
{
    /// <summary>
    /// Single-symbol, single-currency cash ledger. Call synchronously, without concurrency or reentrancy.
    /// Executions and marks share nondecreasing UTC time; ties use call order. Executions update the
    /// market mark to their raw price, not the cost-adjusted price. Fees cannot borrow cash.
    /// OrderExecution has no execution ID: every accepted call is booked, with no duplicate detection.
    /// Rejecting a booking does not undo the matcher's already-created execution/order changes.
    /// </summary>
    public sealed class LongOnlyPortfolio
    {
        private readonly IExecutionCostModel costModel;
        private readonly List<PortfolioTransaction> transactions = new List<PortfolioTransaction>();
        private PortfolioSnapshot snapshot;
        private DateTimeOffset? lastInputTimeUtc;

        public LongOnlyPortfolio(string symbol, decimal initialCash, IExecutionCostModel costModel)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0) throw new ArgumentException("Symbol cannot be blank.", nameof(symbol));
            if (initialCash < 0m) throw new ArgumentOutOfRangeException(nameof(initialCash));
            if (costModel == null) throw new ArgumentNullException(nameof(costModel));
            Symbol = normalizedSymbol.ToUpperInvariant();
            this.costModel = costModel;
            snapshot = new PortfolioSnapshot(initialCash, initialCash, 0L, 0m, null, 0m, 0m);
            Transactions = transactions.AsReadOnly();
        }

        public string Symbol { get; }
        public PortfolioSnapshot Snapshot { get { return snapshot; } }
        /// <summary>Read-only live history; individual transactions never change.</summary>
        public IReadOnlyList<PortfolioTransaction> Transactions { get; }

        public PortfolioTransaction ApplyExecution(OrderExecution execution)
        {
            if (execution == null) throw new ArgumentNullException(nameof(execution));
            ValidateInput(execution.Symbol, execution.TimestampUtc);
            if (execution.ExecutedQuantity <= 0L || execution.ExecutionPrice <= 0m)
                throw new ArgumentOutOfRangeException(nameof(execution), "Quantity and price must be positive.");
            if (execution.Side != OrderSide.Buy && execution.Side != OrderSide.Sell)
                throw new ArgumentOutOfRangeException(nameof(execution), "Unknown execution side.");
            if (execution.Side == OrderSide.Sell && execution.ExecutedQuantity > snapshot.PositionQuantity)
                throw new InvalidOperationException("Cannot sell more than the long position.");

            ExecutionCost cost = costModel.Calculate(execution);
            if (cost == null) throw new InvalidOperationException("Cost model returned no cost.");

            // Stage all arithmetic (including valuation) and objects before committing any state.
            decimal cash;
            long quantity;
            decimal average;
            decimal realized = 0m;
            PortfolioSnapshot next;
            checked
            {
                decimal notional = cost.EffectivePrice * execution.ExecutedQuantity;
                if (execution.Side == OrderSide.Buy)
                {
                    decimal debit = notional + cost.Fee;
                    if (debit > snapshot.Cash) throw new InvalidOperationException("Insufficient cash for buy and fee.");
                    cash = snapshot.Cash - debit;
                    quantity = snapshot.PositionQuantity + execution.ExecutedQuantity;
                    average = (snapshot.AverageEntryPrice * snapshot.PositionQuantity + notional) / quantity;
                }
                else
                {
                    cash = snapshot.Cash + notional - cost.Fee;
                    if (cash < 0m) throw new InvalidOperationException("Insufficient cash for sell fee.");
                    quantity = snapshot.PositionQuantity - execution.ExecutedQuantity;
                    average = quantity == 0L ? 0m : snapshot.AverageEntryPrice;
                    realized = (cost.EffectivePrice - snapshot.AverageEntryPrice) * execution.ExecutedQuantity;
                }
                next = new PortfolioSnapshot(snapshot.InitialCash, cash, quantity, average,
                    execution.ExecutionPrice, snapshot.RealizedPnlGross + realized, snapshot.TotalFees + cost.Fee);
            }
            var transaction = new PortfolioTransaction(execution, cost, cash, quantity, realized);
            transactions.Add(transaction);
            snapshot = next;
            lastInputTimeUtc = execution.TimestampUtc.ToUniversalTime();
            return transaction;
        }

        public void MarkToMarket(MarketTick tick)
        {
            if (tick == null) throw new ArgumentNullException(nameof(tick));
            ValidateInput(tick.Symbol, tick.TimestampUtc);
            var next = new PortfolioSnapshot(snapshot.InitialCash, snapshot.Cash, snapshot.PositionQuantity,
                snapshot.AverageEntryPrice, tick.Price, snapshot.RealizedPnlGross, snapshot.TotalFees);
            snapshot = next;
            lastInputTimeUtc = tick.TimestampUtc.ToUniversalTime();
        }

        private void ValidateInput(string symbol, DateTimeOffset timestampUtc)
        {
            if (!StringComparer.Ordinal.Equals(Symbol, symbol))
                throw new ArgumentException("Input symbol does not match this portfolio.", nameof(symbol));
            if (lastInputTimeUtc.HasValue && timestampUtc < lastInputTimeUtc.Value)
                throw new ArgumentException("Input time cannot precede the last accepted execution or mark.", nameof(timestampUtc));
        }
    }
}
