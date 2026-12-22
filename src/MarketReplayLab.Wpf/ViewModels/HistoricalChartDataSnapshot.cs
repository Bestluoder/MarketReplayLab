using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Wpf.ViewModels
{
    // View-only immutable union. Calendar data never masquerades as a fixed-duration dataset.
    internal sealed class HistoricalChartDataSnapshot
    {
        internal HistoricalChartDataSnapshot(HistoricalBarDataSet data)
        {
            if (data == null) throw new InvalidOperationException("Source returned no dataset.");
            FixedData = data; SourceId = data.SourceId; Symbol = data.Symbol;
            TargetInterval = BarInterval.Fixed(data.TargetInterval); BaseInterval = BarInterval.Fixed(data.BaseInterval);
            RequestedStartTimeUtc = data.RequestedStartTimeUtc; RequestedEndTimeUtc = data.RequestedEndTimeUtc;
            LoadedAtUtc = data.LoadedAtUtc; Bars = data.Bars; Provenance = data.Provenance;
            SkippedLeadingPartialBucket = data.SkippedLeadingPartialBucket; SkippedTrailingPartialBucket = data.SkippedTrailingPartialBucket;
        }
        internal HistoricalChartDataSnapshot(CalendarHistoricalBarDataSet data)
        {
            if (data == null) throw new InvalidOperationException("Source returned no dataset.");
            CalendarData = data;
            SourceId = data.SourceId; Symbol = data.Symbol; TargetInterval = data.TargetInterval; BaseInterval = data.BaseBarInterval;
            RequestedStartTimeUtc = data.RequestedStartTimeUtc; RequestedEndTimeUtc = data.RequestedEndTimeUtc;
            LoadedAtUtc = data.LoadedAtUtc; Bars = data.Bars; Provenance = data.Provenance;
            SkippedLeadingPartialBucket = data.SkippedLeadingPartialBucket; SkippedTrailingPartialBucket = data.SkippedTrailingPartialBucket;
        }
        internal HistoricalBarDataSet FixedData { get; }
        internal CalendarHistoricalBarDataSet CalendarData { get; }
        internal string SourceId { get; }
        internal string Symbol { get; }
        internal BarInterval TargetInterval { get; }
        internal BarInterval BaseInterval { get; }
        internal DateTimeOffset RequestedStartTimeUtc { get; }
        internal DateTimeOffset RequestedEndTimeUtc { get; }
        internal DateTimeOffset LoadedAtUtc { get; }
        internal IReadOnlyList<Bar> Bars { get; }
        internal HistoricalDataProvenance Provenance { get; }
        internal bool SkippedLeadingPartialBucket { get; }
        internal bool SkippedTrailingPartialBucket { get; }
    }

    internal sealed class HistoricalChartLoadRequest
    {
        internal HistoricalChartLoadRequest(string symbol, DateTimeOffset start, DateTimeOffset end, BarInterval interval)
        {
            if (interval == null) throw new ArgumentNullException(nameof(interval));
            if (interval.Kind == BarIntervalKind.Fixed)
            {
                Fixed = new HistoricalBarRequest(symbol, start, end, interval.FixedDuration.Value);
                Symbol = Fixed.Symbol; StartTimeUtc = Fixed.StartTimeUtc; EndTimeUtc = Fixed.EndTimeUtc;
            }
            else
            {
                Calendar = new CalendarHistoricalBarRequest(symbol, start, end, interval);
                Symbol = Calendar.Symbol; StartTimeUtc = Calendar.StartTimeUtc; EndTimeUtc = Calendar.EndTimeUtc;
            }
            TargetInterval = interval;
        }
        internal HistoricalBarRequest Fixed { get; }
        internal CalendarHistoricalBarRequest Calendar { get; }
        internal string Symbol { get; }
        internal DateTimeOffset StartTimeUtc { get; }
        internal DateTimeOffset EndTimeUtc { get; }
        internal BarInterval TargetInterval { get; }
    }
}
