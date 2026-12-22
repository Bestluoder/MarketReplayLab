using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CsvMarketDataSourceTests
    {
        private const string Header = "TimestampUtc,Symbol,Price,Volume";
        private const string FirstTimestamp = "2026-09-14T01:30:00.0000000+00:00";
        private const string SecondTimestamp = "2026-09-14T01:30:01.0000000+00:00";

        [TestMethod]
        public void GivenValidSingleRow_WhenLoaded_ThenMarketTickContainsParsedValues()
        {
            WithCsv(
                Header + "\n" + FirstTimestamp + ",AAPL,229.15,100\n",
                path =>
                {
                    IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                    Assert.AreEqual(1, ticks.Count);
                    Assert.AreEqual("AAPL", ticks[0].Symbol);
                    Assert.AreEqual(
                        new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero),
                        ticks[0].TimestampUtc);
                    Assert.AreEqual(229.15m, ticks[0].Price);
                    Assert.AreEqual(100L, ticks[0].Volume);
                });
        }

        [TestMethod]
        public void GivenMultipleMixedSymbolRows_WhenLoaded_ThenAllTicksPreserveSourceOrder()
        {
            string content = Header + "\n"
                + FirstTimestamp + ",AAPL,229.15,100\n"
                + SecondTimestamp + ",2330,1250.5,0\n";

            WithCsv(content, path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                Assert.AreEqual(2, ticks.Count);
                Assert.AreEqual("AAPL", ticks[0].Symbol);
                Assert.AreEqual("2330", ticks[1].Symbol);
            });
        }

        [TestMethod]
        public void GivenHeaderOnly_WhenLoaded_ThenEmptySnapshotIsReturned()
        {
            WithCsv(Header, path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                Assert.AreEqual(0, ticks.Count);
                AssertReadOnly(ticks);
            });
        }

        [TestMethod]
        public void GivenSupportedSymbolShapes_WhenLoaded_ThenMarketTickNormalizesWithoutExtraRestrictions()
        {
            string content = Header + "\n"
                + FirstTimestamp + ",  aapl  ,1,1\n"
                + FirstTimestamp + ",2330,1,1\n"
                + FirstTimestamp + ",BRK.B,1,1\n"
                + FirstTimestamp + ",BTC-USD,1,1";

            WithCsv(content, path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                CollectionAssert.AreEqual(
                    new[] { "AAPL", "2330", "BRK.B", "BTC-USD" },
                    Symbols(ticks));
            });
        }

        [TestMethod]
        public void GivenNonZeroOffsetTimestamp_WhenLoaded_ThenMarketTickStoresUtc()
        {
            string row = "2026-09-14T09:30:00.0000000+08:00,AAPL,1,1";

            WithCsv(Header + "\n" + row, path =>
            {
                MarketTick tick = new CsvMarketDataSource(path).Load()[0];

                Assert.AreEqual(TimeSpan.Zero, tick.TimestampUtc.Offset);
                Assert.AreEqual(
                    new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero),
                    tick.TimestampUtc);
            });
        }

        [TestMethod]
        public void GivenDecimalPriceAndZeroVolume_WhenLoaded_ThenExactValuesAreRetained()
        {
            WithCsv(Header + "\n" + FirstTimestamp + ",AAPL,0.0000001,0", path =>
            {
                MarketTick tick = new CsvMarketDataSource(path).Load()[0];

                Assert.AreEqual(0.0000001m, tick.Price);
                Assert.AreEqual(0L, tick.Volume);
                Assert.AreEqual(typeof(decimal), tick.Price.GetType());
                Assert.AreEqual(typeof(long), tick.Volume.GetType());
            });
        }

        [TestMethod]
        public void GivenEqualTimestampsAndDuplicateTicks_WhenLoaded_ThenRowsRemainInSourceOrderWithoutDeduplication()
        {
            string content = Header + "\n"
                + FirstTimestamp + ",AAPL,1,1\n"
                + FirstTimestamp + ",MSFT,2,2\n"
                + FirstTimestamp + ",AAPL,1,1";

            WithCsv(content, path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                Assert.AreEqual(3, ticks.Count);
                CollectionAssert.AreEqual(new[] { "AAPL", "MSFT", "AAPL" }, Symbols(ticks));
                Assert.AreEqual(ticks[0], ticks[2]);
                Assert.AreNotSame(ticks[0], ticks[2]);
            });
        }

        [TestMethod]
        public void GivenFileChangesBetweenLoads_WhenLoadedAgain_ThenASeparateFreshSnapshotIsReturned()
        {
            WithCsv(Header + "\n" + FirstTimestamp + ",AAPL,1,1", path =>
            {
                var source = new CsvMarketDataSource(path);
                IReadOnlyList<MarketTick> first = source.Load();

                WriteUtf8(path, Header + "\n" + FirstTimestamp + ",MSFT,2,2", false);
                IReadOnlyList<MarketTick> second = source.Load();

                Assert.AreNotSame(first, second);
                Assert.AreEqual("AAPL", first[0].Symbol);
                Assert.AreEqual("MSFT", second[0].Symbol);
            });
        }

        [TestMethod]
        public void GivenSuccessfulSnapshot_WhenCallerAttemptsMutation_ThenAddRemoveAndClearAreRejected()
        {
            WithCsv(Header + "\n" + FirstTimestamp + ",AAPL,1,1", path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();
                var list = ticks as IList<MarketTick>;

                Assert.IsNotNull(list);
                Assert.IsTrue(list.IsReadOnly);
                CaptureException<NotSupportedException>(() => list.Add(ticks[0]));
                CaptureException<NotSupportedException>(() => list.Remove(ticks[0]));
                CaptureException<NotSupportedException>(() => list.Clear());
                Assert.AreEqual(1, ticks.Count);
            });
        }

        [TestMethod]
        public void GivenUtf8BomLfOrCrLf_WhenLoaded_ThenAllSupportedEncodingsAndLineEndingsParse()
        {
            string[] lineEndings = { "\n", "\r\n" };

            foreach (string lineEnding in lineEndings)
            {
                foreach (bool emitBom in new[] { false, true })
                {
                    string content = Header + lineEnding
                        + FirstTimestamp + ",AAPL,1,1" + lineEnding;

                    WithCsv(content, path =>
                    {
                        Assert.AreEqual(1, new CsvMarketDataSource(path).Load().Count);
                    }, emitBom);
                }
            }
        }

        [TestMethod]
        public void GivenUtf16LeBom_WhenLoaded_ThenEncodingFormatErrorIsReported()
        {
            AssertUnsupportedBomIsRejected(
                new byte[] { 0xFF, 0xFE },
                new UnicodeEncoding(false, true, true));
        }

        [TestMethod]
        public void GivenUtf16BeBom_WhenLoaded_ThenEncodingFormatErrorIsReported()
        {
            AssertUnsupportedBomIsRejected(
                new byte[] { 0xFE, 0xFF },
                new UnicodeEncoding(true, true, true));
        }

        [TestMethod]
        public void GivenUtf32LeBom_WhenLoaded_ThenEncodingFormatErrorIsReported()
        {
            AssertUnsupportedBomIsRejected(
                new byte[] { 0xFF, 0xFE, 0x00, 0x00 },
                new UTF32Encoding(false, true, true));
        }

        [TestMethod]
        public void GivenUtf32BeBom_WhenLoaded_ThenEncodingFormatErrorIsReported()
        {
            AssertUnsupportedBomIsRejected(
                new byte[] { 0x00, 0x00, 0xFE, 0xFF },
                new UTF32Encoding(true, true, true));
        }

        [TestMethod]
        public void GivenMalformedUtf8_WhenLoaded_ThenEncodingFormatErrorRetainsDecoderFailure()
        {
            byte[] validPrefix = new UTF8Encoding(false, true).GetBytes(
                Header + "\n" + FirstTimestamp + ",AAPL,1,1\n");
            byte[] bytes = Combine(validPrefix, new byte[] { 0xC3, 0x28 });

            WithBytes(bytes, path =>
            {
                CsvMarketDataFormatException exception = AssertEncodingFormatError(path);

                Assert.IsNotNull(exception.InnerException);
                Assert.AreEqual(typeof(DecoderFallbackException), exception.InnerException.GetType());

                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }

                byte[] corrected = new UTF8Encoding(false, true).GetBytes(
                    Header + "\n" + FirstTimestamp + ",MSFT,2,2");
                File.WriteAllBytes(path, corrected);

                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();
                Assert.AreEqual(1, ticks.Count);
                Assert.AreEqual("MSFT", ticks[0].Symbol);
            });
        }

        [TestMethod]
        public void GivenNullPath_WhenConstructed_ThenArgumentNullExceptionNamesPath()
        {
            ArgumentNullException exception = CaptureException<ArgumentNullException>(
                () => new CsvMarketDataSource(null));

            Assert.AreEqual("path", exception.ParamName);
        }

        [TestMethod]
        public void GivenEmptyOrWhitespacePath_WhenConstructed_ThenArgumentExceptionNamesPath()
        {
            foreach (string path in new[] { string.Empty, " ", "\t\r\n" })
            {
                ArgumentException exception = CaptureException<ArgumentException>(
                    () => new CsvMarketDataSource(path));

                Assert.AreEqual("path", exception.ParamName);
            }
        }

        [TestMethod]
        public void GivenMissingFile_WhenLoaded_ThenFileNotFoundExceptionIsNotWrapped()
        {
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "missing-" + Guid.NewGuid().ToString("N") + ".csv");

            CaptureException<FileNotFoundException>(() => new CsvMarketDataSource(path).Load());
        }

        [TestMethod]
        public void GivenEmptyFile_WhenLoaded_ThenHeaderFormatErrorPointsToPhysicalLineOne()
        {
            WithCsv(string.Empty, path => AssertFormatError(path, 1, "Header"));
        }

        [TestMethod]
        public void GivenMissingExtraDuplicateOrReorderedHeader_WhenLoaded_ThenHeaderIsRejected()
        {
            string[] invalidHeaders =
            {
                "TimestampUtc,Symbol,Price",
                "TimestampUtc,Symbol,Price,Volume,Extra",
                "TimestampUtc,Symbol,Price,Price",
                "Symbol,TimestampUtc,Price,Volume"
            };

            foreach (string header in invalidHeaders)
            {
                WithCsv(header, path => AssertFormatError(path, 1, "Header"));
            }
        }

        [TestMethod]
        public void GivenCaseDifferencesAndWhitespaceAroundHeaderFields_WhenLoaded_ThenHeaderIsAccepted()
        {
            string header = " timestamputc , SYMBOL , price , Volume ";

            WithCsv(header, path => Assert.AreEqual(0, new CsvMarketDataSource(path).Load().Count));
        }

        [TestMethod]
        public void GivenWrongColumnCountBlankCommentOrQuotedRow_WhenLoaded_ThenRowFormatErrorIsReported()
        {
            string validRow = FirstTimestamp + ",AAPL,1,1";
            string[] invalidRows =
            {
                FirstTimestamp + ",AAPL,1",
                FirstTimestamp + ",AAPL,1,1,Extra",
                string.Empty,
                " \t ",
                "# no comments",
                "#,not,data,row",
                FirstTimestamp + ",\"AAPL\",1,1",
                FirstTimestamp + ",\"AAPL,MSFT\",1,1"
            };

            foreach (string invalidRow in invalidRows)
            {
                string content = Header + "\n" + validRow + "\n" + invalidRow + "\n" + validRow;
                WithCsv(content, path => AssertFormatError(path, 3, "Row"));
            }
        }

        [TestMethod]
        public void GivenInvalidTimestamp_WhenLoaded_ThenTimestampFieldAndLineAreReported()
        {
            WithCsv(
                Header + "\nnot-a-timestamp,AAPL,1,1",
                path => AssertFormatError(path, 2, "TimestampUtc"));
        }

        [TestMethod]
        public void GivenInvalidPriceFormat_WhenLoaded_ThenPriceFieldAndLineAreReported()
        {
            WithCsv(
                Header + "\n" + FirstTimestamp + ",AAPL,not-a-price,1",
                path => AssertFormatError(path, 2, "Price"));
        }

        [TestMethod]
        public void GivenZeroOrNegativePrice_WhenLoaded_ThenMarketTickFailureIsWrappedForPrice()
        {
            foreach (string price in new[] { "0", "-0.01" })
            {
                string content = Header + "\n" + FirstTimestamp + ",AAPL," + price + ",1";
                WithCsv(content, path =>
                {
                    CsvMarketDataFormatException exception = AssertFormatError(path, 2, "Price");

                    Assert.IsNotNull(exception.InnerException);
                    Assert.AreEqual(
                        typeof(ArgumentOutOfRangeException),
                        exception.InnerException.GetType());
                    Assert.AreEqual(
                        "price",
                        ((ArgumentOutOfRangeException)exception.InnerException).ParamName);
                });
            }
        }

        [TestMethod]
        public void GivenInvalidVolumeFormat_WhenLoaded_ThenVolumeFieldAndLineAreReported()
        {
            WithCsv(
                Header + "\n" + FirstTimestamp + ",AAPL,1,1.5",
                path => AssertFormatError(path, 2, "Volume"));
        }

        [TestMethod]
        public void GivenNegativeVolume_WhenLoaded_ThenMarketTickFailureIsWrappedForVolume()
        {
            WithCsv(Header + "\n" + FirstTimestamp + ",AAPL,1,-1", path =>
            {
                CsvMarketDataFormatException exception = AssertFormatError(path, 2, "Volume");

                Assert.IsNotNull(exception.InnerException);
                Assert.AreEqual(typeof(ArgumentOutOfRangeException), exception.InnerException.GetType());
                Assert.AreEqual(
                    "volume",
                    ((ArgumentOutOfRangeException)exception.InnerException).ParamName);
            });
        }

        [TestMethod]
        public void GivenWhitespaceSymbol_WhenLoaded_ThenMarketTickFailureIsWrappedForSymbol()
        {
            WithCsv(Header + "\n" + FirstTimestamp + ",   ,1,1", path =>
            {
                CsvMarketDataFormatException exception = AssertFormatError(path, 2, "Symbol");

                Assert.IsNotNull(exception.InnerException);
                Assert.AreEqual(typeof(ArgumentException), exception.InnerException.GetType());
                Assert.AreEqual("symbol", ((ArgumentException)exception.InnerException).ParamName);
            });
        }

        [TestMethod]
        public void GivenTimestampRegression_WhenLoaded_ThenCurrentTimestampFieldAndLineAreReported()
        {
            string content = Header + "\n"
                + SecondTimestamp + ",AAPL,1,1\n"
                + FirstTimestamp + ",MSFT,1,1";

            WithCsv(content, path => AssertFormatError(path, 3, "TimestampUtc"));
        }

        [TestMethod]
        public void GivenDifferentOffsetsForSameInstant_WhenLoaded_ThenUtcOrderingAllowsEquality()
        {
            string content = Header + "\n"
                + "2026-09-14T09:30:00.0000000+08:00,AAPL,1,1\n"
                + "2026-09-14T01:30:00.0000000+00:00,MSFT,1,1";

            WithCsv(content, path =>
            {
                IReadOnlyList<MarketTick> ticks = new CsvMarketDataSource(path).Load();

                Assert.AreEqual(2, ticks.Count);
                Assert.AreEqual(ticks[0].TimestampUtc, ticks[1].TimestampUtc);
                CollectionAssert.AreEqual(new[] { "AAPL", "MSFT" }, Symbols(ticks));
            });
        }

        [TestMethod]
        public void GivenInvalidLaterRow_WhenLoadFailsThenFileIsCorrected_ThenNoPartialStateLeaksIntoNextLoad()
        {
            string invalid = Header + "\n"
                + FirstTimestamp + ",AAPL,1,1\n"
                + SecondTimestamp + ",MSFT,not-a-price,2";

            WithCsv(invalid, path =>
            {
                var source = new CsvMarketDataSource(path);
                AssertFormatError(source, 3, "Price");

                WriteUtf8(path, Header + "\n" + FirstTimestamp + ",2330,3,0", false);
                IReadOnlyList<MarketTick> ticks = source.Load();

                Assert.AreEqual(1, ticks.Count);
                Assert.AreEqual("2330", ticks[0].Symbol);
            });
        }

        [TestMethod]
        public void GivenNonInvariantCurrentCulture_WhenLoaded_ThenTimestampAndDecimalUseInvariantCulture()
        {
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
                WithCsv(Header + "\n" + FirstTimestamp + ",AAPL,1234.56,1", path =>
                {
                    MarketTick tick = new CsvMarketDataSource(path).Load()[0];

                    Assert.AreEqual(1234.56m, tick.Price);
                    Assert.AreEqual(TimeSpan.Zero, tick.TimestampUtc.Offset);
                });
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = originalCulture;
            }
        }

        [TestMethod]
        public void GivenPublicContracts_WhenInspected_ThenPortAndFormatExceptionHaveRequiredShape()
        {
            Type sourceType = typeof(IMarketDataSource);
            Type exceptionType = typeof(CsvMarketDataFormatException);

            Assert.IsTrue(sourceType.IsInterface);
            Assert.AreEqual(typeof(IReadOnlyList<MarketTick>), sourceType.GetMethod("Load").ReturnType);
            Assert.IsTrue(sourceType.IsAssignableFrom(typeof(CsvMarketDataSource)));
            Assert.IsTrue(exceptionType.IsSealed);
            Assert.IsTrue(typeof(FormatException).IsAssignableFrom(exceptionType));

            foreach (string propertyName in new[] { "LineNumber", "FieldName" })
            {
                PropertyInfo property = exceptionType.GetProperty(propertyName);
                Assert.IsNotNull(property);
                Assert.IsFalse(property.CanWrite);
                Assert.IsNull(property.GetSetMethod());
            }

            Assert.AreEqual(typeof(int), exceptionType.GetProperty("LineNumber").PropertyType);
            Assert.AreEqual(typeof(string), exceptionType.GetProperty("FieldName").PropertyType);
        }

        private static string[] Symbols(IReadOnlyList<MarketTick> ticks)
        {
            var symbols = new string[ticks.Count];
            for (int index = 0; index < ticks.Count; index++)
            {
                symbols[index] = ticks[index].Symbol;
            }

            return symbols;
        }

        private static void AssertReadOnly(IReadOnlyList<MarketTick> ticks)
        {
            var list = ticks as IList<MarketTick>;
            Assert.IsNotNull(list);
            Assert.IsTrue(list.IsReadOnly);
            CaptureException<NotSupportedException>(
                () => list.Add(new MarketTick(
                    "AAPL",
                    new DateTimeOffset(2026, 9, 14, 1, 30, 0, TimeSpan.Zero),
                    1m,
                    0L)));
        }

        private static CsvMarketDataFormatException AssertFormatError(
            string path,
            int expectedLineNumber,
            string expectedFieldName)
        {
            return AssertFormatError(
                new CsvMarketDataSource(path),
                expectedLineNumber,
                expectedFieldName);
        }

        private static CsvMarketDataFormatException AssertFormatError(
            CsvMarketDataSource source,
            int expectedLineNumber,
            string expectedFieldName)
        {
            CsvMarketDataFormatException exception =
                CaptureException<CsvMarketDataFormatException>(() => source.Load());

            Assert.AreEqual(expectedLineNumber, exception.LineNumber);
            Assert.AreEqual(expectedFieldName, exception.FieldName);
            StringAssert.Contains(exception.Message, expectedLineNumber.ToString(CultureInfo.InvariantCulture));
            StringAssert.Contains(exception.Message, expectedFieldName);
            return exception;
        }

        private static TException CaptureException<TException>(Action action)
            where TException : Exception
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                Assert.AreEqual(typeof(TException), exception.GetType());
                return (TException)exception;
            }

            Assert.Fail("Expected exception of type {0}.", typeof(TException).FullName);
            return null;
        }

        private static void WithCsv(string content, Action<string> assertion, bool emitBom = false)
        {
            string directory = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "CsvMarketDataSourceTests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "ticks.csv");

            Directory.CreateDirectory(directory);
            try
            {
                WriteUtf8(path, content, emitBom);
                assertion(path);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        private static void WithBytes(byte[] bytes, Action<string> assertion)
        {
            string directory = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "CsvMarketDataSourceEncodingTests-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(directory, "ticks.csv");

            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllBytes(path, bytes);
                assertion(path);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        private static void AssertUnsupportedBomIsRejected(
            byte[] expectedPreamble,
            Encoding encoding)
        {
            byte[] preamble = encoding.GetPreamble();
            CollectionAssert.AreEqual(expectedPreamble, preamble);

            byte[] content = encoding.GetBytes(
                Header + "\n" + FirstTimestamp + ",AAPL,1,1");
            byte[] bytes = Combine(preamble, content);

            WithBytes(bytes, path =>
            {
                AssertEncodingFormatError(path);

                using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                }
            });
        }

        private static CsvMarketDataFormatException AssertEncodingFormatError(string path)
        {
            CsvMarketDataFormatException exception = AssertFormatError(path, 1, "Header");
            StringAssert.Contains(exception.Message, "UTF-8");
            return exception;
        }

        private static byte[] Combine(byte[] first, byte[] second)
        {
            var result = new byte[first.Length + second.Length];
            Buffer.BlockCopy(first, 0, result, 0, first.Length);
            Buffer.BlockCopy(second, 0, result, first.Length, second.Length);
            return result;
        }

        private static void WriteUtf8(string path, string content, bool emitBom)
        {
            File.WriteAllText(path, content, new UTF8Encoding(emitBom));
        }
    }
}
