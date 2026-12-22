using System;
using System.Globalization;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Wpf.ViewModels
{
    public sealed partial class HistoricalChartViewModel
    {
        private HistoricalBarStrategyStepResult selectedDecision;
        private HistoricalBarOrderResult selectedExecution;
        private bool inspectionBusy;
        private int selectedDetailTabIndex;
        public Bar InspectedBar { get; private set; }
        // Audit selection keeps its original Bar; only the highlight is projected to the display interval.
        public Bar DisplayInspectedBar => InspectedBar == null ? null : DisplayBars.FirstOrDefault(b =>
            StringComparer.Ordinal.Equals(b.Symbol, InspectedBar.Symbol) && b.StartTimeUtc <= InspectedBar.StartTimeUtc
            && b.EndTimeUtc >= InspectedBar.EndTimeUtc);
        /// <summary>One-based position in the loaded dataset, not the replay cursor or an event sequence.</summary>
        public int? InspectedBarNumber { get; private set; }
        public int SelectedDetailTabIndex
        {
            get => selectedDetailTabIndex;
            set => dispatch(() =>
            {
                if (disposed || inspectionBusy || value < 0 || value > 5 || value == selectedDetailTabIndex) return;
                selectedDetailTabIndex = value; Notify(nameof(SelectedDetailTabIndex));
            });
        }
        public HistoricalBarStrategyStepResult SelectedDecision
        {
            get => selectedDecision;
            set => dispatch(() =>
            {
                if (disposed || replayBusy || inspectionBusy || (value == null && selectedDecision == null)) return;
                var row = Decisions.FirstOrDefault(s => ReferenceEquals(s, value));
                ApplyInspection(row?.Bar, row, null);
            });
        }
        public HistoricalBarOrderResult SelectedExecution
        {
            get => selectedExecution;
            set => dispatch(() =>
            {
                if (disposed || replayBusy || inspectionBusy || (value == null && selectedExecution == null)) return;
                var row = Executions.FirstOrDefault(s => ReferenceEquals(s, value));
                // Exact owned result -> exact processing step -> original Bar. Never infer from equal boundary times.
                var step = row == null ? null : strategySteps.FirstOrDefault(s => ReferenceEquals(s.OrderResult, row)
                    && s.EventSequence == row.EventSequence);
                ApplyInspection(step?.Bar, null, row);
            });
        }
        public string InspectionSummary => InspectedBar == null
            ? "No inspected Bar. Select a decision or execution row to view its candle (playback is unchanged)."
            : string.Format(CultureInfo.InvariantCulture,
                "Bar #{0} / {1} | UTC [Start, End): [{2:O}, {3:O})\nOpen: {4}  High: {5}  Low: {6}  Close: {7}  Volume: {8} (source units)",
                InspectedBarNumber, Bars.Count, InspectedBar.StartTimeUtc, InspectedBar.EndTimeUtc,
                InspectedBar.Open, InspectedBar.High, InspectedBar.Low, InspectedBar.Close, InspectedBar.Volume);

        public string DecisionEvidenceSummary => StrategyDecisionEvidenceFormatter.Format(selectedDecision?.Decision
            ?? (selectedExecution == null ? null : strategySteps.FirstOrDefault(s =>
                s.NewPendingOrder != null && ReferenceEquals(s.NewPendingOrder, selectedExecution.Order))?.Decision));

        public string SelectedExecutionSummary => selectedExecution == null ? string.Empty
            : string.Format(CultureInfo.InvariantCulture,
                "Order {0} | {1} | {2:O} | {3} {4} | raw {5}\nEffective {6}; fee {7}; cash after {8}; position after {9}; realized gross delta {10}\n{11}",
                selectedExecution.Order.OrderId, selectedExecution.Outcome, selectedExecution.Execution.TimestampUtc,
                selectedExecution.Execution.Side, selectedExecution.Execution.ExecutedQuantity, selectedExecution.Execution.ExecutionPrice,
                selectedExecution.Transaction?.EffectivePrice, selectedExecution.Transaction?.Fee,
                selectedExecution.Transaction?.CashAfter, selectedExecution.Transaction?.PositionAfter,
                selectedExecution.Transaction?.RealizedPnlGross, selectedExecution.Reason);

        private void ClearInspection() { ApplyInspection(null, null, null); }
        private void ApplyInspection(Bar bar, HistoricalBarStrategyStepResult decision, HistoricalBarOrderResult execution)
        {
            int index = -1;
            if (bar != null && ChartBars.Any(b => ReferenceEquals(b, bar)))
                for (int i = 0; i < Bars.Count; i++) if (ReferenceEquals(Bars[i], bar)) { index = i; break; }
            if (index < 0) { bar = null; decision = null; execution = null; }
            bool wasBusy = replayBusy;
            inspectionBusy = true; replayBusy = true;
            try
            {
                selectedDecision = decision; selectedExecution = execution;
                InspectedBar = bar; InspectedBarNumber = index < 0 ? (int?)null : index + 1;
                if (bar != null) selectedDetailTabIndex = 0;
                // All values are committed before binding callbacks. Selection cannot reenter Step/Reset/Save.
                foreach (string name in new[] { nameof(SelectedDecision), nameof(SelectedExecution), nameof(InspectedBar),
                    nameof(InspectedBarNumber), nameof(InspectionSummary), nameof(DecisionEvidenceSummary), nameof(SelectedExecutionSummary), nameof(SelectedDetailTabIndex), nameof(DisplayInspectedBar) }) Notify(name);
            }
            finally { replayBusy = wasBusy; inspectionBusy = false; }
        }
    }

    /// <summary>Presentation of captured values only. No strategy, chart settings, history or account access.</summary>
    internal static class StrategyDecisionEvidenceFormatter
    {
        internal static string Format(StrategyDecision decision)
        {
            if (decision == null) return "Select a decision to inspect its captured evidence (no strategy recalculation).";
            string identity = string.Format(CultureInfo.InvariantCulture,
                "Captured decision: {0} | {1} | {2} | Bar end UTC: {3:O}\nReference close (not a fill price): {4}",
                decision.StrategyId, decision.Symbol, decision.Kind, decision.BarEndTimeUtc, decision.ReferencePrice);
            var evidence = decision.Evidence;
            if (evidence == null) return identity + "\nNo captured evidence is available for this decision; no reason is reconstructed.";
            string result = identity + "\nRule: " + evidence.RuleId + " — " + Explain(evidence.RuleId);
            if (evidence.Sma != null)
            {
                var sma = evidence.Sma;
                result += string.Format(CultureInfo.InvariantCulture,
                    "\nFast period: {0}; Slow period: {1}; Window: {2} / {1}\nFast SMA: {3}; Slow SMA: {4}\nPrevious: {5}; Current: {6} (fast compared with slow)",
                    sma.FastPeriod, sma.SlowPeriod, sma.ObservedWindowCount, Number(sma.FastSma), Number(sma.SlowSma),
                    Comparison(sma.PreviousComparison), Comparison(sma.CurrentComparison));
                result += "\nEntry rule: previous fast <= slow and current fast > slow. Exit rule: previous fast >= slow and current fast < slow.";
            }
            if (evidence.BuyAndHold != null)
                result += "\nHad prior Bar: " + Boolean(evidence.BuyAndHold.HadPriorBar)
                    + ". Entry rule: no prior Bar. No numeric parameters or exit rule.";
            return result + "\nEnterLong: " + Condition(evidence.EnterLongConditionMet, "not evaluated")
                + "; ExitLong: " + Condition(evidence.ExitLongConditionMet, evidence.BuyAndHold != null ? "not applicable" : "not evaluated")
                + ". Conditions explain the signal, not whether an order was accepted or filled.";
        }
        private static string Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "not available";
        private static string Boolean(bool value) => value ? "true" : "false";
        private static string Condition(bool? value, string missing) => value.HasValue ? Boolean(value.Value) : missing;
        private static string Comparison(int? value) => !value.HasValue ? "not available"
            : value == -1 ? "below" : value == 0 ? "equal" : value == 1 ? "above" : "unrecognized";
        private static string Explain(string rule)
        {
            switch (rule)
            {
                case "first-completed-bar": return "First completed Bar signals entry.";
                case "entry-already-signalled": return "Entry was already signalled; hold.";
                case "insufficient-history": return "Waiting for the slow window; crossover not evaluated.";
                case "comparison-baseline": return "First full window establishes a comparison only; no crossover trade.";
                case "fast-crosses-above-slow": return "Fast SMA crossed above slow SMA; entry signal.";
                case "fast-crosses-below-slow": return "Fast SMA crossed below slow SMA; exit signal.";
                case "equal-averages": return "Equal averages alone do not trigger a signal.";
                case "no-crossover": return "Neither crossover condition is met; hold.";
                default: return "No presentation description is registered for this rule.";
            }
        }
    }
}
