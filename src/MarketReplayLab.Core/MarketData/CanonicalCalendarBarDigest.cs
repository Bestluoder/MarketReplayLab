using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// mrl-bars-v2, calendar only. UTF-8 without BOM, LF records including final LF, every field quoted,
    /// embedded quotes doubled. Record 1: version, interval kind (UtcWeek/UtcMonth), symbol, volume unit.
    /// Record 2: Symbol,StartTimeUtc,EndTimeUtc,Open,High,Low,Close,Volume. Remaining rows: accepted Bars
    /// in validated order. UTC seven fractional digits + Z; invariant decimals up to 28 fractional digits,
    /// no exponent/grouping/trailing fractional zeroes. Unit text is exact, not trimmed or normalized.
    /// Retrieval time, request bounds, provider/name, base aggregation width and page layout are excluded.
    /// No raw HTTP content is asserted. Fixed v1 bytes/algorithm are deliberately not reused or changed.
    /// </summary>
    internal static class CanonicalCalendarBarDigest
    {
        internal static string Compute(CalendarHistoricalBarDataSet data, string volumeUnit)
        {
            if (string.IsNullOrWhiteSpace(volumeUnit)) throw new ArgumentException("Volume units are required.", nameof(volumeUnit));
            string kind;
            switch (data.TargetInterval.Kind)
            {
                case BarIntervalKind.UtcWeek: kind = "UtcWeek"; break;
                case BarIntervalKind.UtcMonth: kind = "UtcMonth"; break;
                default: throw new ArgumentException("v2 is calendar only.", nameof(data));
            }
            var text = new StringBuilder();
            Row(text, "mrl-bars-v2", kind, data.Symbol, volumeUnit);
            Row(text, "Symbol", "StartTimeUtc", "EndTimeUtc", "Open", "High", "Low", "Close", "Volume");
            foreach (var b in data.Bars)
                Row(text, b.Symbol, Time(b.StartTimeUtc), Time(b.EndTimeUtc), Number(b.Open), Number(b.High), Number(b.Low), Number(b.Close), Number(b.Volume));
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(new UTF8Encoding(false, true).GetBytes(text.ToString()))).Replace("-", "").ToLowerInvariant();
        }
        private static string Number(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
        private static string Time(DateTimeOffset value) => value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        private static void Row(StringBuilder text, params string[] fields)
        { text.Append(string.Join(",", fields.Select(f => "\"" + f.Replace("\"", "\"\"") + "\""))); text.Append('\n'); }
    }
}
