using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Wpf.Commands;
using MarketReplayLab.Wpf.Timing;
using State = MarketReplayLab.Core.Replay.ReplayState;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed partial class HistoricalChartViewModel
    {
        private HistoricalBarReplay replay;
        private bool isReplayView, replayBusy;
        private Func<TimeSpan, IReplayPulseScheduler> schedulerFactory;
        private IReplayPulseScheduler scheduler;
        private EventHandler pulseHandler;
        private long schedulerGeneration;
        private decimal speed = 1m;
        private RelayCommand startReplay, pauseReplay, stepReplay, resetReplay, slowerReplay, fasterReplay;

        public IReadOnlyList<Bar> ChartBars => isReplayView && replay != null ? replay.PublishedBars : Bars;
        public State? ReplayState => replay?.State;
        public DateTimeOffset? ReplayVirtualTimeUtc => replay?.VirtualTimeUtc;
        public string ReplayProgress => string.Format(CultureInfo.InvariantCulture, "{0} / {1}", replay?.PublishedBars.Count ?? 0, Bars.Count);
        public string ReplayViewMode => isReplayView ? "Replay" : "Full preview";
        // Explicit identity even when Reset leaves the same Ready/full-preview Bars reference.
        public object ChartViewportResetToken { get; private set; } = new object();
        private void ResetChartViewport()
        { ChartRange = null; Notify(nameof(ChartRange)); ChartViewportResetToken = new object(); Notify(nameof(ChartViewportResetToken)); }
        public string StartReplayLabel => ReplayState == State.Paused ? "Resume" : "Start";
        public IReadOnlyList<decimal> ReplaySpeeds { get; } = Array.AsReadOnly(new[] { 0.5m, 1m, 2m, 5m, 10m });
        public decimal SelectedReplaySpeed
        {
            get => speed;
            set => RunReplayAction(() =>
            {
                if (SpeedIndex(value) < 0 || value == speed) return;
                speed = value;
                if (ReplayState == State.Playing) StartScheduler();
                Notify(nameof(SelectedReplaySpeed));
            });
        }
        public ICommand StartReplayCommand => startReplay;
        public ICommand PauseReplayCommand => pauseReplay;
        public ICommand StepReplayCommand => stepReplay;
        public ICommand ResetReplayCommand => resetReplay;
        public ICommand SlowerReplayCommand => slowerReplay;
        public ICommand FasterReplayCommand => fasterReplay;
        private bool CanLoad => !disposed && !IsLoading && !replayBusy && ReplayState != State.Playing;
        private bool CanReplay => !disposed && !IsLoading && !replayBusy && replay != null && Bars.Count > 0;
        private bool CanStartOrStep => CanReplay && !IsStrategyFaulted && (ReplayState == State.Ready || ReplayState == State.Paused);

        private void InitializeReplay(Func<TimeSpan, IReplayPulseScheduler> factory)
        {
            schedulerFactory = factory ?? throw new ArgumentNullException(nameof(factory));
            startReplay = new RelayCommand(() => RunReplayAction(() =>
            {
                EnsureStrategyRun();
                if (replay.Play()) { isReplayView = true; StartScheduler(); }
            }), () => CanStartOrStep);
            pauseReplay = new RelayCommand(() => RunReplayAction(() => { StopScheduler(); replay.Pause(); }),
                () => CanReplay && ReplayState == State.Playing);
            stepReplay = new RelayCommand(() => RunReplayAction(() =>
            {
                EnsureStrategyRun();
                Bar bar;
                if (replay.TryStep(out bar)) { isReplayView = true; ProcessStrategyBar(bar); }
            }), () => CanStartOrStep);
            resetReplay = new RelayCommand(() => RunReplayAction(() =>
            {
                StopScheduler(); replay.Reset(); isReplayView = false;
                ClearStrategyRun();
                ResetChartViewport();
            }), () => CanReplay);
            slowerReplay = new RelayCommand(() => SelectedReplaySpeed = ReplaySpeeds[SpeedIndex(speed) - 1],
                () => !disposed && !IsLoading && !replayBusy && SpeedIndex(speed) > 0);
            fasterReplay = new RelayCommand(() => SelectedReplaySpeed = ReplaySpeeds[SpeedIndex(speed) + 1],
                () => !disposed && !IsLoading && !replayBusy && SpeedIndex(speed) < ReplaySpeeds.Count - 1);
        }
        private int SpeedIndex(decimal value)
        {
            for (int i = 0; i < ReplaySpeeds.Count; i++) if (ReplaySpeeds[i] == value) return i;
            return -1;
        }
        private void StartScheduler()
        {
            StopScheduler();
            long generation = schedulerGeneration;
            scheduler = schedulerFactory(TimeSpan.FromSeconds((double)(1m / speed)));
            pulseHandler = (s, e) => dispatch(() =>
            {
                if (generation != schedulerGeneration || !CanReplay || ReplayState != State.Playing) return;
                RunReplayAction(() => { Bar bar; if (replay.TryAdvance(out bar)) ProcessStrategyBar(bar); });
            });
            scheduler.Pulse += pulseHandler;
            scheduler.Start();
        }
        private void StopScheduler()
        {
            schedulerGeneration++;
            if (scheduler == null) return;
            scheduler.Pulse -= pulseHandler;
            scheduler.Stop();
            scheduler.Dispose();
            scheduler = null;
            pulseHandler = null;
        }
        private void RunReplayAction(Action action)
        {
            dispatch(() =>
            {
                if (disposed || IsLoading || replayBusy || loadPublishing) return;
                replayBusy = true;
                try
                {
                    action();
                    if (ReplayState == State.Completed) StopScheduler();
                    NotifyReplay();
                }
                catch (Exception error)
                {
                    StopScheduler();
                    replay?.Pause();
                    ErrorMessage = error.Message;
                    Notify(nameof(ErrorMessage));
                    NotifyReplay();
                }
                finally
                {
                    // Publish account/row changes only inside NotifyReplay's operation guard.
                    // Once released, refresh availability only, not the same data notifications again.
                    replayBusy = false;
                    NotifyReplayCommands(); loadCommand.RaiseCanExecuteChanged();
                    Notify(nameof(CanEditStrategySettings)); useSmaSample?.RaiseCanExecuteChanged();
                    saveRun?.RaiseCanExecuteChanged();
                }
            });
        }
        private void NotifyReplay()
        {
            RefreshDisplayTimeframe();
            UpdateSmaOverlays();
            foreach (string name in new[] { nameof(ChartBars), nameof(ReplayState), nameof(ReplayVirtualTimeUtc),
                nameof(ReplayProgress), nameof(ReplayViewMode), nameof(StartReplayLabel) }) Notify(name);
            NotifyStrategy();
        }
        private void NotifyReplayCommands()
        {
            NotifyTimeframes();
            NotifyRanges();
            NotifyIndicatorCommands();
            Notify(nameof(CanEditSourceInputs)); Notify(nameof(CanEditCsvPath));
            startReplay.RaiseCanExecuteChanged(); pauseReplay.RaiseCanExecuteChanged(); stepReplay.RaiseCanExecuteChanged();
            resetReplay.RaiseCanExecuteChanged(); slowerReplay.RaiseCanExecuteChanged(); fasterReplay.RaiseCanExecuteChanged();
        }
    }
}
