using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.Commands;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class DataRangeOption : INotifyPropertyChanged
    {
        private readonly RelayCommand command;
        internal DataRangeOption(DataRangePreset preset, string label, Action action, Func<bool> allowed)
        { Preset = preset; Label = label; command = new RelayCommand(action, allowed); }
        public DataRangePreset Preset { get; }
        public string Label { get; }
        public bool IsSelected { get; private set; }
        public ICommand SelectCommand => command;
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Refresh(DataRangePreset? selected)
        { IsSelected = selected == Preset; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected))); command.RaiseCanExecuteChanged(); }
    }

    public sealed partial class HistoricalChartViewModel
    {
        private bool hasStagedDataRange;
        private DataRangePreset? selectedRange;
        public IReadOnlyList<DataRangeOption> RangeOptions { get; private set; }
        public long? EstimatedBars { get; private set; }
        public bool IsLargeRequest => EstimatedBars >= UtcDataRangeCalculator.LargeRequestThreshold;
        public string LargeRequestMessage => IsLargeRequest ? "Large request (100,000+ bars) — Load explicitly; provider limits still apply." : string.Empty;
        public string RangeCoverageMessage { get; private set; }
        public string RangeErrorMessage { get; private set; }
        public string CalendarRangePolicyMessage => selected != null && selected.CandleInterval.Kind != BarIntervalKind.Fixed
            ? "UTC Monday/month-start buckets; End floors to a completed boundary. 1D/5D select at least one complete candle. All stays inside loaded coverage." : string.Empty;
        public ChartDataRange ChartRange { get; private set; }
        public bool CanSelectDataRange => CanSwitchTimeframe && !IsLoading;
        public bool CanSelectAllRange => CanSelectDataRange && Bars.Count > 0;

        private void InitializeRanges()
        {
            var options = new List<DataRangeOption>();
            var labels = new[] { "1D", "5D", "1M", "3M", "6M", "YTD", "1Y", "5Y", "All" };
            int index = 0;
            foreach (DataRangePreset preset in Enum.GetValues(typeof(DataRangePreset)))
            {
                var captured = preset;
                options.Add(new DataRangeOption(preset, labels[index++], () => ApplyDataRange(captured),
                    () => captured == DataRangePreset.All ? CanSelectAllRange : CanSelectDataRange));
            }
            RangeOptions = options.AsReadOnly();
            RecalculateRangeEstimate();
        }
        public void ApplyDataRange(DataRangePreset preset)
        {
            int invoked = 0;
            dispatch(() =>
            {
                if (Interlocked.Exchange(ref invoked, 1) != 0 || !CanSelectDataRange || loadPublishing || comparisonPublishing) return;
                loadPublishing = true;
                try
                {
                    if (selected == null) throw new ArgumentException("Choose a candle interval.");
                    UtcDataRange range;
                    if (preset == DataRangePreset.All)
                    {
                        if (Bars.Count == 0) throw new ArgumentException("All requires successfully loaded bars; provider history is unknown.");
                        range = UtcDataRangeCalculator.CompleteCoverage(Bars[0].StartTimeUtc, Bars[Bars.Count - 1].EndTimeUtc, selected.CandleInterval);
                    }
                    else range = UtcDataRangeCalculator.Calculate(preset, ParseUtc(end), selected.CandleInterval);
                    var focus = new ChartDataRange(range.StartTimeUtc, range.EndTimeUtc, selected.CandleInterval);
                    int count;
                    bool covered = CoversRange(focus, out count);
                    // Commit all query/estimate/focus fields before the first binding notification.
                    start = UtcText(range.StartTimeUtc); end = UtcText(range.EndTimeUtc);
                    EstimatedBars = range.EstimatedBars; selectedRange = preset; hasStagedDataRange = true;
                    RangeErrorMessage = null;
                    RangeCoverageMessage = covered ? "Loaded range available — viewport focus only; pan for older bars." : "Load required";
                    if (covered) ChartRange = focus; // Missing data never clears the previous view/evidence.
                    Notify(nameof(StartTimeUtc)); Notify(nameof(EndTimeUtc)); Notify(nameof(ChartRange));
                    loadCommand.RaiseCanExecuteChanged();
                }
                catch (Exception error) when (error is ArgumentException || error is FormatException || error is OverflowException)
                { RangeErrorMessage = error.Message; }
                finally { NotifyRanges(); loadPublishing = false; }
            });
        }
        private static string UtcText(DateTimeOffset value)
            => value.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture);
        private bool CoversRange(ChartDataRange range, out int count)
        {
            count = 0; int first;
            return data != null && selected != null && data.TargetInterval.Equals(selected.CandleInterval) && data.Symbol == symbol
                && range.TryLocate(Bars, out first, out count);
        }
        // Re-estimate edited input/interval without rounding or changing either date.
        private void RecalculateRangeEstimate()
        {
            try
            {
                if (selected == null) throw new ArgumentException("Choose a candle interval.");
                var range = UtcDataRangeCalculator.Estimate(ParseUtc(start), ParseUtc(end), selected.CandleInterval);
                EstimatedBars = range.EstimatedBars; RangeErrorMessage = null;
                int count;
                RangeCoverageMessage = CoversRange(new ChartDataRange(range.StartTimeUtc, range.EndTimeUtc, selected.CandleInterval), out count)
                    ? "Loaded range available — Load only if a fresh query is wanted." : "Load required";
            }
            catch (Exception error) when (error is ArgumentException || error is FormatException || error is OverflowException)
            { EstimatedBars = null; RangeErrorMessage = error.Message; RangeCoverageMessage = "Load required"; }
        }
        private void RangeLoadSucceeded()
        {
            hasStagedDataRange = false; selectedRange = null; ChartRange = null;
            RecalculateRangeEstimate(); Notify(nameof(ChartRange)); NotifyRanges();
        }
        private void NotifyRanges()
        {
            bool previous = loadPublishing; loadPublishing = true;
            try
            {
                if (RangeOptions != null) foreach (var option in RangeOptions) option.Refresh(selectedRange);
                foreach (string name in new[] { nameof(CanSelectDataRange), nameof(CanSelectAllRange), nameof(EstimatedBars),
                    nameof(IsLargeRequest), nameof(LargeRequestMessage), nameof(RangeCoverageMessage), nameof(RangeErrorMessage), nameof(CalendarRangePolicyMessage) }) Notify(name);
            }
            finally { loadPublishing = previous; }
        }
    }
}
