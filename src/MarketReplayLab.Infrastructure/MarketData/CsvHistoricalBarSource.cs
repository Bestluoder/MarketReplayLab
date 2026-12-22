using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Runs;

namespace MarketReplayLab.Infrastructure.MarketData
{
    /// <summary>
    /// Strict UTF-8 (optional UTF-8 BOM), exact header, eight unquoted invariant fields.
    /// Times require ISO seconds with Z or an explicit offset and optional 1-7 fractional digits.
    /// Infers base interval from the first row; a header-only file cannot declare an interval and fails.
    /// Reads and validates the whole file, including rows outside the request, before resampling.
    /// </summary>
    public sealed class CsvHistoricalBarSource : IHistoricalBarSource, IHistoricalBarProvenance, ICalendarHistoricalBarSource
    {
        private const string Header = "StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume";
        private static readonly string[] TimeFormats =
        {
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:sszzz",
            "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss'Z'"
        };
        private static readonly string[] PriceNames = { "Open", "High", "Low", "Close" };
        private readonly string path;
        private readonly Func<DateTimeOffset> utcNow;

        public CsvHistoricalBarSource(string path, string sourceId, Func<DateTimeOffset> utcNow = null)
        {
            if (path == null) throw new ArgumentNullException(nameof(path));
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Path cannot be blank.", nameof(path));
            if (string.IsNullOrWhiteSpace(sourceId)) throw new ArgumentException("Source ID cannot be blank.", nameof(sourceId));
            this.path = path;
            SourceId = sourceId.Trim();
            this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        public string SourceId { get; }
        public HistoricalSourceIdentity LoadedSource { get; private set; }

        public HistoricalBarDataSet Load(HistoricalBarRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            TimeSpan baseInterval;
            HistoricalSourceIdentity identity;
            var bars = ReadBars(request.Symbol, CancellationToken.None, out baseInterval, out identity);
            var result = new BarResampler().Resample(SourceId, request, baseInterval, bars, utcNow());
            result = result.WithRawSource(identity.FileName, identity.Sha256, "CSV source-defined units");
            LoadedSource = identity;
            return result;
        }

        public CalendarHistoricalBarDataSet LoadCalendar(CalendarHistoricalBarRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request == null) throw new ArgumentNullException(nameof(request));
            TimeSpan baseInterval;
            HistoricalSourceIdentity identity;
            var bars = ReadBars(request.Symbol, cancellationToken, out baseInterval, out identity);
            var result = new CalendarBarResampler().Resample(SourceId, request, baseInterval, bars, utcNow());
            cancellationToken.ThrowIfCancellationRequested();
            result = result.WithRawSource(identity.FileName, identity.Sha256, "CSV source-defined units");
            cancellationToken.ThrowIfCancellationRequested();
            LoadedSource = identity;
            return result;
        }

        private List<Bar> ReadBars(string symbol, CancellationToken token, out TimeSpan baseInterval, out HistoricalSourceIdentity identity)
        {
            token.ThrowIfCancellationRequested();
            string text;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                token.ThrowIfCancellationRequested();
                int skip = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                text = new UTF8Encoding(false, true).GetString(bytes, skip, bytes.Length - skip);
                using (var sha = SHA256.Create())
                    identity = new HistoricalSourceIdentity(Path.GetFileName(path), BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant());
            }
            catch (DecoderFallbackException error)
            {
                throw Error(1, "Encoding", "Input must be strict UTF-8, not UTF-16/UTF-32 or invalid bytes.", error);
            }

            var bars = new List<Bar>();
            baseInterval = TimeSpan.Zero;
            using (var reader = new StringReader(text))
            {
                if (!StringComparer.Ordinal.Equals(reader.ReadLine(), Header))
                    throw Error(1, "Header", "Expected exact historical Bar header in UTF-8.");
                string line;
                int lineNumber = 1;
                Bar previous = null;
                while ((line = reader.ReadLine()) != null)
                {
                    token.ThrowIfCancellationRequested();
                    lineNumber++;
                    Bar bar = Parse(line, lineNumber);
                    if (!StringComparer.Ordinal.Equals(symbol, bar.Symbol))
                        throw Error(lineNumber, "Symbol", "Symbol does not match the request.");
                    TimeSpan interval = bar.EndTimeUtc - bar.StartTimeUtc;
                    if (previous == null) baseInterval = interval;
                    if (interval != baseInterval)
                        throw Error(lineNumber, "EndTimeUtc", "Every row must have the same base interval.");
                    if (previous != null && bar.StartTimeUtc < previous.EndTimeUtc)
                        throw Error(lineNumber, "StartTimeUtc", "Duplicate, backward or overlapping Bar.");
                    if (bar.StartTimeUtc.Ticks % baseInterval.Ticks != 0L)
                        throw Error(lineNumber, "StartTimeUtc", "Base Bar must align to the fixed UTC grid.");
                    bars.Add(bar);
                    previous = bar;
                }
            }
            if (bars.Count == 0) throw Error(2, "Row", "At least one row is required to determine the base interval.");
            token.ThrowIfCancellationRequested();
            return bars;
        }

        private static Bar Parse(string line, int lineNumber)
        {
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("#", StringComparison.Ordinal)
                || line.IndexOf('"') >= 0)
                throw Error(lineNumber, "Row", "Blank, comment and quoted rows are not supported.");
            string[] fields = line.Split(',');
            if (fields.Length != 8) throw Error(lineNumber, "Row", "Expected exactly eight columns.");
            for (int i = 0; i < fields.Length; i++) fields[i] = fields[i].Trim();
            DateTimeOffset start = ParseTime(fields[0], lineNumber, "StartTimeUtc");
            DateTimeOffset end = ParseTime(fields[1], lineNumber, "EndTimeUtc");
            var prices = new decimal[4];
            for (int i = 0; i < prices.Length; i++)
            {
                if (!decimal.TryParse(fields[i + 3], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out prices[i]))
                    throw Error(lineNumber, PriceNames[i], "Expected an invariant decimal without exponent or grouping.");
            }
            decimal volume;
            if (!decimal.TryParse(fields[7], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out volume))
                throw Error(lineNumber, "Volume", "Expected an invariant decimal without exponent or grouping.");
            // TryParse can round excess fractional precision. Accept only an exact decimal value.
            if (!StringComparer.Ordinal.Equals(CanonicalDecimal(fields[7]),
                CanonicalDecimal(volume.ToString(CultureInfo.InvariantCulture))))
                throw Error(lineNumber, "Volume", "Volume cannot be represented exactly as decimal.");
            try { return new Bar(fields[2], start, end, prices[0], prices[1], prices[2], prices[3], volume); }
            catch (ArgumentException error) { throw Error(lineNumber, "Bar", "Values violate the Bar contract.", error); }
        }

        private static DateTimeOffset ParseTime(string value, int line, string field)
        {
            DateTimeOffset time;
            if (!DateTimeOffset.TryParseExact(value, TimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time))
                throw Error(line, field, "Expected ISO-8601 seconds with Z or explicit offset.");
            return time;
        }

        // Used only after successful decimal parsing, so the sign/dot/digit grammar is already checked.
        private static string CanonicalDecimal(string value)
        {
            bool negative = value.StartsWith("-", StringComparison.Ordinal);
            if (negative || value.StartsWith("+", StringComparison.Ordinal)) value = value.Substring(1);
            string[] parts = value.Split('.');
            string integer = parts[0].TrimStart('0');
            if (integer.Length == 0) integer = "0";
            string fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : string.Empty;
            string magnitude = integer + (fraction.Length == 0 ? string.Empty : "." + fraction);
            return negative && magnitude != "0" ? "-" + magnitude : magnitude;
        }

        private static CsvMarketDataFormatException Error(int line, string field, string detail, Exception inner = null)
        {
            return new CsvMarketDataFormatException(line, field, string.Format(CultureInfo.InvariantCulture,
                "Historical Bar CSV error at line {0}, field {1}: {2}", line, field, detail), inner);
        }
    }
}
