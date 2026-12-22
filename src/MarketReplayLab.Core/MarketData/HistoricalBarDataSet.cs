using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Immutable, validated output of BarResampler. Sources use that common factory, not an unchecked
    /// constructor. Quality flags describe query clipping, not permission to conceal missing full buckets.
    /// Bar.Volume preserves the source's decimal units without conversion. BTC, quote-asset and contract
    /// units are not standardized in phase one. Source-produced datasets declare units in Provenance;
    /// no unit is inferred from Symbol. Pure resampling has no source evidence and leaves Provenance null.
    /// </summary>
    public sealed class HistoricalBarDataSet
    {
        internal HistoricalBarDataSet(string sourceId, HistoricalBarRequest request, TimeSpan baseInterval,
            DateTimeOffset loadedAtUtc, IEnumerable<Bar> bars, bool skippedLeading, bool skippedTrailing,
            HistoricalDataProvenance provenance = null)
        {
            SourceId = sourceId;
            Symbol = request.Symbol;
            BaseInterval = baseInterval;
            TargetInterval = request.TargetInterval;
            RequestedStartTimeUtc = request.StartTimeUtc;
            RequestedEndTimeUtc = request.EndTimeUtc;
            LoadedAtUtc = loadedAtUtc.ToUniversalTime();
            Bars = new List<Bar>(bars).AsReadOnly();
            SkippedLeadingPartialBucket = skippedLeading;
            SkippedTrailingPartialBucket = skippedTrailing;
            Provenance = provenance;
        }

        public HistoricalDataProvenance Provenance { get; }

        /// <summary>Source must supply the SHA of the exact successfully parsed bytes, including any BOM.</summary>
        public HistoricalBarDataSet WithRawSource(string fileName, string sha256, string volumeUnit)
        {
            return Copy(new HistoricalDataProvenance(this, HistoricalSourceKind.File, fileName, volumeUnit,
                sha256, HistoricalDigestBasis.RawSourceBytes));
        }

        public HistoricalBarDataSet WithCanonicalSource(string safeSourceName, string volumeUnit)
        {
            return Copy(new HistoricalDataProvenance(this, HistoricalSourceKind.Network, safeSourceName, volumeUnit,
                CanonicalBarDigest.Compute(this), HistoricalDigestBasis.CanonicalBars));
        }

        private HistoricalBarDataSet Copy(HistoricalDataProvenance provenance)
        {
            return new HistoricalBarDataSet(SourceId,
                new HistoricalBarRequest(Symbol, RequestedStartTimeUtc, RequestedEndTimeUtc, TargetInterval),
                BaseInterval, LoadedAtUtc, Bars, SkippedLeadingPartialBucket, SkippedTrailingPartialBucket, provenance);
        }

        public string SourceId { get; }
        public string Symbol { get; }
        public TimeSpan BaseInterval { get; }
        public TimeSpan TargetInterval { get; }
        public DateTimeOffset RequestedStartTimeUtc { get; }
        public DateTimeOffset RequestedEndTimeUtc { get; }
        public DateTimeOffset LoadedAtUtc { get; }
        public IReadOnlyList<Bar> Bars { get; }
        /// <summary>True if request start cuts a target bucket; no part of that bucket is returned.</summary>
        public bool SkippedLeadingPartialBucket { get; }
        /// <summary>True if request end cuts a target bucket. Both flags can refer to the same bucket.</summary>
        public bool SkippedTrailingPartialBucket { get; }
    }
}
