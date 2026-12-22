using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Wpf.Commands;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class HistoricalSourceOption
    {
        internal HistoricalSourceOption(string label, bool csv) { Label = label; IsCsv = csv; }
        public string Label { get; }
        public bool IsCsv { get; }
    }

    public sealed partial class HistoricalChartViewModel
    {
        private readonly Func<IAsyncHistoricalBarSource> networkSourceFactory;
        private CancellationTokenSource activeLoad;
        private bool loadPublishing;
        private RelayCommand cancelLoad;
        private HistoricalSourceOption selectedSource;
        public IReadOnlyList<HistoricalSourceOption> SourceOptions { get; } = Array.AsReadOnly(new[]
        { new HistoricalSourceOption("CSV File", true), new HistoricalSourceOption("Binance Spot Public Data", false) });
        public HistoricalSourceOption SelectedSource
        {
            get => selectedSource;
            set => dispatch(() =>
            {
                if (loadPublishing || !CanEditSourceInputs || (value != SourceOptions[0] && value != SourceOptions[1])) return;
                selectedSource = value;
                Notify(nameof(SelectedSource)); Notify(nameof(IsCsvSource)); Notify(nameof(CanEditCsvPath));
                loadCommand.RaiseCanExecuteChanged();
            });
        }
        public bool IsCsvSource => selectedSource.IsCsv;
        public bool CanEditSourceInputs => !disposed && !IsLoading && !replayBusy && ReplayState != Core.Replay.ReplayState.Playing;
        public bool CanEditCsvPath => CanEditSourceInputs && IsCsvSource;
        public string LoadStatus { get; private set; } = "Ready";
        public string LoadedVolumeUnit { get; private set; }
        public ICommand CancelLoadCommand => cancelLoad;
        private void InitializeLoading()
        {
            selectedSource = SourceOptions[0];
            cancelLoad = new RelayCommand(() => dispatch(() =>
            {
                if (disposed || activeLoad == null || activeLoad.IsCancellationRequested || LoadStatus != "Loading") return;
                LoadStatus = "Cancelling";
                CancelActiveLoad(); NotifyLoadState();
            }), () => !disposed && activeLoad != null && !activeLoad.IsCancellationRequested && LoadStatus == "Loading");
        }
        private void CancelActiveLoad() { activeLoad?.Cancel(); }

        // Unlike the disabled UI Load command, an explicit new LoadAsync supersedes a pending load.
        // Notification reentry cannot start a new operation. Workers never touch UI-owned state.
        public Task LoadAsync() => LoadCoreAsync(null);
        private async Task LoadCoreAsync(TimeframeOption option)
        {
            TimeframeLoad change = null;
            CancellationTokenSource operation = null;
            HistoricalChartLoadRequest request = null; string path = null; bool csv = false;
            await DispatchLoadAsync(() =>
            {
                if (disposed || replayBusy || loadPublishing || ReplayState == Core.Replay.ReplayState.Playing) return;
                if (option != null)
                {
                    if (!CanSwitchTimeframe || comparisonPublishing || !TimeframeOptions.Contains(option)) return;
                    selected = option;
                    // A data-range shortcut stages a query. Interval edits must not silently load it
                    // or restore the old dataset's dates; only explicit Load consumes that query.
                    if (hasStagedDataRange)
                    {
                        if (activeLoad != null) { CancelActiveLoad(); LoadStatus = "Cancelling"; }
                        RecalculateRangeEstimate(); NotifyLoadState();
                        return;
                    }
                    if (data == null && activeLoad == null)
                    {
                        loadPublishing = true;
                        try { RecalculateRangeEstimate(); NotifyTimeframes(); NotifyRanges(); }
                        finally { loadPublishing = false; }
                        return;
                    }
                    // Capture selection and take operation ownership in ONE dispatcher callback.
                    // Two queued clicks cannot invert their requests on worker continuations.
                    if (data != null)
                        change = new TimeframeLoad { Data = data, Csv = loadedCsv, Path = loadedCsvPath };
                }
                CancelActiveLoad();
                operation = new CancellationTokenSource(); activeLoad = operation;
                ErrorMessage = null; LoadStatus = "Loading"; IsLoading = true;
                try
                {
                    csv = change?.Csv ?? IsCsvSource; path = change?.Path ?? CsvPath;
                    if (csv && string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Choose a CSV file.");
                    if (SelectedTimeframe == null) throw new ArgumentException("Choose a timeframe.");
                    request = change != null
                        ? new HistoricalChartLoadRequest(change.Data.Symbol, change.Data.RequestedStartTimeUtc, change.Data.RequestedEndTimeUtc, option.CandleInterval)
                        : new HistoricalChartLoadRequest(Symbol, ParseUtc(StartTimeUtc), ParseUtc(EndTimeUtc), SelectedTimeframe.CandleInterval);
                    if (change != null && (!request.TargetInterval.IsAligned(request.StartTimeUtc)
                        || !request.TargetInterval.IsAligned(request.EndTimeUtc)))
                        throw new ArgumentException("Loaded UTC range does not align to this interval. Edit the range and Load explicitly.");
                }
                catch (Exception error) when (error is ArgumentException || error is FormatException)
                { request = null; ErrorMessage = error.Message; LoadStatus = "Error"; }
                NotifyLoadState();
            }).ConfigureAwait(false);
            if (operation == null) return;
            try
            {
                if (request == null) return;
                HistoricalSourceIdentity provenance = null; string units = null;
                var loaded = await Task.Run(async () =>
                {
                    operation.Token.ThrowIfCancellationRequested();
                    if (csv)
                    {
                        var source = sourceFactory(path) ?? throw new InvalidOperationException("CSV factory returned no source.");
                        try
                        {
                            operation.Token.ThrowIfCancellationRequested();
                            HistoricalChartDataSnapshot result;
                            if (request.Calendar != null)
                            {
                                var calendar = source as ICalendarHistoricalBarSource
                                    ?? throw new InvalidOperationException("CSV source does not support calendar intervals.");
                                result = new HistoricalChartDataSnapshot(calendar.LoadCalendar(request.Calendar, operation.Token));
                            }
                            else result = new HistoricalChartDataSnapshot(source.Load(request.Fixed));
                            provenance = (source as IHistoricalBarProvenance)?.LoadedSource;
                            units = result.Provenance?.VolumeUnit ?? "CSV source-defined units";
                            return result;
                        }
                        finally { (source as IDisposable)?.Dispose(); }
                    }
                    var network = networkSourceFactory?.Invoke() ?? throw new InvalidOperationException("Network source is not configured.");
                    try
                    {
                        operation.Token.ThrowIfCancellationRequested();
                        if (request.Calendar != null)
                        {
                            var calendar = network as IAsyncCalendarHistoricalBarSource
                                ?? throw new InvalidOperationException("Network source does not support calendar intervals.");
                            var calendarData = new HistoricalChartDataSnapshot(await calendar.LoadCalendarAsync(request.Calendar, operation.Token).ConfigureAwait(false));
                            units = calendarData.Provenance?.VolumeUnit;
                            return calendarData;
                        }
                        var result = await network.LoadAsync(request.Fixed, operation.Token).ConfigureAwait(false);
                        if (result == null) throw new InvalidOperationException("Source returned no download.");
                        units = result.VolumeUnit; return new HistoricalChartDataSnapshot(result.DataSet);
                    }
                    finally { (network as IDisposable)?.Dispose(); }
                }).ConfigureAwait(false);
                operation.Token.ThrowIfCancellationRequested();
                if (loaded == null) throw new InvalidOperationException("Source returned no dataset.");
                if ((option != null || request.Calendar != null) && (!loaded.TargetInterval.Equals(request.TargetInterval) || loaded.Symbol != request.Symbol
                    || loaded.RequestedStartTimeUtc != request.StartTimeUtc || loaded.RequestedEndTimeUtc != request.EndTimeUtc))
                    throw new InvalidOperationException("Source returned a dataset inconsistent with the interval request.");
                var loadedReplay = new HistoricalBarReplay(loaded.Bars);
                await DispatchLoadAsync(() =>
                {
                    if (!OwnsLoad(operation) || operation.IsCancellationRequested) return;
                    loadPublishing = true;
                    try
                    {
                        data = loaded; loadedSource = provenance; LoadedVolumeUnit = units;
                        loadedCsv = csv; loadedCsvPath = path;
                        if (request.Calendar != null) selected = LoadedTimeframe;
                        if (change != null)
                        {
                            selected = LoadedTimeframe;
                            selectedSource = SourceOptions[csv ? 0 : 1]; csvPath = path; symbol = request.Symbol;
                            start = request.StartTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture);
                            end = request.EndTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", System.Globalization.CultureInfo.InvariantCulture);
                            foreach (var name in new[] { nameof(SelectedSource), nameof(IsCsvSource), nameof(CsvPath), nameof(Symbol), nameof(StartTimeUtc), nameof(EndTimeUtc) }) Notify(name);
                        }
                        StopScheduler(); replay = loadedReplay; isReplayView = false; ClearStrategyRun();
                        ResetChartViewport();
                        RangeLoadSucceeded();
                        LoadStatus = "Loaded";
                        foreach (var name in new[] { nameof(Bars), nameof(LoadedBarCount), nameof(ActualStart), nameof(ActualEnd),
                            nameof(HasPartialBoundaryBuckets), nameof(QualityMessage), nameof(LoadedDataDescription), nameof(LoadedVolumeUnit),
                            nameof(LoadedProvenance), nameof(IsCalendarData), nameof(CalendarPreviewMessage) }) Notify(name);
                        NotifyReplay();
                    }
                    finally { loadPublishing = false; }
                }).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                await DispatchLoadAsync(() =>
                {
                    if (!OwnsLoad(operation)) return;
                    if (operation.IsCancellationRequested) { LoadStatus = "Cancelled"; ErrorMessage = null; }
                    else { LoadStatus = "Error"; ErrorMessage = error.Message; }
                }).ConfigureAwait(false);
            }
            finally
            {
                await DispatchLoadAsync(() =>
                {
                    if (!OwnsLoad(operation)) return;
                    if (operation.IsCancellationRequested) { LoadStatus = "Cancelled"; ErrorMessage = null; }
                    if (change != null) selected = LoadedTimeframe;
                    activeLoad = null; IsLoading = false; NotifyLoadState();
                }).ConfigureAwait(false);
                operation.Dispose();
            }
        }
        private bool OwnsLoad(CancellationTokenSource operation) => !disposed && ReferenceEquals(activeLoad, operation);
        private Task DispatchLoadAsync(Action action)
        {
            if (disposed) return Task.CompletedTask;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            int invoked = 0;
            try
            {
                dispatch(() =>
                {
                    if (Interlocked.Exchange(ref invoked, 1) != 0) return;
                    try { action(); completion.TrySetResult(true); }
                    catch (Exception error) { completion.TrySetException(error); }
                });
            }
            catch (Exception error) { if (disposed) completion.TrySetResult(true); else completion.TrySetException(error); }
            return completion.Task;
        }
    }
}
