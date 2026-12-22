using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using MarketReplayLab.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class HistoricalBarInspectionTests
    {
        [TestMethod]
        public void DisplayMarkersUseCompletedContainingCandlesWithoutRewritingAuditEvents()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                var minute15 = vm.TimeframeOptions.Single(o => o.Interval == TimeSpan.FromMinutes(15));
                var minute3 = vm.TimeframeOptions.Single(o => o.Interval == TimeSpan.FromMinutes(3));
                vm.DisplayTimeframe = minute15;
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.ChartMarkers.Count); // entry at source Bar4 close
                Assert.AreEqual(0, vm.DisplayBars.Count);
                Assert.AreEqual(0, vm.DisplayChartMarkers.Count); // no complete15-minute candle yet
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.DisplayBars.Count);
                Assert.AreEqual(2, vm.DisplayChartMarkers.Count);
                Assert.AreSame(vm.DisplayBars[0], vm.DisplayChartMarkers[0].Bar);
                Assert.AreSame(vm.DisplayBars[0], vm.DisplayChartMarkers[1].Bar);
                Assert.AreEqual(ChartMarkerKind.EnterLong, vm.DisplayChartMarkers[0].Kind);
                Assert.AreEqual(101m, vm.DisplayChartMarkers[0].Price);
                Assert.AreEqual(4L, vm.DisplayChartMarkers[0].EventSequence);
                Assert.AreEqual(ChartMarkerKind.Buy, vm.DisplayChartMarkers[1].Kind);
                Assert.AreEqual(101.1m, vm.DisplayChartMarkers[1].Price);
                Assert.AreEqual(5L, vm.DisplayChartMarkers[1].EventSequence);
                Assert.AreSame(vm.Bars[3], vm.ChartMarkers[0].Bar);
                Assert.AreSame(vm.Bars[4], vm.ChartMarkers[1].Bar);
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(4, vm.ChartMarkers.Count);
                Assert.AreEqual(2, vm.DisplayChartMarkers.Count); // trailing15..30 bucket is incomplete
                var snapshot = vm.CreateRunSnapshot(); var performance = vm.Performance;
                var originalMarkers = vm.ChartMarkers;
                vm.DisplayTimeframe = minute3;
                Assert.AreSame(originalMarkers, vm.DisplayChartMarkers);
                Assert.AreSame(vm.Bars[5], vm.DisplayChartMarkers[2].Bar);
                Assert.AreSame(vm.Bars[6], vm.DisplayChartMarkers[3].Bar);
                vm.DisplayTimeframe = minute15;
                Assert.AreSame(snapshot.Identity, vm.CreateRunSnapshot().Identity);
                Assert.AreSame(snapshot.Portfolio, vm.Portfolio);
                Assert.AreSame(performance, vm.Performance);
                Assert.AreEqual(10016m, vm.Portfolio.Equity);
                Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                Assert.AreEqual("7 / 7", vm.ReplayProgress);
                try { ((IList<ChartMarker>)vm.DisplayChartMarkers).Clear(); Assert.Fail("Expected read-only markers."); }
                catch (NotSupportedException) { }
                vm.ResetReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.DisplayChartMarkers.Count);
            }
        }

        [TestMethod]
        public void CapturedSmaEvidenceShowsWarmupBaselineEntryAndExitWithoutChangingRun()
        {
            using (var vm = Create())
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[0];
                StringAssert.Contains(vm.DecisionEvidenceSummary, "insufficient-history");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Window: 1 / 3");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Fast SMA: not available");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "EnterLong: not evaluated");
                string warmup = vm.DecisionEvidenceSummary;
                for (int i = 0; i < 2; i++) vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[2];
                StringAssert.Contains(vm.DecisionEvidenceSummary, "comparison-baseline");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Fast SMA: 98.5; Slow SMA: 99");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Previous: not available; Current: below");
                vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[3];
                string entry = vm.DecisionEvidenceSummary;
                StringAssert.Contains(entry, "fast-crosses-above-slow");
                StringAssert.Contains(entry, "Fast period: 2; Slow period: 3");
                StringAssert.Contains(entry, "Fast SMA: 99.5; Slow SMA: 99.33333333333333333333333333");
                StringAssert.Contains(entry, "Previous: below; Current: above");
                StringAssert.Contains(entry, "EnterLong: true; ExitLong: false");
                StringAssert.Contains(entry, "Reference close (not a fill price): 101");
                StringAssert.Contains(entry, "2026-10-01T00:12:00.0000000+00:00");
                Assert.AreEqual(4, vm.InspectedBarNumber);
                for (int i = 0; i < 3; i++) vm.StepReplayCommand.Execute(null);
                var before = vm.CreateRunSnapshot(); var performance = vm.Performance;
                var orders = vm.StrategyOrders; var executions = vm.Executions; var chart = vm.ChartBars;
                var time = vm.ReplayVirtualTimeUtc;
                vm.SelectedDecision = vm.Decisions[5];
                StringAssert.Contains(vm.DecisionEvidenceSummary, "fast-crosses-below-slow");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Fast SMA: 96.5; Slow SMA: 98");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "Previous: above; Current: below");
                StringAssert.Contains(vm.DecisionEvidenceSummary, "EnterLong: false; ExitLong: true");
                Assert.AreEqual(6, vm.InspectedBarNumber);
                vm.SelectedDecision = vm.Decisions[3]; Assert.AreEqual(entry, vm.DecisionEvidenceSummary);
                vm.SelectedDecision = vm.Decisions[0]; Assert.AreEqual(warmup, vm.DecisionEvidenceSummary);
                var after = vm.CreateRunSnapshot();
                Assert.AreSame(before.Identity, after.Identity); Assert.AreSame(before.Portfolio, after.Portfolio);
                CollectionAssert.AreEqual(before.Transactions.ToArray(), after.Transactions.ToArray());
                CollectionAssert.AreEqual(before.Decisions.ToArray(), after.Decisions.ToArray());
                Assert.AreSame(orders, vm.StrategyOrders); Assert.AreSame(executions, vm.Executions);
                Assert.AreSame(chart, vm.ChartBars); Assert.AreSame(performance, vm.Performance);
                Assert.AreEqual(2, after.Orders.Count); Assert.AreEqual(2, after.Transactions.Count);
                Assert.AreEqual(7, after.EquityHistory.Count);
                Assert.AreEqual(10016m, vm.Portfolio.Cash); Assert.AreEqual(10016m, vm.Portfolio.Equity);
                Assert.AreEqual(0L, vm.Portfolio.PositionQuantity); Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                Assert.AreEqual(0.16m, vm.Performance.TotalReturnPercent);
                Assert.AreEqual(52m, vm.Performance.MaximumDrawdown);
                Assert.AreEqual("7 / 7", vm.ReplayProgress); Assert.AreEqual(ReplayState.Completed, vm.ReplayState);
                Assert.AreEqual(time, vm.ReplayVirtualTimeUtc);
                vm.SelectedExecution = vm.Executions[0];
                Assert.AreEqual(entry, vm.DecisionEvidenceSummary);
                vm.ResetReplayCommand.Execute(null);
                Assert.AreEqual("Select a decision to inspect its captured evidence (no strategy recalculation).", vm.DecisionEvidenceSummary);
            }
        }

        [TestMethod]
        public void EvidenceSelectionIsDispatchedAndCannotReenterPausedPlayback()
        {
            bool defer = false; var queue = new Queue<Action>();
            using (var vm = Create(a => { if (defer) queue.Enqueue(a); else a(); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 5; i++) vm.StepReplayCommand.Execute(null);
                var before = vm.CreateRunSnapshot(); var performance = vm.Performance;
                var orders = vm.StrategyOrders; var executions = vm.Executions;
                string empty = vm.DecisionEvidenceSummary;
                System.ComponentModel.PropertyChangedEventHandler handler = (s, e) =>
                {
                    if (e.PropertyName == "DecisionEvidenceSummary")
                    {
                        StringAssert.Contains(vm.DecisionEvidenceSummary, "fast-crosses-above-slow");
                        Assert.AreEqual(4, vm.InspectedBarNumber);
                        vm.StepReplayCommand.Execute(null); vm.ResetReplayCommand.Execute(null);
                    }
                };
                vm.PropertyChanged += handler;
                defer = true; vm.SelectedDecision = vm.Decisions[3];
                Assert.AreEqual(empty, vm.DecisionEvidenceSummary); Assert.IsNull(vm.InspectedBar);
                defer = false; queue.Dequeue()();
                Assert.AreEqual(0, queue.Count);
                var after = vm.CreateRunSnapshot();
                Assert.AreSame(before.Identity, after.Identity); Assert.AreSame(before.Portfolio, after.Portfolio);
                CollectionAssert.AreEqual(before.Transactions.ToArray(), after.Transactions.ToArray());
                Assert.AreSame(orders, vm.StrategyOrders); Assert.AreSame(executions, vm.Executions);
                Assert.AreSame(performance, vm.Performance);
                Assert.AreEqual(8988m, vm.Portfolio.Cash); Assert.AreEqual(9958m, vm.Portfolio.Equity);
                Assert.AreEqual(10L, vm.Portfolio.PositionQuantity); Assert.AreEqual(-42m, vm.Portfolio.NetPnl);
                Assert.AreEqual(1, vm.StrategyOrders.Count); Assert.AreEqual(1, after.Transactions.Count);
                Assert.AreEqual(ReplayState.Paused, vm.ReplayState); Assert.AreEqual("5 / 7", vm.ReplayProgress);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, 15, 0, TimeSpan.Zero), vm.ReplayVirtualTimeUtc);
                vm.PropertyChanged -= handler;
            }
        }

        [TestMethod]
        public void EvidencePresentationDoesNotInventLegacyEvidenceAndUsesCapturedValuesOnly()
        {
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var bar = new Bar("BTCUSDT", start, start.AddMinutes(3), 100m, 100m, 100m, 100m, 0.3m);
            var legacy = new StrategyDecision("scripted", bar, StrategyDecisionKind.EnterLong);
            StringAssert.Contains(StrategyDecisionEvidenceFormatter.Format(legacy), "No captured evidence is available");
            Assert.IsFalse(StrategyDecisionEvidenceFormatter.Format(legacy).Contains("Fast SMA:"));
            var captured = new StrategyDecisionEvidence("audit-only-rule", false, true, null,
                new SmaCrossoverDecisionContext(4, 9, 9, 123.125m, 456.375m, 1, -1));
            var decision = new StrategyDecision("scripted", bar, StrategyDecisionKind.ExitLong, captured);
            // These intentionally unrelated operands cannot be reconstructed from this Bar or chart settings.
            var culture = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
                string text = StrategyDecisionEvidenceFormatter.Format(decision);
                StringAssert.Contains(text, "audit-only-rule");
                StringAssert.Contains(text, "Fast period: 4; Slow period: 9");
                StringAssert.Contains(text, "Fast SMA: 123.125; Slow SMA: 456.375");
                StringAssert.Contains(text, "Reference close (not a fill price): 100");
            }
            finally { Thread.CurrentThread.CurrentCulture = culture; }
            var buyHold = new BuiltInStrategyRegistry().Create("buy-and-hold", "BTCUSDT");
            string first = StrategyDecisionEvidenceFormatter.Format(buyHold.OnBarClosed(bar));
            StringAssert.Contains(first, "first-completed-bar");
            StringAssert.Contains(first, "Had prior Bar: false");
            StringAssert.Contains(first, "ExitLong: not applicable");
        }

        [TestMethod]
        public void SmaInspectionMapsSignalAndNextOpenWithoutChangingRun()
        {
            using (var vm = Create())
            {
                Complete(vm);
                var account = vm.Portfolio; var orders = vm.StrategyOrders; var executions = vm.Executions;
                var decisions = vm.Decisions; var chart = vm.ChartBars; var identity = vm.CreateRunSnapshot().Identity;
                var time = vm.ReplayVirtualTimeUtc;
                var notifications = new List<string>();
                vm.PropertyChanged += (s, e) => notifications.Add(e.PropertyName);
                vm.SelectedDetailTabIndex = 1;
                vm.SelectedDecision = vm.Decisions[3];
                Assert.AreSame(vm.Bars[3], vm.InspectedBar);
                Assert.AreEqual(4, vm.InspectedBarNumber);
                Assert.AreEqual(0, vm.SelectedDetailTabIndex);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, 9, 0, TimeSpan.Zero), vm.InspectedBar.StartTimeUtc);
                Assert.AreEqual(new DateTimeOffset(2026, 10, 1, 0, 12, 0, TimeSpan.Zero), vm.InspectedBar.EndTimeUtc);
                Assert.AreEqual(98m, vm.InspectedBar.Open); Assert.AreEqual(102m, vm.InspectedBar.High);
                Assert.AreEqual(97m, vm.InspectedBar.Low); Assert.AreEqual(101m, vm.InspectedBar.Close);
                Assert.AreEqual(0.3m, vm.InspectedBar.Volume);
                StringAssert.Contains(vm.InspectionSummary, "0.3");
                StringAssert.Contains(vm.InspectionSummary, "2026-10-01T00:09:00.0000000+00:00");
                vm.SelectedExecution = vm.Executions[0];
                Assert.AreEqual(5, vm.InspectedBarNumber); Assert.AreSame(vm.Bars[4], vm.InspectedBar);
                Assert.AreEqual(101m, vm.InspectedBar.Open); Assert.IsNull(vm.SelectedDecision);
                vm.SelectedExecution = vm.Executions[1];
                Assert.AreEqual(7, vm.InspectedBarNumber); Assert.AreEqual(103m, vm.InspectedBar.Open);
                Assert.AreSame(vm.Bars[6], vm.InspectedBar);
                Assert.AreSame(account, vm.Portfolio); Assert.AreSame(orders, vm.StrategyOrders);
                Assert.AreSame(executions, vm.Executions); Assert.AreSame(decisions, vm.Decisions);
                Assert.AreSame(chart, vm.ChartBars); Assert.AreSame(identity, vm.CreateRunSnapshot().Identity);
                Assert.AreEqual(ReplayState.Completed, vm.ReplayState); Assert.AreEqual("7 / 7", vm.ReplayProgress);
                Assert.AreEqual(time, vm.ReplayVirtualTimeUtc); Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                Assert.IsTrue(notifications.Contains("InspectedBar")); Assert.IsTrue(notifications.Contains("InspectionSummary"));
                Assert.IsFalse(notifications.Contains("Portfolio"));
            }
        }

        [TestMethod]
        public void ChartMarkersPublishOnlyProcessedSignalsAndBookedFillsAndClearWithRun()
        {
            bool defer = false; var queue = new Queue<Action>();
            using (var vm = Create(a => { if (defer) queue.Enqueue(a); else a(); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(0, vm.ChartMarkers.Count);
                for (int i = 0; i < 3; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.ChartMarkers.Count);
                int notifications = 0;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "ChartMarkers") notifications++; };
                defer = true; vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.ChartMarkers.Count);
                defer = false; while (queue.Count > 0) queue.Dequeue()();
                Assert.AreEqual(1, vm.ChartMarkers.Count); Assert.IsTrue(notifications > 0);
                Assert.AreEqual(ChartMarkerKind.EnterLong, vm.ChartMarkers[0].Kind);
                Assert.AreSame(vm.Bars[3], vm.ChartMarkers[0].Bar);
                Assert.AreEqual(101m, vm.ChartMarkers[0].Price);
                var prior = vm.ChartMarkers;
                vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, prior.Count);
                Assert.AreEqual(2, vm.ChartMarkers.Count);
                Assert.AreEqual(ChartMarkerKind.Buy, vm.ChartMarkers[1].Kind);
                Assert.AreSame(vm.Bars[4], vm.ChartMarkers[1].Bar);
                Assert.AreEqual(101.1m, vm.ChartMarkers[1].Price);
                Assert.AreEqual(vm.ChartMarkers[0].Bar.EndTimeUtc, vm.ChartMarkers[1].Bar.StartTimeUtc);
                vm.PauseReplayCommand.Execute(null); vm.SelectedReplaySpeed = 5m;
                Assert.AreSame(vm.ChartMarkers[1].Bar, vm.Bars[4]);
                vm.StepReplayCommand.Execute(null); vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(4, vm.ChartMarkers.Count);
                Assert.AreEqual(ChartMarkerKind.ExitLong, vm.ChartMarkers[2].Kind);
                Assert.AreSame(vm.Bars[5], vm.ChartMarkers[2].Bar);
                Assert.AreEqual(96m, vm.ChartMarkers[2].Price);
                Assert.AreEqual(ChartMarkerKind.Sell, vm.ChartMarkers[3].Kind);
                Assert.AreSame(vm.Bars[6], vm.ChartMarkers[3].Bar);
                Assert.AreEqual(102.9m, vm.ChartMarkers[3].Price);
                try { ((IList<ChartMarker>)vm.ChartMarkers).Clear(); Assert.Fail("Markers must be read-only."); }
                catch (NotSupportedException) { }
                vm.SelectedExecution = vm.Executions[0];
                Assert.AreEqual(5, vm.InspectedBarNumber); Assert.AreEqual(4, vm.ChartMarkers.Count);
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreEqual(0, vm.ChartMarkers.Count);
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(1, vm.ChartMarkers.Count);
                vm.ResetReplayCommand.Execute(null); Assert.AreEqual(0, vm.ChartMarkers.Count);
                vm.StepReplayCommand.Execute(null); Assert.AreEqual(0, vm.ChartMarkers.Count);
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreEqual(0, vm.ChartMarkers.Count);
                vm.SelectedStrategy = vm.StrategyOptions[0];
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(0, vm.ChartMarkers.Count);
            }
        }

        [TestMethod]
        public void FailedBookingNeverAppearsAsExecutedChartMarker()
        {
            using (var vm = Create())
            {
                vm.InitialCash = "1";
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 5; i++) vm.StepReplayCommand.Execute(null);
                Assert.IsTrue(vm.IsStrategyFaulted);
                Assert.AreEqual(1, vm.Executions.Count); // Attempt retained as failure evidence.
                Assert.IsNull(vm.Executions[0].Transaction);
                Assert.AreEqual(1, vm.ChartMarkers.Count);
                Assert.AreEqual(ChartMarkerKind.EnterLong, vm.ChartMarkers[0].Kind);
                Assert.AreEqual(1m, vm.Portfolio.Cash);
            }
        }

        [TestMethod]
        public void MarkerLayoutUsesExactPriceAndVisibleOwnedBarsIncludingFlatAndResize()
        {
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var bars = Enumerable.Range(0, 400).Select(n => new Bar("BTCUSDT", start.AddMinutes(n), start.AddMinutes(n + 1),
                100m, 100m, 100m, 100m, 0m)).ToArray();
            var markers = new[] { new ChartMarker(bars[3], ChartMarkerKind.EnterLong, 100m, 4),
                new ChartMarker(bars[399], ChartMarkerKind.Buy, 101m, 400) };
            var layout = CandleLayoutCalculator.Calculate(bars, 900, 300, null, markers);
            Assert.AreEqual(300, layout.Candles.Count); Assert.AreEqual(1, layout.Markers.Count);
            Assert.AreEqual(101m, layout.MaximumPrice); Assert.AreEqual(100m, layout.MinimumPrice);
            Assert.AreEqual(28d, layout.Markers[0].Y, 0.00001);
            Assert.AreEqual(ChartMarkerKind.Buy, layout.Markers[0].Kind);
            var inspected = CandleLayoutCalculator.Calculate(bars, 900, 300, bars[3], markers);
            Assert.AreEqual(1, inspected.Markers.Count);
            Assert.AreEqual(ChartMarkerKind.EnterLong, inspected.Markers[0].Kind);
            Assert.IsTrue(inspected.Candles[3].IsInspected);
            Assert.AreEqual(105.76d, inspected.Markers[0].Y, 0.00001);
            var resized = CandleLayoutCalculator.Calculate(bars, 180, 120, bars[3], markers);
            Assert.AreEqual(1, resized.Markers.Count);
            Assert.IsTrue(resized.Markers[0].Y >= 0 && resized.Markers[0].Y <= 120);
            Assert.IsTrue(resized.Markers[0].Radius > 0);
            var foreign = new Bar("BTCUSDT", start, start.AddMinutes(1), 100m, 100m, 100m, 100m, 0m);
            Assert.AreEqual(0, CandleLayoutCalculator.Calculate(bars, 900, 300, bars[0],
                new[] { new ChartMarker(foreign, ChartMarkerKind.Buy, 100m, 1) }).Markers.Count);
            var shared = CandleLayoutCalculator.Calculate(new[] { bars[0] }, 900, 300, null,
                new[] { new ChartMarker(bars[0], ChartMarkerKind.EnterLong, 100m, 1),
                    new ChartMarker(bars[0], ChartMarkerKind.Buy, 100m, 1) });
            Assert.AreEqual(2, shared.Markers.Count);
            Assert.IsTrue(shared.Markers[0].X < shared.Candles[0].X - shared.Candles[0].Width / 2);
            Assert.IsTrue(shared.Markers[1].X > shared.Candles[0].X + shared.Candles[0].Width / 2);
            Assert.AreEqual(shared.Markers[0].Y, shared.Markers[1].Y);
        }

        [TestMethod]
        public void EqualBoundarySelectionCommitsAllFieldsBeforeOrderedNotifications()
        {
            using (var vm = Create())
            {
                Complete(vm);
                var signal = vm.Decisions[3];
                var execution = vm.Executions[0];
                var boundary = new DateTimeOffset(2026, 10, 1, 0, 12, 0, TimeSpan.Zero);
                Assert.AreEqual(boundary, signal.Bar.EndTimeUtc);
                Assert.AreEqual(boundary, vm.Bars[4].StartTimeUtc);
                var expectedNotifications = new[] { "SelectedDecision", "SelectedExecution", "InspectedBar",
                    "InspectedBarNumber", "InspectionSummary", "DecisionEvidenceSummary", "SelectedExecutionSummary", "SelectedDetailTabIndex", "DisplayInspectedBar" };
                var notifications = new List<string>();
                Bar expectedBar = vm.Bars[3];
                int expectedNumber = 4;
                bool selectingDecision = true;
                System.ComponentModel.PropertyChangedEventHandler handler = (s, e) =>
                {
                    notifications.Add(e.PropertyName);
                    Assert.AreSame(expectedBar, vm.InspectedBar);
                    Assert.AreEqual(expectedNumber, vm.InspectedBarNumber);
                    Assert.AreEqual(0, vm.SelectedDetailTabIndex);
                    if (selectingDecision)
                    {
                        Assert.AreSame(signal, vm.SelectedDecision);
                        StringAssert.Contains(vm.DecisionEvidenceSummary, "fast-crosses-above-slow");
                        Assert.IsNull(vm.SelectedExecution);
                    }
                    else
                    {
                        Assert.IsNull(vm.SelectedDecision);
                        Assert.AreSame(execution, vm.SelectedExecution);
                    }
                    Assert.AreEqual("7 / 7", vm.ReplayProgress);
                    Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                };
                vm.PropertyChanged += handler;
                vm.SelectedDecision = signal;
                CollectionAssert.AreEqual(expectedNotifications, notifications);
                notifications.Clear();
                expectedBar = vm.Bars[4]; expectedNumber = 5; selectingDecision = false;
                vm.SelectedExecution = execution;
                CollectionAssert.AreEqual(expectedNotifications, notifications);
                vm.PropertyChanged -= handler;
            }
        }

        [TestMethod]
        public void ResetReloadDisposeAndForeignRowsCannotLeaveStaleInspection()
        {
            using (var vm = Create())
            using (var other = Create())
            {
                Complete(vm); Complete(other);
                var staleDecision = vm.Decisions[3]; var staleExecution = vm.Executions[0];
                vm.SelectedDecision = staleDecision;
                vm.CsvPath = "missing-inspection-fixture.csv";
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.IsNotNull(vm.ErrorMessage); Assert.AreSame(vm.Bars[3], vm.InspectedBar);
                vm.SelectedDecision = other.Decisions[3];
                Assert.IsNull(vm.InspectedBar); Assert.IsNull(vm.SelectedDecision);
                vm.SelectedExecution = other.Executions[0]; Assert.IsNull(vm.InspectedBar);
                vm.SelectedDecision = staleDecision;
                vm.ResetReplayCommand.Execute(null);
                Assert.IsNull(vm.InspectedBar); Assert.IsNull(vm.InspectedBarNumber);
                vm.SelectedDecision = staleDecision; vm.SelectedExecution = staleExecution;
                Assert.IsNull(vm.InspectedBar);
                vm.CsvPath = Fixture;
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                vm.SelectedDecision = vm.Decisions[3];
                vm.LoadAsync().GetAwaiter().GetResult(); Assert.IsNull(vm.InspectedBar);
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                vm.SelectedExecution = vm.Executions[0];
                var current = vm.SelectedExecution;
                vm.Dispose(); Assert.IsNull(vm.InspectedBar); Assert.IsNull(vm.SelectedExecution);
                vm.SelectedExecution = current; Assert.IsNull(vm.InspectedBar);
            }
        }

        [TestMethod]
        public void InspectionDispatchAndNotificationsCannotAdvancePausedReplay()
        {
            bool defer = false; var queue = new Queue<Action>();
            using (var vm = Create(a => { if (defer) queue.Enqueue(a); else a(); }))
            {
                vm.LoadAsync().GetAwaiter().GetResult();
                for (int i = 0; i < 5; i++) vm.StepReplayCommand.Execute(null);
                var account = vm.Portfolio; var identity = vm.CreateRunSnapshot().Identity;
                vm.PropertyChanged += (s, e) => { if (e.PropertyName == "InspectedBar") vm.StepReplayCommand.Execute(null); };
                defer = true; vm.SelectedExecution = vm.Executions[0]; Assert.IsNull(vm.InspectedBar);
                defer = false; while (queue.Count > 0) queue.Dequeue()();
                Assert.AreEqual(5, vm.InspectedBarNumber); Assert.AreEqual("5 / 7", vm.ReplayProgress);
                Assert.AreEqual(ReplayState.Paused, vm.ReplayState); Assert.AreSame(account, vm.Portfolio);
                Assert.AreSame(identity, vm.CreateRunSnapshot().Identity);
                vm.SelectedDecision = null; // An unselected grid cannot clear the other grid's selection.
                Assert.AreEqual(5, vm.InspectedBarNumber);
                vm.SelectedExecution = null; Assert.IsNull(vm.InspectedBar);
            }
        }

        [TestMethod]
        public void SelectedOlderCandleUsesBoundedViewportAndNoNearestTimeGuess()
        {
            var start = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var bars = Enumerable.Range(0, 400).Select(n => new Bar("BTCUSDT", start.AddMinutes(n), start.AddMinutes(n + 1),
                100m, 101m, 99m, 100m, 0.125m)).ToArray();
            var normal = CandleLayoutCalculator.Calculate(bars, 900, 300);
            Assert.AreEqual(300, normal.Candles.Count); Assert.IsFalse(normal.Candles.Any(c => c.IsInspected));
            var selected = CandleLayoutCalculator.Calculate(bars, 900, 300, bars[3]);
            Assert.AreEqual(300, selected.Candles.Count); Assert.IsTrue(selected.Candles[3].IsInspected);
            Assert.AreEqual(1, selected.Candles.Count(c => c.IsInspected));
            Assert.AreEqual(start, selected.StartTimeUtc); Assert.AreEqual(start.AddMinutes(300), selected.EndTimeUtc);
            var foreign = new Bar("BTCUSDT", start.AddMinutes(3), start.AddMinutes(4), 100m, 101m, 99m, 100m, 0.125m);
            Assert.IsFalse(CandleLayoutCalculator.Calculate(bars, 900, 300, foreign).Candles.Any(c => c.IsInspected));
        }

        [TestMethod]
        public void RealGridSelectionBindsInspectionAndKeepsChartReadableAtMinimumSize()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var window = new MainWindow();
                    try
                    {
                        var view = (FrameworkElement)window.FindName("HistoricalView");
                        var vm = (HistoricalChartViewModel)view.DataContext;
                        vm.UseSmaSampleCommand.Execute(null); Pump(vm.LoadAsync());
                        for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                        var root = (FrameworkElement)window.Content;
                        root.Measure(new Size(728, 428)); root.Arrange(new Rect(0, 0, 728, 428)); root.UpdateLayout();
                        foreach (int tab in new[] { 0, 1, 1 })
                        {
                            ((ComboBox)view.FindName("InlineRecordKind")).SelectedIndex = tab; Pump(Task.CompletedTask); root.UpdateLayout();
                            var grid = (DataGrid)view.FindName(tab == 0 ? "InlineDecisions" : "InlineExecutions");
                            grid.SelectedItem = tab == 0 ? (object)vm.Decisions[3]
                                : vm.Executions[vm.InspectedBarNumber == 5 ? 1 : 0];
                            Pump(Task.CompletedTask); root.UpdateLayout();
                            Assert.AreEqual(0, vm.SelectedDetailTabIndex);
                            var chart = Descendants<CandlestickChart>(view).Single();
                            Assert.AreSame(vm.InspectedBar, chart.InspectedBar);
                            Assert.AreSame(vm.ChartMarkers, chart.Markers);
                            Assert.AreEqual(4, chart.Markers.Count);
                            Assert.IsNotNull(chart.InspectedBar);
                            var evidence = Descendants<TextBlock>(view).Single(t => t.Name == "DecisionEvidenceText");
                            Assert.AreEqual(vm.DecisionEvidenceSummary, evidence.Text);
                            StringAssert.Contains(evidence.Text, vm.InspectedBarNumber == 7
                                ? "fast-crosses-below-slow" : "fast-crosses-above-slow");
                            Assert.IsTrue(chart.ActualHeight >= 120, "Inspected chart height: " + chart.ActualHeight);
                            Assert.AreEqual("7 / 7", vm.ReplayProgress); Assert.AreEqual(16m, vm.Portfolio.NetPnl);
                        }
                        Assert.AreEqual(7, vm.InspectedBarNumber);
                        root.Measure(new Size(1900, 970)); root.Arrange(new Rect(0, 0, 1900, 970)); root.UpdateLayout();
                        vm.SelectedDecision = vm.Decisions[3]; Pump(Task.CompletedTask); root.UpdateLayout();
                        Assert.IsTrue(Descendants<CandlestickChart>(view).Single().ActualHeight >= 120,
                            "Expanded evidence must also preserve chart space in a large window.");
                    }
                    finally { window.Close(); }
                }
                catch (Exception error) { failure = error; }
            });
            thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(20)), "UI test timed out.");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found) yield return found;
                foreach (var nested in Descendants<T>(child)) yield return nested;
            }
        }
        private static void Pump(Task task)
        {
            var frame = new DispatcherFrame(); var dispatcher = Dispatcher.CurrentDispatcher;
            task.ContinueWith(t => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            Dispatcher.PushFrame(frame); task.GetAwaiter().GetResult();
            dispatcher.Invoke(DispatcherPriority.DataBind, new Action(() => { }));
        }

        private static string Fixture => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
        private static HistoricalChartViewModel Create(Action<Action> dispatch = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), dispatch ?? (a => a()), interval => new Timer());
            vm.CsvPath = Fixture; vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover"); return vm;
        }
        private static void Complete(HistoricalChartViewModel vm)
        {
            vm.LoadAsync().GetAwaiter().GetResult(); for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
        }
    }
}
