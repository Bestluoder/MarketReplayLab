using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Runs
{
    /// <summary>
    /// One immutable dataset and identical explicit fixed-cost settings for every candidate.
    /// Positive initial cash is required by HistoricalPerformance. IDs use registry defaults,
    /// not tuned parameters; copied request order is presentation order, never a ranking.
    /// </summary>
    public sealed class HistoricalStrategyComparisonRequest
    {
        public HistoricalStrategyComparisonRequest(HistoricalBarDataSet dataSet, IEnumerable<string> strategyIds,
            decimal initialCash, long fixedOrderQuantity, decimal feePerExecution, decimal slippagePerUnit)
            : this(dataSet ?? throw new ArgumentNullException(nameof(dataSet)), null, strategyIds, initialCash, fixedOrderQuantity, feePerExecution, slippagePerUnit) { }

        // Named factory keeps legacy new Request(null, ...) unambiguous. No calendar-to-TimeSpan coercion.
        public static HistoricalStrategyComparisonRequest ForCalendar(CalendarHistoricalBarDataSet dataSet, IEnumerable<string> strategyIds,
            decimal initialCash, long fixedOrderQuantity, decimal feePerExecution, decimal slippagePerUnit)
            => new HistoricalStrategyComparisonRequest(null, dataSet ?? throw new ArgumentNullException(nameof(dataSet)), strategyIds,
                initialCash, fixedOrderQuantity, feePerExecution, slippagePerUnit);

        private HistoricalStrategyComparisonRequest(HistoricalBarDataSet dataSet, CalendarHistoricalBarDataSet calendarDataSet,
            IEnumerable<string> strategyIds, decimal initialCash, long fixedOrderQuantity, decimal feePerExecution, decimal slippagePerUnit)
        {
            if (strategyIds == null) throw new ArgumentNullException(nameof(strategyIds));
            if (initialCash <= 0m) throw new ArgumentOutOfRangeException(nameof(initialCash));
            if (fixedOrderQuantity <= 0L) throw new ArgumentOutOfRangeException(nameof(fixedOrderQuantity));
            if (feePerExecution < 0m) throw new ArgumentOutOfRangeException(nameof(feePerExecution));
            if (slippagePerUnit < 0m) throw new ArgumentOutOfRangeException(nameof(slippagePerUnit));
            var ids = new List<string>(strategyIds);
            if (ids.Count == 0) throw new ArgumentException("At least one strategy is required.", nameof(strategyIds));
            var known = new HashSet<string>(new BuiltInStrategyRegistry().Descriptors.Select(d => d.Id), StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ids)
                if (string.IsNullOrWhiteSpace(id) || !known.Contains(id) || !seen.Add(id))
                    throw new ArgumentException("Strategy IDs must be known, unique, case-sensitive registry IDs.", nameof(strategyIds));
            DataSet = dataSet;
            CalendarDataSet = calendarDataSet;
            StrategyIds = ids.AsReadOnly();
            InitialCash = initialCash;
            FixedOrderQuantity = fixedOrderQuantity;
            FeePerExecution = feePerExecution;
            SlippagePerUnit = slippagePerUnit;
        }
        public HistoricalBarDataSet DataSet { get; }
        public CalendarHistoricalBarDataSet CalendarDataSet { get; }
        public IReadOnlyList<Bar> Bars => DataSet?.Bars ?? CalendarDataSet.Bars;
        public string Symbol => DataSet?.Symbol ?? CalendarDataSet.Symbol;
        public IReadOnlyList<string> StrategyIds { get; }
        public decimal InitialCash { get; }
        public long FixedOrderQuantity { get; }
        public decimal FeePerExecution { get; }
        public decimal SlippagePerUnit { get; }
    }
}
