using System;
using System.Globalization;

namespace MarketReplayLab.Core.Indicators
{
    /// <summary>Display-only configuration. Never passed to a strategy or execution coordinator.</summary>
    public sealed class SmaIndicatorSettings
    {
        public SmaIndicatorSettings(int period)
        {
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            Period = period; Id = "sma-" + period.ToString(CultureInfo.InvariantCulture);
        }
        public string Id { get; }
        public int Period { get; }
    }
}
