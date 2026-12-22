using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Indicators
{
    public sealed class EmaSeries : IIndicatorSeries
    {
        internal EmaSeries(int period, List<Bar> bars, List<decimal?> values)
        { Period = period; Bars = bars.AsReadOnly(); Values = values.AsReadOnly(); }
        public IndicatorKind Kind => IndicatorKind.EMA;
        public int Period { get; }
        public IReadOnlyList<Bar> Bars { get; }
        public IReadOnlyList<decimal?> Values { get; }
    }

    /// <summary>
    /// Close-only display EMA. First N-1 values are absent; Nth is a checked chronological
    /// sum divided by N (SMA seed). Thereafter alpha=2/(N+1), current*alpha+previous*(1-alpha).
    /// Decimal operation order is intentional. No reassociation, rounding or future input.
    /// All state is local: validation/overflow failure publishes no partial series.
    /// </summary>
    public static class ExponentialMovingAverage
    {
        public static EmaSeries CalculateSeries(IReadOnlyList<Bar> bars, int period)
        {
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            var owned = new List<Bar>(bars);
            var values = new List<decimal?>(owned.Count);
            StrategyInputState input = null;
            decimal sum = 0m, previous = 0m;
            decimal alpha = 2m / (period + 1m); // decimal addition also handles int.MaxValue.
            for (int i = 0; i < owned.Count; i++)
            {
                Bar bar = owned[i];
                if (bar == null) throw new ArgumentException("Bars cannot contain null.", nameof(bars));
                if (input == null) input = new StrategyInputState(bar.Symbol);
                input.Validate(bar);
                // A prefix shorter than N has no seed calculation and needs no period-sized allocation.
                if (owned.Count < period) values.Add(null);
                else if (i < period)
                {
                    sum = checked(sum + bar.Close);
                    if (i == period - 1) { previous = sum / period; values.Add(previous); }
                    else values.Add(null);
                }
                else
                {
                    previous = checked(bar.Close * alpha + previous * (1m - alpha));
                    values.Add(previous);
                }
                input.Commit(bar);
            }
            return new EmaSeries(period, owned, values);
        }
    }
}
