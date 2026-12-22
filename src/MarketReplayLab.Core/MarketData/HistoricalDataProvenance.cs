using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MarketReplayLab.Core.MarketData
{
    public enum HistoricalSourceKind { File, Network }
    public enum HistoricalDigestBasis { RawSourceBytes, CanonicalBars }

    /// <summary>Immutable source assertion and content integrity evidence, not a signed authenticity certificate.</summary>
    public sealed class HistoricalDataProvenance
    {
        internal HistoricalDataProvenance(HistoricalBarDataSet data, HistoricalSourceKind kind,
            string sourceName, string volumeUnit, string digest, HistoricalDigestBasis basis)
            : this(data.SourceId, data.Symbol, BarInterval.Fixed(data.TargetInterval), data.LoadedAtUtc,
                data.RequestedStartTimeUtc, data.RequestedEndTimeUtc, kind, sourceName, volumeUnit, digest, basis, "mrl-bars-v1") { }

        internal HistoricalDataProvenance(CalendarHistoricalBarDataSet data, HistoricalSourceKind kind,
            string sourceName, string volumeUnit, string digest, HistoricalDigestBasis basis)
            : this(data.SourceId, data.Symbol, data.TargetInterval, data.LoadedAtUtc,
                data.RequestedStartTimeUtc, data.RequestedEndTimeUtc, kind, sourceName, volumeUnit, digest, basis, "mrl-bars-v2") { }

        private HistoricalDataProvenance(string providerId, string symbol, BarInterval interval, DateTimeOffset retrieved,
            DateTimeOffset start, DateTimeOffset end, HistoricalSourceKind kind, string sourceName, string volumeUnit,
            string digest, HistoricalDigestBasis basis, string canonicalVersion)
        {
            if (string.IsNullOrWhiteSpace(sourceName) || sourceName.IndexOfAny(new[] { '/', '\\', ':', '?', '#' }) >= 0
                || sourceName.Any(char.IsControl))
                throw new ArgumentException("Use a safe leaf filename or provider description, never a path or URL.", nameof(sourceName));
            if (string.IsNullOrWhiteSpace(volumeUnit)) throw new ArgumentException("Volume units are required.", nameof(volumeUnit));
            if (providerId.Any(c => !char.IsLetterOrDigit(c) && c != '-' && c != '_' && c != '.'))
                throw new ArgumentException("Provider ID must be an identifier, not a path or URL.");
            if (digest == null || digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c)))
                throw new ArgumentException("Expected a SHA-256 hexadecimal digest.", nameof(digest));
            SourceKind = kind; ProviderId = providerId; SourceName = sourceName;
            RetrievedAtUtc = retrieved; Symbol = symbol; Interval = interval;
            RequestedStartTimeUtc = start; RequestedEndTimeUtc = end;
            VolumeUnit = volumeUnit; Sha256 = digest.ToLowerInvariant(); DigestBasis = basis;
            CanonicalVersion = basis == HistoricalDigestBasis.CanonicalBars ? canonicalVersion : null;
        }

        public HistoricalSourceKind SourceKind { get; }
        public string ProviderId { get; }
        public string SourceName { get; }
        public DateTimeOffset RetrievedAtUtc { get; }
        public string Symbol { get; }
        public BarInterval Interval { get; }
        /// <summary>Fixed compatibility accessor; calendar evidence must use Interval, never fake ticks.</summary>
        public TimeSpan Timeframe => Interval.FixedDuration
            ?? throw new InvalidOperationException("Calendar timeframe has no fixed duration; use Interval.");
        public DateTimeOffset RequestedStartTimeUtc { get; }
        public DateTimeOffset RequestedEndTimeUtc { get; }
        public string VolumeUnit { get; }
        public string Sha256 { get; }
        public HistoricalDigestBasis DigestBasis { get; }
        public string CanonicalVersion { get; }
    }

    /// <summary>
    /// mrl-bars-v1: UTF-8 without BOM; LF records, including the final LF; every CSV field quoted,
    /// embedded quotes doubled. First record: version, symbol, target interval in .NET ticks.
    /// Second record: fixed header below. Remaining records: Bars in validated dataset order.
    /// UTC times have seven fractional digits and Z. Decimals have no exponent, grouping or trailing
    /// fractional zeroes (up to 28 places). Provider, request bounds and retrieval time are NOT content.
    /// </summary>
    internal static class CanonicalBarDigest
    {
        internal static string Compute(HistoricalBarDataSet data)
        {
            var text = new StringBuilder();
            Row(text, "mrl-bars-v1", data.Symbol, data.TargetInterval.Ticks.ToString(CultureInfo.InvariantCulture));
            Row(text, "Symbol", "StartTimeUtc", "EndTimeUtc", "Open", "High", "Low", "Close", "Volume");
            foreach (var b in data.Bars)
                Row(text, b.Symbol, Time(b.StartTimeUtc), Time(b.EndTimeUtc), Number(b.Open), Number(b.High),
                    Number(b.Low), Number(b.Close), Number(b.Volume));
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(new UTF8Encoding(false, true).GetBytes(text.ToString())))
                    .Replace("-", "").ToLowerInvariant();
        }
        private static string Number(decimal value) { return value.ToString("0.############################", CultureInfo.InvariantCulture); }
        private static string Time(DateTimeOffset value) { return value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture); }
        private static void Row(StringBuilder text, params string[] fields)
        {
            text.Append(string.Join(",", fields.Select(f => "\"" + f.Replace("\"", "\"\"") + "\"")));
            text.Append('\n');
        }
    }
}
