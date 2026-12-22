using System;

namespace MarketReplayLab.Core.Replay
{
    public sealed class StrategyReplaySettings
    {
        public StrategyReplaySettings(string symbol, long entryQuantity, decimal buyLimitOffset,
            decimal sellLimitOffset, TimeSpan barPeriod)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0) throw new ArgumentException("Symbol cannot be blank.", nameof(symbol));
            if (entryQuantity <= 0L) throw new ArgumentOutOfRangeException(nameof(entryQuantity));
            if (buyLimitOffset < 0m) throw new ArgumentOutOfRangeException(nameof(buyLimitOffset));
            if (sellLimitOffset < 0m) throw new ArgumentOutOfRangeException(nameof(sellLimitOffset));
            if (barPeriod <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(barPeriod));
            Symbol = normalizedSymbol.ToUpperInvariant();
            EntryQuantity = entryQuantity;
            BuyLimitOffset = buyLimitOffset;
            SellLimitOffset = sellLimitOffset;
            BarPeriod = barPeriod;
        }

        public string Symbol { get; }
        public long EntryQuantity { get; }
        public decimal BuyLimitOffset { get; }
        public decimal SellLimitOffset { get; }
        public TimeSpan BarPeriod { get; }
    }
}
