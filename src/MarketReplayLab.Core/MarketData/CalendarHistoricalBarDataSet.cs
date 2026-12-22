using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Calendar-only companion to the legacy fixed HistoricalBarRequest. Calendar source capabilities
    /// accept this request; fixed API and export contracts are not given invented TimeSpan values.
    /// </summary>
    public sealed class CalendarHistoricalBarRequest
    {
        public CalendarHistoricalBarRequest(string symbol, DateTimeOffset startTimeUtc, DateTimeOffset endTimeUtc,
            BarInterval targetInterval)
        {
            if (targetInterval == null) throw new ArgumentNullException(nameof(targetInterval));
            if (targetInterval.Kind == BarIntervalKind.Fixed)
                throw new ArgumentException("Use HistoricalBarRequest and BarResampler for fixed intervals.", nameof(targetInterval));
            if (symbol == null) throw new ArgumentNullException(nameof(symbol));
            if (string.IsNullOrWhiteSpace(symbol)) throw new ArgumentException("Symbol cannot be blank.", nameof(symbol));
            if (startTimeUtc >= endTimeUtc) throw new ArgumentException("Start must precede end.", nameof(endTimeUtc));
            Symbol = symbol.Trim().ToUpperInvariant();
            StartTimeUtc = startTimeUtc.ToUniversalTime(); EndTimeUtc = endTimeUtc.ToUniversalTime();
            TargetInterval = targetInterval;
        }
        public string Symbol { get; }
        public DateTimeOffset StartTimeUtc { get; }
        public DateTimeOffset EndTimeUtc { get; }
        public BarInterval TargetInterval { get; }
    }

    /// <summary>
    /// Owned immutable Core aggregation result; quality flags mean query clipping, never hidden gaps.
    /// Pure resampling has no provenance; sources attach immutable raw-byte or canonical-v2 evidence.
    /// It is deliberately not exportable
    /// through the legacy fixed HistoricalBarDataSet/ZIP schema. Volume retains source-defined units.
    /// </summary>
    public sealed class CalendarHistoricalBarDataSet
    {
        internal CalendarHistoricalBarDataSet(string sourceId, CalendarHistoricalBarRequest request,
            TimeSpan baseInterval, DateTimeOffset loadedAtUtc, IEnumerable<Bar> bars, bool leading, bool trailing)
            : this(sourceId, request, BarInterval.Fixed(baseInterval), loadedAtUtc, bars, leading, trailing, null) { }

        internal CalendarHistoricalBarDataSet(string sourceId, CalendarHistoricalBarRequest request,
            BarInterval baseInterval, DateTimeOffset loadedAtUtc, IEnumerable<Bar> bars, bool leading, bool trailing,
            HistoricalDataProvenance provenance)
        {
            SourceId = sourceId; Symbol = request.Symbol; TargetInterval = request.TargetInterval;
            BaseBarInterval = baseInterval; RequestedStartTimeUtc = request.StartTimeUtc; RequestedEndTimeUtc = request.EndTimeUtc;
            LoadedAtUtc = loadedAtUtc.ToUniversalTime(); Bars = new List<Bar>(bars).AsReadOnly();
            SkippedLeadingPartialBucket = leading; SkippedTrailingPartialBucket = trailing;
            Provenance = provenance;
        }
        public string SourceId { get; }
        public string Symbol { get; }
        /// <summary>Legacy fixed-base accessor. Native calendar sources have no fixed base duration.</summary>
        public TimeSpan BaseInterval => BaseBarInterval.FixedDuration
            ?? throw new InvalidOperationException("Calendar base has no fixed duration; use BaseBarInterval.");
        public BarInterval BaseBarInterval { get; }
        public BarInterval TargetInterval { get; }
        public DateTimeOffset RequestedStartTimeUtc { get; }
        public DateTimeOffset RequestedEndTimeUtc { get; }
        public DateTimeOffset LoadedAtUtc { get; }
        public IReadOnlyList<Bar> Bars { get; }
        public bool SkippedLeadingPartialBucket { get; }
        public bool SkippedTrailingPartialBucket { get; }
        public HistoricalDataProvenance Provenance { get; }

        public CalendarHistoricalBarDataSet WithRawSource(string fileName, string sha256, string volumeUnit)
            => Copy(new HistoricalDataProvenance(this, HistoricalSourceKind.File, fileName, volumeUnit, sha256, HistoricalDigestBasis.RawSourceBytes));

        public CalendarHistoricalBarDataSet WithCanonicalSource(string safeSourceName, string volumeUnit)
            => Copy(new HistoricalDataProvenance(this, HistoricalSourceKind.Network, safeSourceName, volumeUnit,
                CanonicalCalendarBarDigest.Compute(this, volumeUnit), HistoricalDigestBasis.CanonicalBars));

        private CalendarHistoricalBarDataSet Copy(HistoricalDataProvenance provenance)
            => new CalendarHistoricalBarDataSet(SourceId,
                new CalendarHistoricalBarRequest(Symbol, RequestedStartTimeUtc, RequestedEndTimeUtc, TargetInterval),
                BaseBarInterval, LoadedAtUtc, Bars, SkippedLeadingPartialBucket, SkippedTrailingPartialBucket, provenance);
    }
}
