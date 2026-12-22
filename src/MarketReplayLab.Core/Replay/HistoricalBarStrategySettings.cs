using System;

namespace MarketReplayLab.Core.Replay
{
    /// <summary>
    /// Long-only sizing. The coordinator separately receives the strategy and a fresh Portfolio;
    /// initial cash and the replaceable execution cost model are configured on that Portfolio only.
    /// There is deliberately no second cost model here that could disagree or apply costs twice.
    /// </summary>
    public sealed class HistoricalBarStrategySettings
    {
        public HistoricalBarStrategySettings(string symbol, long fixedOrderQuantity)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            if (string.IsNullOrWhiteSpace(symbol)) throw new ArgumentException("Symbol cannot be blank.", nameof(symbol));
            if (fixedOrderQuantity <= 0L) throw new ArgumentOutOfRangeException(nameof(fixedOrderQuantity));
            Symbol = symbol.Trim().ToUpperInvariant();
            FixedOrderQuantity = fixedOrderQuantity;
        }
        public string Symbol { get; }
        public long FixedOrderQuantity { get; }
    }
}
