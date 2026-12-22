using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Wpf.Commands;

namespace MarketReplayLab.Wpf.ViewModels
{
    /// <summary>Read-only presentation of Core evidence, not another performance calculator.</summary>
    public sealed class HistoricalComparisonRow
    {
        internal HistoricalComparisonRow(HistoricalStrategyComparisonResult result) { Result = result; }
        public HistoricalStrategyComparisonResult Result { get; }
        public int ProcessedBarCount => Result.Steps.Count(s => s.Bar != null);
        public string StatusText => Result.Status == StrategyComparisonStatus.Completed ? "Completed" : "Faulted — partial period";
        public string WinRateText => Result.Performance == null ? "N/A (metric unavailable)"
            : Result.Performance.WinRatePercent.HasValue
                ? Result.Performance.WinRatePercent.Value.ToString("0.########", CultureInfo.InvariantCulture) + "%"
                : "N/A (no closed trades)";
    }

    public sealed partial class HistoricalChartViewModel
    {
        private Func<HistoricalStrategyComparisonRequest, CancellationToken, IReadOnlyList<HistoricalStrategyComparisonResult>> comparisonRunner;
        // Core cooperatively checks cancellation. Never run an old and new request in parallel;
        // cancelled waiters skip the runner entirely, even if an injected worker ignores cancellation.
        private readonly SemaphoreSlim comparisonGate = new SemaphoreSlim(1, 1);
        private ComparisonOperation activeComparison;
        private RelayCommand compareStrategies, cancelCompare;
        private bool comparisonPublishing;
        public bool IsComparing { get; private set; }
        public IReadOnlyList<HistoricalComparisonRow> ComparisonResults { get; private set; } = Array.AsReadOnly(new HistoricalComparisonRow[0]);
        public string ComparisonDescription { get; private set; }
        public string ComparisonErrorMessage { get; private set; }
        public string ComparisonStatus { get; private set; } = "Ready";
        public ICommand CompareStrategiesCommand => compareStrategies;
        public ICommand CancelCompareCommand => cancelCompare;
        public Task CurrentComparisonTask { get; private set; } = Task.CompletedTask;
        private bool CanCompare => !disposed && !IsLoading && !IsComparing && data != null && data.Bars.Count > 0;

        private void InitializeComparison(Func<HistoricalStrategyComparisonRequest, CancellationToken, IReadOnlyList<HistoricalStrategyComparisonResult>> runner)
        {
            comparisonRunner = runner ?? new HistoricalStrategyComparisonRunner().Run;
            compareStrategies = new RelayCommand(() => CurrentComparisonTask = CompareStrategiesAsync(), () => CanCompare);
            cancelCompare = new RelayCommand(() =>
            {
                // Capture identity at the click, not when a delayed dispatcher eventually runs it.
                var requested = activeComparison;
                int invoked = 0;
                dispatch(() =>
                {
                    if (Interlocked.Exchange(ref invoked, 1) != 0 || disposed || !IsComparing
                        || requested == null || !ReferenceEquals(activeComparison, requested)) return;
                    activeComparison = null; IsComparing = false;
                    ComparisonStatus = "Cancelled"; ComparisonErrorMessage = null;
                    bool wasPublishing = comparisonPublishing; comparisonPublishing = true;
                    try { requested.Cancel(); NotifyComparison(); }
                    finally { comparisonPublishing = wasPublishing; }
                });
            }, () => !disposed && IsComparing && activeComparison != null);
        }

        public async Task CompareStrategiesAsync()
        {
            ComparisonOperation operation = null;
            HistoricalStrategyComparisonRequest request = null;
            string description = null;
            await DispatchLoadAsync(() =>
            {
                if (!CanCompare || replayBusy || loadPublishing || comparisonPublishing) return;
                try
                {
                    long quantity;
                    if (!long.TryParse(fixedOrderQuantity, NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity) || quantity <= 0)
                        throw new ArgumentException("Fixed order quantity must be a positive integer.");
                    request = IsCalendarData
                        ? HistoricalStrategyComparisonRequest.ForCalendar(data.CalendarData, strategyRegistry.Descriptors.Select(d => d.Id),
                            ParseSetting(initialCash, "Initial cash", true), quantity,
                            ParseSetting(feePerExecution, "Fee per execution", false), ParseSetting(slippagePerUnit, "Slippage per unit", false))
                        : new HistoricalStrategyComparisonRequest(data.FixedData, strategyRegistry.Descriptors.Select(d => d.Id),
                        ParseSetting(initialCash, "Initial cash", true), quantity,
                        ParseSetting(feePerExecution, "Fee per execution", false), ParseSetting(slippagePerUnit, "Slippage per unit", false));
                    operation = new ComparisonOperation(); activeComparison = operation;
                    IsComparing = true; ComparisonStatus = "Comparing"; ComparisonErrorMessage = null;
                    // Keep the previous successful table AND its captured settings until full success.
                    description = string.Format(CultureInfo.InvariantCulture,
                        "Captured: {0} / {1} / [{2:O}, {3:O}) — {4} Bars; cash {5}, quantity {6}, fee/execution {7}, slippage/unit {8}.",
                        data.Symbol, data.TargetInterval.FixedDuration?.ToString("g", CultureInfo.InvariantCulture) ?? LoadedTimeframeLabel, data.RequestedStartTimeUtc, data.RequestedEndTimeUtc,
                        data.Bars.Count, request.InitialCash, request.FixedOrderQuantity, request.FeePerExecution, request.SlippagePerUnit);
                }
                catch (Exception error) when (error is ArgumentException || error is FormatException)
                { ComparisonStatus = "Error"; ComparisonErrorMessage = error.Message; }
                NotifyComparison();
            }).ConfigureAwait(false);
            if (operation == null) return;
            try
            {
                var rows = await Task.Run(async () =>
                {
                    await comparisonGate.WaitAsync(operation.Token).ConfigureAwait(false);
                    try
                    {
                        operation.Token.ThrowIfCancellationRequested();
                        var results = comparisonRunner(request, operation.Token) ?? throw new InvalidOperationException("Comparison returned no results.");
                        operation.Token.ThrowIfCancellationRequested();
                        return results.Select(r => new HistoricalComparisonRow(r)).ToList().AsReadOnly();
                    }
                    finally { comparisonGate.Release(); }
                }).ConfigureAwait(false);
                await DispatchLoadAsync(() =>
                {
                    if (!OwnsComparison(operation)) return;
                    ComparisonResults = rows;
                    ComparisonDescription = description; ComparisonStatus = "Completed";
                    activeComparison = null; IsComparing = false;
                    NotifyComparison();
                }).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                await DispatchLoadAsync(() =>
                {
                    if (!OwnsComparison(operation)) return;
                    ComparisonStatus = "Error"; ComparisonErrorMessage = error.Message;
                }).ConfigureAwait(false);
            }
            finally
            {
                try
                {
                    await DispatchLoadAsync(() =>
                    {
                        if (!OwnsComparison(operation)) return;
                        activeComparison = null; IsComparing = false; NotifyComparison();
                    }).ConfigureAwait(false);
                }
                finally { operation.Dispose(); }
            }
        }
        private bool OwnsComparison(ComparisonOperation operation)
            => !disposed && ReferenceEquals(activeComparison, operation) && !operation.Token.IsCancellationRequested;

        private void ClearComparison()
        {
            var previous = activeComparison; activeComparison = null; IsComparing = false;
            ComparisonResults = Array.AsReadOnly(new HistoricalComparisonRow[0]);
            ComparisonDescription = null; ComparisonErrorMessage = null; ComparisonStatus = "Ready";
            previous?.Cancel();
            NotifyComparison();
        }
        private void NotifyComparison()
        {
            bool previousReplay = replayBusy, previousLoad = loadPublishing, previousPublishing = comparisonPublishing;
            comparisonPublishing = true; replayBusy = true; loadPublishing = true;
            try
            {
                foreach (string name in new[] { nameof(IsComparing), nameof(ComparisonResults),
                    nameof(ComparisonDescription), nameof(ComparisonErrorMessage), nameof(ComparisonStatus) }) Notify(name);
                compareStrategies?.RaiseCanExecuteChanged();
                cancelCompare?.RaiseCanExecuteChanged();
            }
            finally { replayBusy = previousReplay; loadPublishing = previousLoad; comparisonPublishing = previousPublishing; }
        }

        private sealed class ComparisonOperation : IDisposable
        {
            private readonly object sync = new object();
            private readonly CancellationTokenSource source = new CancellationTokenSource();
            private bool disposed;
            internal ComparisonOperation() { Token = source.Token; }
            internal CancellationToken Token { get; }
            // Cancel may synchronously invoke callbacks while the worker unwinds. Serialize disposal
            // without exposing/re-reading a disposed source. Only the owning worker disposes it.
            internal void Cancel() { lock (sync) { if (!disposed) source.Cancel(); } }
            public void Dispose() { lock (sync) { if (disposed) return; disposed = true; source.Dispose(); } }
        }
    }
}
