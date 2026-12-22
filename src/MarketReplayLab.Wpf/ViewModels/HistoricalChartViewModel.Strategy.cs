using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Input;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Wpf.Commands;
using MarketReplayLab.Wpf.Charts;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed class HistoricalStrategyOption
    {
        internal HistoricalStrategyOption(string id, string label) { Id = id; Label = label; }
        public string Id { get; }
        public string Label { get; }
    }

    public sealed class HistoricalStrategyOrderRow
    {
        internal HistoricalStrategyOrderRow(HistoricalBarPendingOrder order, DateTimeOffset? scheduled, HistoricalBarOrderResult result)
        { Order = order; ScheduledTimeUtc = scheduled; Result = result; }
        public HistoricalBarPendingOrder Order { get; }
        public DateTimeOffset? ScheduledTimeUtc { get; }
        public HistoricalBarOrderResult Result { get; }
        public string Status => Result == null ? "Pending next Bar Open" : Result.Outcome.ToString();
        public string Reason => Result?.Reason;
    }

    public sealed partial class HistoricalChartViewModel
    {
        private readonly BuiltInStrategyRegistry strategyRegistry = new BuiltInStrategyRegistry();
        private HistoricalStrategyOption selectedStrategy;
        private string initialCash = "10000", fixedOrderQuantity = "10", feePerExecution = "1", slippagePerUnit = "0.1";
        private bool runStarted;
        private HistoricalBarStrategyCoordinator coordinator;
        private readonly List<HistoricalBarStrategyStepResult> strategySteps = new List<HistoricalBarStrategyStepResult>();
        private RelayCommand useSmaSample;
        private PortfolioSnapshot initialRunPortfolio;
        public IReadOnlyList<HistoricalEquityPoint> EquityHistory { get; private set; } = Array.AsReadOnly(new HistoricalEquityPoint[0]);
        public EquityCurveData EquityCurve { get; private set; }

        public IReadOnlyList<HistoricalStrategyOption> StrategyOptions { get; private set; }
        public HistoricalStrategyOption SelectedStrategy
        {
            get => selectedStrategy;
            set => SetStrategyInput(() => { if (StrategyOptions.Contains(value)) selectedStrategy = value; }, nameof(SelectedStrategy));
        }
        // Text retains malformed UI input rather than silently using an earlier valid numeric binding value.
        // Inputs are invariant decimals / integer; validate the entire set before changing replay/preview.
        public string InitialCash { get => initialCash; set => SetStrategyInput(() => initialCash = value, nameof(InitialCash)); }
        public string FixedOrderQuantity { get => fixedOrderQuantity; set => SetStrategyInput(() => fixedOrderQuantity = value, nameof(FixedOrderQuantity)); }
        public string FeePerExecution { get => feePerExecution; set => SetStrategyInput(() => feePerExecution = value, nameof(FeePerExecution)); }
        public string SlippagePerUnit { get => slippagePerUnit; set => SetStrategyInput(() => slippagePerUnit = value, nameof(SlippagePerUnit)); }
        public bool CanEditStrategySettings => !disposed && !IsLoading && !runStarted && !replayBusy;
        public bool IsStrategyFaulted => coordinator?.IsFaulted ?? false;
        public bool IsStrategyCompleted => coordinator?.IsCompleted ?? false;
        public string RunScopeDescription => IsStrategyFaulted ? "Faulted — partial results; committed evidence is retained."
            : !runStarted ? "Preview only — no backtest result."
            : coordinator == null ? "Chart playback only (None); no strategy account."
            : IsStrategyCompleted ? "Completed — all loaded bars processed; open positions remain marked to the last close."
            : "In progress — partial-period results, not a completed backtest.";
        public PortfolioSnapshot Portfolio { get; private set; }
        public HistoricalPerformance Performance { get; private set; }
        public string PerformanceDescription => Performance == null ? "No strategy run."
            : string.Format(CultureInfo.InvariantCulture,
                "Initial Equity: {0}\nCurrent / Final Equity: {1}\nNet PnL: {2}\nTotal Return: {3:0.########}%\nMaximum Drawdown: {4} / {5:0.########}%\nClosed Trades: {6}\nWinning / Losing / Breakeven: {7} / {8} / {9}\nWin Rate: {10}",
                Performance.InitialEquity, Performance.CurrentEquity, Performance.NetPnl, Performance.TotalReturnPercent,
                Performance.MaximumDrawdown, Performance.MaximumDrawdownPercent, Performance.ClosedTrades,
                Performance.WinningTrades, Performance.LosingTrades, Performance.BreakevenTrades,
                Performance.WinRatePercent.HasValue ? Performance.WinRatePercent.Value.ToString("0.########", CultureInfo.InvariantCulture) + "%" : "N/A (no closed trades)");
        public IReadOnlyList<HistoricalBarStrategyStepResult> Decisions { get; private set; } = Array.AsReadOnly(new HistoricalBarStrategyStepResult[0]);
        public IReadOnlyList<HistoricalStrategyOrderRow> StrategyOrders { get; private set; } = Array.AsReadOnly(new HistoricalStrategyOrderRow[0]);
        public IReadOnlyList<HistoricalBarOrderResult> Executions { get; private set; } = Array.AsReadOnly(new HistoricalBarOrderResult[0]);
        public ICommand UseSmaSampleCommand => useSmaSample;
        public IReadOnlyList<ChartMarker> ChartMarkers { get; private set; } = Array.AsReadOnly(new ChartMarker[0]);

        private void InitializeStrategy()
        {
            var options = new List<HistoricalStrategyOption> { new HistoricalStrategyOption(null, "None") };
            foreach (var descriptor in strategyRegistry.Descriptors)
            {
                // Presentation names only; available identities always come from the explicit Core registry.
                string label = descriptor.NameKey == "Strategy_BuyAndHold_Name" ? "Buy and Hold"
                    : descriptor.NameKey == "Strategy_SmaCrossover_Name" ? "SMA Crossover" : descriptor.Id;
                options.Add(new HistoricalStrategyOption(descriptor.Id, label));
            }
            StrategyOptions = options.AsReadOnly(); selectedStrategy = options[0];
            useSmaSample = new RelayCommand(() => dispatch(() =>
            {
                if (!CanEditStrategySettings || !CanLoad) return;
                SelectedSource = SourceOptions[0];
                CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "samples", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
                Symbol = "BTCUSDT"; StartTimeUtc = "2026-10-01T00:00:00Z"; EndTimeUtc = "2026-10-01T00:21:00Z";
                SelectedTimeframe = TimeframeOptions[1];
                SelectedStrategy = StrategyOptions.Single(o => o.Id == "sma-crossover");
            }), () => CanEditStrategySettings && CanLoad);
        }
        private void SetStrategyInput(Action set, string name)
        {
            dispatch(() => { if (CanEditStrategySettings) { set(); Notify(name); Notify(nameof(StrategyChartIndicators)); } });
        }
        private void EnsureStrategyRun()
        {
            if (runStarted) return;
            if (selectedStrategy.Id != null)
            {
                decimal cash = ParseSetting(initialCash, "Initial cash", true);
                decimal fee = ParseSetting(feePerExecution, "Fee per execution", false);
                decimal slip = ParseSetting(slippagePerUnit, "Slippage per unit", false);
                long quantity;
                if (!long.TryParse(fixedOrderQuantity, NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity) || quantity <= 0)
                    throw new ArgumentException("Fixed order quantity must be a positive integer.");
                var portfolio = new LongOnlyPortfolio(data.Symbol, cash, new FixedExecutionCostModel(fee, slip));
                var strategy = strategyRegistry.Create(selectedStrategy.Id, data.Symbol);
                coordinator = new HistoricalBarStrategyCoordinator(new HistoricalBarStrategySettings(data.Symbol, quantity), strategy, portfolio);
                Portfolio = portfolio.Snapshot;
                initialRunPortfolio = Portfolio;
                EquityCurve = new EquityCurveData(initialRunPortfolio, Bars[0].StartTimeUtc, EquityHistory);
                BeginRunIdentity(cash, quantity, fee, slip);
                Performance = HistoricalPerformanceCalculator.FromSteps(cash, strategySteps);
            }
            runStarted = true;
            ErrorMessage = null; Notify(nameof(ErrorMessage));
        }
        private static decimal ParseSetting(string value, string name, bool positive)
        {
            decimal number;
            if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
                CultureInfo.InvariantCulture, out number) || number < 0m || (positive && number == 0m))
                throw new ArgumentException(name + (positive ? " must be greater than zero." : " must be nonnegative.") + " Use invariant decimal notation.");
            return number;
        }
        private void ProcessStrategyBar(Bar bar)
        {
            if (coordinator == null) return;
            try
            {
                strategySteps.Add(coordinator.ProcessBar(bar));
                if (replay.State == Core.Replay.ReplayState.Completed) strategySteps.Add(coordinator.Complete());
            }
            catch
            {
                var failed = coordinator.LastStepResult;
                if (failed != null && !strategySteps.Contains(failed)) strategySteps.Add(failed);
                throw;
            }
            finally { PublishStrategy(); }
        }
        private void PublishStrategy()
        {
            // Commit immutable projections together before notifying any binding. No account arithmetic here.
            Decisions = strategySteps.Where(s => s.Decision != null).ToList().AsReadOnly();
            Executions = coordinator.OrderResults.Where(r => r.Execution != null).ToList().AsReadOnly();
            var rows = new List<HistoricalStrategyOrderRow>();
            foreach (var step in strategySteps.Where(s => s.NewPendingOrder != null))
            {
                var order = step.NewPendingOrder;
                // Schedule label from already loaded data only; it never affects execution or strategy inputs.
                var next = Bars.FirstOrDefault(b => b.StartTimeUtc >= step.Bar.EndTimeUtc);
                rows.Add(new HistoricalStrategyOrderRow(order, next?.StartTimeUtc,
                    coordinator.OrderResults.FirstOrDefault(r => r.Order.OrderId == order.OrderId)));
            }
            StrategyOrders = rows.AsReadOnly();
            Portfolio = coordinator.LastStepResult?.Portfolio ?? Portfolio;
            EquityHistory = HistoricalEquityPoint.FromSteps(strategySteps);
            Performance = HistoricalPerformanceCalculator.Calculate(Portfolio.InitialCash, EquityHistory,
                strategySteps.Where(s => s.Transaction != null).Select(s => s.Transaction));
            EquityCurve = new EquityCurveData(initialRunPortfolio, Bars[0].StartTimeUtc, EquityHistory);
            var markers = new List<ChartMarker>();
            foreach (var step in strategySteps.Where(s => s.Bar != null))
            {
                // BookingFailed retains only an attempted execution, not a booked fill.
                if (step.Transaction != null && step.Transaction.ExecutionTimeUtc == step.Bar.StartTimeUtc)
                    markers.Add(new ChartMarker(step.Bar, step.Transaction.Side == Core.Orders.OrderSide.Buy
                        ? ChartMarkerKind.Buy : ChartMarkerKind.Sell, step.Transaction.EffectivePrice, step.EventSequence));
                if (step.Decision != null && step.Decision.BarEndTimeUtc == step.Bar.EndTimeUtc)
                {
                    if (step.Decision.Kind == StrategyDecisionKind.EnterLong)
                        markers.Add(new ChartMarker(step.Bar, ChartMarkerKind.EnterLong, step.Decision.ReferencePrice, step.EventSequence));
                    else if (step.Decision.Kind == StrategyDecisionKind.ExitLong)
                        markers.Add(new ChartMarker(step.Bar, ChartMarkerKind.ExitLong, step.Decision.ReferencePrice, step.EventSequence));
                }
            }
            ChartMarkers = markers.AsReadOnly();
        }
        private void ClearStrategyRun()
        {
            ClearComparison();
            ClearInspection();
            coordinator = null; runStarted = false; strategySteps.Clear(); Portfolio = null; Performance = null;
            initialRunPortfolio = null; EquityCurve = null;
            EquityHistory = Array.AsReadOnly(new HistoricalEquityPoint[0]);
            ClearRunSave();
            Decisions = Array.AsReadOnly(new HistoricalBarStrategyStepResult[0]);
            StrategyOrders = Array.AsReadOnly(new HistoricalStrategyOrderRow[0]);
            Executions = Array.AsReadOnly(new HistoricalBarOrderResult[0]);
            ChartMarkers = Array.AsReadOnly(new ChartMarker[0]);
            ErrorMessage = null; Notify(nameof(ErrorMessage));
        }
        private void NotifyStrategy()
        {
            Notify(nameof(RunScopeDescription));
            foreach (string name in new[] { nameof(CanEditStrategySettings), nameof(IsStrategyFaulted), nameof(IsStrategyCompleted),
                nameof(Portfolio), nameof(Performance), nameof(PerformanceDescription), nameof(EquityHistory), nameof(EquityCurve), nameof(Decisions), nameof(StrategyOrders), nameof(Executions), nameof(ChartMarkers) }) Notify(name);
            useSmaSample?.RaiseCanExecuteChanged();
            saveRun?.RaiseCanExecuteChanged();
        }
    }
}
