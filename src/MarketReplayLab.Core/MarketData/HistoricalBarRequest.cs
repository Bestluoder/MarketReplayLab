using System;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>Single-symbol UTC half-open historical range, for a 24/7 fixed-time grid.</summary>
    public sealed class HistoricalBarRequest
    {
        public HistoricalBarRequest(string symbol, DateTimeOffset startTimeUtc, DateTimeOffset endTimeUtc,
            TimeSpan targetInterval)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            if (string.IsNullOrWhiteSpace(symbol)) throw new ArgumentException("Symbol cannot be blank.", nameof(symbol));
            if (startTimeUtc >= endTimeUtc) throw new ArgumentException("Start must precede end.", nameof(endTimeUtc));
            if (targetInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(targetInterval));
            Symbol = symbol.Trim().ToUpperInvariant();
            StartTimeUtc = startTimeUtc.ToUniversalTime();
            EndTimeUtc = endTimeUtc.ToUniversalTime();
            TargetInterval = targetInterval;
        }

        public string Symbol { get; }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset EndTimeUtc { get; }
        public TimeSpan TargetInterval { get; }
    }
}
