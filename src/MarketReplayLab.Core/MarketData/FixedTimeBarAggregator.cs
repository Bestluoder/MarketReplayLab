using System;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Single-symbol, synchronous aggregation on a fixed UTC grid anchored at
    /// 0001-01-01T00:00:00Z. One-minute periods therefore align to whole UTC minutes.
    /// This is not an exchange-calendar or local-time/DST aggregator. Equal timestamps
    /// retain input order; missing intervals do not produce synthetic bars.
    /// </summary>
    public sealed class FixedTimeBarAggregator
    {
        private readonly string symbol;
        private readonly TimeSpan period;
        private Bar current;
        private DateTimeOffset? lastTimestampUtc;
        private bool finished;

        public FixedTimeBarAggregator(string symbol, TimeSpan period)
        {
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            string normalizedSymbol = symbol.Trim();
            if (normalizedSymbol.Length == 0)
                throw new ArgumentException("Symbol cannot be empty or whitespace.", nameof(symbol));
            if (period <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(period));
            this.symbol = normalizedSymbol.ToUpperInvariant();
            this.period = period;
        }

        /// <summary>
        /// Returns only the previous completed bar, or null. The triggering tick is
        /// already part of the next bar before this method returns. Future strategies
        /// may observe only completed bars: an order derived from this return value
        /// must never be matched retroactively against this same triggering tick.
        /// Rejected ticks leave the aggregate and last accepted timestamp unchanged.
        /// </summary>
        public Bar Add(MarketTick tick)
        {
            if (tick == null) throw new ArgumentNullException(nameof(tick));
            if (finished) throw new InvalidOperationException("The input stream has been flushed.");
            if (!StringComparer.Ordinal.Equals(symbol, tick.Symbol))
                throw new ArgumentException("Tick belongs to a different symbol.", nameof(tick));
            if (lastTimestampUtc.HasValue && tick.TimestampUtc < lastTimestampUtc.Value)
                throw new ArgumentException("Tick timestamp moves backwards.", nameof(tick));

            Bar completed = null;
            Bar next;
            if (current == null || tick.TimestampUtc >= current.EndTimeUtc)
            {
                // Validate the next interval before releasing the current bar.
                long timestampTicks = tick.TimestampUtc.Ticks;
                long startTicks = timestampTicks - timestampTicks % period.Ticks;
                if (period.Ticks > DateTimeOffset.MaxValue.Ticks - startTicks)
                    throw new ArgumentOutOfRangeException(nameof(tick),
                        "The bar end exceeds the representable UTC range.");
                var start = new DateTimeOffset(startTicks, TimeSpan.Zero);
                var end = new DateTimeOffset(startTicks + period.Ticks, TimeSpan.Zero);
                next = new Bar(symbol, start, end, tick.Price, tick.Price,
                    tick.Price, tick.Price, (decimal)tick.Volume);
                completed = current;
            }
            else
            {
                decimal volume = DecimalVolumeMath.Add(current.Volume, (decimal)tick.Volume);
                next = new Bar(symbol, current.StartTimeUtc, current.EndTimeUtc,
                    current.Open, Math.Max(current.High, tick.Price), Math.Min(current.Low, tick.Price),
                    tick.Price, volume);
            }

            current = next;
            lastTimestampUtc = tick.TimestampUtc;
            return completed;
        }

        /// <summary>
        /// Ends the stream, finalizing its last (possibly temporally incomplete) bar
        /// without inventing ticks or shortening its scheduled interval. The caller
        /// explicitly declares end-of-data; this does not claim the full interval was
        /// observed. Repeated calls return null. Further Add calls are rejected;
        /// create another aggregator for another stream. Flush does not create a
        /// future execution opportunity for a strategy at the end of its dataset.
        /// </summary>
        public Bar Flush()
        {
            if (finished) return null;
            Bar completed = current;
            current = null;
            finished = true;
            return completed;
        }
    }
}
