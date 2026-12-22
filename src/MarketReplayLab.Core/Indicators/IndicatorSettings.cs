using System;
using System.Collections.Generic;
using System.Globalization;
using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Indicators
{
    public enum IndicatorKind { SMA, EMA, RSI }

    /// <summary>Display configuration only; never a strategy parameter.</summary>
    public sealed class IndicatorSettings
    {
        public IndicatorSettings(IndicatorKind kind, int period)
        {
            if (!Enum.IsDefined(typeof(IndicatorKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            Kind = kind; Period = period;
            Id = kind.ToString().ToLowerInvariant() + "-" + period.ToString(CultureInfo.InvariantCulture);
        }
        public IndicatorKind Kind { get; }
        public int Period { get; }
        public string Id { get; }
    }

    /// <summary>Bar-identity/index-aligned display values. Null denotes an incomplete warmup.</summary>
    public interface IIndicatorSeries
    {
        IndicatorKind Kind { get; }
        int Period { get; }
        IReadOnlyList<Bar> Bars { get; }
        IReadOnlyList<decimal?> Values { get; }
    }
}
