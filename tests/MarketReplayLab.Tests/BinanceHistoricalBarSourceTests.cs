using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class BinanceHistoricalBarSourceTests
    {
        // SIMULATED responses only. No test constructs a real HTTP transport.
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private const long Epoch = 1767225600000L;
        private const string Row = "[1767225600000,\"100.125\",\"102\",\"99\",\"101\",\"0.125\",1767225659999,\"12\",1,\"0.1\",\"10\",\"0\"]";

        [TestMethod]
        public void SimulatedMinuteMapsExactDecimalsUtcAndImmutableMetadataWithoutCredentials()
        {
            var handler = new Fake((r, c) => Response("[" + Row + "]"));
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                using (var source = Source(handler))
                {
                    IAsyncHistoricalBarSource contract = source;
                    var result = contract.LoadAsync(Request(1), CancellationToken.None).GetAwaiter().GetResult();
                    var d = result.DataSet; var b = d.Bars.Single();
                    Assert.AreEqual("binance-spot-klines", d.SourceId);
                    Assert.AreEqual("Binance Spot base-asset quantity", result.VolumeUnit);
                    Assert.AreEqual(T.AddDays(10), d.LoadedAtUtc);
                    Assert.AreEqual(T, d.RequestedStartTimeUtc); Assert.AreEqual(T.AddMinutes(1), d.RequestedEndTimeUtc);
                    Assert.AreEqual(TimeSpan.FromMinutes(1), d.BaseInterval);
                    Assert.AreEqual(TimeSpan.FromMinutes(1), d.TargetInterval);
                    Assert.AreEqual("BTCUSDT", b.Symbol); Assert.AreEqual(T, b.StartTimeUtc);
                    Assert.AreEqual(T.AddMinutes(1), b.EndTimeUtc); Assert.AreEqual(TimeSpan.Zero, b.EndTimeUtc.Offset);
                    Assert.AreEqual(100.125m, b.Open); Assert.AreEqual(102m, b.High);
                    Assert.AreEqual(99m, b.Low); Assert.AreEqual(101m, b.Close); Assert.AreEqual(0.125m, b.Volume);
                    Assert.IsFalse(d.SkippedLeadingPartialBucket); Assert.IsFalse(d.SkippedTrailingPartialBucket);
                    Reject<NotSupportedException>(() => ((IList<Bar>)d.Bars).Clear());
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
            Assert.AreEqual("https://data-api.binance.vision/api/v3/klines?symbol=BTCUSDT&interval=1m&startTime=1767225600000&endTime=1767225659999&limit=1&timeZone=0", handler.Uris.Single());
            Assert.AreEqual(0, handler.HeaderCount); Assert.AreEqual("GET", handler.Method);
        }

        [TestMethod]
        public void NineNativeIntervalsIncludeFiveThirtyMinutesTwoHoursAndUtcDay()
        {
            int[] minutes = { 1, 3, 5, 15, 30, 60, 120, 240, 1440 };
            string[] names = { "1m", "3m", "5m", "15m", "30m", "1h", "2h", "4h", "1d" };
            for (int i = 0; i < minutes.Length; i++)
            {
                long width = minutes[i] * 60000L;
                var h = new Fake((r, c) => Response("[" + SimulatedRow(Epoch, width) + "]"));
                using (var s = Source(h))
                {
                    var d = Load(s, new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(minutes[i]), TimeSpan.FromMinutes(minutes[i]))).DataSet;
                    Assert.AreEqual(1, d.Bars.Count); Assert.AreEqual(T.AddMinutes(minutes[i]), d.Bars[0].EndTimeUtc);
                    Assert.IsTrue(h.Uris.Single().Contains("interval=" + names[i] + "&"));
                    Assert.IsTrue(h.Uris.Single().EndsWith("&limit=1&timeZone=0", StringComparison.Ordinal));
                    Reject<ArgumentException>(() => Load(s, new HistoricalBarRequest("BTCUSDT", T.AddSeconds(1), T.AddMinutes(minutes[i]), TimeSpan.FromMinutes(minutes[i]))));
                    Assert.AreEqual(1, h.Uris.Count); // alignment fails before HTTP for every interval
                    Reject<InvalidDataException>(() => Load(s, new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(minutes[i] * 2), TimeSpan.FromMinutes(minutes[i]))));
                    Assert.AreEqual(2, h.Uris.Count); // one returned native bar cannot stand in for two
                }
            }
        }

        [TestMethod]
        public void ThousandAndOneBarsUseTwoExactPagesAndNoDuplicates()
        {
            var h = new Fake((r, c) => Response(r.RequestUri.Query.Contains("startTime=1767225600000&")
                ? "[" + string.Join(",", Enumerable.Range(0, 1000).Select(i => SimulatedRow(Epoch + i * 60000L))) + "]"
                : "[" + SimulatedRow(1767285600000L) + "]"));
            using (var s = Source(h))
            {
                var d = Load(s, Request(1001)).DataSet;
                Assert.AreEqual(1001, d.Bars.Count); Assert.AreEqual(1001, d.Bars.Select(b => b.StartTimeUtc).Distinct().Count());
                Assert.AreEqual(T.AddMinutes(1000), d.Bars[1000].StartTimeUtc);
                Assert.AreEqual(T.AddMinutes(1001), d.Bars[1000].EndTimeUtc);
                Assert.IsTrue(d.Bars.All(b => b.Volume == 0.125m));
            }
            CollectionAssert.AreEqual(new[] {
                "https://data-api.binance.vision/api/v3/klines?symbol=BTCUSDT&interval=1m&startTime=1767225600000&endTime=1767285659999&limit=1000&timeZone=0",
                "https://data-api.binance.vision/api/v3/klines?symbol=BTCUSDT&interval=1m&startTime=1767285600000&endTime=1767285659999&limit=1&timeZone=0" }, h.Uris);
        }

        [TestMethod]
        public void AlignmentUnsupportedPeriodAndUnfinishedRangeRejectBeforeHttp()
        {
            var h = new Fake((r, c) => Response("[]"));
            using (var s = Source(h))
            {
                Reject<ArgumentException>(() => Load(s, new HistoricalBarRequest("BTCUSDT", T.AddSeconds(1), T.AddMinutes(2), TimeSpan.FromMinutes(1))));
                Reject<ArgumentException>(() => Load(s, new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1).AddTicks(1), TimeSpan.FromMinutes(1))));
                Reject<ArgumentException>(() => Load(s, new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(2), TimeSpan.FromMinutes(2))));
                Reject<ArgumentException>(() => Load(s, Request(14401)));
            }
            Assert.AreEqual(0, h.Uris.Count);
        }

        [TestMethod]
        public void EmptyShortDuplicateReverseMissingAndOutOfRangePagesAreAtomicFailures()
        {
            string a = SimulatedRow(Epoch), b = SimulatedRow(Epoch + 60000), end = SimulatedRow(Epoch + 120000);
            foreach (var payload in new[] { "[]", "[" + a + "]", "[" + a + "," + a + "]", "[" + b + "," + a + "]",
                "[" + a + "," + end + "]", "[" + SimulatedRow(Epoch - 60000) + "," + a + "]",
                "[" + a + "," + b + "," + end + "]", "[" + SimulatedRow(Epoch + 1) + "," + b + "]" })
            {
                var h = new Fake((r, c) => Response(payload));
                using (var s = Source(h)) Reject<InvalidDataException>(() => Load(s, Request(2)));
                Assert.AreEqual(1, h.Uris.Count);
            }
        }

        [TestMethod]
        public void RepeatedPageCannotLoopOrReturnFirstPageAsPartialSuccess()
        {
            string first = "[" + string.Join(",", Enumerable.Range(0, 1000).Select(i => SimulatedRow(Epoch + i * 60000L))) + "]";
            var h = new Fake((r, c) => Response(first));
            using (var s = Source(h)) Reject<InvalidDataException>(() => Load(s, Request(2000)));
            Assert.AreEqual(2, h.Uris.Count);
        }

        [TestMethod]
        public void MalformedSchemaOhlcvAndInexactNumbersRejectWithoutRounding()
        {
            foreach (var payload in new[] { "{", "{}", "null", "[null]", "[[1]]", "[" + Row + "] trailing",
                "[" + Row.Replace("1767225659999", "1767225660000") + "]",
                "[" + Row.Replace("\"0.125\"", "\"-0.125\"") + "]",
                "[" + Row.Replace("\"0.125\"", "\"79228162514264337593543950336\"") + "]",
                "[" + Row.Replace("\"0.125\"", "\"0.12345678901234567890123456789\"") + "]",
                "[" + Row.Replace("\"100.125\"", "\"100.12345678901234567890123456789\"") + "]",
                "[" + Row.Replace("\"100.125\"", "100.125") + "]",
                "[" + Row.Replace("\"102\"", "\"98\"") + "]",
                "[" + Row.Replace("\"101\"", "\"NaN\"") + "]",
                "[" + Row.Replace("1767225600000", "1767225600000.5") + "]" })
            {
                using (var s = Source(new Fake((r, c) => Response(payload))))
                    Reject<InvalidDataException>(() => Load(s, Request(1)));
            }
        }

        [TestMethod]
        public void HttpErrorsAreExplicitAndNeverRetriedOrEchoed()
        {
            foreach (int status in new[] { 400, 403, 418, 429, 500, 503 })
            {
                var h = new Fake((r, c) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent("secret response") }));
                using (var s = Source(h))
                {
                    var e = Reject<HttpRequestException>(() => Load(s, Request(1)));
                    Assert.IsTrue(e.Message.Contains(status.ToString(CultureInfo.InvariantCulture)));
                    Assert.IsFalse(e.Message.Contains("secret"));
                }
                Assert.AreEqual(1, h.Uris.Count);
            }
        }

        [TestMethod]
        public void CancellationBeforeAndDuringHttpNeverPublishesOrRequestsAnotherPage()
        {
            using (var cts = new CancellationTokenSource())
            {
                var h = new Fake((r, c) => { cts.Cancel(); c.ThrowIfCancellationRequested(); return Response("[]"); });
                using (var s = Source(h)) Reject<OperationCanceledException>(() => s.LoadAsync(Request(1001), cts.Token).GetAwaiter().GetResult());
                Assert.AreEqual(1, h.Uris.Count);
            }
            using (var cts = new CancellationTokenSource())
            {
                cts.Cancel(); var h = new Fake((r, c) => Response("[]"));
                using (var s = Source(h)) Reject<OperationCanceledException>(() => s.LoadAsync(Request(1), cts.Token).GetAwaiter().GetResult());
                Assert.AreEqual(0, h.Uris.Count);
            }
            using (var cts = new CancellationTokenSource())
            {
                var h = new Fake((r, c) => { cts.Cancel(); return Response("[" + string.Join(",", Enumerable.Range(0, 1000).Select(i => SimulatedRow(Epoch + i * 60000L))) + "]"); });
                using (var s = Source(h)) Reject<OperationCanceledException>(() => s.LoadAsync(Request(1001), cts.Token).GetAwaiter().GetResult());
                Assert.AreEqual(1, h.Uris.Count);
            }
        }

        [TestMethod]
        public void TimeoutAndTransportFailureAreNotCancellationOrPartialSuccess()
        {
            var h = new Fake((r, c) => { throw new TaskCanceledException("simulated transport timeout"); });
            using (var s = Source(h)) Reject<TimeoutException>(() => Load(s, Request(1)));
            Assert.AreEqual(1, h.Uris.Count);
            using (var s = Source(new Fake((r, c) => { throw new HttpRequestException("simulated offline"); })))
                Reject<HttpRequestException>(() => Load(s, Request(1)));
        }

        [TestMethod]
        public void PendingHttpIsActuallyAsyncAndTokenAndConfiguredTimeoutStopIt()
        {
            var entered = new TaskCompletionSource<bool>();
            var h = new Fake(async (r, c) => { entered.SetResult(true); await Task.Delay(Timeout.Infinite, c); return new HttpResponseMessage(HttpStatusCode.OK); });
            using (var cts = new CancellationTokenSource())
            using (var s = Source(h))
            {
                var pending = s.LoadAsync(Request(1001), cts.Token);
                Assert.IsTrue(entered.Task.IsCompleted); Assert.IsFalse(pending.IsCompleted);
                cts.Cancel();
                Reject<OperationCanceledException>(() => pending.GetAwaiter().GetResult());
                Assert.AreEqual(1, h.Uris.Count);
            }
            var timeoutHandler = new Fake(async (r, c) => { await Task.Delay(Timeout.Infinite, c); return new HttpResponseMessage(HttpStatusCode.OK); });
            using (var s = new BinanceHistoricalBarSource(timeoutHandler, () => T.AddDays(10), TimeSpan.FromMilliseconds(50)))
                Reject<TimeoutException>(() => Load(s, Request(1)));
            Assert.AreEqual(1, timeoutHandler.Uris.Count);
        }

        [TestMethod]
        public void ExactCompletionBoundaryZeroVolumeAndEscapedSymbolAreSupported()
        {
            var h = new Fake((r, c) => Response("[" + Row.Replace("\"0.125\"", "\"0.000\"") + "]"));
            using (var s = new BinanceHistoricalBarSource(h, () => T.AddMinutes(1)))
            {
                var d = Load(s, new HistoricalBarRequest("BTC&USDT", T.ToOffset(TimeSpan.FromHours(8)), T.AddMinutes(1), TimeSpan.FromMinutes(1))).DataSet;
                Assert.AreEqual(0m, d.Bars.Single().Volume);
                Assert.AreEqual(T.AddMinutes(1), d.LoadedAtUtc);
                Assert.IsTrue(h.Uris.Single().Contains("symbol=BTC%26USDT&interval=1m"));
            }
            var failed = new Fake((r, c) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 0xff, 0xfe, 0x5b, 0x5d }) }));
            using (var s = Source(failed)) Reject<InvalidDataException>(() => Load(s, Request(1)));
        }

        private static HistoricalBarRequest Request(int count) { return new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(count), TimeSpan.FromMinutes(1)); }
        private static BinanceHistoricalBarSource Source(Fake h) { return new BinanceHistoricalBarSource(h, () => T.AddDays(10)); }
        private static HistoricalBarDownload Load(BinanceHistoricalBarSource s, HistoricalBarRequest r) { return s.LoadAsync(r, CancellationToken.None).GetAwaiter().GetResult(); }
        private static Task<HttpResponseMessage> Response(string json) { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) }); }
        // Fixture expansion only; expected URI/values above are independent fixed constants.
        private static string SimulatedRow(long start, long width = 60000) { return "[" + start.ToString(CultureInfo.InvariantCulture) + ",\"100.125\",\"102\",\"99\",\"101\",\"0.125\"," + (start + width - 1).ToString(CultureInfo.InvariantCulture) + ",\"12\",1,\"0.1\",\"10\",\"0\"]"; }
        private static TException Reject<TException>(Action action) where TException : Exception
        { try { action(); } catch (TException e) { return e; } Assert.Fail("Expected " + typeof(TException).Name); return null; }
        private sealed class Fake : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;
            public readonly List<string> Uris = new List<string>(); public int HeaderCount; public string Method;
            public Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) { this.send = send; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            { Uris.Add(request.RequestUri.AbsoluteUri); HeaderCount += request.Headers.Count(); Method = request.Method.Method; return send(request, cancellationToken); }
        }
    }
}
