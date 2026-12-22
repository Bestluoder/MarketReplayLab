using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.Orders;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;

namespace MarketReplayLab.Core.Runs
{
    /// <summary>Immutable, descriptive evidence for one processed prefix; not a ranking or forecast.</summary>
    public sealed class HistoricalPerformance
    {
        internal HistoricalPerformance(decimal initial, decimal current, decimal netPnl, decimal drawdown,
            decimal drawdownPercent, int wins, int losses, int breakeven)
        {
            InitialEquity = initial; CurrentEquity = current; NetPnl = netPnl;
            TotalReturnPercent = checked((current - initial) / initial * 100m);
            MaximumDrawdown = drawdown; MaximumDrawdownPercent = drawdownPercent;
            WinningTrades = wins; LosingTrades = losses; BreakevenTrades = breakeven;
            ClosedTrades = checked(wins + losses + breakeven);
            WinRatePercent = ClosedTrades == 0 ? (decimal?)null : (decimal)wins / ClosedTrades * 100m;
        }
        public decimal InitialEquity { get; }
        public decimal CurrentEquity { get; }
        public decimal NetPnl { get; }
        public decimal TotalReturnPercent { get; }
        public decimal MaximumDrawdown { get; }
        /// <summary>Maximum percentage drawdown; its peak/trough need not be those of the maximum amount.</summary>
        public decimal MaximumDrawdownPercent { get; }
        public int ClosedTrades { get; }
        public int WinningTrades { get; }
        public int LosingTrades { get; }
        public int BreakevenTrades { get; }
        /// <summary>Null means no closed lifecycle, not zero percent.</summary>
        public decimal? WinRatePercent { get; }
    }

    public static class HistoricalPerformanceCalculator
    {
        public static HistoricalPerformance Calculate(HistoricalRunRecord run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            var result = Calculate(run.Identity.InitialCash, run.EquityHistory, run.Transactions.Select(s => s.Transaction));
            if (run.Portfolio.InitialCash != result.InitialEquity || run.Portfolio.Equity != result.CurrentEquity || run.Portfolio.NetPnl != result.NetPnl)
                throw new ArgumentException("Final account does not match the processed history.", nameof(run));
            return result;
        }

        /// <summary>Use existing immutable step evidence, excluding the Complete event from equity history.</summary>
        public static HistoricalPerformance FromSteps(decimal initialCash, IEnumerable<HistoricalBarStrategyStepResult> steps)
        {
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            var copy = steps.ToList();
            long previous = 0; bool ended = false;
            foreach (var step in copy)
            {
                if (step == null || step.EventSequence <= previous || ended)
                    throw new ArgumentException("Steps must be ordered and cannot follow a terminal event.", nameof(steps));
                previous = step.EventSequence; ended = step.IsCompleted || step.IsFaulted;
            }
            return Calculate(initialCash, HistoricalEquityPoint.FromSteps(copy),
                copy.Where(s => s.Transaction != null).Select(s => s.Transaction));
        }

        /// <summary>
        /// Pure calculation; snapshots are copied before validation and never sorted or mutated.
        /// Transactions at a Bar end belong to the next observed Bar, not the preceding equity point.
        /// Only successful transactions count; a Faulted point retains its last committed valuation.
        /// </summary>
        public static HistoricalPerformance Calculate(decimal initialCash, IEnumerable<HistoricalEquityPoint> equityHistory,
            IEnumerable<PortfolioTransaction> transactions)
        {
            if (initialCash <= 0m) throw new ArgumentOutOfRangeException(nameof(initialCash));
            if (equityHistory == null) throw new ArgumentNullException(nameof(equityHistory));
            if (transactions == null) throw new ArgumentNullException(nameof(transactions));
            var points = equityHistory.ToList(); var trades = transactions.ToList();
            long sequence = 0; DateTimeOffset? previousEnd = null; bool faulted = false;
            foreach (var point in points)
            {
                if (point == null || point.Portfolio == null || point.EventSequence <= sequence || faulted
                    || (previousEnd.HasValue && point.BarEndTimeUtc <= previousEnd.Value))
                    throw new ArgumentException("Equity points must be ordered, unique and end at a fault.", nameof(equityHistory));
                var p = point.Portfolio;
                if (p.InitialCash != initialCash || p.Cash < 0m || p.PositionQuantity < 0 || p.TotalFees < 0m
                    || p.AverageEntryPrice < 0m || p.Equity < 0m
                    || (p.PositionQuantity == 0 && p.AverageEntryPrice != 0m)
                    || (p.PositionQuantity > 0 && (p.AverageEntryPrice <= 0m || !p.LastMarketPrice.HasValue || p.LastMarketPrice.Value <= 0m)))
                    throw new ArgumentException("Invalid account valuation.", nameof(equityHistory));
                sequence = point.EventSequence; previousEnd = point.BarEndTimeUtc; faulted = point.IsFaulted;
            }
            DateTimeOffset? previousTime = null; string symbol = null;
            foreach (var t in trades)
            {
                if (t == null || string.IsNullOrWhiteSpace(t.OrderId) || string.IsNullOrWhiteSpace(t.Symbol)
                    || (symbol != null && !StringComparer.Ordinal.Equals(symbol, t.Symbol))
                    || (previousTime.HasValue && t.ExecutionTimeUtc < previousTime.Value)
                    || (t.Side != OrderSide.Buy && t.Side != OrderSide.Sell) || t.Quantity <= 0L
                    || t.ExecutionPrice <= 0m || t.EffectivePrice <= 0m || t.Fee < 0m || t.PositionAfter < 0L || t.CashAfter < 0m)
                    throw new ArgumentException("Invalid or unordered transaction.", nameof(transactions));
                previousTime = t.ExecutionTimeUtc; symbol = t.Symbol;
            }

            decimal peak = initialCash, maxDrawdown = 0m, maxPercent = 0m, current = initialCash, netPnl = 0m;
            decimal cash = initialCash, fees = 0m, gross = 0m, lifecycleNet = 0m;
            long position = 0L; int index = 0, wins = 0, losses = 0, breakeven = 0;
            checked
            {
                foreach (var point in points)
                {
                    while (index < trades.Count && trades[index].ExecutionTimeUtc < point.BarEndTimeUtc)
                    {
                        var t = trades[index++];
                        // Validate accounting continuity, not a second matching/cost/average-price implementation.
                        if (t.Side == OrderSide.Sell && t.Quantity > position)
                            throw new ArgumentException("Sell exceeds the open long position.", nameof(transactions));
                        if (t.Side == OrderSide.Buy && t.RealizedPnlGross != 0m)
                            throw new ArgumentException("A buy cannot realize long-only PnL.", nameof(transactions));
                        position = t.Side == OrderSide.Buy ? position + t.Quantity : position - t.Quantity;
                        cash = t.Side == OrderSide.Buy ? cash - t.EffectivePrice * t.Quantity - t.Fee : cash + t.EffectivePrice * t.Quantity - t.Fee;
                        if (position != t.PositionAfter || cash != t.CashAfter)
                            throw new ArgumentException("Transaction cash/position is inconsistent.", nameof(transactions));
                        fees += t.Fee; gross += t.RealizedPnlGross;
                        lifecycleNet += t.RealizedPnlGross - t.Fee;
                        if (position == 0L)
                        {
                            if (lifecycleNet > 0m) wins++; else if (lifecycleNet < 0m) losses++; else breakeven++;
                            lifecycleNet = 0m;
                        }
                    }
                    var p = point.Portfolio;
                    if (p.Cash != cash || p.PositionQuantity != position || p.TotalFees != fees || p.RealizedPnlGross != gross)
                        throw new ArgumentException("Equity account does not match booked transactions.", nameof(equityHistory));
                    current = p.Equity; netPnl = p.NetPnl;
                    peak = Math.Max(peak, current);
                    decimal drawdown = peak - current;
                    maxDrawdown = Math.Max(maxDrawdown, drawdown);
                    maxPercent = Math.Max(maxPercent, drawdown / peak * 100m);
                }
                if (index != trades.Count) throw new ArgumentException("Transaction has no processed equity point.", nameof(transactions));
                return new HistoricalPerformance(initialCash, current, netPnl, maxDrawdown, maxPercent, wins, losses, breakeven);
            }
        }
    }
}
