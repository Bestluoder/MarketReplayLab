using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CsvHistoricalBarSourceTests
    {
        private const string Header = "StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume";
        private const string Row0 = "2026-09-14T00:00:00Z,2026-09-14T00:01:00Z,BTCUSDT,100,102,99,101,10";
        private const string Row1 = "2026-09-14T00:01:00Z,2026-09-14T00:02:00Z,BTCUSDT,101,103,100,102,20";
        private const string Row2 = "2026-09-14T00:02:00Z,2026-09-14T00:03:00Z,BTCUSDT,102,104,101,103,30";
        private static readonly DateTimeOffset T = new DateTimeOffset(2026, 9, 14, 0, 0, 0, TimeSpan.Zero);

        [TestMethod]
        public void FractionalAndIntegerCsvVolumes_ArePreservedAndSumToTwo()
        {
            string text = Header + "\n" + Row0.Replace(",101,10", ",101,0.125") + "\n"
                + Row1.Replace(",102,20", ",102,0.375") + "\n" + Row2.Replace(",103,30", ",103,1.5");
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                WithText(text, path =>
                {
                    var source = Source(path);
                    var original = source.Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(3), TimeSpan.FromMinutes(1)));
                    Assert.AreEqual(0.125m, original.Bars[0].Volume);
                    Assert.AreEqual(0.375m, original.Bars[1].Volume);
                    Assert.AreEqual(1.5m, original.Bars[2].Volume);
                    Assert.AreEqual(2.0m, source.Load(Request()).Bars[0].Volume);
                });
            }
            finally { Thread.CurrentThread.CurrentCulture = saved; }
        }

        [TestMethod]
        public void CsvVolumeOverflowPrecisionLossAndNegativeFraction_AreRejected()
        {
            foreach (string volume in new[] { "79228162514264337593543950336", "-0.125",
                "0.00000000000000000000000000001", "1.12345678901234567890123456789", "NaN", "1e2" })
            {
                WithText(Header + "\n" + Row0.Replace(",101,10", ",101," + volume), path =>
                {
                    HistoricalBarDataSet data = null;
                    Reject<CsvMarketDataFormatException>(() => data = Source(path).Load(
                        new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1), TimeSpan.FromMinutes(1))));
                    Assert.IsNull(data);
                });
            }
            WithText(Header + "\n" + Row0.Replace(",101,10", ",101,79228162514264337593543950335")
                + "\n" + Row1.Replace(",102,20", ",102,1") + "\n" + Row2, path =>
            {
                HistoricalBarDataSet data = null;
                Reject<OverflowException>(() => data = Source(path).Load(Request()));
                Assert.IsNull(data);
            });
        }

        [TestMethod]
        public void ActualCsvThroughSourceInterface_ProducesExactThreeMinuteBar()
        {
            WithText(Header + "\r\n" + Row0 + "\r\n" + Row1 + "\r\n" + Row2 + "\r\n", path =>
            {
                IHistoricalBarSource source = new CsvHistoricalBarSource(path, "csv-fixture", () => T.AddDays(1));
                var data = source.Load(Request());
                Assert.AreEqual("csv-fixture", data.SourceId);
                Assert.AreEqual(T.AddDays(1), data.LoadedAtUtc);
                Assert.AreEqual(TimeSpan.FromMinutes(1), data.BaseInterval);
                Assert.AreEqual(1, data.Bars.Count);
                Assert.AreEqual(T, data.Bars[0].StartTimeUtc);
                Assert.AreEqual(T.AddMinutes(3), data.Bars[0].EndTimeUtc);
                Assert.AreEqual(100m, data.Bars[0].Open); Assert.AreEqual(104m, data.Bars[0].High);
                Assert.AreEqual(99m, data.Bars[0].Low); Assert.AreEqual(103m, data.Bars[0].Close);
                Assert.AreEqual(60m, data.Bars[0].Volume);
            });
        }

        [TestMethod]
        public void ActualCsvSixHourBars_ResampleToUtcDay()
        {
            string text = Header + "\n"
                + "2026-09-14T00:00:00Z,2026-09-14T06:00:00Z,BTCUSDT,100,100,100,100,1\n"
                + "2026-09-14T06:00:00Z,2026-09-14T12:00:00Z,BTCUSDT,105,105,105,105,2\n"
                + "2026-09-14T12:00:00Z,2026-09-14T18:00:00Z,BTCUSDT,98,98,98,98,3\n"
                + "2026-09-14T18:00:00Z,2026-09-15T00:00:00Z,BTCUSDT,102,102,102,102,4";
            WithText(text, path =>
            {
                var data = Source(path).Load(new HistoricalBarRequest("BTCUSDT", T, T.AddDays(1), TimeSpan.FromDays(1)));
                Assert.AreEqual(TimeSpan.FromHours(6), data.BaseInterval);
                Assert.AreEqual(TimeSpan.FromDays(1), data.TargetInterval);
                Assert.AreEqual(1, data.Bars.Count);
                Assert.AreEqual(T, data.Bars[0].StartTimeUtc);
                Assert.AreEqual(T.AddDays(1), data.Bars[0].EndTimeUtc);
                Assert.AreEqual(100m, data.Bars[0].Open);
                Assert.AreEqual(105m, data.Bars[0].High);
                Assert.AreEqual(98m, data.Bars[0].Low);
                Assert.AreEqual(102m, data.Bars[0].Close);
                Assert.AreEqual(10m, data.Bars[0].Volume);
            });
        }

        [TestMethod]
        public void InvalidOutOfRangeTail_CannotReturnAlreadyParsedValidData()
        {
            string invalidTail = "2026-09-14T00:03:00Z,2026-09-14T00:04:00Z,BTCUSDT,100,90,99,100,1";
            WithText(Header + "\n" + Row0 + "\n" + Row1 + "\n" + Row2 + "\n" + invalidTail, path =>
            {
                HistoricalBarDataSet result = null;
                var error = Reject<CsvMarketDataFormatException>(() => result = Source(path).Load(Request()));
                Assert.IsNull(result);
                Assert.AreEqual(5, error.LineNumber);
            });
        }

        [TestMethod]
        public void Utf8BomAndOffsetTimes_AreAcceptedAndNormalized()
        {
            string row = Row0.Replace("T00:00:00Z", "T08:00:00.0000000+08:00")
                .Replace("T00:01:00Z", "T08:01:00.0000000+08:00");
            WithBytes(Combine(new byte[] { 0xEF, 0xBB, 0xBF }, Encoding.UTF8.GetBytes(Header + "\n" + row)), path =>
            {
                var data = Source(path).Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1), TimeSpan.FromMinutes(1)));
                Assert.AreEqual(T, data.Bars[0].StartTimeUtc);
                Assert.AreEqual(TimeSpan.Zero, data.Bars[0].StartTimeUtc.Offset);
            });
        }

        [TestMethod]
        public void InvariantDecimals_AreIndependentOfCurrentCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                WithText(Header + "\n" + Row0.Replace(",100,102,99,101,10", ",100.5,102.5,99.5,101.5,10"), path =>
                {
                    var data = Source(path).Load(new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(1), TimeSpan.FromMinutes(1)));
                    Assert.AreEqual(100.5m, data.Bars[0].Open);
                    Assert.AreEqual(101.5m, data.Bars[0].Close);
                });
            }
            finally { Thread.CurrentThread.CurrentCulture = saved; }
        }

        [TestMethod]
        public void BadHeaderEmptyFileAndHeaderOnly_AreRejected()
        {
            foreach (string text in new[] { "", Header, Header.ToLowerInvariant() + "\n" + Row0,
                " " + Header + "\n" + Row0, Header.Replace("Open,High", "High,Open") + "\n" + Row0 })
                WithText(text, path => Reject<CsvMarketDataFormatException>(() => Source(path).Load(Request())));
        }

        [TestMethod]
        public void InvalidUtf8AndUtf16OrUtf32_AreRejectedWithoutReplacementCharacters()
        {
            var invalid = Combine(Encoding.UTF8.GetBytes(Header + "\n" + Row0), new byte[] { 0xC3, 0x28 });
            WithBytes(invalid, path => Reject<CsvMarketDataFormatException>(() => Source(path).Load(Request())));
            foreach (Encoding encoding in new Encoding[] { Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF32 })
                WithBytes(Combine(encoding.GetPreamble(), encoding.GetBytes(Header + "\n" + Row0)),
                    path => Reject<CsvMarketDataFormatException>(() => Source(path).Load(Request())));
        }

        [TestMethod]
        public void InvalidNumericTimeOhlcvAndRows_AreRejectedWithLineInformation()
        {
            foreach (string row in new[] { Row0.Replace(",100,", ",NaN,"), Row0.Replace(",100,", ",1e2,"),
                Row0.Replace(",100,", ",0,"), Row0.Replace(",102,", ",100,"),
                Row0.Replace(",101,10", ",101,-10"), Row0.Replace(",101,10", ",101,1.2.3"),
                Row0.Replace("2026-09-14T00:00:00Z", "2026-09-14T00:00:00"),
                Row0.Replace("2026-09-14", "2026-02-30"), Row0 + ",extra", "", "#comment", "\"" + Row0 + "\"" })
            {
                WithText(Header + "\n" + row + "\n", path =>
                {
                    var error = Reject<CsvMarketDataFormatException>(() => Source(path).Load(Request()));
                    Assert.AreEqual(2, error.LineNumber);
                });
            }
        }

        [TestMethod]
        public void DuplicateBackwardOverlapMixedSymbolAndInterval_AreRejectedEvenOutsideQuery()
        {
            foreach (string rows in new[] { Row0 + "\n" + Row0, Row1 + "\n" + Row0,
                Row0 + "\n" + Row1.Replace("00:01:00", "00:00:30").Replace("00:02:00", "00:01:30"),
                Row0 + "\n" + Row1.Replace("BTCUSDT", "ETHUSDT"),
                Row0 + "\n" + Row1.Replace("00:02:00", "00:03:00") })
                WithText(Header + "\n" + rows, path => Reject<CsvMarketDataFormatException>(() =>
                    Source(path).Load(new HistoricalBarRequest("BTCUSDT", T.AddHours(1), T.AddHours(2), TimeSpan.FromMinutes(3)))));
        }

        [TestMethod]
        public void FilteringAndClippingUseCommonPipeline_AndInteriorMissingDataFails()
        {
            WithText(Header + "\n" + Row0 + "\n" + Row1 + "\n" + Row2, path =>
            {
                var data = Source(path).Load(new HistoricalBarRequest("BTCUSDT", T.AddMinutes(1), T.AddMinutes(2), TimeSpan.FromMinutes(1)));
                Assert.AreEqual(1, data.Bars.Count);
                Assert.AreEqual(102m, data.Bars[0].Close);
                var clipped = Source(path).Load(new HistoricalBarRequest("BTCUSDT", T.AddMinutes(1), T.AddMinutes(2), TimeSpan.FromMinutes(3)));
                Assert.AreEqual(0, clipped.Bars.Count);
                Assert.IsTrue(clipped.SkippedLeadingPartialBucket);
                Assert.IsTrue(clipped.SkippedTrailingPartialBucket);
            });
            WithText(Header + "\n" + Row0 + "\n" + Row2,
                path => Reject<ArgumentException>(() => Source(path).Load(Request())));
        }

        private static HistoricalBarRequest Request()
        { return new HistoricalBarRequest("BTCUSDT", T, T.AddMinutes(3), TimeSpan.FromMinutes(3)); }
        private static CsvHistoricalBarSource Source(string path)
        { return new CsvHistoricalBarSource(path, "fixture", () => T.AddDays(1)); }
        private static TException Reject<TException>(Action action) where TException : Exception
        {
            try { action(); } catch (TException error) { return error; }
            Assert.Fail("Expected " + typeof(TException).Name); return null;
        }
        private static byte[] Combine(byte[] a, byte[] b)
        {
            var bytes = new byte[a.Length + b.Length];
            Buffer.BlockCopy(a, 0, bytes, 0, a.Length); Buffer.BlockCopy(b, 0, bytes, a.Length, b.Length);
            return bytes;
        }
        private static void WithText(string text, Action<string> assertion)
        { WithBytes(new UTF8Encoding(false, true).GetBytes(text), assertion); }
        private static void WithBytes(byte[] bytes, Action<string> assertion)
        {
            string directory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "HistoricalBarTests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "bars.csv");
            Directory.CreateDirectory(directory);
            try { File.WriteAllBytes(path, bytes); assertion(path); }
            finally { Directory.Delete(directory, true); }
        }
    }
}
