using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Input;
using System.Windows.Media;
using MarketReplayLab.Core.Indicators;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.Commands;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class DisplayIndicatorRow
    {
        private readonly RelayCommand remove;
        internal DisplayIndicatorRow(IndicatorSettings settings, Action action, Func<bool> allowed)
        { Settings = settings; remove = new RelayCommand(action, allowed); }
        public IndicatorSettings Settings { get; }
        public string Label => Settings.Kind + " " + Settings.Period.ToString(CultureInfo.InvariantCulture);
        public Brush Color => SmaPalette.Color(Settings.Period, Settings.Kind);
        public ICommand RemoveCommand => remove;
        internal void NotifyAvailability() => remove.RaiseCanExecuteChanged();
    }

    public sealed partial class HistoricalChartViewModel
    {
        private IReadOnlyList<Bar> indicatorBars;
        private string indicatorPeriodInput = "20";
        private RelayCommand addIndicator;
        public IReadOnlyList<DisplayIndicatorRow> Indicators { get; private set; } = Array.AsReadOnly(new DisplayIndicatorRow[0]);
        public IReadOnlyList<IIndicatorSeries> IndicatorSeries { get; private set; } = Array.AsReadOnly(new IIndicatorSeries[0]);
        // Only built-in strategy-relevant overlays appear in the simplified workspace.
        // These remain display calculations, never substituted for captured decision evidence.
        public IReadOnlyList<IIndicatorSeries> StrategyChartIndicators => selectedStrategy?.Id == "sma-crossover"
            ? IndicatorSeries.OfType<SmaSeries>().Where(s => s.Period == Core.Strategies.SmaCrossoverStrategy.DefaultFastPeriod
                || s.Period == Core.Strategies.SmaCrossoverStrategy.DefaultSlowPeriod).Cast<IIndicatorSeries>().ToList().AsReadOnly()
            : Array.AsReadOnly(new IIndicatorSeries[0]);
        private IReadOnlyList<Bar> displayIndicatorBars;
        private IReadOnlyList<DisplayIndicatorRow> displayIndicatorSettings;
        private IReadOnlyList<IIndicatorSeries> projectedIndicatorSeries = Array.AsReadOnly(new IIndicatorSeries[0]);
        private string projectedIndicatorError;
        public IReadOnlyList<IIndicatorSeries> DisplayIndicatorSeries => ReferenceEquals(DisplayBars, ChartBars) ? IndicatorSeries : projectedIndicatorSeries;
        public string DisplayIndicatorError => ReferenceEquals(DisplayBars, ChartBars) ? SmaOverlayError : projectedIndicatorError;
        public SmaSeries DisplayFastSma => DisplayIndicatorSeries.OfType<SmaSeries>().FirstOrDefault(s => s.Period == 2);
        public SmaSeries DisplaySlowSma => DisplayIndicatorSeries.OfType<SmaSeries>().FirstOrDefault(s => s.Period == 3);
        public IReadOnlyList<IndicatorKind> IndicatorKinds { get; } = Array.AsReadOnly(new[] { IndicatorKind.SMA, IndicatorKind.EMA, IndicatorKind.RSI });
        private IndicatorKind selectedIndicatorKind;
        public IndicatorKind SelectedIndicatorKind
        {
            get => selectedIndicatorKind;
            set => EditIndicators(() =>
            {
                if (!IndicatorKinds.Contains(value)) return;
                selectedIndicatorKind = value; ValidateIndicatorInput();
                Notify(nameof(SelectedIndicatorKind)); Notify(nameof(IndicatorError));
            });
        }
        public string IndicatorError { get; private set; }
        public bool CanEditIndicators => CanSwitchTimeframe && !IsLoading;
        public bool HasRsiIndicators => Indicators.Any(row => row.Settings.Kind == IndicatorKind.RSI);
        public string IndicatorPeriodInput
        {
            get => indicatorPeriodInput;
            set => EditIndicators(() =>
            {
                indicatorPeriodInput = value; ValidateIndicatorInput();
                Notify(nameof(IndicatorPeriodInput)); Notify(nameof(IndicatorError));
            });
        }
        public ICommand AddIndicatorCommand => addIndicator;
        private void InitializeIndicators()
        {
            // Independent display defaults retained for compatibility with the original overlays.
            // These values do not read or alter SmaCrossoverStrategy parameters.
            Indicators = new List<DisplayIndicatorRow> { CreateIndicatorRow(IndicatorKind.SMA, 2), CreateIndicatorRow(IndicatorKind.SMA, 3) }.AsReadOnly();
            addIndicator = new RelayCommand(() => EditIndicators(() =>
            {
                int period;
                if (!ValidNewPeriod(out period)) { ValidateIndicatorInput(); Notify(nameof(IndicatorError)); return; }
                var next = new List<DisplayIndicatorRow>(Indicators) { CreateIndicatorRow(selectedIndicatorKind, period) };
                CommitIndicators(next);
            }), () => { int period; return CanEditIndicators && ValidNewPeriod(out period); });
        }
        private DisplayIndicatorRow CreateIndicatorRow(IndicatorKind kind, int period)
        {
            DisplayIndicatorRow row = null;
            row = new DisplayIndicatorRow(new IndicatorSettings(kind, period), () => EditIndicators(() =>
            {
                if (!Indicators.Contains(row)) return;
                var next = new List<DisplayIndicatorRow>(Indicators); next.Remove(row); CommitIndicators(next);
            }), () => CanEditIndicators && Indicators.Contains(row));
            return row;
        }
        private bool ValidNewPeriod(out int period)
        {
            if (!int.TryParse(indicatorPeriodInput?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out period) || period <= 0) return false;
            foreach (var row in Indicators) if (row.Settings.Kind == selectedIndicatorKind && row.Settings.Period == period) return false;
            return true;
        }
        private void ValidateIndicatorInput()
        {
            int period;
            IndicatorError = !int.TryParse(indicatorPeriodInput?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out period) || period <= 0
                ? "Indicator period must be an integer from 1 to 2147483647."
                : Indicators.Any(row => row.Settings.Kind == selectedIndicatorKind && row.Settings.Period == period) ? "This indicator type and period are already present." : null;
        }
        private void CommitIndicators(List<DisplayIndicatorRow> next)
        {
            Indicators = next.AsReadOnly(); indicatorBars = null;
            ValidateIndicatorInput(); UpdateSmaOverlays();
            Notify(nameof(Indicators)); Notify(nameof(IndicatorError)); Notify(nameof(HasRsiIndicators));
        }
        private void EditIndicators(Action action)
        {
            int invoked = 0;
            dispatch(() =>
            {
                if (Interlocked.Exchange(ref invoked, 1) != 0 || !CanEditIndicators || loadPublishing || comparisonPublishing) return;
                loadPublishing = true;
                try { action(); NotifyIndicatorCommands(); }
                finally { loadPublishing = false; }
            });
        }
        private void NotifyIndicatorCommands()
        {
            bool previous = loadPublishing; loadPublishing = true;
            try
            {
                Notify(nameof(CanEditIndicators)); addIndicator?.RaiseCanExecuteChanged();
                foreach (var row in Indicators) row.NotifyAvailability();
            }
            finally { loadPublishing = previous; }
        }
        private bool showFastSma = true, showSlowSma = true;
        // Compatibility projections for prior consumers/tests; the configurable collection owns values.
        public SmaSeries FastSma => IndicatorSeries.OfType<SmaSeries>().FirstOrDefault(s => s.Period == 2);
        public SmaSeries SlowSma => IndicatorSeries.OfType<SmaSeries>().FirstOrDefault(s => s.Period == 3);
        public string SmaOverlayError { get; private set; }
        public string FastSmaLabel => "Fast SMA (2)";
        public string SlowSmaLabel => "Slow SMA (3)";
        public bool ShowFastSma
        {
            get => showFastSma;
            set => dispatch(() => { if (disposed || showFastSma == value) return; showFastSma = value; Notify(nameof(ShowFastSma)); });
        }
        public bool ShowSlowSma
        {
            get => showSlowSma;
            set => dispatch(() => { if (disposed || showSlowSma == value) return; showSlowSma = value; Notify(nameof(ShowSlowSma)); });
        }
        private void UpdateSmaOverlays()
        {
            var bars = ChartBars;
            if (ReferenceEquals(indicatorBars, bars)) return;
            string error;
            IndicatorSeries = CalculateIndicatorSeries(bars, Indicators, out error);
            indicatorBars = bars; SmaOverlayError = error;
            RefreshDisplayIndicators();
            Notify(nameof(IndicatorSeries));
            Notify(nameof(StrategyChartIndicators));
            Notify(nameof(FastSma)); Notify(nameof(SlowSma)); Notify(nameof(SmaOverlayError));
            NotifyDisplayIndicators();
        }
        private void RefreshDisplayIndicators()
        {
            if (ReferenceEquals(displayIndicatorBars, DisplayBars) && ReferenceEquals(displayIndicatorSettings, Indicators)) return;
            string error;
            var series = CalculateIndicatorSeries(DisplayBars, Indicators, out error);
            displayIndicatorBars = DisplayBars; displayIndicatorSettings = Indicators;
            projectedIndicatorSeries = series; projectedIndicatorError = error;
            NotifyDisplayIndicators();
        }
        private void NotifyDisplayIndicators()
        {
            Notify(nameof(DisplayIndicatorSeries)); Notify(nameof(DisplayIndicatorError));
            Notify(nameof(DisplayFastSma)); Notify(nameof(DisplaySlowSma));
        }
        private static IReadOnlyList<IIndicatorSeries> CalculateIndicatorSeries(IReadOnlyList<Bar> bars,
            IReadOnlyList<DisplayIndicatorRow> settings, out string error)
        {
            var series = new List<IIndicatorSeries>();
            error = null;
            try
            {
                // Replay supplies only the revealed prefix, never future bars.
                foreach (var row in settings)
                {
                    switch (row.Settings.Kind)
                    {
                        case IndicatorKind.SMA: series.Add(SimpleMovingAverage.CalculateSeries(bars, row.Settings.Period)); break;
                        case IndicatorKind.EMA: series.Add(ExponentialMovingAverage.CalculateSeries(bars, row.Settings.Period)); break;
                        case IndicatorKind.RSI: series.Add(RelativeStrengthIndex.CalculateSeries(bars, row.Settings.Period)); break;
                        default: throw new ArgumentException("Unknown display indicator kind.");
                    }
                }
            }
            catch (OverflowException) { series.Clear(); error = "Indicator overlay unavailable: decimal overflow."; }
            catch (ArgumentException) { series.Clear(); error = "Indicator overlay unavailable: invalid bar sequence."; }
            return series.AsReadOnly();
        }
    }
}
