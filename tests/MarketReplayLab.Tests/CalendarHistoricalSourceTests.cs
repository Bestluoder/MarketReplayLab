using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CalendarHistoricalSourceTests
    {
        private const string Header = "StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume\n";
        private const string Units = "Binance Spot base-asset quantity";
        // Independently hashed literal UTF-8 records (all fields quoted; final LF):
        // "mrl-bars-v2","UtcMonth","BTCUSDT","Binance Spot base-asset quantity"
        // "Symbol","StartTimeUtc","EndTimeUtc","Open","High","Low","Close","Volume"
        // "BTCUSDT","2024-02-01T00:00:00.0000000Z","2024-03-01T00:00:00.0000000Z","100.125","102","99","101","0.125"
        private const string MonthSha = "473963bd010fcaab93736943a5df428b412027a2bfe59020674bd1cb415e7d7c";
        // Same literal, followed by a second Bar 2024-03-01 through 2024-04-01 with identical OHLCV.
        private const string TwoMonthsSha = "fc8035802b8fb9c44b4e916304558cc0ce62c0d477312dd6b585dcce87ea3be4";
        private static DateTimeOffset T(int y, int m, int d) => new DateTimeOffset(y, m, d, 0, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset Now = T(2026, 1, 1);
        [TestMethod]
        public void OfflineOctoberFixtureHasThreeCompleteWeeksAndOneCompleteMonth()
        {
            // Explicit synthetic OHLC rows, not exchange data or product-generated expected values.
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-October2026-1d.csv");
            var source = new CsvHistoricalBarSource(path, "simulated-calendar-fixture", () => Now);
            var daily = source.Load(new HistoricalBarRequest("BTCUSDT", T(2026, 10, 1), T(2026, 11, 1), TimeSpan.FromDays(1)));
            Assert.AreEqual(31, daily.Bars.Count);
            Assert.AreEqual(T(2026, 10, 1), daily.Bars[0].StartTimeUtc);
            Assert.AreEqual(T(2026, 11, 1), daily.Bars[30].EndTimeUtc);
            Assert.IsTrue(daily.Bars.All(b => b.Volume == 0.1m));
            var week = source.LoadCalendar(Request(T(2026, 10, 1), T(2026, 11, 1), BarInterval.UtcWeek), CancellationToken.None);
            Assert.AreEqual(3, week.Bars.Count);
            CollectionAssert.AreEqual(new[] { T(2026, 10, 5), T(2026, 10, 12), T(2026, 10, 19) }, week.Bars.Select(b => b.StartTimeUtc).ToArray());
            Assert.AreEqual(T(2026, 10, 26), week.Bars[2].EndTimeUtc);
            Assert.IsTrue(week.Bars.All(b => b.Volume == 0.7m));
            Assert.IsTrue(week.SkippedLeadingPartialBucket); Assert.IsTrue(week.SkippedTrailingPartialBucket);
            var month = source.LoadCalendar(Request(T(2026, 10, 1), T(2026, 11, 1), BarInterval.UtcMonth), CancellationToken.None);
            Assert.AreEqual(1, month.Bars.Count);
            Assert.AreEqual(T(2026, 10, 1), month.Bars[0].StartTimeUtc); Assert.AreEqual(T(2026, 11, 1), month.Bars[0].EndTimeUtc);
            Assert.AreEqual(100m, month.Bars[0].Open); Assert.AreEqual(105m, month.Bars[0].High);
            Assert.AreEqual(98m, month.Bars[0].Low); Assert.AreEqual(101m, month.Bars[0].Close);
            Assert.AreEqual(3.1m, month.Bars[0].Volume);
            Assert.IsFalse(month.SkippedLeadingPartialBucket); Assert.IsFalse(month.SkippedTrailingPartialBucket);
            Assert.AreEqual(week.Provenance.Sha256, month.Provenance.Sha256);
            Assert.AreEqual("SIMULATED-BTCUSDT-October2026-1d.csv", month.Provenance.SourceName);
            Assert.AreEqual(31, daily.Bars.Count);
        }

        private static CalendarHistoricalBarRequest Request(DateTimeOffset start, DateTimeOffset end, BarInterval interval)
            => new CalendarHistoricalBarRequest("BTCUSDT", start, end, interval);

        [TestMethod]
        public void CsvDailyToWeekAndLeapMonthKeepsRawBytesProvenanceAndMetadata()
        {
            WithCsv(Daily(T(2024, 2, 1), 29), path =>
            {
                ICalendarHistoricalBarSource source = new CsvHistoricalBarSource(path, "fixture", () => Now);
                var data = source.LoadCalendar(Request(T(2024, 1, 2), T(2024, 3, 15), BarInterval.UtcMonth), CancellationToken.None);
                Assert.AreEqual(1, data.Bars.Count); Assert.AreEqual(3.625m, data.Bars[0].Volume);
                Assert.AreEqual(100m, data.Bars[0].Open); Assert.AreEqual(102m, data.Bars[0].High);
                Assert.AreEqual(99m, data.Bars[0].Low); Assert.AreEqual(101m, data.Bars[0].Close);
                Assert.AreEqual(T(2024, 2, 1), data.Bars[0].StartTimeUtc); Assert.AreEqual(T(2024, 3, 1), data.Bars[0].EndTimeUtc);
                Assert.IsTrue(data.SkippedLeadingPartialBucket); Assert.IsTrue(data.SkippedTrailingPartialBucket);
                Assert.AreEqual(TimeSpan.FromDays(1), data.BaseInterval); Assert.AreEqual(BarInterval.Fixed(TimeSpan.FromDays(1)), data.BaseBarInterval);
                Assert.AreEqual(BarInterval.UtcMonth, data.Provenance.Interval); Assert.AreEqual(Now, data.Provenance.RetrievedAtUtc);
                Assert.AreEqual(HistoricalSourceKind.File, data.Provenance.SourceKind);
                Assert.AreEqual(HistoricalDigestBasis.RawSourceBytes, data.Provenance.DigestBasis);
                Assert.IsNull(data.Provenance.CanonicalVersion); Assert.AreEqual("CSV source-defined units", data.Provenance.VolumeUnit);
                Assert.AreEqual("simulated.csv", data.Provenance.SourceName);
                Assert.AreEqual(Hash(File.ReadAllBytes(path)), data.Provenance.Sha256);
                var week = source.LoadCalendar(Request(T(2024, 2, 5), T(2024, 2, 12), BarInterval.UtcWeek), CancellationToken.None);
                Assert.AreEqual(1, week.Bars.Count); Assert.AreEqual(0.875m, week.Bars[0].Volume);
                Assert.AreEqual(data.Provenance.Sha256, week.Provenance.Sha256); // Raw source, not resampled-content hash.
                var empty = source.LoadCalendar(Request(T(2024, 2, 2), T(2024, 2, 3), BarInterval.UtcMonth), CancellationToken.None);
                Assert.AreEqual(0, empty.Bars.Count); Assert.IsNotNull(empty.Provenance);
                Reject<NotSupportedException>(() => ((IList<Bar>)data.Bars).Clear());
            });
        }

        [TestMethod]
        public void CsvCrossYearAndMalformedGapOverflowCancellationNeverReplaceSuccessfulIdentity()
        {
            WithCsv(Daily(T(2023, 12, 1), 62), path =>
            {
                using (var cancel = new CancellationTokenSource())
                {
                    bool cancelAtClock = false;
                    var source = new CsvHistoricalBarSource(path, "fixture", () => { if (cancelAtClock) cancel.Cancel(); return Now; });
                    var request = Request(T(2023, 12, 1), T(2024, 2, 1), BarInterval.UtcMonth);
                    Assert.AreEqual(2, source.LoadCalendar(request, CancellationToken.None).Bars.Count);
                    var prior = source.LoadedSource;
                    foreach (var invalid in new[] { "bad header", Header + string.Join("", DailyRows(T(2023, 12, 1), 62).Where((r, i) => i != 40)),
                        Header + string.Join("", DailyRows(T(2023, 12, 1), 62).Select((r, i) => i == 31 ? r.Replace("0.125", "79228162514264337593543950335") : r)),
                        Daily(T(2023, 12, 1), 62) + "invalid tail\n" })
                    {
                        File.WriteAllText(path, invalid, new UTF8Encoding(false));
                        CalendarHistoricalBarDataSet result = null;
                        try { result = source.LoadCalendar(request, CancellationToken.None); Assert.Fail("Expected invalid source."); }
                        catch (Exception e) when (e is ArgumentException || e is OverflowException || e is CsvMarketDataFormatException) { }
                        Assert.IsNull(result); Assert.AreSame(prior, source.LoadedSource);
                    }
                    File.WriteAllText(path, Daily(T(2023, 12, 1), 62), new UTF8Encoding(false)); cancelAtClock = true;
                    Reject<OperationCanceledException>(() => source.LoadCalendar(request, cancel.Token));
                    Assert.AreSame(prior, source.LoadedSource);
                    Reject<OperationCanceledException>(() => source.LoadCalendar(request, cancel.Token));
                }
            });
        }

        [TestMethod]
        public void CalendarCsvStrictEncodingRowsBomAndEarlyCancellationKeepExactRawIdentity()
        {
            string csv = Daily(T(2024, 1, 1), 7);
            WithCsv(csv, path =>
            {
                var request = Request(T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek);
                var source = new CsvHistoricalBarSource(path, "fixture", () => Now);
                byte[] bom = new byte[] { 239, 187, 191 }.Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
                File.WriteAllBytes(path, bom);
                var success = source.LoadCalendar(request, CancellationToken.None);
                Assert.AreEqual(Hash(bom), success.Provenance.Sha256); Assert.AreEqual(0.875m, success.Bars[0].Volume);
                var identity = source.LoadedSource;
                var rows = DailyRows(T(2024, 1, 1), 7).ToArray();
                foreach (byte[] invalid in new[] { new byte[] { 0xC3, 0x28 }, Encoding.Unicode.GetBytes(csv),
                    Encoding.UTF8.GetBytes(csv.Replace(Header, Header.ToLowerInvariant())),
                    Encoding.UTF8.GetBytes(csv + rows[0]), Encoding.UTF8.GetBytes(Header + rows[1] + rows[0]),
                    Encoding.UTF8.GetBytes(csv.Replace("BTCUSDT", "ETHUSDT")),
                    Encoding.UTF8.GetBytes(csv.Replace("2024-01-02T00:00:00Z", "2024-01-02T01:00:00Z")),
                    Encoding.UTF8.GetBytes(csv.Replace("0.125", "0.12345678901234567890123456789")),
                    Encoding.UTF8.GetBytes(csv.Replace(",102,", ",98,")) })
                {
                    File.WriteAllBytes(path, invalid); CalendarHistoricalBarDataSet result = null;
                    Reject<CsvMarketDataFormatException>(() => result = source.LoadCalendar(request, CancellationToken.None));
                    Assert.IsNull(result); Assert.AreSame(identity, source.LoadedSource);
                }
                // Pre-cancelled load must not attempt to open even a nonexistent file.
                using (var cancel = new CancellationTokenSource())
                {
                    cancel.Cancel(); var missing = new CsvHistoricalBarSource(path + ".missing", "fixture");
                    Reject<OperationCanceledException>(() => missing.LoadCalendar(request, cancel.Token)); Assert.IsNull(missing.LoadedSource);
                }
            });
        }

        [TestMethod]
        public void NativeCalendarFactoryRejectsNonCalendarCoverageBeforePublishingAndOwnsBars()
        {
            var factory = new CalendarBarResampler();
            var request = Request(T(2024, 2, 1), T(2024, 4, 1), BarInterval.UtcMonth);
            var a = Bar(); var b = Bar(start: T(2024, 3, 1), end: T(2024, 4, 1));
            foreach (var input in new[] { new[] { a }, new[] { a, a }, new[] { b, a }, new Bar[] { a, null },
                new[] { a, Bar(symbol: "ETHUSDT", start: T(2024, 3, 1), end: T(2024, 4, 1)) },
                new[] { a, Bar(start: T(2024, 3, 1), end: T(2024, 3, 31)) }, new[] { a, b, b } })
            {
                CalendarHistoricalBarDataSet result = null;
                Reject<ArgumentException>(() => result = factory.AcceptNative("fixture", request, input, Now));
                Assert.IsNull(result);
            }
            Reject<ArgumentException>(() => factory.AcceptNative("fixture", Request(T(2024, 2, 2), T(2024, 4, 1), BarInterval.UtcMonth), new[] { a, b }, Now));
            Reject<ArgumentNullException>(() => factory.AcceptNative("fixture", request, null, Now));
            Reject<ArgumentNullException>(() => factory.AcceptNative("fixture", null, new[] { a, b }, Now));
            var owned = new List<Bar> { a, b }; var accepted = factory.AcceptNative("fixture", request, owned, Now);
            owned.Clear(); Assert.AreEqual(2, accepted.Bars.Count); Assert.IsNull(accepted.Provenance);
            Assert.AreEqual(BarInterval.UtcMonth, accepted.BaseBarInterval);
            Assert.IsTrue(typeof(CalendarHistoricalBarDataSet).GetProperties().All(p => !p.CanWrite));
        }

        [TestMethod]
        public void V2EscapingHasLiteralByteOracleAndWeeklyCancellationAtPublicationIsAtomic()
        {
            // Independently authored canonical bytes: quotes, comma, LF inside a quoted metadata field.
            const string literal = "\"mrl-bars-v2\",\"UtcMonth\",\"BTCUSDT\",\"base,\"\"units\"\"\nquantity\"\n"
                + "\"Symbol\",\"StartTimeUtc\",\"EndTimeUtc\",\"Open\",\"High\",\"Low\",\"Close\",\"Volume\"\n"
                + "\"BTCUSDT\",\"2024-02-01T00:00:00.0000000Z\",\"2024-03-01T00:00:00.0000000Z\",\"100.125\",\"102\",\"99\",\"101\",\"0.125\"\n";
            Assert.AreEqual(Hash(Encoding.UTF8.GetBytes(literal)), Tagged(Bar(), units: "base,\"units\"\nquantity").Provenance.Sha256);
            using (var cancel = new CancellationTokenSource())
            {
                int clockCalls = 0;
                var h = new Fake((r, c) => Response("[" + Json(T(2024, 1, 1), T(2024, 1, 8)) + "]"));
                using (var source = new BinanceHistoricalBarSource(h, () => { if (++clockCalls == 2) cancel.Cancel(); return Now; }))
                {
                    CalendarHistoricalBarDataSet result = null;
                    Reject<OperationCanceledException>(() => result = source.LoadCalendarAsync(Request(T(2024, 1, 1), T(2024, 1, 8), BarInterval.UtcWeek), cancel.Token).GetAwaiter().GetResult());
                    Assert.IsNull(result); Assert.AreEqual(1, h.Uris.Count); Assert.AreEqual(2, clockCalls);
                }
            }
        }

        [TestMethod]
        public void CalendarNetworkTokensAndGoldenDigestUseActualUtcBucketEnds()
        {
            foreach (bool week in new[] { false, true })
            {
                var start = week ? T(2024, 1, 1) : T(2024, 2, 1);
                var end = week ? T(2024, 1, 8) : T(2024, 3, 1);
                var h = new Fake((r, c) => Response("[" + Json(start, end) + "]"));
                using (var source = new BinanceHistoricalBarSource(h, () => end))
                {
                    IAsyncCalendarHistoricalBarSource contract = source;
                    var d = contract.LoadCalendarAsync(Request(start.ToOffset(TimeSpan.FromHours(8)), end, week ? BarInterval.UtcWeek : BarInterval.UtcMonth), CancellationToken.None).GetAwaiter().GetResult();
                    Assert.AreEqual(1, d.Bars.Count); Assert.AreEqual(start, d.Bars[0].StartTimeUtc); Assert.AreEqual(end, d.Bars[0].EndTimeUtc);
                    Assert.AreEqual(100.125m, d.Bars[0].Open); Assert.AreEqual(0.125m, d.Bars[0].Volume);
                    Assert.AreEqual(d.TargetInterval, d.BaseBarInterval); Assert.AreEqual(d.TargetInterval, d.Provenance.Interval);
                    Reject<InvalidOperationException>(() => { var unused = d.BaseInterval; });
                    Reject<InvalidOperationException>(() => { var unused = d.Provenance.Timeframe; });
                    Assert.AreEqual("mrl-bars-v2", d.Provenance.CanonicalVersion); Assert.AreEqual(Units, d.Provenance.VolumeUnit);
                    Assert.AreEqual("Binance Spot public klines", d.Provenance.SourceName);
                    Assert.AreEqual(end, d.Provenance.RetrievedAtUtc);
                    if (!week) Assert.AreEqual(MonthSha, d.Provenance.Sha256);
                    Assert.IsTrue(h.Uris.Single().Contains(week ? "interval=1w&" : "interval=1M&"));
                    Assert.IsTrue(h.Uris.Single().EndsWith("&limit=1&timeZone=0", StringComparison.Ordinal));
                    Assert.AreEqual(0, h.HeaderCount);
                }
            }
        }

        [TestMethod]
        public void MonthlyPaginationAcrossLeapFebruaryAndDifferentClocksHasSameGoldenDigest()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                foreach (int size in new[] { 1, 2 })
                {
                    int calls = 0;
                    var h = new Fake((r, c) => { calls++; return Response(size == 2
                        ? "[" + Json(T(2024, 2, 1), T(2024, 3, 1)) + "," + Json(T(2024, 3, 1), T(2024, 4, 1)) + "]"
                        : "[" + (calls == 1 ? Json(T(2024, 2, 1), T(2024, 3, 1)) : Json(T(2024, 3, 1), T(2024, 4, 1))) + "]"); });
                    using (var source = new BinanceHistoricalBarSource(h, () => Now.AddDays(size), pageSize: size))
                    {
                        var d = source.LoadCalendarAsync(Request(T(2024, 2, 1), T(2024, 4, 1), BarInterval.UtcMonth), CancellationToken.None).GetAwaiter().GetResult();
                        Assert.AreEqual(2, d.Bars.Count); Assert.AreEqual(TwoMonthsSha, d.Provenance.Sha256);
                        Assert.AreEqual(Now.AddDays(size), d.LoadedAtUtc); Assert.AreEqual(size == 1 ? 2 : 1, calls);
                        if (size == 1) StringAssert.Contains(h.Uris[1], "startTime=1709251200000&endTime=1711929599999&limit=1&timeZone=0");
                    }
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
        }

        [TestMethod]
        public void CalendarThousandAndOneBarsRespectPageCapAndCursorForBothKinds()
        {
            foreach (bool week in new[] { true, false })
            {
                var start = T(2000, 1, 3); if (!week) start = T(2000, 1, 1);
                var finish = week ? start.AddDays(7007) : start.AddMonths(1001);
                int calls = 0;
                var h = new Fake((r, c) =>
                {
                    int first = calls++ == 0 ? 0 : 1000, count = first == 0 ? 1000 : 1;
                    return Response("[" + string.Join(",", Enumerable.Range(first, count).Select(i => Json(
                        week ? start.AddDays(i * 7) : start.AddMonths(i), week ? start.AddDays((i + 1) * 7) : start.AddMonths(i + 1)))) + "]");
                });
                using (var source = new BinanceHistoricalBarSource(h, () => T(2100, 1, 1)))
                {
                    var d = source.LoadCalendarAsync(Request(start, finish, week ? BarInterval.UtcWeek : BarInterval.UtcMonth), CancellationToken.None).GetAwaiter().GetResult();
                    Assert.AreEqual(1001, d.Bars.Count); Assert.AreEqual(1001, d.Bars.Select(b => b.StartTimeUtc).Distinct().Count());
                    Assert.AreEqual(finish, d.Bars[1000].EndTimeUtc); Assert.AreEqual(2, calls);
                    StringAssert.EndsWith(h.Uris[0], "&limit=1000&timeZone=0"); StringAssert.EndsWith(h.Uris[1], "&limit=1&timeZone=0");
                }
            }
        }

        [TestMethod]
        public void CalendarInvalidRangeUnfinishedAndPreCancelledRejectBeforeTransport()
        {
            var h = new Fake((r, c) => Response("[]"));
            using (var source = new BinanceHistoricalBarSource(h, () => T(2024, 3, 1).AddTicks(-1)))
            {
                foreach (var request in new[] { Request(T(2024, 2, 1), T(2024, 3, 1), BarInterval.UtcMonth),
                    Request(T(2024, 1, 2), T(2024, 2, 1), BarInterval.UtcMonth),
                    Request(T(2024, 1, 1), T(2024, 1, 9), BarInterval.UtcWeek),
                    Request(T(1969, 1, 1), T(1969, 2, 1), BarInterval.UtcMonth) })
                    Reject<ArgumentException>(() => source.LoadCalendarAsync(request, CancellationToken.None).GetAwaiter().GetResult());
                using (var c = new CancellationTokenSource())
                {
                    c.Cancel(); Reject<OperationCanceledException>(() => source.LoadCalendarAsync(Request(T(2024, 1, 1), T(2024, 2, 1), BarInterval.UtcMonth), c.Token).GetAwaiter().GetResult());
                }
                Assert.AreEqual(0, h.Uris.Count);
            }
        }

        [TestMethod]
        public void CalendarBadJsonGapDuplicateWrongCloseAndDecimalNeverPublishData()
        {
            string a = Json(T(2024, 2, 1), T(2024, 3, 1)), b = Json(T(2024, 3, 1), T(2024, 4, 1));
            foreach (string json in new[] { "{", "null", "[]", "[" + a + "]", "[" + a + "," + a + "]", "[" + b + "," + a + "]",
                "[" + a + "," + b + "] trailing", "[" + a.Replace("1709251199999", "1709251200000") + "," + b + "]",
                "[" + a.Replace("\"0.125\"", "\"0.12345678901234567890123456789\"") + "," + b + "]",
                "[" + a.Replace("\"102\"", "\"98\"") + "," + b + "]" })
            {
                CalendarHistoricalBarDataSet result = null;
                using (var source = new BinanceHistoricalBarSource(new Fake((r, c) => Response(json)), () => Now))
                    Reject<InvalidDataException>(() => result = source.LoadCalendarAsync(Request(T(2024, 2, 1), T(2024, 4, 1), BarInterval.UtcMonth), CancellationToken.None).GetAwaiter().GetResult());
                Assert.IsNull(result);
            }
        }

        [TestMethod]
        public void CalendarSecondPageErrorTimeoutCancelAndGapDiscardEverythingWithoutRetry()
        {
            for (int mode = 0; mode < 4; mode++)
            using (var cts = new CancellationTokenSource())
            {
                int calls = 0;
                var h = new Fake((r, c) =>
                {
                    if (++calls == 1) return Response("[" + Json(T(2024, 2, 1), T(2024, 3, 1)) + "]");
                    if (mode == 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("SECRET") });
                    if (mode == 1) throw new TaskCanceledException();
                    if (mode == 2) { cts.Cancel(); c.ThrowIfCancellationRequested(); }
                    return Response("[" + Json(T(2024, 2, 1), T(2024, 3, 1)) + "]");
                });
                using (var source = new BinanceHistoricalBarSource(h, () => Now, pageSize: 1))
                {
                    CalendarHistoricalBarDataSet result = null;
                    Action load = () => result = source.LoadCalendarAsync(Request(T(2024, 2, 1), T(2024, 4, 1), BarInterval.UtcMonth), cts.Token).GetAwaiter().GetResult();
                    if (mode == 0) Assert.IsFalse(Reject<HttpRequestException>(load).Message.Contains("SECRET"));
                    if (mode == 1) Reject<TimeoutException>(load);
                    if (mode == 2) Reject<OperationCanceledException>(load);
                    if (mode == 3) Reject<InvalidDataException>(load);
                    Assert.IsNull(result); Assert.AreEqual(2, calls);
                }
            }
        }

        [TestMethod]
        public void CalendarPendingTransportIsAsyncAndStopsOnTokenOrActualTimeout()
        {
            foreach (bool timeout in new[] { false, true })
            using (var cancel = new CancellationTokenSource())
            {
                var h = new Fake(async (r, c) => { await Task.Delay(Timeout.Infinite, c); return new HttpResponseMessage(HttpStatusCode.OK); });
                using (var source = new BinanceHistoricalBarSource(h, () => Now, TimeSpan.FromMilliseconds(timeout ? 50 : 30000)))
                {
                    var task = source.LoadCalendarAsync(Request(T(2024, 2, 1), T(2024, 3, 1), BarInterval.UtcMonth), cancel.Token);
                    Assert.IsFalse(task.IsCompleted); if (!timeout) cancel.Cancel();
                    if (timeout) Reject<TimeoutException>(() => task.GetAwaiter().GetResult()); else Reject<OperationCanceledException>(() => task.GetAwaiter().GetResult());
                    Assert.AreEqual(1, h.Uris.Count);
                }
            }
        }

        [TestMethod]
        public void V2GoldenIdentityContentUnitsEscapingAndScaleAreDeterministic()
        {
            var b = Bar(); Assert.AreEqual(MonthSha, Tagged(b).Provenance.Sha256);
            foreach (var variant in new[] { Bar(open: 100.126m), Bar(high: 103m), Bar(low: 98m), Bar(close: 100m), Bar(volume: 0.126m),
                Bar(symbol: "ETHUSDT"), Bar(start: T(2024, 3, 1), end: T(2024, 4, 1)) })
                Assert.AreNotEqual(MonthSha, Tagged(variant).Provenance.Sha256);
            Assert.AreEqual(MonthSha, Tagged(Bar(open: 100.12500m, volume: 0.125000m)).Provenance.Sha256);
            Assert.AreNotEqual(MonthSha, Tagged(b, units: "quote-asset quantity").Provenance.Sha256);
            Assert.AreNotEqual(Tagged(Bar(symbol: "BTC,\"X\nY")).Provenance.Sha256, Tagged(Bar(symbol: "BTC,\"X\nZ")).Provenance.Sha256);
            Assert.AreNotEqual(Tagged(Bar(volume: 0m)).Provenance.Sha256, Tagged(Bar(volume: 0.0000000000000000000000000001m)).Provenance.Sha256);
            // Empty accepted content isolates interval identity from the Bar fields.
            var resampler = new CalendarBarResampler();
            var week = resampler.Resample("fixture", Request(T(2024, 2, 2), T(2024, 2, 3), BarInterval.UtcWeek), TimeSpan.FromDays(1), new Bar[0], Now).WithCanonicalSource("safe", Units);
            var month = resampler.Resample("fixture", Request(T(2024, 2, 2), T(2024, 2, 3), BarInterval.UtcMonth), TimeSpan.FromDays(1), new Bar[0], Now).WithCanonicalSource("safe", Units);
            Assert.AreNotEqual(week.Provenance.Sha256, month.Provenance.Sha256);
            Assert.IsTrue(typeof(HistoricalDataProvenance).GetProperties().All(p => !p.CanWrite));
            Reject<ArgumentException>(() => Tagged(b, name: "https://host/?token=SECRET"));
            Reject<NotSupportedException>(() => ((IList<Bar>)Tagged(b).Bars).Clear());
        }

        private static Bar Bar(decimal open = 100.125m, decimal high = 102m, decimal low = 99m, decimal close = 101m,
            decimal volume = 0.125m, string symbol = "BTCUSDT", DateTimeOffset? start = null, DateTimeOffset? end = null)
            => new Bar(symbol, start ?? T(2024, 2, 1), end ?? T(2024, 3, 1), open, high, low, close, volume);
        private static CalendarHistoricalBarDataSet Tagged(Bar bar, string units = Units, string name = "public klines")
            => new CalendarBarResampler().AcceptNative("fixture", new CalendarHistoricalBarRequest(bar.Symbol, bar.StartTimeUtc, bar.EndTimeUtc, BarInterval.UtcMonth), new[] { bar }, Now).WithCanonicalSource(name, units);
        private static string Daily(DateTimeOffset start, int count) => Header + string.Join("", DailyRows(start, count));
        private static IEnumerable<string> DailyRows(DateTimeOffset start, int count)
            => Enumerable.Range(0, count).Select(i => start.AddDays(i).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + "," + start.AddDays(i + 1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) + ",BTCUSDT,100,102,99,101,0.125\n");
        private static string Json(DateTimeOffset start, DateTimeOffset end) => "[" + start.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) + ",\"100.125\",\"102\",\"99\",\"101\",\"0.125\"," + (end.ToUnixTimeMilliseconds() - 1).ToString(CultureInfo.InvariantCulture) + ",\"12\",1,\"0.1\",\"10\",\"0\"]";
        private static Task<HttpResponseMessage> Response(string json) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
        private static TException Reject<TException>(Action action) where TException : Exception
        { try { action(); } catch (TException e) { return e; } Assert.Fail("Expected " + typeof(TException).Name); return null; }
        private static void WithCsv(string text, Action<string> action)
        {
            string directory = Path.Combine(Path.GetTempPath(), "mrl-calendar-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory); string path = Path.Combine(directory, "simulated.csv");
            try { File.WriteAllText(path, text, new UTF8Encoding(false)); action(path); }
            finally { File.Delete(path); Directory.Delete(directory); }
        }
        private sealed class Fake : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;
            internal readonly List<string> Uris = new List<string>(); internal int HeaderCount;
            internal Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) { this.send = send; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            { Uris.Add(request.RequestUri.AbsoluteUri); HeaderCount += request.Headers.Count(); return send(request, token); }
        }
    }
}
