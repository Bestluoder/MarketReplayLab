using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Validates ALL base bars before filtering. Base and target grids are anchored at 0001-01-01 UTC,
    /// matching the tick aggregator; a day therefore starts at UTC midnight. No trading calendar/DST.
    /// Only target buckets wholly contained in the request are emitted. Every such bucket requires
    /// continuous base coverage, including the first/last full bucket and entirely absent buckets.
    /// Query-clipped buckets are flagged and omitted, never filled or relabelled as complete bars.
    /// </summary>
    public sealed class BarResampler
    {
        public HistoricalBarDataSet Resample(string sourceId, HistoricalBarRequest request, TimeSpan baseInterval,
            IReadOnlyList<Bar> bars, DateTimeOffset loadedAtUtc)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("Source ID cannot be blank.", nameof(sourceId));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            if (baseInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(baseInterval));
            long targetTicks = request.TargetInterval.Ticks;
            if (targetTicks % baseInterval.Ticks != 0L)
                throw new ArgumentException("Target interval must be an integer multiple of base interval.", nameof(request));

            var input = new List<Bar>(bars);
            Bar previous = null;
            foreach (Bar bar in input)
            {
                if (bar == null) throw new ArgumentException("Bars cannot contain null.", nameof(bars));
                if (!StringComparer.Ordinal.Equals(request.Symbol, bar.Symbol))
                    throw new ArgumentException("All bars must match the requested symbol.", nameof(bars));
                if (bar.EndTimeUtc - bar.StartTimeUtc != baseInterval)
                    throw new ArgumentException("All bars must have the declared base interval.", nameof(bars));
                if (bar.StartTimeUtc.Ticks % baseInterval.Ticks != 0L)
                    throw new ArgumentException("Base bars must align to the fixed UTC grid.", nameof(bars));
                if (previous != null && bar.StartTimeUtc < previous.EndTimeUtc)
                    throw new ArgumentException("Bars must be ordered, unique and non-overlapping.", nameof(bars));
                previous = bar;
            }

            long start = request.StartTimeUtc.Ticks;
            long end = request.EndTimeUtc.Ticks;
            long startRemainder = start % targetTicks;
            long endRemainder = end % targetTicks;
            bool skippedLeading = startRemainder != 0L;
            bool skippedTrailing = endRemainder != 0L;
            long distanceToStart = skippedLeading ? targetTicks - startRemainder : 0L;
            var output = new List<Bar>();
            // Avoid overflow even for TimeSpan.MaxValue or a query at DateTimeOffset.MaxValue.
            if (distanceToStart > end - start)
                return Result(sourceId, request, baseInterval, loadedAtUtc, output, skippedLeading, skippedTrailing);
            long fullStart = start + distanceToStart;
            long fullEnd = end - endRemainder;
            if (fullStart >= fullEnd)
                return Result(sourceId, request, baseInterval, loadedAtUtc, output, skippedLeading, skippedTrailing);

            long expected = fullStart;
            long bucketStart = fullStart;
            long bucketEnd = bucketStart + targetTicks; // <= fullEnd, so representable.
            decimal open = 0m, high = 0m, low = 0m, close = 0m;
            decimal volume = 0m;
            foreach (Bar bar in input)
            {
                if (bar.StartTimeUtc.Ticks < fullStart || bar.EndTimeUtc.Ticks > fullEnd) continue;
                if (bar.StartTimeUtc.Ticks != expected)
                    throw new ArgumentException("Missing base bars within a fully requested bucket.", nameof(bars));
                if (expected == bucketStart)
                {
                    open = bar.Open;
                    high = bar.High;
                    low = bar.Low;
                    volume = 0m;
                }
                high = Math.Max(high, bar.High);
                low = Math.Min(low, bar.Low);
                close = bar.Close;
                volume = DecimalVolumeMath.Add(volume, bar.Volume);
                expected = bar.EndTimeUtc.Ticks;
                if (expected == bucketEnd)
                {
                    output.Add(new Bar(request.Symbol, new DateTimeOffset(bucketStart, TimeSpan.Zero),
                        new DateTimeOffset(bucketEnd, TimeSpan.Zero), open, high, low, close, volume));
                    bucketStart = bucketEnd;
                    if (bucketStart < fullEnd) bucketEnd = bucketStart + targetTicks;
                }
            }
            if (expected != fullEnd)
                throw new ArgumentException("Missing base bars within a fully requested bucket.", nameof(bars));
            return Result(sourceId, request, baseInterval, loadedAtUtc, output, skippedLeading, skippedTrailing);
        }

        private static HistoricalBarDataSet Result(string sourceId, HistoricalBarRequest request,
            TimeSpan baseInterval, DateTimeOffset loadedAtUtc, List<Bar> bars, bool leading, bool trailing)
        {
            return new HistoricalBarDataSet(sourceId.Trim(), request, baseInterval, loadedAtUtc, bars, leading, trailing);
        }
    }
}
