using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Wpf.Charts
{
    /// <summary>Immutable viewport request. Does not filter or copy the dataset.</summary>
    public sealed class ChartDataRange
    {
        public ChartDataRange(DateTimeOffset start, DateTimeOffset end, BarInterval candleInterval = null)
        {
            if (start >= end) throw new ArgumentException("Empty chart range.");
            StartTimeUtc = start.ToUniversalTime(); EndTimeUtc = end.ToUniversalTime();
            CandleInterval = candleInterval;
        }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset EndTimeUtc { get; }
        public BarInterval CandleInterval { get; }
        internal bool TryLocate(IReadOnlyList<Bar> bars, out int first, out int count)
        {
            first = 0; count = 0;
            if (bars == null || bars.Count == 0) return false;
            while (first < bars.Count && bars[first].StartTimeUtc < StartTimeUtc) first++;
            if (first == bars.Count || bars[first].StartTimeUtc != StartTimeUtc) return false;
            var expected = StartTimeUtc;
            var interval = bars[first].EndTimeUtc - bars[first].StartTimeUtc;
            for (int i = first; i < bars.Count && expected < EndTimeUtc; i++)
            {
                if (bars[i].StartTimeUtc != expected || bars[i].EndTimeUtc > EndTimeUtc) return false;
                if (CandleInterval == null)
                {
                    if (bars[i].EndTimeUtc - bars[i].StartTimeUtc != interval) return false;
                }
                else
                {
                    DateTimeOffset bucketEnd;
                    if (!CandleInterval.IsAligned(expected) || !CandleInterval.TryGetBucketEnd(expected, out bucketEnd)
                        || bars[i].EndTimeUtc != bucketEnd) return false;
                }
                expected = bars[i].EndTimeUtc; count++;
            }
            return expected == EndTimeUtc;
        }
    }
}
