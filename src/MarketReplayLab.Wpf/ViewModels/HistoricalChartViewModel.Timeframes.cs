using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.Charts;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed partial class HistoricalChartViewModel
    {
        private bool loadedCsv;
        private string loadedCsvPath;
        private HistoricalChartDataSnapshot displayData;
        private TimeframeOption displayTimeframe;
        private IReadOnlyList<Bar> displayBars = EmptyBars;
        // Separate view projection. Never call LoadCoreAsync or mutate replay/account state here.
        // Loaded/run data remains separate from this display-only projection.
        public bool CanChangeDisplayTimeframe => !disposed && !IsLoading && !replayBusy && data != null;
        public TimeframeOption DisplayTimeframe
        {
            get => displayTimeframe;
            set => dispatch(() =>
            {
                if (disposed || IsLoading || replayBusy || loadPublishing || data == null) return;
                loadPublishing = true;
                try
                {
                    var projected = ProjectDisplayBars(value);
                    displayTimeframe = value; displayBars = projected; DisplayTimeframeError = null;
                }
                catch (Exception error) { DisplayTimeframeError = error.Message; }
                finally
                {
                    try { NotifyDisplayTimeframe(); }
                    finally { loadPublishing = false; }
                }
            });
        }
        public IReadOnlyList<Bar> DisplayBars => displayBars;
        public IReadOnlyList<ChartMarker> DisplayChartMarkers { get; private set; } = Array.AsReadOnly(new ChartMarker[0]);
        public string DisplayTimeframeError { get; private set; }
        public string DisplayTimeframeStatus
        {
            get
            {
                if (data == null) return "Load data to choose a chart view interval.";
                var context = "Loaded/run: " + LoadedTimeframeLabel + ". View: " + displayTimeframe?.ShortLabel + ". ";
                if (!string.IsNullOrEmpty(DisplayTimeframeError))
                    return context + "View could not be changed or refreshed; see the error below.";
                if (DisplayBars.Count != 0)
                    return context + "Complete visible candles: " + DisplayBars.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
                return context + (isReplayView
                    ? "No complete display candle in the published replay data. Advance playback or choose a supported shorter view interval."
                    : "No complete display candle in the loaded range. Choose a supported shorter view interval or load a wider range.")
                    + " Incomplete boundary candles are omitted; no data is invented.";
            }
        }
        private IReadOnlyList<Bar> ProjectDisplayBars(TimeframeOption option)
        {
            if (option == null || !TimeframeOptions.Contains(option))
                throw new ArgumentException("Choose an available display interval.");
            var input = ChartBars;
            if (option.CandleInterval.Equals(data.TargetInterval)) return input;
            if (data.TargetInterval.Kind != BarIntervalKind.Fixed)
                throw new ArgumentException("Calendar source bars cannot be split into another display interval; keep the loaded interval.");
            var sourceInterval = data.TargetInterval.FixedDuration.Value;
            if (option.CandleInterval.Kind != BarIntervalKind.Fixed)
            {
                if (input.Count == 0) return EmptyBars;
                // Only the published prefix is visible. The shared calendar resampler excludes
                // clipped weeks/months rather than using future bars to complete them.
                var calendarRequest = new CalendarHistoricalBarRequest(data.Symbol, input[0].StartTimeUtc,
                    input[input.Count - 1].EndTimeUtc, option.CandleInterval);
                return new CalendarBarResampler().Resample(data.SourceId, calendarRequest,
                    sourceInterval, input, data.LoadedAtUtc).Bars;
            }
            var target = option.CandleInterval.FixedDuration.Value;
            if (target < sourceInterval || target.Ticks % sourceInterval.Ticks != 0)
                throw new ArgumentException("Loaded/run: " + LoadedTimeframeLabel + "; requested view: " + option.ShortLabel
                    + ". View must be a whole multiple of the loaded interval; finer bars cannot be invented."
                    + " To change the run, Reset then Load finer source data; this clears the previous run. Nothing was reloaded.");
            if (input.Count == 0) return EmptyBars;
            var request = new HistoricalBarRequest(data.Symbol, input[0].StartTimeUtc,
                input[input.Count - 1].EndTimeUtc, target);
            return new BarResampler().Resample(data.SourceId, request, sourceInterval, input, data.LoadedAtUtc).Bars;
        }
        private void RefreshDisplayTimeframe()
        {
            if (!ReferenceEquals(displayData, data))
            { displayData = data; displayTimeframe = LoadedTimeframe; }
            try
            {
                displayBars = data == null ? EmptyBars : ProjectDisplayBars(displayTimeframe);
                DisplayTimeframeError = null;
            }
            catch (Exception error)
            {
                // Projection failure must not stop playback or present a stale prefix as current.
                displayBars = EmptyBars; DisplayTimeframeError = error.Message;
            }
            NotifyDisplayTimeframe();
        }
        private void NotifyDisplayTimeframe()
        {
            DisplayChartMarkers = ProjectDisplayMarkers();
            RefreshDisplayIndicators();
            Notify(nameof(DisplayTimeframe)); Notify(nameof(DisplayBars)); Notify(nameof(DisplayTimeframeError));
            Notify(nameof(DisplayTimeframeStatus));
            Notify(nameof(DisplayChartMarkers));
            Notify(nameof(DisplayInspectedBar));
        }
        private IReadOnlyList<ChartMarker> ProjectDisplayMarkers()
        {
            if (ReferenceEquals(DisplayBars, ChartBars)) return ChartMarkers;
            var result = new List<ChartMarker>();
            foreach (var marker in ChartMarkers)
            {
                // Map the owned source Bar, not the event timestamp: close signals at a boundary
                // belong to the preceding source candle; next-open fills belong to the next one.
                // A clipped/incomplete display bucket has no candle and receives no visible marker.
                int low = 0, high = DisplayBars.Count - 1, candidate = -1;
                while (low <= high)
                {
                    int middle = low + (high - low) / 2;
                    if (DisplayBars[middle].StartTimeUtc <= marker.Bar.StartTimeUtc)
                    { candidate = middle; low = middle + 1; }
                    else high = middle - 1;
                }
                if (candidate < 0) continue;
                var bar = DisplayBars[candidate];
                if (marker.Bar.EndTimeUtc > bar.EndTimeUtc || !StringComparer.Ordinal.Equals(marker.Bar.Symbol, bar.Symbol)) continue;
                result.Add(new ChartMarker(bar, marker.Kind, marker.Price, marker.EventSequence));
            }
            return result.AsReadOnly();
        }
        public TimeframeOption LoadedTimeframe => data == null ? null : TimeframeOptions.FirstOrDefault(o => o.CandleInterval.Equals(data.TargetInterval));
        public string LoadedTimeframeLabel => LoadedTimeframe?.ShortLabel ?? "Not loaded";
        public IReadOnlyList<TimeframeOption> QuickTimeframes { get; private set; }
        public bool CanSwitchTimeframe => !disposed && !replayBusy && !runStarted
            && ReplayState != Core.Replay.ReplayState.Playing && ReplayState != Core.Replay.ReplayState.Paused;
        public TimeframeOption ToolbarTimeframe
        {
            get => selected;
            set { if (!ReferenceEquals(selected, value)) CurrentLoadTask = SwitchTimeframeAsync(value); }
        }
        private IReadOnlyList<TimeframeOption> CreateTimeframeOptions()
        {
            var options = new List<TimeframeOption>();
            foreach (var item in FixedBarIntervalCatalog.All)
            {
                TimeframeOption option = null;
                option = new TimeframeOption(item, () => CurrentLoadTask = SwitchTimeframeAsync(option), () => CanSwitchTimeframe);
                options.Add(option);
            }
            foreach (var interval in new[] { BarInterval.UtcWeek, BarInterval.UtcMonth })
            {
                TimeframeOption option = null;
                bool week = interval.Kind == BarIntervalKind.UtcWeek;
                option = new TimeframeOption(interval, week ? "1 week (UTC Monday)" : "1 month (UTC calendar)", week ? "1W" : "1M",
                    () => CurrentLoadTask = SwitchTimeframeAsync(option), () => CanSwitchTimeframe);
                options.Add(option);
            }
            QuickTimeframes = options.Where(o => o.IsCommon).ToList().AsReadOnly();
            return options.AsReadOnly();
        }
        private sealed class TimeframeLoad
        {
            internal HistoricalChartDataSnapshot Data;
            internal bool Csv;
            internal string Path;
        }
        public Task SwitchTimeframeAsync(TimeframeOption option)
            => option == null ? Task.CompletedTask : LoadCoreAsync(option);
        private void NotifyTimeframes()
        {
            bool previous = loadPublishing; loadPublishing = true;
            try
            {
                foreach (var option in TimeframeOptions) option.Refresh(data != null && option.CandleInterval.Equals(data.TargetInterval));
                Notify(nameof(ToolbarTimeframe)); Notify(nameof(SelectedTimeframe));
                Notify(nameof(LoadedTimeframe)); Notify(nameof(LoadedTimeframeLabel)); Notify(nameof(CanSwitchTimeframe));
                Notify(nameof(CanChangeDisplayTimeframe));
            }
            finally { loadPublishing = previous; }
        }
    }
}
