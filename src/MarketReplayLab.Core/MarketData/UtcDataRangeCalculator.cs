using System;

namespace MarketReplayLab.Core.MarketData
{
    public enum DataRangePreset { OneDay, FiveDays, OneMonth, ThreeMonths, SixMonths, YearToDate, OneYear, FiveYears, All }

    public sealed class UtcDataRange
    {
        internal UtcDataRange(DateTimeOffset start, DateTimeOffset end, long count)
        { StartTimeUtc = start; EndTimeUtc = end; EstimatedBars = count; }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset EndTimeUtc { get; }
        public long EstimatedBars { get; }
        public bool IsLargeRequest => EstimatedBars >= UtcDataRangeCalculator.LargeRequestThreshold;
    }

    /// <summary>Query estimates, not a promise of provider coverage. Range presets and candle intervals are independent.</summary>
    public static class UtcDataRangeCalculator
    {
        public const long LargeRequestThreshold = 100000;
        public static UtcDataRange Calculate(DataRangePreset preset, DateTimeOffset anchor, BarInterval interval)
        {
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            if (interval.Kind == BarIntervalKind.Fixed) return Calculate(preset, anchor, interval.FixedDuration.Value);
            anchor = anchor.ToUniversalTime();
            DateTimeOffset start = PresetStart(preset, anchor);
            DateTimeOffset end = interval.GetBucketStart(anchor);
            start = interval.GetBucketStart(start);
            // A short preset still requests one fully completed calendar candle, never a future bucket.
            if (start == end && (preset == DataRangePreset.OneDay || preset == DataRangePreset.FiveDays))
                start = interval.Kind == BarIntervalKind.UtcMonth ? end.AddMonths(-1) : end.AddDays(-7);
            return Estimate(start, end, interval);
        }
        public static UtcDataRange Estimate(DateTimeOffset start, DateTimeOffset end, BarInterval interval)
        {
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            if (interval.Kind == BarIntervalKind.Fixed) return Estimate(start, end, interval.FixedDuration.Value);
            start = start.ToUniversalTime(); end = end.ToUniversalTime();
            if (start >= end) throw new ArgumentException("Start UTC must precede End UTC.");
            if (!interval.IsAligned(start) || !interval.IsAligned(end))
                throw new ArgumentException("Query bounds must align to the selected UTC Monday/month-start candle interval.");
            return new UtcDataRange(start, end, interval.CountCompleteBuckets(start, end));
        }
        // All can narrow to full calendar buckets inside known loaded coverage, but never invent history.
        public static UtcDataRange CompleteCoverage(DateTimeOffset start, DateTimeOffset end, BarInterval interval)
        {
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            if (interval.Kind == BarIntervalKind.Fixed) return Estimate(start, end, interval.FixedDuration.Value);
            start = start.ToUniversalTime(); end = end.ToUniversalTime();
            var floor = interval.GetBucketStart(start);
            if (floor < start) start = interval.GetBucketEnd(floor);
            return Estimate(start, interval.GetBucketStart(end), interval);
        }
        public static UtcDataRange Calculate(DataRangePreset preset, DateTimeOffset anchor, TimeSpan interval)
        {
            if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
            anchor = anchor.ToUniversalTime();
            return Estimate(Floor(PresetStart(preset, anchor), interval), Floor(anchor, interval), interval);
        }
        private static DateTimeOffset PresetStart(DataRangePreset preset, DateTimeOffset anchor)
        {
            DateTimeOffset start;
            switch (preset)
            {
                case DataRangePreset.OneDay: start = anchor.AddDays(-1); break;
                case DataRangePreset.FiveDays: start = anchor.AddDays(-5); break;
                case DataRangePreset.OneMonth: start = anchor.AddMonths(-1); break;
                case DataRangePreset.ThreeMonths: start = anchor.AddMonths(-3); break;
                case DataRangePreset.SixMonths: start = anchor.AddMonths(-6); break;
                case DataRangePreset.YearToDate: start = new DateTimeOffset(anchor.Year, 1, 1, 0, 0, 0, TimeSpan.Zero); break;
                case DataRangePreset.OneYear: start = anchor.AddYears(-1); break;
                case DataRangePreset.FiveYears: start = anchor.AddYears(-5); break;
                default: throw new ArgumentException("All requires actual loaded coverage; unknown presets are not supported.", nameof(preset));
            }
            return start;
        }
        public static UtcDataRange Estimate(DateTimeOffset start, DateTimeOffset end, TimeSpan interval)
        {
            if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
            start = start.ToUniversalTime(); end = end.ToUniversalTime();
            if (start >= end) throw new ArgumentException("Start UTC must precede End UTC.");
            if (start.Ticks % interval.Ticks != 0 || end.Ticks % interval.Ticks != 0)
                throw new ArgumentException("Query bounds must align to the selected candle interval; edit bounds or select a data range.");
            long count = checked((end.Ticks - start.Ticks) / interval.Ticks);
            return new UtcDataRange(start, end, count);
        }
        private static DateTimeOffset Floor(DateTimeOffset value, TimeSpan interval)
            => new DateTimeOffset(value.Ticks - value.Ticks % interval.Ticks, TimeSpan.Zero);
    }
}
