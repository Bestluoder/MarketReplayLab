using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.Charts;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class CalendarChartLoadingTests
    {
        private static DateTimeOffset U(int year, int month, int day) => new DateTimeOffset(year, month, day, 0, 0, 0, TimeSpan.Zero);
        private static TimeframeOption Option(HistoricalChartViewModel vm, string label) => vm.TimeframeOptions.Single(o => o.ShortLabel == label);

        [TestMethod]
        public void CalendarCatalogHasKindsWithoutInventedDurationAndDoesNotChangeFixedCatalog()
        {
            using (var vm = new HistoricalChartViewModel(p => null, a => a()))
            {
                Assert.AreEqual(11, vm.TimeframeOptions.Count);
                Assert.AreEqual(9, FixedBarIntervalCatalog.All.Count);
                Assert.AreEqual(BarIntervalKind.UtcWeek, Option(vm, "1W").CandleInterval.Kind);
                Assert.AreEqual(BarIntervalKind.UtcMonth, Option(vm, "1M").CandleInterval.Kind);
                Assert.IsNull(Option(vm, "1W").Interval);
                Assert.IsNull(Option(vm, "1M").Interval);
                Assert.AreEqual(TimeSpan.FromMinutes(1), Option(vm, "1m").Interval);
            }
        }

        [TestMethod]
        public void CalendarCsvUsesCapabilityAndPublishesOwnedMetadataWithReplayButDisablesExport()
        {
            var source = new CalendarSource();
            using (var vm = new HistoricalChartViewModel(p => source, a => a()))
            {
                vm.StartTimeUtc = "2024-02-01T00:00:00Z"; vm.EndTimeUtc = "2024-04-01T00:00:00Z";
                vm.SelectedTimeframe = Option(vm, "1M");
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.AreEqual(0, source.FixedCalls); Assert.AreEqual(1, source.CalendarCalls);
                Assert.AreEqual(U(2024, 2, 1), source.Request.StartTimeUtc);
                Assert.AreEqual(U(2024, 4, 1), source.Request.EndTimeUtc);
                Assert.AreSame(BarInterval.UtcMonth, source.Request.TargetInterval);
                Assert.AreEqual("BTCUSDT", source.Request.Symbol);
                Assert.AreEqual(2, vm.Bars.Count); Assert.AreEqual(0.125m, vm.Bars[0].Volume);
                Assert.AreSame(source.Data.Bars, vm.Bars);
                Assert.AreSame(source.Data.Provenance, vm.LoadedProvenance);
                Assert.AreEqual("1M", vm.LoadedTimeframeLabel); Assert.IsTrue(Option(vm, "1M").IsLoaded);
                Assert.AreEqual(2L, vm.EstimatedBars);
                Assert.AreEqual("Calendar export not yet supported", vm.SaveRunUnavailableReason);
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                Assert.IsTrue(vm.StartReplayCommand.CanExecute(null)); Assert.IsTrue(vm.StepReplayCommand.CanExecute(null));
                Assert.IsTrue(vm.CompareStrategiesCommand.CanExecute(null));
                Assert.IsTrue(vm.CanEditStrategySettings);
                StringAssert.Contains(vm.CalendarPreviewMessage, "next observed Bar Open");
                Assert.AreEqual("Loaded", vm.LoadStatus);
                Assert.IsTrue(((IList<Bar>)vm.Bars).IsReadOnly);
            }
        }

        [TestMethod]
        public void CalendarPresetsUseExactUtcMonthsAndMondayWeeksIncludingShortRanges()
        {
            var anchor = U(2024, 7, 31).AddHours(12);
            var presets = new[] { DataRangePreset.OneDay, DataRangePreset.FiveDays, DataRangePreset.OneMonth,
                DataRangePreset.ThreeMonths, DataRangePreset.SixMonths, DataRangePreset.YearToDate, DataRangePreset.OneYear, DataRangePreset.FiveYears };
            var monthStarts = new[] { U(2024,6,1), U(2024,6,1), U(2024,6,1), U(2024,4,1), U(2024,1,1), U(2024,1,1), U(2023,7,1), U(2019,7,1) };
            var weekStarts = new[] { U(2024,7,22), U(2024,7,22), U(2024,6,24), U(2024,4,29), U(2024,1,29), U(2024,1,1), U(2023,7,31), U(2019,7,29) };
            long[] months = { 1,1,1,3,6,6,12,60 }, weeks = { 1,1,5,13,26,30,52,261 };
            for (int i = 0; i < presets.Length; i++)
            {
                var m = UtcDataRangeCalculator.Calculate(presets[i], anchor, BarInterval.UtcMonth);
                Assert.AreEqual(monthStarts[i], m.StartTimeUtc); Assert.AreEqual(U(2024,7,1), m.EndTimeUtc); Assert.AreEqual(months[i], m.EstimatedBars);
                var w = UtcDataRangeCalculator.Calculate(presets[i], anchor, BarInterval.UtcWeek);
                Assert.AreEqual(weekStarts[i], w.StartTimeUtc); Assert.AreEqual(U(2024,7,29), w.EndTimeUtc); Assert.AreEqual(weeks[i], w.EstimatedBars);
            }
            var leap = UtcDataRangeCalculator.Calculate(DataRangePreset.OneMonth, U(2024,3,31), BarInterval.UtcMonth);
            Assert.AreEqual(U(2024,2,1), leap.StartTimeUtc); Assert.AreEqual(U(2024,3,1), leap.EndTimeUtc); Assert.AreEqual(1L, leap.EstimatedBars);
        }

        [TestMethod]
        public void NetworkCalendarUsesAsyncCapabilityAndKeepsProvenanceV2WithoutExportFallback()
        {
            var source = new Pending();
            using (var vm = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => source))
            {
                CalendarInputs(vm, "1W"); vm.SelectedSource = vm.SourceOptions[1];
                var task = vm.LoadAsync(); Assert.IsTrue(source.Entered.Wait(5000));
                Assert.IsTrue(vm.IsLoading); Assert.IsFalse(vm.LoadCommand.CanExecute(null));
                Assert.IsTrue(vm.CancelLoadCommand.CanExecute(null)); Assert.AreEqual(0, source.FixedCalls);
                Assert.AreEqual(U(2024,1,1), source.Request.StartTimeUtc); Assert.AreEqual(U(2024,4,1), source.Request.EndTimeUtc);
                Assert.AreEqual(BarIntervalKind.UtcWeek, source.Request.TargetInterval.Kind);
                var result = NetworkData(source.Request); source.Done.SetResult(result); task.GetAwaiter().GetResult();
                Assert.AreSame(result.Bars, vm.Bars); Assert.AreSame(result.Provenance, vm.LoadedProvenance);
                Assert.AreEqual(13, vm.LoadedBarCount); Assert.AreEqual("1W", vm.LoadedTimeframeLabel);
                Assert.AreEqual("mrl-bars-v2", vm.LoadedProvenance.CanonicalVersion);
                Assert.AreEqual("Binance Spot base-asset quantity", vm.LoadedVolumeUnit);
                Assert.IsTrue(source.Disposed); Assert.IsFalse(vm.IsLoading);
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                Reject<InvalidOperationException>(() => vm.CreateRunSnapshot());
                vm.SelectedTimeframe = Option(vm, "1m"); // A staged fixed choice cannot enable export of loaded calendar data.
                Assert.AreEqual("Calendar export not yet supported", vm.SaveRunUnavailableReason);
                Assert.IsTrue(vm.StartReplayCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void CalendarCancellationTimeoutAndFailurePreserveFixedRunInspectionAndSuccessfulHighlight()
        {
            Pending pending = null;
            using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "calendar-ui-fixture"), a => a(), interval => new Timer(), networkSourceFactory: () => pending))
            {
                vm.UseSmaSampleCommand.Execute(null); vm.SelectedStrategy = vm.StrategyOptions.Single(o => o.Id == "sma-crossover");
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.CompareStrategiesAsync().GetAwaiter().GetResult(); Assert.AreEqual(2, vm.ComparisonResults.Count);
                for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                Assert.AreEqual(16m, vm.Portfolio.NetPnl); vm.SelectedDecision = vm.Decisions[3];
                var bars = vm.Bars; var chart = vm.ChartBars; var account = vm.Portfolio; var inspected = vm.InspectedBar;
                var performance = vm.Performance; var reset = vm.ChartViewportResetToken; var decisions = vm.Decisions;
                var identity = vm.CreateRunSnapshot().Identity; var provenance = vm.LoadedProvenance;
                var comparison = vm.ComparisonResults;
                vm.SelectedSource = vm.SourceOptions[1]; CalendarInputs(vm, "1M");
                foreach (int failure in new[] { 0, 1, 2 })
                {
                    pending = new Pending(); var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                    if (failure == 0) { vm.CancelLoadCommand.Execute(null); Assert.IsTrue(pending.Token.IsCancellationRequested); pending.Done.SetResult(NetworkData(pending.Request)); }
                    else pending.Done.SetException(failure == 1 ? (Exception)new TimeoutException("offline timeout") : new InvalidOperationException("offline failure"));
                    task.GetAwaiter().GetResult();
                    Assert.AreSame(bars, vm.Bars); Assert.AreSame(chart, vm.ChartBars); Assert.AreSame(account, vm.Portfolio);
                    Assert.AreSame(performance, vm.Performance); Assert.AreSame(inspected, vm.InspectedBar); Assert.AreSame(decisions, vm.Decisions);
                    Assert.AreSame(comparison, vm.ComparisonResults); Assert.AreEqual(2, vm.ComparisonResults.Count);
                    Assert.AreSame(reset, vm.ChartViewportResetToken); Assert.AreSame(provenance, vm.LoadedProvenance);
                    Assert.AreSame(identity, vm.CreateRunSnapshot().Identity); Assert.AreEqual("7 / 7", vm.ReplayProgress);
                    Assert.IsTrue(Option(vm, "3m").IsLoaded); Assert.IsFalse(Option(vm, "1M").IsLoaded);
                    Assert.AreEqual(string.Empty, vm.SaveRunUnavailableReason);
                    Assert.AreEqual(failure == 0 ? "Cancelled" : "Error", vm.LoadStatus);
                    if (failure == 0) Assert.IsNull(vm.ErrorMessage);
                }
                pending = new Pending(); var success = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(NetworkData(pending.Request)); success.GetAwaiter().GetResult();
                Assert.IsNull(vm.Portfolio); Assert.IsNull(vm.Performance); Assert.IsNull(vm.InspectedBar);
                Assert.AreEqual(0, vm.Decisions.Count); Assert.AreEqual(0, vm.ComparisonResults.Count);
                Assert.AreNotSame(reset, vm.ChartViewportResetToken); Assert.AreEqual("1M", vm.LoadedTimeframeLabel);
                Assert.AreSame(vm.Bars, vm.ChartBars); Assert.AreEqual(ReplayState.Ready, vm.ReplayState);
            }
        }

        [TestMethod]
        public void RapidCalendarSwitchStaleSuccessOrFailureCannotChangeLatestOwnedResult()
        {
            foreach (bool oldFails in new[] { false, true })
            {
                Pending pending = new Pending();
                using (var vm = new HistoricalChartViewModel(p => null, a => a(), networkSourceFactory: () => pending))
                {
                    CalendarInputs(vm, "1M"); vm.SelectedSource = vm.SourceOptions[1];
                    var initial = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                    pending.Done.SetResult(NetworkData(pending.Request)); initial.GetAwaiter().GetResult(); var original = vm.Bars;
                    pending = new Pending(); var old = pending; var a = vm.SwitchTimeframeAsync(Option(vm, "1W")); Assert.IsTrue(old.Entered.Wait(5000));
                    Assert.AreSame(original, vm.Bars); Assert.IsTrue(Option(vm, "1M").IsLoaded);
                    pending = new Pending(); var b = vm.SwitchTimeframeAsync(Option(vm, "1M")); Assert.IsTrue(pending.Entered.Wait(5000));
                    Assert.IsTrue(old.Token.IsCancellationRequested);
                    var latest = NetworkData(pending.Request); pending.Done.SetResult(latest); b.GetAwaiter().GetResult(); var viewport = vm.ChartViewportResetToken;
                    if (oldFails) old.Done.SetException(new InvalidOperationException("stale")); else old.Done.SetResult(NetworkData(old.Request));
                    a.GetAwaiter().GetResult();
                    Assert.AreSame(latest.Bars, vm.Bars); Assert.AreSame(latest.Provenance, vm.LoadedProvenance);
                    Assert.AreSame(viewport, vm.ChartViewportResetToken); Assert.AreEqual("Loaded", vm.LoadStatus); Assert.IsNull(vm.ErrorMessage);
                    Assert.IsTrue(Option(vm, "1M").IsLoaded); Assert.IsFalse(Option(vm, "1W").IsLoaded);
                    Assert.AreSame(Option(vm, "1M"), vm.ToolbarTimeframe);
                }
            }
        }

        [TestMethod]
        public void DelayedDuplicateCalendarPublicationIsAtomicAndRejectsNotificationReentry()
        {
            bool defer = false; int calls = 0, notifications = 0; var queue = new ConcurrentQueue<Action>(); var source = new Pending();
            using (var vm = new HistoricalChartViewModel(p => null, a => { if (defer) queue.Enqueue(a); else a(); }, networkSourceFactory: () => { calls++; return source; }))
            {
                CalendarInputs(vm, "1M"); vm.SelectedSource = vm.SourceOptions[1]; defer = true;
                var task = vm.LoadAsync(); Assert.IsFalse(vm.IsLoading); Action capture;
                Assert.IsTrue(queue.TryDequeue(out capture)); capture(); capture(); Assert.IsTrue(source.Entered.Wait(5000));
                var data = NetworkData(source.Request);
                vm.PropertyChanged += (s, e) =>
                {
                    if (e.PropertyName != "Bars") return;
                    notifications++; Assert.AreSame(data.Bars, vm.Bars); Assert.AreSame(data.Provenance, vm.LoadedProvenance);
                    Assert.AreEqual("1M", vm.LoadedTimeframeLabel); Assert.AreEqual("Loaded", vm.LoadStatus);
                    Assert.IsNull(vm.Portfolio); Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                    // Immediate notification reentry is ignored; delayed callbacks are independently single-use.
                    defer = false; vm.LoadAsync(); vm.StartReplayCommand.Execute(null); defer = true;
                };
                source.Done.SetResult(data); Pump(queue, task);
                Assert.AreEqual(1, calls); Assert.AreEqual(1, notifications); Assert.IsFalse(vm.IsLoading);
                defer = false;
            }
        }

        [TestMethod]
        public void CalendarQueuedSuccessAfterCancelOrDisposeNeverPublishes()
        {
            foreach (bool dispose in new[] { false, true })
            {
                bool defer = false; int notices = 0; var queue = new ConcurrentQueue<Action>(); var source = new Pending();
                var vm = new HistoricalChartViewModel(p => new CalendarSource(), a => { if (defer) queue.Enqueue(a); else a(); }, networkSourceFactory: () => source);
                CalendarInputs(vm, "1M"); vm.LoadAsync().GetAwaiter().GetResult(); var old = vm.Bars; var reset = vm.ChartViewportResetToken;
                vm.SelectedSource = vm.SourceOptions[1]; var task = vm.LoadAsync(); Assert.IsTrue(source.Entered.Wait(5000));
                defer = true; source.Done.SetResult(NetworkData(source.Request)); Assert.IsTrue(SpinWait.SpinUntil(() => queue.Count > 0, 5000));
                defer = false; if (dispose) vm.Dispose(); else vm.CancelLoadCommand.Execute(null);
                vm.PropertyChanged += (s, e) => notices++; defer = true; Pump(queue, task); defer = false;
                Assert.AreSame(old, vm.Bars); Assert.AreSame(reset, vm.ChartViewportResetToken); Assert.IsTrue(source.Token.IsCancellationRequested);
                if (dispose) Assert.AreEqual(0, notices); else { Assert.AreEqual("Cancelled", vm.LoadStatus); Assert.IsNull(vm.ErrorMessage); }
                vm.Dispose();
            }
        }

        [TestMethod]
        public void CalendarMissingCapabilityFactoryErrorAndMismatchedDataNeverReplacePreview()
        {
            Func<IAsyncHistoricalBarSource> factory = () => throw new InvalidOperationException("factory");
            using (var vm = new HistoricalChartViewModel(p => new CalendarSource(), a => a(), networkSourceFactory: () => factory()))
            {
                CalendarInputs(vm, "1M"); vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars; var evidence = vm.LoadedProvenance;
                vm.SelectedSource = vm.SourceOptions[1]; vm.LoadAsync().GetAwaiter().GetResult(); Assert.AreEqual("factory", vm.ErrorMessage);
                factory = () => new FixedOnly(); vm.LoadAsync().GetAwaiter().GetResult(); StringAssert.Contains(vm.ErrorMessage, "does not support calendar");
                var pending = new Pending(); factory = () => pending; var task = vm.LoadAsync(); Assert.IsTrue(pending.Entered.Wait(5000));
                pending.Done.SetResult(NetworkData(new CalendarHistoricalBarRequest("OTHER", U(2024,1,1), U(2024,4,1), BarInterval.UtcMonth)));
                task.GetAwaiter().GetResult(); StringAssert.Contains(vm.ErrorMessage, "inconsistent");
                Assert.AreSame(bars, vm.Bars); Assert.AreSame(evidence, vm.LoadedProvenance); Assert.IsFalse(vm.IsLoading);
                Assert.IsTrue(Option(vm, "1M").IsLoaded);
            }
        }

        [TestMethod]
        public void CalendarAllUsesOnlyLoadedCompleteCoverageAndPresetStagingDoesNotLoad()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => { calls++; return new CalendarSource(); }, a => a()))
            {
                CalendarInputs(vm, "1M"); vm.LoadAsync().GetAwaiter().GetResult(); var bars = vm.Bars;
                vm.StartTimeUtc = "1900-01-01T00:00:00Z"; vm.EndTimeUtc = "2099-01-01T00:00:00Z";
                vm.ApplyDataRange(DataRangePreset.All);
                Assert.AreEqual("2024-01-01T00:00:00Z", vm.StartTimeUtc); Assert.AreEqual("2024-04-01T00:00:00Z", vm.EndTimeUtc);
                Assert.AreEqual(3L, vm.EstimatedBars); Assert.IsNotNull(vm.ChartRange); Assert.AreEqual(1, calls);
                vm.EndTimeUtc = "2024-07-31T12:00:00Z"; vm.ApplyDataRange(DataRangePreset.OneDay);
                Assert.AreEqual("2024-06-01T00:00:00Z", vm.StartTimeUtc); Assert.AreEqual("2024-07-01T00:00:00Z", vm.EndTimeUtc);
                Assert.AreEqual(1L, vm.EstimatedBars); Assert.AreEqual("Load required", vm.RangeCoverageMessage);
                Assert.AreSame(bars, vm.Bars); Assert.AreEqual(1, calls); StringAssert.Contains(vm.CalendarRangePolicyMessage, "at least one");
                vm.SwitchTimeframeAsync(Option(vm, "1W")).GetAwaiter().GetResult(); Assert.AreEqual(1, calls); Assert.IsNotNull(vm.RangeErrorMessage);
            }
            var bounded = UtcDataRangeCalculator.CompleteCoverage(U(2024,1,15), U(2024,4,15), BarInterval.UtcMonth);
            Assert.AreEqual(U(2024,2,1), bounded.StartTimeUtc); Assert.AreEqual(U(2024,4,1), bounded.EndTimeUtc); Assert.AreEqual(2L, bounded.EstimatedBars);
            Reject<ArgumentException>(() => UtcDataRangeCalculator.CompleteCoverage(U(2024,1,15), U(2024,1,20), BarInterval.UtcMonth));
            Reject<ArgumentException>(() => UtcDataRangeCalculator.Calculate(DataRangePreset.YearToDate, U(2024,1,1), BarInterval.UtcMonth));
            Reject<ArgumentException>(() => UtcDataRangeCalculator.Calculate(DataRangePreset.YearToDate, U(2024,1,15), BarInterval.UtcMonth));
            Reject<ArgumentException>(() => UtcDataRangeCalculator.Estimate(U(2024,1,2), U(2024,4,1), BarInterval.UtcWeek));
            var large = UtcDataRangeCalculator.Estimate(U(1,1,1), U(8334,5,1), BarInterval.UtcMonth);
            Assert.AreEqual(100000L, large.EstimatedBars); Assert.IsTrue(large.IsLargeRequest);
            var offset = UtcDataRangeCalculator.Calculate(DataRangePreset.OneMonth, new DateTimeOffset(2024,4,1,0,0,0,TimeSpan.FromHours(8)), BarInterval.UtcMonth);
            Assert.AreEqual(U(2024,2,1), offset.StartTimeUtc); Assert.AreEqual(U(2024,3,1), offset.EndTimeUtc); Assert.AreEqual(1L, offset.EstimatedBars);
        }

        [TestMethod]
        public void RealOfflineDailyCsvRoutesWeeksAndLeapMonthsWithRawProvenanceAndNoInventedDuration()
        {
            string directory = Path.Combine(Path.GetTempPath(), "mrl-calendar-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string file = Path.Combine(directory, "SIMULATED-daily.csv");
                var csv = new StringBuilder("StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume\n");
                // Authored flat daily fixture, 91 UTC days including leap February; no product resampling for expectations.
                for (int i = 0; i < 91; i++) csv.Append(U(2024,1,1).AddDays(i).ToString("O", CultureInfo.InvariantCulture)).Append(',')
                    .Append(U(2024,1,1).AddDays(i+1).ToString("O", CultureInfo.InvariantCulture)).Append(",BTCUSDT,100,102,99,101,0.125\n");
                File.WriteAllText(file, csv.ToString(), new UTF8Encoding(false, true));
                using (var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "offline-csv", () => U(2025,1,1)), a => a()))
                {
                    CalendarInputs(vm, "1M"); vm.CsvPath = file; vm.LoadAsync().GetAwaiter().GetResult();
                    Assert.AreEqual("Loaded", vm.LoadStatus); Assert.AreEqual(3, vm.Bars.Count);
                    CollectionAssert.AreEqual(new[] { 3.875m, 3.625m, 3.875m }, vm.Bars.Select(b => b.Volume).ToArray());
                    Assert.AreEqual(U(2024,2,1), vm.Bars[1].StartTimeUtc); Assert.AreEqual(U(2024,3,1), vm.Bars[1].EndTimeUtc);
                    Assert.AreEqual(HistoricalDigestBasis.RawSourceBytes, vm.LoadedProvenance.DigestBasis);
                    string hash;
                    using (var sha = System.Security.Cryptography.SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(file))).Replace("-", "").ToLowerInvariant();
                    Assert.AreEqual(hash, vm.LoadedProvenance.Sha256); Assert.AreEqual("CSV source-defined units", vm.LoadedVolumeUnit);
                    var focus = new ChartDataRange(U(2024,1,1), U(2024,4,1), BarInterval.UtcMonth);
                    var viewport = new CandleViewport(); viewport.Update(vm.Bars); Assert.IsTrue(viewport.FocusRange(vm.Bars, focus));
                    Assert.AreEqual(3, viewport.VisibleCount); Assert.AreEqual(0, viewport.FirstIndex);
                    var wrong = new ChartDataRange(U(2024,1,1), U(2024,4,1), BarInterval.Fixed(TimeSpan.FromDays(30)));
                    Assert.IsFalse(viewport.FocusRange(vm.Bars, wrong));
                    vm.SwitchTimeframeAsync(Option(vm,"1W")).GetAwaiter().GetResult();
                    Assert.AreEqual(13, vm.Bars.Count); Assert.IsTrue(vm.Bars.All(b => b.Volume == 0.875m));
                    Assert.AreEqual(U(2024,1,1), vm.ActualStart); Assert.AreEqual(U(2024,4,1), vm.ActualEnd);
                    Assert.AreEqual(hash, vm.LoadedProvenance.Sha256); Assert.AreEqual("1W", vm.LoadedTimeframeLabel);
                    // Switching back to a fixed candle restores legacy preview/playback, not a calendar replay.
                    vm.SwitchTimeframeAsync(Option(vm,"1D")).GetAwaiter().GetResult();
                    Assert.AreEqual(91, vm.Bars.Count); Assert.IsTrue(vm.StartReplayCommand.CanExecute(null));
                    Assert.AreEqual(string.Empty, vm.SaveRunUnavailableReason); Assert.IsFalse(vm.IsCalendarData);
                }
            }
            finally { Directory.Delete(directory, true); }
        }

        [TestMethod]
        public void FixedPlayingAndPausedRejectInteractiveCalendarAndRangeChangesBeforeSource()
        {
            int calls = 0;
            using (var vm = new HistoricalChartViewModel(p => { calls++; return new CsvHistoricalBarSource(p, "fixed-fixture"); }, a => a(), interval => new Timer()))
            {
                vm.UseSmaSampleCommand.Execute(null); vm.LoadAsync().GetAwaiter().GetResult(); vm.StartReplayCommand.Execute(null);
                foreach (bool pause in new[] { false, true })
                {
                    if (pause) vm.PauseReplayCommand.Execute(null);
                    string start = vm.StartTimeUtc, end = vm.EndTimeUtc;
                    Assert.IsFalse(vm.CanSwitchTimeframe); Assert.IsFalse(vm.CanSelectDataRange);
                    Assert.IsFalse(Option(vm,"1M").SelectCommand.CanExecute(null));
                    vm.SwitchTimeframeAsync(Option(vm,"1M")).GetAwaiter().GetResult(); vm.ApplyDataRange(DataRangePreset.OneYear);
                    Assert.AreEqual(1, calls); Assert.AreEqual("3m", vm.SelectedTimeframe.ShortLabel);
                    Assert.AreEqual(start, vm.StartTimeUtc); Assert.AreEqual(end, vm.EndTimeUtc);
                }
                vm.ResetReplayCommand.Execute(null); Assert.IsTrue(vm.CanSwitchTimeframe);
            }
        }

        private static void CalendarInputs(HistoricalChartViewModel vm, string interval)
        { vm.StartTimeUtc = "2024-01-01T00:00:00Z"; vm.EndTimeUtc = "2024-04-01T00:00:00Z"; vm.SelectedTimeframe = Option(vm, interval); }
        private static void Reject<T>(Action action) where T : Exception
        { try { action(); Assert.Fail("Expected " + typeof(T).Name); } catch (Exception e) { Assert.AreEqual(typeof(T), e.GetType()); } }
        private static void Pump(ConcurrentQueue<Action> queue, Task task)
        {
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!task.IsCompleted && DateTime.UtcNow < until) { Action a; if (queue.TryDequeue(out a)) { a(); a(); } else Thread.Yield(); }
            Assert.IsTrue(task.IsCompleted); task.GetAwaiter().GetResult();
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse { add { } remove { } }
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; } public void Stop() { IsRunning = false; } public void Dispose() { Stop(); }
        }
        private sealed class FixedOnly : IAsyncHistoricalBarSource
        { public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest r, CancellationToken token) => throw new InvalidOperationException("Wrong route"); }
        private sealed class Pending : IAsyncHistoricalBarSource, IAsyncCalendarHistoricalBarSource, IDisposable
        {
            internal readonly ManualResetEventSlim Entered = new ManualResetEventSlim();
            internal readonly TaskCompletionSource<CalendarHistoricalBarDataSet> Done = new TaskCompletionSource<CalendarHistoricalBarDataSet>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal int FixedCalls; internal bool Disposed;
            internal CalendarHistoricalBarRequest Request; internal CancellationToken Token;
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest r, CancellationToken token) { FixedCalls++; throw new InvalidOperationException("Wrong route"); }
            public Task<CalendarHistoricalBarDataSet> LoadCalendarAsync(CalendarHistoricalBarRequest r, CancellationToken token)
            { Request = r; Token = token; Entered.Set(); return Done.Task; }
            public void Dispose() { Disposed = true; }
        }
        private static CalendarHistoricalBarDataSet NetworkData(CalendarHistoricalBarRequest r)
            => CalendarData(r).WithCanonicalSource("Binance public klines", "Binance Spot base-asset quantity");

        private sealed class CalendarSource : IHistoricalBarSource, ICalendarHistoricalBarSource
        {
            internal int FixedCalls, CalendarCalls;
            internal CalendarHistoricalBarRequest Request;
            internal CalendarHistoricalBarDataSet Data;
            public HistoricalBarDataSet Load(HistoricalBarRequest r) { FixedCalls++; throw new InvalidOperationException("Wrong fixed route"); }
            public CalendarHistoricalBarDataSet LoadCalendar(CalendarHistoricalBarRequest r, CancellationToken token)
            {
                CalendarCalls++; Request = r; token.ThrowIfCancellationRequested();
                Data = CalendarData(r); return Data;
            }
        }
        private static CalendarHistoricalBarDataSet CalendarData(CalendarHistoricalBarRequest r)
        {
            var bars = new List<Bar>();
            for (var t = r.StartTimeUtc; t < r.EndTimeUtc; t = r.TargetInterval.GetBucketEnd(t))
                bars.Add(new Bar(r.Symbol, t, r.TargetInterval.GetBucketEnd(t), 100m, 102m, 99m, 101m, 0.125m));
            return new CalendarBarResampler().AcceptNative("calendar-fixture", r, bars, U(2025,1,1))
                .WithRawSource("SIMULATED.csv", new string('a', 64), "CSV source-defined units");
        }
    }
}
