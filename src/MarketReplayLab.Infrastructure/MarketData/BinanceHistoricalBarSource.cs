using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Infrastructure.MarketData
{
    /// <summary>
    /// Public Spot klines only, UTC aligned complete ranges. No retries, credentials, cache or UI.
    /// Owns its HttpClient and injected handler; dispose after use. Injected handlers are trusted transports.
    /// Native intervals are downloaded directly (base == target), then validated by the common resampler.
    /// Completion is measured against the injected local UTC clock captured at request start; no server clock sync.
    /// </summary>
    public sealed class BinanceHistoricalBarSource : IAsyncHistoricalBarSource, IAsyncCalendarHistoricalBarSource, IDisposable
    {
        private const string BaseUrl = "https://data-api.binance.vision/api/v3/klines";
        private readonly HttpClient client;
        private readonly Func<DateTimeOffset> utcNow;
        private readonly int pageSize;

        public BinanceHistoricalBarSource(HttpMessageHandler handler = null, Func<DateTimeOffset> utcNow = null,
            TimeSpan? timeout = null, int pageSize = 1000)
        {
            var duration = timeout ?? TimeSpan.FromSeconds(30);
            if (pageSize < 1 || pageSize > 1000) throw new ArgumentOutOfRangeException(nameof(pageSize));
            this.pageSize = pageSize;
            if (duration <= TimeSpan.Zero || duration.TotalMilliseconds > int.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(timeout));
            client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false }, true);
            client.Timeout = duration;
            client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            this.utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        }

        public async Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request == null) throw new ArgumentNullException(nameof(request));
            string interval = Interval(request.TargetInterval);
            var bars = await DownloadBars(request.Symbol, request.StartTimeUtc, request.EndTimeUtc,
                BarInterval.Fixed(request.TargetInterval), interval, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var data = new BarResampler().Resample("binance-spot-klines", request, request.TargetInterval, bars, utcNow());
            data = data.WithCanonicalSource("Binance Spot public klines", "Binance Spot base-asset quantity");
            cancellationToken.ThrowIfCancellationRequested();
            return new HistoricalBarDownload(data, "Binance Spot base-asset quantity");
        }

        public async Task<CalendarHistoricalBarDataSet> LoadCalendarAsync(CalendarHistoricalBarRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (request == null) throw new ArgumentNullException(nameof(request));
            string code;
            switch (request.TargetInterval.Kind)
            {
                case BarIntervalKind.UtcWeek: code = "1w"; break;
                case BarIntervalKind.UtcMonth: code = "1M"; break;
                default: throw new ArgumentException("Calendar source supports UTC week or month.", nameof(request));
            }
            var bars = await DownloadBars(request.Symbol, request.StartTimeUtc, request.EndTimeUtc,
                request.TargetInterval, code, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var data = new CalendarBarResampler().AcceptNative("binance-spot-klines", request, bars, utcNow());
            data = data.WithCanonicalSource("Binance Spot public klines", "Binance Spot base-asset quantity");
            cancellationToken.ThrowIfCancellationRequested();
            return data;
        }

        private async Task<List<Bar>> DownloadBars(string symbol, DateTimeOffset startTimeUtc, DateTimeOffset endTimeUtc,
            BarInterval interval, string code, CancellationToken cancellationToken)
        {
            DateTimeOffset cutoff = utcNow().ToUniversalTime();
            if (!interval.IsAligned(startTimeUtc) || !interval.IsAligned(endTimeUtc) || startTimeUtc.ToUnixTimeMilliseconds() < 0)
                throw new ArgumentException("Binance range must align to the UTC interval and start at or after Unix epoch.");
            if (endTimeUtc > cutoff)
                throw new ArgumentException("Requested range includes a Bar not yet completed at the request-start UTC clock.");
            long next = startTimeUtc.ToUnixTimeMilliseconds();
            long end = endTimeUtc.ToUnixTimeMilliseconds();
            var bars = new List<Bar>();
            while (next < end)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = (int)Math.Min((long)pageSize, interval.CountCompleteBuckets(DateTimeOffset.FromUnixTimeMilliseconds(next), endTimeUtc));
                string uri = string.Format(CultureInfo.InvariantCulture,
                    "{0}?symbol={1}&interval={2}&startTime={3}&endTime={4}&limit={5}&timeZone=0",
                    BaseUrl, Uri.EscapeDataString(symbol), code, next, end - 1, count);
                byte[] bytes;
                try
                {
                    using (var message = new HttpRequestMessage(HttpMethod.Get, uri))
                    using (var response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!response.IsSuccessStatusCode)
                            throw new HttpRequestException(string.Format(CultureInfo.InvariantCulture,
                                "Binance klines HTTP {0}; no retry or partial dataset. 429 means rate limited; 418 means IP banned.", (int)response.StatusCode));
                        bytes = await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new TimeoutException("Binance klines request timed out; no partial dataset or retry.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                var page = ParsePage(bytes, symbol, next, interval, count, cancellationToken);
                bars.AddRange(page);
                next = page[page.Count - 1].EndTimeUtc.ToUnixTimeMilliseconds();
            }
            cancellationToken.ThrowIfCancellationRequested();
            return bars;
        }

        private static List<Bar> ParsePage(byte[] bytes, string symbol, long first, BarInterval interval, int count, CancellationToken token)
        {
            try
            {
                // Framework JSON-to-XML reader preserves number lexemes. OHLCV strings go straight to
                // decimal, and timestamp lexemes straight to Int64: no floating-point intermediary.
                new UTF8Encoding(false, true).GetString(bytes);
                XElement root;
                using (var reader = JsonReaderWriterFactory.CreateJsonReader(bytes, XmlDictionaryReaderQuotas.Max))
                {
                    root = XElement.Load(reader);
                    while (reader.Read()) { if (reader.NodeType != XmlNodeType.Whitespace) throw Invalid("Trailing JSON content."); }
                }
                RequireType(root, "array");
                var rows = root.Elements().ToList();
                if (rows.Count != count) throw Invalid("Empty, short or oversized page; complete coverage is required.");
                var result = new List<Bar>(count);
                long expected = first;
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    RequireType(row, "array");
                    var f = row.Elements().ToArray();
                    if (f.Length != 12) throw Invalid("Expected exactly 12 kline fields.");
                    long start = Integer(f[0]); long closeTime = Integer(f[6]);
                    long end = interval.GetBucketEnd(DateTimeOffset.FromUnixTimeMilliseconds(expected)).ToUnixTimeMilliseconds();
                    if (start != expected || closeTime != checked(end - 1))
                        throw Invalid("Duplicate, unordered, missing, misaligned or out-of-range Bar / close time.");
                    // Validate unused schema fields without interpreting them as base volume.
                    Decimal(f[7]); if (Integer(f[8]) < 0) throw Invalid("Negative trade count.");
                    Decimal(f[9]); Decimal(f[10]); RequireType(f[11], "string");
                    result.Add(new Bar(symbol, DateTimeOffset.FromUnixTimeMilliseconds(start),
                        DateTimeOffset.FromUnixTimeMilliseconds(end),
                        Decimal(f[1]), Decimal(f[2]), Decimal(f[3]), Decimal(f[4]), Decimal(f[5])));
                    expected = end;
                }
                return result;
            }
            catch (XmlException e) { throw Invalid("Malformed JSON.", e); }
            catch (ArgumentException e) { throw Invalid("Invalid encoding, timestamp or OHLCV.", e); }
            catch (OverflowException e) { throw Invalid("Kline numeric overflow.", e); }
        }

        private static void RequireType(XElement element, string type)
        {
            if ((string)element.Attribute("type") != type) throw Invalid("Unexpected JSON field type.");
            if (type != "array" && element.HasElements) throw Invalid("Expected scalar JSON field.");
        }
        private static long Integer(XElement element)
        {
            RequireType(element, "number");
            long result;
            if (!long.TryParse(element.Value, NumberStyles.None, CultureInfo.InvariantCulture, out result))
                throw Invalid("Expected nonnegative Int64 timestamp / count.");
            return result;
        }
        private static decimal Decimal(XElement element)
        {
            RequireType(element, "string");
            string value = element.Value;
            decimal result;
            if (value.Length == 0 || value.Any(c => (c < '0' || c > '9') && c != '.')
                || !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out result)
                || Canonical(value) != Canonical(result.ToString(CultureInfo.InvariantCulture)))
                throw Invalid("Expected exact nonnegative decimal string without exponent, grouping or rounding.");
            return result;
        }
        private static string Canonical(string value)
        {
            var parts = value.Split('.');
            string whole = parts[0].TrimStart('0');
            string fraction = parts.Length == 2 ? parts[1].TrimEnd('0') : "";
            return (whole.Length == 0 ? "0" : whole) + (fraction.Length == 0 ? "" : "." + fraction);
        }
        private static string Interval(TimeSpan interval)
        {
            var item = FixedBarIntervalCatalog.Find(interval);
            if (item != null) return item.BinanceCode;
            throw new ArgumentException("Choose a supported fixed interval from the interval catalog.", nameof(interval));
        }
        private static InvalidDataException Invalid(string reason, Exception inner = null)
        { return new InvalidDataException("Binance klines: " + reason + " No partial dataset.", inner); }
        public void Dispose() { client.Dispose(); }
    }
}
