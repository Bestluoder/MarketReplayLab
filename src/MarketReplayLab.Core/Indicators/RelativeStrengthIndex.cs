using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Indicators
{
    public sealed class RsiSeries : IIndicatorSeries
    {
        internal RsiSeries(int period, List<Bar> bars, List<decimal?> values)
        { Period = period; Bars = bars.AsReadOnly(); Values = values.AsReadOnly(); }
        public IndicatorKind Kind => IndicatorKind.RSI;
        public int Period { get; }
        public IReadOnlyList<Bar> Bars { get; }
        public IReadOnlyList<decimal?> Values { get; }
    }

    /// <summary>
    /// Display-only Wilder RSI on observed closes: first N changes seed average gain/loss,
    /// then (previous*(N-1)+current)/N. First value is on Bar N+1; no gap filling or rounding.
    /// Flat averages map to 50, no loss to 100, no gain to 0. Other values use
    /// 100-100/(1+averageGain/averageLoss), in exactly that checked-decimal operation order.
    /// No externally visible state or partial series survives invalid input or overflow.
    /// </summary>
    public static class RelativeStrengthIndex
    {
        public static RsiSeries CalculateSeries(IReadOnlyList<Bar> bars, int period)
        {
            if (bars == null) throw new ArgumentNullException(nameof(bars));
            if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
            var owned = new List<Bar>(bars);
            var values = new List<decimal?>(owned.Count);
            StrategyInputState input = null;
            decimal avgGain = 0m, avgLoss = 0m;
            checked
            {
                for (int i = 0; i < owned.Count; i++)
                {
                    Bar bar = owned[i];
                    if (bar == null) throw new ArgumentException("Bars cannot contain null.", nameof(bars));
                    if (input == null) input = new StrategyInputState(bar.Symbol);
                    input.Validate(bar);
                    // Avoid N+1 integer overflow and period-sized allocation; validate the entire prefix.
                    if (i == 0 || owned.Count <= period) values.Add(null);
                    else
                    {
                        decimal change = bar.Close - owned[i - 1].Close;
                        decimal gain = Math.Max(0m, change), loss = Math.Max(0m, -change);
                        if (i <= period)
                        {
                            avgGain += gain; avgLoss += loss;
                            if (i == period) { avgGain /= period; avgLoss /= period; }
                        }
                        else
                        {
                            avgGain = (avgGain * (period - 1m) + gain) / period;
                            avgLoss = (avgLoss * (period - 1m) + loss) / period;
                        }
                        values.Add(i < period ? (decimal?)null : Value(avgGain, avgLoss));
                    }
                    input.Commit(bar);
                }
            }
            return new RsiSeries(period, owned, values);
        }
        private static decimal Value(decimal gain, decimal loss)
        {
            if (gain == 0m && loss == 0m) return 50m;
            if (loss == 0m) return 100m;
            if (gain == 0m) return 0m;
            return checked(100m - 100m / (1m + gain / loss));
        }
    }
}
