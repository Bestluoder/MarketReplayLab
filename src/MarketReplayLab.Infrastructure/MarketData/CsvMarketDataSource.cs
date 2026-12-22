using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Infrastructure.MarketData
{
    public sealed class CsvMarketDataSource : IMarketDataSource
    {
        private static readonly string[] ExpectedHeader =
        {
            "TimestampUtc",
            "Symbol",
            "Price",
            "Volume"
        };

        private const NumberStyles PriceStyles =
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

        private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

        private readonly string _path;

        public CsvMarketDataSource(string path)
        {
            if (path == null)
            {
                throw new ArgumentNullException(nameof(path));
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("CSV file path cannot be empty or whitespace.", nameof(path));
            }

            _path = path;
        }

        public IReadOnlyList<MarketTick> Load()
        {
            string[] lines = ReadAllLinesStrictUtf8();
            ValidateHeader(lines);

            var ticks = new List<MarketTick>();
            DateTimeOffset? previousTimestampUtc = null;

            for (int index = 1; index < lines.Length; index++)
            {
                int lineNumber = index + 1;
                MarketTick tick = ParseRow(lines[index], lineNumber);

                if (previousTimestampUtc.HasValue
                    && tick.TimestampUtc < previousTimestampUtc.Value)
                {
                    throw CreateFormatException(
                        lineNumber,
                        "TimestampUtc",
                        "Timestamp moves backwards relative to the preceding row.");
                }

                ticks.Add(tick);
                previousTimestampUtc = tick.TimestampUtc;
            }

            return new ReadOnlyCollection<MarketTick>(ticks);
        }

        private string[] ReadAllLinesStrictUtf8()
        {
            try
            {
                using (var stream = new FileStream(
                    _path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read))
                {
                    int contentOffset = GetUtf8ContentOffset(stream);
                    stream.Position = contentOffset;

                    using (var reader = new StreamReader(
                        stream,
                        StrictUtf8,
                        false))
                    {
                        var lines = new List<string>();
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            lines.Add(line);
                        }

                        return lines.ToArray();
                    }
                }
            }
            catch (DecoderFallbackException exception)
            {
                throw CreateFormatException(
                    1,
                    "Header",
                    "CSV input must contain valid UTF-8 text.",
                    exception);
            }
        }

        private static int GetUtf8ContentOffset(Stream stream)
        {
            var prefix = new byte[4];
            int bytesRead = 0;

            while (bytesRead < prefix.Length)
            {
                int count = stream.Read(prefix, bytesRead, prefix.Length - bytesRead);
                if (count == 0)
                {
                    break;
                }

                bytesRead += count;
            }

            if ((bytesRead >= 4
                    && prefix[0] == 0xFF
                    && prefix[1] == 0xFE
                    && prefix[2] == 0x00
                    && prefix[3] == 0x00)
                || (bytesRead >= 4
                    && prefix[0] == 0x00
                    && prefix[1] == 0x00
                    && prefix[2] == 0xFE
                    && prefix[3] == 0xFF)
                || (bytesRead >= 2
                    && prefix[0] == 0xFF
                    && prefix[1] == 0xFE)
                || (bytesRead >= 2
                    && prefix[0] == 0xFE
                    && prefix[1] == 0xFF))
            {
                throw CreateFormatException(
                    1,
                    "Header",
                    "CSV input encoding must be UTF-8; UTF-16 and UTF-32 are not supported.");
            }

            if (bytesRead >= 3
                && prefix[0] == 0xEF
                && prefix[1] == 0xBB
                && prefix[2] == 0xBF)
            {
                return 3;
            }

            return 0;
        }

        private static void ValidateHeader(string[] lines)
        {
            if (lines.Length == 0)
            {
                throw CreateFormatException(1, "Header", "Header is required.");
            }

            string[] fields = lines[0].Split(new[] { ',' }, StringSplitOptions.None);
            if (fields.Length != ExpectedHeader.Length)
            {
                throw CreateFormatException(
                    1,
                    "Header",
                    "Header must contain exactly four columns.");
            }

            for (int index = 0; index < ExpectedHeader.Length; index++)
            {
                if (!string.Equals(
                    fields[index].Trim(),
                    ExpectedHeader[index],
                    StringComparison.OrdinalIgnoreCase))
                {
                    throw CreateFormatException(
                        1,
                        "Header",
                        "Header columns are missing, duplicated, or out of order.");
                }
            }
        }

        private static MarketTick ParseRow(string line, int lineNumber)
        {
            if (string.IsNullOrWhiteSpace(line)
                || line.TrimStart().StartsWith("#", StringComparison.Ordinal)
                || line.IndexOf('"') >= 0)
            {
                throw CreateFormatException(
                    lineNumber,
                    "Row",
                    "Blank, comment-like, or quoted rows are not supported by CSV v1.");
            }

            string[] fields = line.Split(new[] { ',' }, StringSplitOptions.None);
            if (fields.Length != ExpectedHeader.Length)
            {
                throw CreateFormatException(
                    lineNumber,
                    "Row",
                    "Data row must contain exactly four columns.");
            }

            for (int index = 0; index < fields.Length; index++)
            {
                fields[index] = fields[index].Trim();
            }

            DateTimeOffset timestamp;
            if (!DateTimeOffset.TryParseExact(
                fields[0],
                "O",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out timestamp))
            {
                throw CreateFormatException(
                    lineNumber,
                    "TimestampUtc",
                    "Timestamp is not a valid ISO-8601 round-trip value.");
            }

            decimal price;
            if (!decimal.TryParse(
                fields[2],
                PriceStyles,
                CultureInfo.InvariantCulture,
                out price))
            {
                throw CreateFormatException(
                    lineNumber,
                    "Price",
                    "Price is not a valid invariant decimal value.");
            }

            long volume;
            if (!long.TryParse(
                fields[3],
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out volume))
            {
                throw CreateFormatException(
                    lineNumber,
                    "Volume",
                    "Volume is not a valid invariant integer value.");
            }

            try
            {
                return new MarketTick(fields[1], timestamp, price, volume);
            }
            catch (ArgumentException exception)
            {
                string fieldName = GetFieldName(exception.ParamName);
                throw CreateFormatException(
                    lineNumber,
                    fieldName,
                    "Value violates the MarketTick contract.",
                    exception);
            }
        }

        private static string GetFieldName(string parameterName)
        {
            switch (parameterName)
            {
                case "symbol":
                    return "Symbol";
                case "price":
                    return "Price";
                case "volume":
                    return "Volume";
                default:
                    return "Row";
            }
        }

        private static CsvMarketDataFormatException CreateFormatException(
            int lineNumber,
            string fieldName,
            string detail,
            Exception innerException = null)
        {
            string message = string.Format(
                CultureInfo.InvariantCulture,
                "CSV format error at line {0}, field {1}: {2}",
                lineNumber,
                fieldName,
                detail);

            return new CsvMarketDataFormatException(
                lineNumber,
                fieldName,
                message,
                innerException);
        }
    }
}
