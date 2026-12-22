using System;

namespace MarketReplayLab.Infrastructure.MarketData
{
    public sealed class CsvMarketDataFormatException : FormatException
    {
        public CsvMarketDataFormatException(int lineNumber, string fieldName, string message)
            : this(lineNumber, fieldName, message, null)
        {
        }

        public CsvMarketDataFormatException(
            int lineNumber,
            string fieldName,
            string message,
            Exception innerException)
            : base(message, innerException)
        {
            LineNumber = lineNumber;
            FieldName = fieldName;
        }

        public int LineNumber { get; }

        public string FieldName { get; }
    }
}
