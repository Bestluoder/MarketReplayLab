using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Wpf.Commands;
using MarketReplayLab.Wpf.Export;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed partial class HistoricalChartViewModel
    {
        private ISaveRunDialog saveDialog;
        private IHistoricalRunExporter runExporter;
        private HistoricalSourceIdentity loadedSource;
        private HistoricalRunIdentity runIdentity;
        private RelayCommand saveRun;
        private bool isSavingRun;
        public ICommand SaveRunCommand => saveRun;
        public Task CurrentSaveTask { get; private set; } = Task.CompletedTask;
        public string SavedRunPath { get; private set; }
        public string SaveRunError { get; private set; }
        public string SaveRunUnavailableReason => IsCalendarData ? "Calendar export not yet supported" : string.Empty;
        public bool IsSavingRun => isSavingRun;

        private void InitializeSave(ISaveRunDialog dialog, IHistoricalRunExporter exporter)
        {
            saveDialog = dialog; runExporter = exporter;
            saveRun = new RelayCommand(() => CurrentSaveTask = SaveRunAsync(),
                () => !disposed && !IsLoading && !replayBusy && !isSavingRun && !IsCalendarData && runIdentity != null && saveDialog != null && runExporter != null);
        }
        private void BeginRunIdentity(decimal cash, long quantity, decimal fee, decimal slip)
        {
            // Missing/inconsistent provenance disables export, not chart replay or strategy execution.
            runIdentity = null;
            if (IsCalendarData) return; // Replay owns its evidence, but calendar ZIP schemas are not defined.
            try
            {
                runIdentity = new HistoricalRunIdentity(Guid.NewGuid(), DateTimeOffset.UtcNow,
                    data.FixedData, loadedSource, selectedStrategy.Id, cash, quantity, fee, slip);
            }
            catch (ArgumentException error) { SaveRunError = error.Message; }
        }
        public HistoricalRunRecord CreateRunSnapshot()
        {
            HistoricalRunRecord record = null;
            dispatch(() =>
            {
                if (disposed || replayBusy || IsCalendarData || runIdentity == null) throw new InvalidOperationException("No exportable strategy run at this boundary.");
                var status = IsStrategyFaulted ? HistoricalRunStatus.Faulted : IsStrategyCompleted ? HistoricalRunStatus.Completed
                    : ReplayState == Core.Replay.ReplayState.Playing ? HistoricalRunStatus.Playing : HistoricalRunStatus.Paused;
                record = new HistoricalRunRecord(runIdentity, status, Portfolio, strategySteps);
            });
            return record;
        }
        private async Task SaveRunAsync()
        {
            HistoricalRunRecord snapshot = null;
            string target = null;
            bool accepted = false;
            dispatch(() =>
            {
                if (!saveRun.CanExecute(null)) return;
                accepted = true; isSavingRun = true; SaveRunError = null; NotifySave();
                try
                {
                    snapshot = CreateRunSnapshot();
                    // Capture before modal dialog: its nested Dispatcher may legitimately advance playback.
                    var id = snapshot.Identity;
                    string suggestion = string.Format(CultureInfo.InvariantCulture, "{0}_{1}_{2}ticks_{3:yyyyMMddTHHmmssZ}.mrlrun.zip",
                        SafeName(id.Data.Symbol), SafeName(id.StrategyId), id.Data.TargetInterval.Ticks, id.CreatedAtUtc);
                    target = saveDialog.ChoosePath(suggestion);
                }
                catch (Exception error) { SaveRunError = error.Message; }
            });
            if (!accepted) return;
            try
            {
                if (!string.IsNullOrWhiteSpace(target))
                {
                    await Task.Run(() => runExporter.Export(snapshot, target)).ConfigureAwait(false);
                    dispatch(() => { if (!disposed && runIdentity == snapshot.Identity) SavedRunPath = target; });
                }
            }
            catch (Exception error)
            {
                dispatch(() => { if (!disposed && runIdentity == snapshot?.Identity) SaveRunError = error.Message; });
            }
            finally
            {
                dispatch(() => { isSavingRun = false; if (!disposed) NotifySave(); });
            }
        }
        private static string SafeName(string text) => new string(text.Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '_').ToArray());
        private void ClearRunSave()
        {
            runIdentity = null; SavedRunPath = null; SaveRunError = null; NotifySave();
        }
        private void NotifySave()
        {
            Notify(nameof(IsSavingRun)); Notify(nameof(SavedRunPath)); Notify(nameof(SaveRunError)); Notify(nameof(SaveRunUnavailableReason)); saveRun?.RaiseCanExecuteChanged();
        }
    }
}
