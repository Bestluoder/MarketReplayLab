using System;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>Immutable OHLCV for the half-open UTC interval [StartTimeUtc, EndTimeUtc).</summary>
    public sealed class Bar
    {
        public Bar(string symbol, DateTimeOffset startTimeUtc, DateTimeOffset endTimeUtc,
            decimal open, decimal high, decimal low, decimal close, decimal volume)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0)
                throw new ArgumentException("Symbol cannot be empty or whitespace.", nameof(symbol));
            DateTimeOffset start = startTimeUtc.ToUniversalTime();
            DateTimeOffset end = endTimeUtc.ToUniversalTime();
            if (start >= end)
                throw new ArgumentException("End must be later than start.", nameof(endTimeUtc));
            if (open <= 0m) throw new ArgumentOutOfRangeException(nameof(open));
            if (high <= 0m) throw new ArgumentOutOfRangeException(nameof(high));
            if (low <= 0m) throw new ArgumentOutOfRangeException(nameof(low));
            if (close <= 0m) throw new ArgumentOutOfRangeException(nameof(close));
            if (volume < 0m) throw new ArgumentOutOfRangeException(nameof(volume));
            if (high < low || high < open || high < close || low > open || low > close)
                throw new ArgumentException("Low and high must enclose open and close.");

            Symbol = normalizedSymbol.ToUpperInvariant();
            StartTimeUtc = start;
            EndTimeUtc = end;
            Open = open;
            High = high;
            Low = low;
            Close = close;
            Volume = volume;
        }

        public string Symbol { get; }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset EndTimeUtc { get; }
        public decimal Open { get; }
        public decimal High { get; }
        public decimal Low { get; }
        public decimal Close { get; }
        /// <summary>
        /// Nonnegative volume in the source's units, not necessarily BTC, quote assets or contracts.
        /// Units are not standardized yet; a future provider must declare its volume unit in metadata.
        /// This value is not an order quantity or permission to submit fractional orders.
        /// </summary>
        public decimal Volume { get; }
    }
}
