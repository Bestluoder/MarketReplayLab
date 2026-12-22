using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Indicators
{
    /// <summary>Owned immutable Bar/index-aligned values; incomplete windows are null, not zero.</summary>
    public sealed class SmaSeries : IIndicatorSeries
    {
        internal SmaSeries(int period, List<Bar> bars, List<decimal?> values)
        { Period = period; Bars = bars.AsReadOnly(); Values = values.AsReadOnly(); }
        public int Period { get; }
        public IndicatorKind Kind => IndicatorKind.SMA;
        public IReadOnlyList<Bar> Bars { get; }
        public IReadOnlyList<decimal?> Values { get; }
    }

    /// <summary>
    /// One arithmetic source for strategy and chart: sum the last N observed closes chronologically
    /// in checked decimal, then divide once. No rolling-sum reassociation, time fill or rounding.
    /// A series is published only after validation/calculation succeeds for its entire supplied prefix.
    /// </summary>
    public static class SimpleMovingAverage
    {
        internal static decimal? Window(IReadOnlyList<decimal> closes, int period)
        {
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            if (closes == null) throw new ArgumentNullException(nameof(closes));
            if (closes.Count < period) return null;
            decimal sum = 0m;
            for (int i = closes.Count - period; i < closes.Count; i++) sum = checked(sum + closes[i]);
            return sum / period;
        }

        public static SmaSeries CalculateSeries(IReadOnlyList<Bar> bars, int period)
        {
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            var owned = new List<Bar>(bars);
            var values = new List<decimal?>(owned.Count);
            var window = new List<decimal>();
            StrategyInputState input = null;
            foreach (Bar bar in owned)
            {
                if (bar == null) throw new ArgumentException("Bars cannot contain null.", nameof(bars));
                if (input == null) input = new StrategyInputState(bar.Symbol);
                input.Validate(bar);
                if (window.Count == period) window.RemoveAt(0);
                window.Add(bar.Close);
                values.Add(Window(window, period));
                input.Commit(bar);
            }
            return new SmaSeries(period, owned, values);
        }
    }
}
