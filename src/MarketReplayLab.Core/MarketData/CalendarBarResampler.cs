using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Fixed base Bars to UTC Monday weeks or calendar months. All input rows are validated before
    /// filtering. Every full requested bucket must be exactly tiled by consecutive fixed base Bars;
    /// a base Bar crossing a calendar edge cannot be split. Query-clipped buckets are omitted.
    /// No callbacks/state: invalid input, missing coverage or overflow cannot publish partial results.
    /// </summary>
    public sealed class CalendarBarResampler
    {
        /// <summary>Validate already-native complete calendar Bars, not synthetic fixed-duration Bars.</summary>
        public CalendarHistoricalBarDataSet AcceptNative(string sourceId, CalendarHistoricalBarRequest request,
            IReadOnlyList<Bar> bars, DateTimeOffset loadedAtUtc)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("Source ID cannot be blank.", nameof(sourceId));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            var interval = request.TargetInterval;
            if (!interval.IsAligned(request.StartTimeUtc) || !interval.IsAligned(request.EndTimeUtc))
                throw new ArgumentException("Native calendar range must be UTC bucket aligned.", nameof(request));
            var copy = new List<Bar>(bars);
            var expected = request.StartTimeUtc;
            foreach (var bar in copy)
            {
                if (bar == null || !StringComparer.Ordinal.Equals(bar.Symbol, request.Symbol)
                    || expected >= request.EndTimeUtc || bar.StartTimeUtc != expected
                    || bar.EndTimeUtc != interval.GetBucketEnd(expected))
                    throw new ArgumentException("Native calendar Bars must have exact consecutive UTC boundaries and requested symbol.", nameof(bars));
                expected = bar.EndTimeUtc;
            }
            if (expected != request.EndTimeUtc) throw new ArgumentException("Incomplete native calendar coverage.", nameof(bars));
            return new CalendarHistoricalBarDataSet(sourceId.Trim(), request, interval, loadedAtUtc, copy, false, false, null);
        }

        public CalendarHistoricalBarDataSet Resample(string sourceId, CalendarHistoricalBarRequest request,
            TimeSpan baseInterval, IReadOnlyList<Bar> bars, DateTimeOffset loadedAtUtc)
        {
            if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("Source ID cannot be blank.", nameof(sourceId));
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            if (baseInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(baseInterval));
            var input = new List<Bar>(bars);
            Bar previous = null;
            foreach (Bar bar in input)
            {
                if (bar == null) throw new ArgumentException("Bars cannot contain null.", nameof(bars));
                if (!StringComparer.Ordinal.Equals(bar.Symbol, request.Symbol))
                    throw new ArgumentException("Bars must match the requested symbol.", nameof(bars));
                if (bar.EndTimeUtc - bar.StartTimeUtc != baseInterval || bar.StartTimeUtc.Ticks % baseInterval.Ticks != 0)
                    throw new ArgumentException("Bars must have the declared fixed base duration and UTC grid alignment.", nameof(bars));
                if (previous != null && bar.StartTimeUtc < previous.EndTimeUtc)
                    throw new ArgumentException("Bars must be ordered, unique and non-overlapping.", nameof(bars));
                previous = bar;
            }

            BarInterval interval = request.TargetInterval;
            bool leading = !interval.IsAligned(request.StartTimeUtc), trailing = !interval.IsAligned(request.EndTimeUtc);
            var output = new List<Bar>();
            DateTimeOffset bucketStart = interval.GetBucketStart(request.StartTimeUtc);
            bool hasStart = !leading || interval.TryGetBucketEnd(request.StartTimeUtc, out bucketStart);
            DateTimeOffset fullEnd = interval.GetBucketStart(request.EndTimeUtc);
            if (hasStart && bucketStart < fullEnd)
            {
                int index = 0;
                while (index < input.Count && input[index].StartTimeUtc < bucketStart) index++;
                while (bucketStart < fullEnd)
                {
                    DateTimeOffset bucketEnd = interval.GetBucketEnd(bucketStart);
                    if (bucketStart.Ticks % baseInterval.Ticks != 0 || bucketEnd.Ticks % baseInterval.Ticks != 0)
                        throw new ArgumentException("Fixed base interval cannot exactly tile this calendar bucket.", nameof(baseInterval));
                    DateTimeOffset expected = bucketStart;
                    decimal open = 0m, high = 0m, low = 0m, close = 0m, volume = 0m;
                    while (expected < bucketEnd)
                    {
                        if (index >= input.Count || input[index].StartTimeUtc != expected || input[index].EndTimeUtc > bucketEnd)
                            throw new ArgumentException("Missing base Bars within a fully requested calendar bucket.", nameof(bars));
                        Bar bar = input[index++];
                        if (expected == bucketStart) { open = bar.Open; high = bar.High; low = bar.Low; }
                        high = Math.Max(high, bar.High); low = Math.Min(low, bar.Low); close = bar.Close;
                        volume = DecimalVolumeMath.Add(volume, bar.Volume);
                        expected = bar.EndTimeUtc;
                    }
                    output.Add(new Bar(request.Symbol, bucketStart, bucketEnd, open, high, low, close, volume));
                    bucketStart = bucketEnd;
                }
            }
            return new CalendarHistoricalBarDataSet(sourceId.Trim(), request, baseInterval, loadedAtUtc, output, leading, trailing);
        }
    }
}
