using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>Fixed UTC durations only. Calendar weeks/months/years are not represented.</summary>
    public sealed class FixedBarInterval
    {
        internal FixedBarInterval(string label, string shortLabel, int minutes, string binanceCode, bool common)
        { Label = label; ShortLabel = shortLabel; Interval = TimeSpan.FromMinutes(minutes); BinanceCode = binanceCode; IsCommon = common; }
        public string Label { get; }
        public string ShortLabel { get; }
        public TimeSpan Interval { get; }
        public string BinanceCode { get; }
        public bool IsCommon { get; }
    }
    public static class FixedBarIntervalCatalog
    {
        public static IReadOnlyList<FixedBarInterval> All { get; } = Array.AsReadOnly(new[]
        {
            new FixedBarInterval("1 minute", "1m", 1, "1m", true),
            new FixedBarInterval("3 minutes", "3m", 3, "3m", false),
            new FixedBarInterval("5 minutes", "5m", 5, "5m", true),
            new FixedBarInterval("15 minutes", "15m", 15, "15m", true),
            new FixedBarInterval("30 minutes", "30m", 30, "30m", true),
            new FixedBarInterval("1 hour", "1h", 60, "1h", true),
            new FixedBarInterval("2 hours", "2h", 120, "2h", false),
            new FixedBarInterval("4 hours", "4h", 240, "4h", true),
            new FixedBarInterval("1 day (UTC)", "1D", 1440, "1d", true)
        });
        public static FixedBarInterval Find(TimeSpan interval)
        {
            foreach (var item in All) if (item.Interval == interval) return item;
            return null;
        }
    }
}
