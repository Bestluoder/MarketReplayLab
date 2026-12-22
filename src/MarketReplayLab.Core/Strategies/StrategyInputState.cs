using System;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Strategies
{
    internal sealed class StrategyInputState
    {
        private DateTimeOffset? lastEndTimeUtc;

        internal StrategyInputState(string symbol)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            string normalized = symbol.Trim();
            if (normalized.Length == 0)
                throw new ArgumentException("Symbol cannot be empty or whitespace.", nameof(symbol));
            Symbol = normalized.ToUpperInvariant();
        }

        internal string Symbol { get; }
        internal bool HasHistory { get { return lastEndTimeUtc.HasValue; } }

        internal void Validate(Bar bar)
        {
            if (bar == null) throw new ArgumentNullException(nameof(bar));
            if (!StringComparer.Ordinal.Equals(Symbol, bar.Symbol))
                throw new ArgumentException("Bar belongs to a different symbol.", nameof(bar));
            if (lastEndTimeUtc.HasValue && bar.EndTimeUtc <= lastEndTimeUtc.Value)
                throw new ArgumentException("Bar end time must strictly increase.", nameof(bar));
        }

        internal void Commit(Bar bar) { lastEndTimeUtc = bar.EndTimeUtc; }
        internal void Reset() { lastEndTimeUtc = null; }
    }
}
