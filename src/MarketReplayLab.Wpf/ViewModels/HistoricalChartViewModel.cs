using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Wpf.Export;
using MarketReplayLab.Wpf.Commands;
using MarketReplayLab.Wpf.Timing;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class TimeframeOption : INotifyPropertyChanged
    {
        private readonly RelayCommand select;
        internal TimeframeOption(FixedBarInterval item, Action action, Func<bool> canSelect)
            : this(BarInterval.Fixed(item.Interval), item.Label, item.ShortLabel, action, canSelect, item.IsCommon) { }
        internal TimeframeOption(BarInterval interval, string label, string shortLabel, Action action, Func<bool> canSelect, bool common = false)
        { Label = label; ShortLabel = shortLabel; CandleInterval = interval; IsCommon = common; select = new RelayCommand(action, canSelect); }
        public string Label { get; }
        public string ShortLabel { get; }
        public BarInterval CandleInterval { get; }
        public TimeSpan? Interval => CandleInterval.FixedDuration;
        public bool IsCommon { get; }
        public bool IsLoaded { get; private set; }
        public ICommand SelectCommand => select;
        public event PropertyChangedEventHandler PropertyChanged;
        internal void Refresh(bool loaded)
        { IsLoaded = loaded; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLoaded))); select.RaiseCanExecuteChanged(); }
    }

    /// <summary>
    /// Chart/backtest projection with one current load; superseded workers cannot publish.
    /// dispatch invokes on the UI thread (Dispatcher.Invoke in production); load capture/publication
    /// also awaits deferred dispatch callbacks. Parsing/I/O run off the UI thread. Input edits never load.
    /// </summary>
    public sealed partial class HistoricalChartViewModel : INotifyPropertyChanged, IDisposable
    {
        private readonly Func<string, IHistoricalBarSource> sourceFactory;
        private readonly Action<Action> dispatch;
        private readonly RelayCommand loadCommand;
        private static readonly IReadOnlyList<Bar> EmptyBars = Array.AsReadOnly(new Bar[0]);
        private HistoricalChartDataSnapshot data;
        private string csvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples", "SIMULATED-BTCUSDT-1m.csv");
        private string symbol = "BTCUSDT";
        private string start = "2026-10-01T00:00:00Z";
        private string end = "2026-10-01T00:12:00Z";
        private TimeframeOption selected;
        private bool disposed;

        public HistoricalChartViewModel(Func<string, IHistoricalBarSource> sourceFactory, Action<Action> dispatch,
            Func<IAsyncHistoricalBarSource> networkSourceFactory = null)
            : this(sourceFactory, dispatch, interval => new DispatcherTimerPulseScheduler(interval), null, null, networkSourceFactory) { }

        public HistoricalChartViewModel(Func<string, IHistoricalBarSource> sourceFactory, Action<Action> dispatch,
            ISaveRunDialog dialog, IHistoricalRunExporter exporter, Func<IAsyncHistoricalBarSource> networkSourceFactory = null)
            : this(sourceFactory, dispatch, interval => new DispatcherTimerPulseScheduler(interval), dialog, exporter, networkSourceFactory) { }

        internal HistoricalChartViewModel(Func<string, IHistoricalBarSource> sourceFactory, Action<Action> dispatch,
            Func<TimeSpan, IReplayPulseScheduler> schedulerFactory, ISaveRunDialog dialog = null, IHistoricalRunExporter exporter = null,
            Func<IAsyncHistoricalBarSource> networkSourceFactory = null,
            Func<HistoricalStrategyComparisonRequest, System.Threading.CancellationToken, IReadOnlyList<HistoricalStrategyComparisonResult>> comparisonRunner = null)
        {
            this.sourceFactory = sourceFactory ?? throw new ArgumentNullException(nameof(sourceFactory));
            this.dispatch = dispatch ?? throw new ArgumentNullException(nameof(dispatch));
            TimeframeOptions = CreateTimeframeOptions();
            selected = TimeframeOptions[0];
            InitializeReplay(schedulerFactory);
            this.networkSourceFactory = networkSourceFactory;
            InitializeLoading();
            loadCommand = new RelayCommand(() => CurrentLoadTask = LoadAsync(), () => CanLoad && (!IsCsvSource || !string.IsNullOrWhiteSpace(CsvPath)));
            InitializeStrategy();
            InitializeSave(dialog, exporter);
            InitializeComparison(comparisonRunner);
            InitializeRanges();
            InitializeIndicators();
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public string CsvPath { get => csvPath; set => SetInput(() => csvPath = value, nameof(CsvPath)); }
        public string Symbol { get => symbol; set => SetInput(() => symbol = value, nameof(Symbol)); }
        // Explicit ISO UTC text avoids machine-local timezone and DateTime binding assumptions.
        public string StartTimeUtc { get => start; set => SetInput(() => start = value, nameof(StartTimeUtc)); }
        public string EndTimeUtc { get => end; set => SetInput(() => end = value, nameof(EndTimeUtc)); }
        public IReadOnlyList<TimeframeOption> TimeframeOptions { get; }
        // Programmatic staging remains compatible. Interactive selection uses ToolbarTimeframe.
        public TimeframeOption SelectedTimeframe
        {
            get => selected;
            set => SetInput(() => { selected = value; Notify(nameof(ToolbarTimeframe)); }, nameof(SelectedTimeframe));
        }
        public IReadOnlyList<Bar> Bars => data == null ? EmptyBars : data.Bars;
        public HistoricalDataProvenance LoadedProvenance => data?.Provenance;
        public bool IsCalendarData => data != null && data.TargetInterval.Kind != BarIntervalKind.Fixed;
        public string CalendarPreviewMessage => IsCalendarData ? "UTC calendar candles; strategy signals execute at the next observed Bar Open. Calendar export not yet supported." : string.Empty;
        public int LoadedBarCount => Bars.Count;
        public DateTimeOffset? ActualStart => Bars.Count == 0 ? (DateTimeOffset?)null : Bars[0].StartTimeUtc;
        public DateTimeOffset? ActualEnd => Bars.Count == 0 ? (DateTimeOffset?)null : Bars[Bars.Count - 1].EndTimeUtc;
        public bool HasPartialBoundaryBuckets => data != null && (data.SkippedLeadingPartialBucket || data.SkippedTrailingPartialBucket);
        public string QualityMessage => data == null ? "No data loaded. Sample is simulated, not exchange data."
            : HasPartialBoundaryBuckets ? "Query-clipped boundary buckets omitted; no synthetic bars."
            : "Complete requested buckets; no synthetic bars.";
        public string LoadedDataDescription => data == null ? string.Empty : string.Format(CultureInfo.InvariantCulture,
            "Loaded: {0} / {1} / [{2:O}, {3:O}) / source: {4}", data.Symbol,
            data.TargetInterval.FixedDuration?.ToString("g", CultureInfo.InvariantCulture) ?? LoadedTimeframeLabel,
            data.RequestedStartTimeUtc, data.RequestedEndTimeUtc, data.Provenance?.SourceName ?? data.SourceId);
        public string ErrorMessage { get; private set; }
        public bool IsLoading { get; private set; }
        public ICommand LoadCommand => loadCommand;
        public Task CurrentLoadTask { get; private set; } = Task.CompletedTask;

        private static DateTimeOffset ParseUtc(string text)
        {
            DateTimeOffset value;
            if (!DateTimeOffset.TryParseExact(text, new[] { "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'" },
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value))
                throw new FormatException("Use UTC ISO time, for example 2026-10-01T00:00:00Z.");
            return value;
        }
        private void SetInput(Action set, string name)
        {
            dispatch(() =>
            {
                if (disposed || loadPublishing) return;
                loadPublishing = true;
                try
                {
                    set();
                    if (name == nameof(StartTimeUtc) || name == nameof(EndTimeUtc)) selectedRange = null;
                    if (name == nameof(StartTimeUtc) || name == nameof(EndTimeUtc) || name == nameof(SelectedTimeframe) || name == nameof(Symbol))
                        RecalculateRangeEstimate();
                    Notify(name); NotifyRanges(); loadCommand.RaiseCanExecuteChanged();
                }
                finally { loadPublishing = false; }
            });
        }
        private void Notify(string name) { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name)); }
        private void NotifyLoadState()
        {
            bool previous = loadPublishing; loadPublishing = true;
            try
            {
                Notify(nameof(IsLoading)); Notify(nameof(ErrorMessage)); Notify(nameof(LoadStatus));
                NotifyTimeframes();
                Notify(nameof(CanEditSourceInputs)); Notify(nameof(CanEditCsvPath));
                loadCommand.RaiseCanExecuteChanged(); cancelLoad.RaiseCanExecuteChanged();
                NotifyReplayCommands(); NotifyStrategy(); NotifySave();
                compareStrategies?.RaiseCanExecuteChanged();
            }
            finally { loadPublishing = previous; }
        }
        public void Dispose()
        {
            // In-flight synchronous file reads finish, but their result is no longer published.
            dispatch(() => { if (disposed) return; disposed = true; CancelActiveLoad(); activeLoad = null; ClearComparison(); StopScheduler(); ClearInspection(); IsLoading = false; loadCommand.RaiseCanExecuteChanged(); cancelLoad.RaiseCanExecuteChanged(); NotifyReplayCommands(); });
        }
    }
}
