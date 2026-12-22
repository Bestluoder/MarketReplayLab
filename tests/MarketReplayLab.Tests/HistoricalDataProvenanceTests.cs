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
    public class HistoricalDataProvenanceTests
    {
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        private const string Csv = "StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume\n2026-01-01T00:00:00Z,2026-01-01T00:01:00Z,BTCUSDT,100.125,102,99,101,0.125\n";
        private const string Row1 = "[1767225600000,\"100.125\",\"102\",\"99\",\"101\",\"0.125\",1767225659999,\"12\",1,\"0.1\",\"10\",\"0\"]";
        private const string Row2 = "[1767225660000,\"100.125\",\"102\",\"99\",\"101\",\"0.125\",1767225719999,\"12\",1,\"0.1\",\"10\",\"0\"]";
        // Independently SHA-256 hashed literal UTF-8 fixture, not an oracle calling the product canonicalizer:
        // "mrl-bars-v1","BTCUSDT","600000000" LF
        // "Symbol","StartTimeUtc","EndTimeUtc","Open","High","Low","Close","Volume" LF
        // "BTCUSDT","2026-01-01T00:00:00.0000000Z","2026-01-01T00:01:00.0000000Z","100.125","102","99","101","0.125" LF
        private const string CanonicalSha = "e052e0f2a04679b04ef59b1a107f85ab7cc3bf918c4975539d96c064974b4f5f";

        [TestMethod]
        public void CsvRawBytesIdentityRemainsCompatibleAndNeverStoresFullPath()
        {
            string directory = Path.Combine(Path.GetTempPath(), "mrl-provenance-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "simulated.csv");
            try
            {
                File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Csv));
                var source = new CsvHistoricalBarSource(path, "csv-fixture", () => T.AddDays(1));
                var data = source.Load(Request()); var p = data.Provenance;
                Assert.AreEqual("99a95b4a2ba26c2df32f143e62deadea1de8a260d586524c7760fc32146165f7", p.Sha256);
                Assert.AreEqual(source.LoadedSource.Sha256, p.Sha256);
                Assert.AreEqual("simulated.csv", p.SourceName); Assert.AreEqual("csv-fixture", p.ProviderId);
                Assert.AreEqual(HistoricalSourceKind.File, p.SourceKind);
                Assert.AreEqual(HistoricalDigestBasis.RawSourceBytes, p.DigestBasis);
                Assert.IsNull(p.CanonicalVersion); Assert.AreEqual("CSV source-defined units", p.VolumeUnit);
                Assert.AreEqual(T.AddDays(1), p.RetrievedAtUtc);
                Assert.IsFalse(typeof(HistoricalDataProvenance).GetProperties().Where(x => x.PropertyType == typeof(string))
                    .Any(x => ((string)x.GetValue(p))?.Contains(directory) == true));
                byte[] bomBytes = new byte[] { 239, 187, 191 }.Concat(Encoding.UTF8.GetBytes(Csv)).ToArray();
                File.WriteAllBytes(path, bomBytes);
                using (var sha = SHA256.Create())
                    Assert.AreEqual(BitConverter.ToString(sha.ComputeHash(bomBytes)).Replace("-", "").ToLowerInvariant(), source.Load(Request()).Provenance.Sha256);
                Assert.AreEqual("99a95b4a2ba26c2df32f143e62deadea1de8a260d586524c7760fc32146165f7", data.Provenance.Sha256);
                File.WriteAllText(path, "invalid header");
                HistoricalBarDataSet failed = null;
                Reject<CsvMarketDataFormatException>(() => failed = source.Load(Request()));
                Assert.IsNull(failed); // No new dataset or provenance escapes the failed parse.
            }
            finally { File.Delete(path); Directory.Delete(directory); }
        }

        [TestMethod]
        public void BinanceFixedCanonicalDigestAndMetadataAreIndependentOfClockAndCulture()
        {
            var old = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                foreach (var day in new[] { 1, 2 })
                using (var source = new BinanceHistoricalBarSource(new Fake((r, c) => Response("[" + Row1 + "]")), () => T.AddDays(day)))
                {
                    var d = source.LoadAsync(Request(), CancellationToken.None).GetAwaiter().GetResult(); var p = d.DataSet.Provenance;
                    Assert.AreEqual(CanonicalSha, p.Sha256); Assert.AreEqual("mrl-bars-v1", p.CanonicalVersion);
                    Assert.AreEqual(HistoricalSourceKind.Network, p.SourceKind);
                    Assert.AreEqual(HistoricalDigestBasis.CanonicalBars, p.DigestBasis);
                    Assert.AreEqual("binance-spot-klines", p.ProviderId);
                    Assert.AreEqual("Binance Spot public klines", p.SourceName);
                    Assert.AreEqual("Binance Spot base-asset quantity", p.VolumeUnit); Assert.AreEqual(d.VolumeUnit, p.VolumeUnit);
                    Assert.AreEqual(T.AddDays(day), p.RetrievedAtUtc); Assert.AreEqual(TimeSpan.Zero, p.RetrievedAtUtc.Offset);
                    Assert.AreEqual("BTCUSDT", p.Symbol); Assert.AreEqual(TimeSpan.FromMinutes(1), p.Timeframe);
                    Assert.AreEqual(T, p.RequestedStartTimeUtc); Assert.AreEqual(T.AddMinutes(1), p.RequestedEndTimeUtc);
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = old; }
        }

        [TestMethod]
        public void IdenticalBarsWithOneOrTwoHttpPagesHaveIdenticalDigests()
        {
            string digest = null;
            foreach (int pageSize in new[] { 2, 1 })
            {
                int calls = 0;
                using (var source = new BinanceHistoricalBarSource(new Fake((r, c) =>
                {
                    calls++; return Response(pageSize == 2 ? "[" + Row1 + "," + Row2 + "]" : "[" + (calls == 1 ? Row1 : Row2) + "]");
                }), () => T.AddDays(1), pageSize: pageSize))
                {
                    var data = source.LoadAsync(Request(2), CancellationToken.None).GetAwaiter().GetResult().DataSet;
                    Assert.AreEqual(2, data.Bars.Count);
                    if (digest == null) digest = data.Provenance.Sha256; else Assert.AreEqual(digest, data.Provenance.Sha256);
                    Assert.AreEqual(pageSize == 2 ? 1 : 2, calls);
                }
            }
        }

        [TestMethod]
        public void EveryOhlcvTimeSymbolAndTimeframeChangeAffectsDigestWithoutDecimalScaleAmbiguity()
        {
            var original = Bar(); Assert.AreEqual(CanonicalSha, Digest(original));
            var variants = new[] { Bar(open: 100.126m), Bar(high: 103m), Bar(low: 98m), Bar(close: 100m),
                Bar(volume: 0.126m), Bar(start: T.AddMinutes(1)), Bar(symbol: "ETHUSDT"), Bar(minutes: 3) };
            foreach (var b in variants) Assert.AreNotEqual(CanonicalSha, Digest(b));
            Assert.AreEqual(CanonicalSha, Digest(Bar(open: 100.12500m, high: 102.000m, volume: 0.125000m)));
            Assert.AreNotEqual(Digest(Bar(volume: 0m)), Digest(Bar(volume: 0.0000000000000000000000000001m)));
            Assert.AreNotEqual(Digest(Bar(symbol: "BTC,\"X\nY")), Digest(Bar(symbol: "BTC,\"X\nZ")));
            Assert.AreNotEqual(Digest(Bar(volume: decimal.MaxValue)), Digest(Bar(volume: decimal.MaxValue - 1m)));
        }

        [TestMethod]
        public void ProvenanceAndDatasetAreImmutableAndRejectUnsafeSourceDescriptions()
        {
            var d = Data(Bar()); var tagged = d.WithCanonicalSource("public klines", "base quantity");
            Assert.IsNull(d.Provenance); Assert.IsNotNull(tagged.Provenance);
            Assert.IsTrue(typeof(HistoricalDataProvenance).GetProperties().All(p => !p.CanWrite));
            Assert.IsTrue(typeof(HistoricalBarDataSet).GetProperties().All(p => !p.CanWrite));
            Reject<NotSupportedException>(() => ((IList<Bar>)tagged.Bars).Clear());
            foreach (var name in new[] { "D:\\secret.csv", "https://host/klines?token=secret", "file\nsecret", "a/b.csv" })
                Reject<ArgumentException>(() => d.WithCanonicalSource(name, "units"));
            Reject<ArgumentException>(() => d.WithRawSource("safe.csv", "invalid", "units"));
        }

        [TestMethod]
        public void PartialDownloadErrorTimeoutGapAndCancellationNeverPublishProvenance()
        {
            for (int mode = 0; mode < 4; mode++)
            using (var cancel = new CancellationTokenSource())
            {
                int calls = 0;
                using (var source = new BinanceHistoricalBarSource(new Fake((r, c) =>
                {
                    if (++calls == 1) return Response("[" + Row1 + "]");
                    if (mode == 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
                    if (mode == 1) throw new OperationCanceledException();
                    if (mode == 2) return Response("[" + Row1 + "]"); // Missing next minute / duplicate.
                    cancel.Cancel(); c.ThrowIfCancellationRequested(); return Response("[]");
                }), () => T.AddDays(1), pageSize: 1))
                {
                    HistoricalBarDownload result = null;
                    Action action = () => result = source.LoadAsync(Request(2), cancel.Token).GetAwaiter().GetResult();
                    if (mode == 0) Reject<HttpRequestException>(action);
                    if (mode == 1) Reject<TimeoutException>(action);
                    if (mode == 2) Reject<InvalidDataException>(action);
                    if (mode == 3) Reject<OperationCanceledException>(action);
                    Assert.IsNull(result); Assert.AreEqual(2, calls);
                }
            }
        }

        private static HistoricalBarRequest Request(int minutes = 1) { return new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(minutes), TimeSpan.FromMinutes(1)); }
        private static Bar Bar(decimal open = 100.125m, decimal high = 102m, decimal low = 99m, decimal close = 101m,
            decimal volume = 0.125m, string symbol = "BTCUSDT", DateTimeOffset? start = null, int minutes = 1)
        { var t = start ?? T; return new Bar(symbol, t, t.AddMinutes(minutes), open, high, low, close, volume); }
        private static HistoricalBarDataSet Data(Bar b)
        { var interval = b.EndTimeUtc - b.StartTimeUtc; return new BarResampler().Resample("fixture", new HistoricalBarRequest(b.Symbol, b.StartTimeUtc, b.EndTimeUtc, interval), interval, new[] { b }, T.AddDays(1)); }
        private static string Digest(Bar b) { return Data(b).WithCanonicalSource("public klines", "base quantity").Provenance.Sha256; }
        private static Task<HttpResponseMessage> Response(string text) { return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) }); }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); } catch (T) { return; } Assert.Fail("Expected " + typeof(T).Name); }
        private sealed class Fake : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send;
            public Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) { this.send = send; }
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) { return send(r, c); }
        }
    }
}
