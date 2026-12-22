using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MarketReplayLab.Core.Runs;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Infrastructure.MarketData;
using MarketReplayLab.Infrastructure.Runs;
using MarketReplayLab.Wpf.Export;
using MarketReplayLab.Wpf.Timing;
using MarketReplayLab.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MarketReplayLab.Tests
{
    [TestClass]
    public class SaveRunTests
    {
        [TestMethod]
        public void CompletedSmaExportsSevenEntriesInvariantValuesAndSourceHash()
        {
            WithDirectory(dir =>
            {
                var dialog = new Dialog { Path = System.IO.Path.Combine(dir, "sma.mrlrun.zip") };
                using (var vm = Create(dialog, new HistoricalRunZipExporter()))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    for (int i = 0; i < 7; i++) vm.StepReplayCommand.Execute(null);
                    var snapshot = vm.CreateRunSnapshot();
                    Assert.AreEqual(1, snapshot.SchemaVersion);
                    Assert.AreEqual(HistoricalRunStatus.Completed, snapshot.Status);
                    Assert.AreEqual(7, snapshot.Bars.Count);
                    Assert.AreEqual(7, snapshot.EquityHistory.Count);
                    Assert.AreEqual(7, snapshot.Decisions.Count);
                    Assert.AreEqual(2, snapshot.Orders.Count);
                    Assert.AreEqual(2, snapshot.Transactions.Count);
                    Assert.AreEqual(16m, snapshot.Portfolio.NetPnl);
                    string expectedHash;
                    using (var sha = SHA256.Create()) expectedHash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(vm.CsvPath))).Replace("-", "").ToLowerInvariant();
                    Assert.AreEqual(expectedHash, snapshot.Identity.Source.Sha256);
                    Assert.AreEqual("SIMULATED-BTCUSDT-sma-next-open-1m.csv", snapshot.Identity.Source.FileName);
                    var before = vm.Portfolio;
                    var culture = CultureInfo.CurrentCulture;
                    try
                    {
                        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                        vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                    }
                    finally { CultureInfo.CurrentCulture = culture; }
                    Assert.AreSame(before, vm.Portfolio);
                    Assert.AreEqual("7 / 7", vm.ReplayProgress);
                    Assert.IsNull(vm.SaveRunError);
                    Assert.AreEqual(dialog.Path, vm.SavedRunPath);
                    Assert.AreEqual(snapshot.Identity.RunId, vm.CreateRunSnapshot().Identity.RunId);
                    using (var zip = ZipFile.OpenRead(dialog.Path))
                    {
                        CollectionAssert.AreEquivalent(new[] { "run.csv", "bars.csv", "decisions.csv", "orders.csv", "transactions.csv", "equity.csv", "README.txt" }, zip.Entries.Select(e => e.FullName).ToArray());
                        string run = Read(zip, "run.csv");
                        Assert.AreEqual("\"Field\",\"Value\"", Lines(run)[0]);
                        CollectionAssert.AreEqual(new[] { "Field", "SchemaVersion", "RunId", "CreatedAtUtc", "RunStatus", "Symbol", "SourceId", "SourceFileName", "SourceSha256",
                            "RequestedStartUtc", "RequestedEndUtc", "TimeframeTicks", "BaseIntervalTicks", "StrategyId", "InitialCash", "FixedOrderQuantity", "FeePerExecution",
                            "SlippagePerUnit", "Cash", "Equity", "PositionQuantity", "AverageEntryPrice", "LastMarketPrice", "MarketValue", "RealizedPnlGross", "UnrealizedPnl",
                            "TotalFees", "NetPnl", "LoadedBarCount", "ProcessedBarCount", "SkippedLeadingPartialBucket", "SkippedTrailingPartialBucket", "FaultMessage" },
                            Lines(run).Select(line => line.Split(',')[0].Trim('"')).ToArray());
                        StringAssert.Contains(run, "\"SourceSha256\",\"" + expectedHash + "\"");
                        var headers = new Dictionary<string, string>
                        {
                            { "bars.csv", "StartTimeUtc,EndTimeUtc,Symbol,Open,High,Low,Close,Volume" },
                            { "decisions.csv", "EventSequence,BarEndTimeUtc,StrategyId,Symbol,Kind,ReferencePrice" },
                            { "orders.csv", "CreatedEventSequence,OrderId,Symbol,Side,Quantity,DecisionTimeUtc,ReferencePrice,ResultEventSequence,Outcome,ExecutionTimeUtc,RawPrice,Reason" },
                            { "transactions.csv", "EventSequence,OrderId,ExecutionTimeUtc,Symbol,Side,Quantity,RawPrice,EffectivePrice,Fee,CashAfter,PositionAfter,RealizedPnlGrossDelta" },
                            { "equity.csv", "EventSequence,BarEndTimeUtc,Cash,Equity,PositionQuantity,AverageEntryPrice,RealizedPnlGross,UnrealizedPnl,TotalFees,NetPnl,IsFaulted" }
                        };
                        foreach (var header in headers) Assert.AreEqual("\"" + header.Value.Replace(",", "\",\"") + "\"", Lines(Read(zip, header.Key))[0]);
                        StringAssert.StartsWith(Read(zip, "README.txt"), "MarketReplayLab run schema 1\r\n");
                        StringAssert.Contains(run, "\"Cash\",\"10016");
                        StringAssert.Contains(run, "\"Equity\",\"10016");
                        StringAssert.Contains(run, "\"NetPnl\",\"16");
                        StringAssert.Contains(run, "\"PositionQuantity\",\"0\"");
                        StringAssert.Contains(run, "\"FixedOrderQuantity\",\"10\"");
                        StringAssert.Contains(run, "\"SlippagePerUnit\",\"0.1\"");
                        Assert.AreEqual(8, Lines(Read(zip, "bars.csv")).Length);
                        Assert.AreEqual(8, Lines(Read(zip, "equity.csv")).Length);
                        StringAssert.Contains(Read(zip, "bars.csv"), "\"0.3\"");
                        string decisions = Read(zip, "decisions.csv");
                        Assert.IsTrue(decisions.IndexOf("EnterLong", StringComparison.Ordinal) < decisions.IndexOf("ExitLong", StringComparison.Ordinal));
                        var transactions = Lines(Read(zip, "transactions.csv"));
                        Assert.AreEqual(3, transactions.Length);
                        StringAssert.StartsWith(transactions[1], "\"5\",\"sma-crossover-1\"");
                        StringAssert.StartsWith(transactions[2], "\"7\",\"sma-crossover-2\"");
                        StringAssert.Contains(transactions[1], "\"101.1\"");
                        StringAssert.Contains(transactions[2], "\"102.9\"");
                        StringAssert.Contains(transactions[2], "2026-10-01T00:18:00.0000000+00:00");
                        Assert.AreEqual(3, Lines(Read(zip, "orders.csv")).Length);
                        foreach (var entry in zip.Entries)
                        {
                            string text = Read(zip, entry.FullName);
                            Assert.IsFalse(text.Contains(System.IO.Path.GetDirectoryName(vm.CsvPath)));
                            Assert.IsFalse(text.Contains(dir));
                        }
                    }
                    Assert.AreEqual(1, Directory.GetFiles(dir).Length);
                }
            });
        }

        [TestMethod]
        public void SaveCancellationAndExporterFailureLeavePlaybackUntouched()
        {
            var dialog = new Dialog(); var exporter = new Exporter(); var timers = new Timers();
            using (var vm = Create(dialog, exporter, timers))
            {
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StartReplayCommand.Execute(null);
                var before = vm.Portfolio;
                vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                Assert.AreEqual(0, exporter.Calls);
                Assert.IsNull(vm.SaveRunError);
                Assert.AreSame(before, vm.Portfolio);
                Assert.IsTrue(timers.Last.IsRunning);
                dialog.Path = "unused.mrlrun.zip";
                exporter.Fail = true;
                vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                Assert.AreEqual(1, exporter.Calls);
                Assert.IsNotNull(vm.SaveRunError);
                Assert.IsTrue(timers.Last.IsRunning);
                Assert.AreSame(before, vm.Portfolio);
                Assert.AreEqual(HistoricalRunStatus.Playing, exporter.Record.Status);
            }
        }

        [TestMethod]
        public void PausedFaultedAndResetSnapshotsRetainEvidenceAndNewIdentity()
        {
            using (var vm = Create(new Dialog(), new Exporter()))
            {
                vm.InitialCash = "100";
                vm.LoadAsync().GetAwaiter().GetResult();
                vm.StepReplayCommand.Execute(null);
                var paused = vm.CreateRunSnapshot();
                Assert.AreEqual(HistoricalRunStatus.Paused, paused.Status);
                Assert.AreEqual(1, paused.EquityHistory.Count);
                for (int i = 0; i < 4; i++) vm.StepReplayCommand.Execute(null);
                var fault = vm.CreateRunSnapshot();
                Assert.AreEqual(HistoricalRunStatus.Faulted, fault.Status);
                Assert.AreEqual(5, fault.EquityHistory.Count);
                Assert.AreEqual(0, fault.Transactions.Count);
                Assert.IsNotNull(fault.FaultMessage);
                Assert.AreEqual(1, paused.EquityHistory.Count);
                Assert.IsTrue(vm.SaveRunCommand.CanExecute(null));
                vm.ResetReplayCommand.Execute(null);
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                vm.InitialCash = "10000";
                vm.StepReplayCommand.Execute(null);
                Assert.AreNotEqual(paused.Identity.RunId, vm.CreateRunSnapshot().Identity.RunId);
                Assert.AreEqual(1, vm.CreateRunSnapshot().EquityHistory.Count);
                vm.LoadAsync().GetAwaiter().GetResult();
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                vm.SelectedStrategy = vm.StrategyOptions[0];
                vm.StepReplayCommand.Execute(null);
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
            }
        }

        [TestMethod]
        public void LockedTargetAndMidWriteFailurePreserveOriginalAndCleanOwnTemp()
        {
            WithDirectory(dir =>
            {
                using (var vm = Create(new Dialog(), new Exporter()))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    string target = Path.Combine(dir, "existing.mrlrun.zip");
                    byte[] original = Encoding.UTF8.GetBytes("original remains");
                    File.WriteAllBytes(target, original);
                    bool refused = false;
                    using (var locked = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        try { new HistoricalRunZipExporter().Export(vm.CreateRunSnapshot(), target); }
                        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException) { refused = true; }
                    }
                    Assert.IsTrue(refused, "Windows can report a sharing/replace failure as access denied or I/O error.");
                    CollectionAssert.AreEqual(original, File.ReadAllBytes(target));
                    Assert.AreEqual(1, Directory.GetFiles(dir).Length);
                    new HistoricalRunZipExporter().Export(vm.CreateRunSnapshot(), target);
                    using (var zip = ZipFile.OpenRead(target)) Assert.AreEqual(7, zip.Entries.Count);
                    byte[] goodZip = File.ReadAllBytes(target);
                    var bad = WithStrategyId(vm.CreateRunSnapshot(), "bad-utf8-\ud800");
                    Reject<EncoderFallbackException>(() => new HistoricalRunZipExporter().Export(bad, target));
                    CollectionAssert.AreEqual(goodZip, File.ReadAllBytes(target));
                    Assert.AreEqual(1, Directory.GetFiles(dir).Length);
                    string newTarget = Path.Combine(dir, "new.mrlrun.zip");
                    Reject<EncoderFallbackException>(() => new HistoricalRunZipExporter().Export(bad, newTarget));
                    Assert.IsFalse(File.Exists(newTarget));
                    Assert.AreEqual(1, Directory.GetFiles(dir).Length);
                }
            });
        }

        [TestMethod]
        public void CsvEscapesTextAndSnapshotsAreReadOnly()
        {
            WithDirectory(dir =>
            {
                using (var vm = Create(new Dialog(), new Exporter()))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    var snapshot = WithStrategyId(vm.CreateRunSnapshot(), "simulated,\"quoted\"\r\nsecond line");
                    string path = Path.Combine(dir, "quoted.mrlrun.zip");
                    new HistoricalRunZipExporter().Export(snapshot, path);
                    using (var zip = ZipFile.OpenRead(path))
                    {
                        StringAssert.Contains(Read(zip, "run.csv"), "\"StrategyId\",\"simulated,\"\"quoted\"\"\r\nsecond line\"\r\n");
                        StringAssert.Contains(Read(zip, "README.txt"), "do not guarantee live trading performance");
                        StringAssert.Contains(Read(zip, "README.txt"), "Volume units are defined by the data source");
                    }
                    Reject<NotSupportedException>(() => ((IList<HistoricalEquityPoint>)snapshot.EquityHistory).Clear());
                    Reject<NotSupportedException>(() => ((IList<Bar>)snapshot.Bars).Clear());
                    vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(1, snapshot.EquityHistory.Count);
                    Assert.AreEqual(2, vm.CreateRunSnapshot().EquityHistory.Count);
                    Reject<ArgumentException>(() => new HistoricalSourceIdentity("D:\\private\\data.csv", new string('a', 64)));
                }
            });
        }

        [TestMethod]
        public void SaveCapturesBeforeDialogWhilePlaybackContinuesAndUsesLoadedMetadata()
        {
            var dialog = new Dialog { Path = "unused.mrlrun.zip" }; var exporter = new Exporter(); var timers = new Timers();
            using (var vm = Create(dialog, exporter, timers))
            {
                vm.LoadAsync().GetAwaiter().GetResult(); vm.StartReplayCommand.Execute(null);
                var id = vm.CreateRunSnapshot().Identity.RunId;
                vm.CsvPath = "edited-not-loaded.csv"; vm.Symbol = "ETHUSDT"; vm.SelectedTimeframe = vm.TimeframeOptions[5];
                dialog.OnChoose = () => timers.Last.Fire();
                vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                Assert.AreEqual(HistoricalRunStatus.Playing, exporter.Record.Status);
                Assert.AreEqual(0, exporter.Record.EquityHistory.Count);
                Assert.AreEqual(1, vm.CreateRunSnapshot().EquityHistory.Count);
                Assert.AreEqual("BTCUSDT", exporter.Record.Identity.Data.Symbol);
                Assert.AreEqual(TimeSpan.FromMinutes(3), exporter.Record.Identity.Data.TargetInterval);
                Assert.AreEqual("SIMULATED-BTCUSDT-sma-next-open-1m.csv", exporter.Record.Identity.Source.FileName);
                Assert.AreEqual(id, exporter.Record.Identity.RunId);
                Assert.IsTrue(timers.Last.IsRunning);
                StringAssert.Contains(dialog.Suggestion, "BTCUSDT_sma-crossover_1800000000ticks_");
                Assert.IsTrue(dialog.Suggestion.EndsWith("Z.mrlrun.zip", StringComparison.Ordinal));
            }
        }

        [TestMethod]
        public void ProvenanceIsTheLoadedBytesEvenWhenTheSourceFileChangesLater()
        {
            WithDirectory(dir =>
            {
                using (var vm = Create(new Dialog(), new Exporter()))
                {
                    string source = Path.Combine(dir, "source.csv"); File.Copy(vm.CsvPath, source); vm.CsvPath = source;
                    vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    string hash = vm.CreateRunSnapshot().Identity.Source.Sha256;
                    File.WriteAllText(source, "changed after loading");
                    vm.StepReplayCommand.Execute(null);
                    Assert.AreEqual(hash, vm.CreateRunSnapshot().Identity.Source.Sha256);
                    vm.LoadAsync().GetAwaiter().GetResult(); // Invalid replacement must not replace provenance/history.
                    Assert.IsNotNull(vm.ErrorMessage);
                    Assert.AreEqual(hash, vm.CreateRunSnapshot().Identity.Source.Sha256);
                    Assert.AreEqual(2, vm.CreateRunSnapshot().EquityHistory.Count);
                }
            });
        }

        [TestMethod]
        public void PausedAndFaultedZipsKeepPartialHistoryAndFailureEvidence()
        {
            WithDirectory(dir =>
            {
                using (var vm = Create(new Dialog(), new Exporter()))
                {
                    vm.InitialCash = "100"; vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    string path = Path.Combine(dir, "partial.mrlrun.zip");
                    new HistoricalRunZipExporter().Export(vm.CreateRunSnapshot(), path);
                    using (var zip = ZipFile.OpenRead(path))
                    {
                        StringAssert.Contains(Read(zip, "run.csv"), "\"RunStatus\",\"Paused\"");
                        Assert.AreEqual(2, Lines(Read(zip, "equity.csv")).Length);
                        Assert.AreEqual(8, Lines(Read(zip, "bars.csv")).Length);
                    }
                    for (int n = 0; n < 4; n++) vm.StepReplayCommand.Execute(null);
                    new HistoricalRunZipExporter().Export(vm.CreateRunSnapshot(), path);
                    using (var zip = ZipFile.OpenRead(path))
                    {
                        StringAssert.Contains(Read(zip, "run.csv"), "\"RunStatus\",\"Faulted\"");
                        StringAssert.Contains(Read(zip, "orders.csv"), "BookingFailed");
                        StringAssert.Contains(Read(zip, "orders.csv"), "\"101\"");
                        Assert.AreEqual(1, Lines(Read(zip, "transactions.csv")).Length);
                        Assert.AreEqual(6, Lines(Read(zip, "equity.csv")).Length);
                    }
                }
            });
        }

        private static HistoricalRunRecord WithStrategyId(HistoricalRunRecord record, string strategyId)
        {
            var id = record.Identity; var d = id.Data;
            var identity = new HistoricalRunIdentity(id.RunId, id.CreatedAtUtc, d, id.Source, strategyId, id.InitialCash, id.FixedOrderQuantity, id.FeePerExecution, id.SlippagePerUnit);
            return new HistoricalRunRecord(identity, record.Status, record.Portfolio, record.Decisions);
        }

        [TestMethod]
        public void NetworkSmaZipHasEightEntriesCanonicalProvenanceAndNoFabricatedFileIdentity()
        {
            WithDirectory(dir =>
            {
                var dialog = new Dialog { Path = Path.Combine(dir, "network.mrlrun.zip") };
                using (var vm = CreateNetwork(dialog, new HistoricalRunZipExporter()))
                {
                    vm.LoadAsync().GetAwaiter().GetResult();
                    for (int n = 0; n < 7; n++) vm.StepReplayCommand.Execute(null);
                    var before = vm.CreateRunSnapshot(); var performance = vm.Performance; var portfolio = vm.Portfolio;
                    Assert.AreEqual(2, before.SchemaVersion); Assert.IsNull(before.Identity.Source);
                    // Independently hashed literal seven-Bar canonical fixture (not generated by the product).
                    Assert.AreEqual("99b6e297d29d238bdc64a80dfa3139e89118d321252d8f45111742f2c09e525f", before.Identity.Provenance.Sha256);
                    Assert.AreEqual(16m, vm.Performance.NetPnl); Assert.AreEqual(10016m, portfolio.Equity);
                    Assert.AreEqual(0L, portfolio.PositionQuantity); Assert.AreEqual(2, before.Transactions.Count);
                    vm.Symbol = "EDITED"; vm.CsvPath = "D:\\secret\\apikey-token.csv";
                    vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                    Assert.IsNull(vm.SaveRunError); Assert.AreSame(portfolio, vm.Portfolio); Assert.AreSame(performance, vm.Performance);
                    using (var zip = ZipFile.OpenRead(dialog.Path))
                    {
                        CollectionAssert.AreEquivalent(new[] { "run.csv", "bars.csv", "decisions.csv", "orders.csv", "transactions.csv", "equity.csv", "README.txt", "provenance.csv" }, zip.Entries.Select(e => e.FullName).ToArray());
                        string run = Read(zip, "run.csv");
                        StringAssert.Contains(run, "\"SchemaVersion\",\"2\""); StringAssert.Contains(run, "\"ProvenanceEntry\",\"provenance.csv\"");
                        Assert.IsFalse(run.Contains("SourceFileName")); Assert.IsFalse(run.Contains("SourceSha256"));
                        StringAssert.Contains(run, "\"NetPnl\",\"16"); StringAssert.Contains(run, "\"Equity\",\"10016");
                        string p = Read(zip, "provenance.csv");
                        Assert.AreEqual("\"SourceKind\",\"ProviderId\",\"SafeSourceName\",\"RetrievedAtUtc\",\"Symbol\",\"Timeframe\",\"RequestedStartUtc\",\"RequestedEndUtc\",\"VolumeUnitDescription\",\"DigestAlgorithm\",\"DigestBasis\",\"DigestVersion\",\"DigestSha256\"", Lines(p)[0]);
                        StringAssert.Contains(p, "\"Network\",\"binance-spot-klines\",\"Binance Spot public klines\"");
                        StringAssert.Contains(p, "\"00:03:00\""); StringAssert.Contains(p, "2026-10-02T00:00:00.0000000+00:00");
                        StringAssert.Contains(p, "\"Binance Spot base-asset quantity\",\"SHA-256\",\"AcceptedCanonicalBars\",\"mrl-bars-v1\"");
                        StringAssert.Contains(p, before.Identity.Provenance.Sha256);
                        Assert.AreEqual(8, Lines(Read(zip, "bars.csv")).Length); Assert.AreEqual(8, Lines(Read(zip, "equity.csv")).Length);
                        Assert.AreEqual(8, Lines(Read(zip, "decisions.csv")).Length); Assert.AreEqual(3, Lines(Read(zip, "orders.csv")).Length);
                        var transactions = Lines(Read(zip, "transactions.csv")); Assert.AreEqual(3, transactions.Length);
                        StringAssert.StartsWith(transactions[1], "\"5\",\"sma-crossover-1\"");
                        StringAssert.StartsWith(transactions[2], "\"7\",\"sma-crossover-2\"");
                        StringAssert.Contains(transactions[1], "\"101.1\""); StringAssert.Contains(transactions[2], "\"102.9\"");
                        foreach (var entry in zip.Entries)
                        foreach (string secret in new[] { "https://", "?symbol=", "headers", "apikey-token", "D:\\", dir })
                            Assert.IsFalse(Read(zip, entry.FullName).Contains(secret), entry.FullName + " leaked " + secret);
                        StringAssert.Contains(Read(zip, "README.txt"), "NOT raw HTTP response bytes");
                        StringAssert.Contains(Read(zip, "README.txt"), "Redistribution must comply");
                    }
                    vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                    Assert.AreEqual(before.Identity.RunId, vm.CreateRunSnapshot().Identity.RunId);
                    Assert.AreEqual(before.Identity.Provenance.Sha256, vm.CreateRunSnapshot().Identity.Provenance.Sha256);
                    using (var zip = ZipFile.OpenRead(dialog.Path)) StringAssert.Contains(Read(zip, "run.csv"), before.Identity.RunId.ToString());
                }
            });
        }

        [TestMethod]
        public void NetworkPlayingPausedCompletedFaultedSaveAndCancellationDoNotMutateRun()
        {
            WithDirectory(dir =>
            {
                foreach (var status in new[] { HistoricalRunStatus.Playing, HistoricalRunStatus.Paused, HistoricalRunStatus.Completed, HistoricalRunStatus.Faulted })
                {
                    var dialog = new Dialog(); var timers = new Timers();
                    using (var vm = CreateNetwork(dialog, new HistoricalRunZipExporter(), timers))
                    {
                        if (status == HistoricalRunStatus.Faulted) vm.InitialCash = "100";
                        Assert.IsFalse(vm.SaveRunCommand.CanExecute(null)); vm.LoadAsync().GetAwaiter().GetResult();
                        Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
                        if (status == HistoricalRunStatus.Playing) vm.StartReplayCommand.Execute(null);
                        else for (int n = 0; n < (status == HistoricalRunStatus.Paused ? 1 : status == HistoricalRunStatus.Faulted ? 5 : 7); n++) vm.StepReplayCommand.Execute(null);
                        Assert.IsTrue(vm.SaveRunCommand.CanExecute(null)); var account = vm.Portfolio; var progress = vm.ReplayProgress;
                        vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                        Assert.IsNull(vm.SaveRunError); Assert.AreEqual(0, Directory.GetFiles(dir).Length);
                        dialog.Path = Path.Combine(dir, "status.mrlrun.zip");
                        File.WriteAllText(dialog.Path, "original");
                        using (var locked = new FileStream(dialog.Path, FileMode.Open, FileAccess.Read, FileShare.None))
                        { vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult(); }
                        Assert.IsNotNull(vm.SaveRunError); Assert.AreEqual("original", File.ReadAllText(dialog.Path));
                        Assert.AreEqual(1, Directory.GetFiles(dir).Length);
                        vm.SaveRunCommand.Execute(null); vm.CurrentSaveTask.GetAwaiter().GetResult();
                        Assert.IsNull(vm.SaveRunError); Assert.AreSame(account, vm.Portfolio); Assert.AreEqual(progress, vm.ReplayProgress);
                        using (var zip = ZipFile.OpenRead(dialog.Path))
                        { Assert.AreEqual(8, zip.Entries.Count); StringAssert.Contains(Read(zip, "run.csv"), "\"RunStatus\",\"" + status + "\""); }
                        if (status == HistoricalRunStatus.Playing) Assert.IsTrue(timers.Last.IsRunning);
                        File.Delete(dialog.Path);
                    }
                }
            });
        }

        [TestMethod]
        public void MissingContradictoryAndWrongDigestProvenanceCannotCreateExportableRun()
        {
            var d = NetworkData(); var p = d.Provenance;
            var request = new HistoricalBarRequest(d.Symbol, d.RequestedStartTimeUtc, d.RequestedEndTimeUtc, d.TargetInterval);
            var plain = new BarResampler().Resample(d.SourceId, request, d.BaseInterval, d.Bars, d.LoadedAtUtc);
            var altered = new HistoricalDataProvenance(d, HistoricalSourceKind.Network, p.SourceName, p.VolumeUnit, new string('a', 64), HistoricalDigestBasis.CanonicalBars);
            var wrongBasis = new HistoricalDataProvenance(d, HistoricalSourceKind.Network, p.SourceName, p.VolumeUnit, p.Sha256, HistoricalDigestBasis.RawSourceBytes);
            var mismatched = new HistoricalBarDataSet("different-provider", request, d.BaseInterval, d.LoadedAtUtc, d.Bars, false, false, p);
            foreach (var invalid in new[] { plain, mismatched,
                new HistoricalBarDataSet(d.SourceId, request, d.BaseInterval, d.LoadedAtUtc, d.Bars, false, false, altered),
                new HistoricalBarDataSet(d.SourceId, request, d.BaseInterval, d.LoadedAtUtc, d.Bars, false, false, wrongBasis) })
            {
                Reject<ArgumentException>(() => new HistoricalRunIdentity(Guid.NewGuid(), d.LoadedAtUtc, invalid, null, "sma-crossover", 10000m, 10, 1m, 0.1m));
                using (var vm = CreateNetwork(new Dialog(), new Exporter(), data: invalid))
                {
                    vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                    Assert.IsFalse(vm.SaveRunCommand.CanExecute(null)); Assert.IsNotNull(vm.SaveRunError);
                    Reject<InvalidOperationException>(() => vm.CreateRunSnapshot());
                }
            }
            Reject<ArgumentException>(() => new HistoricalRunIdentity(Guid.NewGuid(), d.LoadedAtUtc, d,
                new HistoricalSourceIdentity("fake.csv", p.Sha256), "sma-crossover", 10000m, 10, 1m, 0.1m));
            using (var vm = CreateNetwork(new Dialog(), new Exporter()))
            {
                vm.SelectedStrategy = vm.StrategyOptions[0]; vm.LoadAsync().GetAwaiter().GetResult(); vm.StepReplayCommand.Execute(null);
                Assert.IsFalse(vm.SaveRunCommand.CanExecute(null));
            }
        }

        private static HistoricalBarDataSet NetworkData()
        {
            var t = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
            var request = new HistoricalBarRequest("BTCUSDT", t, t.AddMinutes(21), TimeSpan.FromMinutes(3));
            var csv = new CsvHistoricalBarSource(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv"), "fixture").Load(request);
            return new BarResampler().Resample("binance-spot-klines", request, TimeSpan.FromMinutes(3), csv.Bars, t.AddDays(1))
                .WithCanonicalSource("Binance Spot public klines", "Binance Spot base-asset quantity");
        }
        private static HistoricalChartViewModel CreateNetwork(Dialog dialog, IHistoricalRunExporter exporter, Timers timers = null, HistoricalBarDataSet data = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), (timers ?? new Timers()).Create,
                dialog, exporter, () => new NetworkSource(data ?? NetworkData()));
            vm.SelectedSource = vm.SourceOptions[1]; vm.EndTimeUtc = "2026-10-01T00:21:00Z";
            vm.SelectedTimeframe = vm.TimeframeOptions[1]; vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover");
            return vm;
        }
        private sealed class NetworkSource : IAsyncHistoricalBarSource
        {
            private readonly HistoricalBarDataSet data;
            internal NetworkSource(HistoricalBarDataSet data) { this.data = data; }
            public Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken token)
            { token.ThrowIfCancellationRequested(); return Task.FromResult(new HistoricalBarDownload(data, "Binance Spot base-asset quantity")); }
        }

        private static HistoricalChartViewModel Create(Dialog dialog, IHistoricalRunExporter exporter, Timers timers = null)
        {
            var vm = new HistoricalChartViewModel(p => new CsvHistoricalBarSource(p, "simulated"), a => a(), (timers ?? new Timers()).Create, dialog, exporter);
            vm.CsvPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", "SIMULATED-BTCUSDT-sma-next-open-1m.csv");
            vm.EndTimeUtc = "2026-10-01T00:21:00Z"; vm.SelectedTimeframe = vm.TimeframeOptions[1];
            vm.SelectedStrategy = vm.StrategyOptions.Single(s => s.Id == "sma-crossover");
            return vm;
        }
        private static string Read(ZipArchive zip, string name) { using (var r = new StreamReader(zip.GetEntry(name).Open(), new UTF8Encoding(false, true))) return r.ReadToEnd(); }
        private static string[] Lines(string text) => text.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        private static void Reject<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } Assert.Fail("Expected " + typeof(T).Name); }
        private static void WithDirectory(Action<string> action)
        {
            string dir = Path.Combine(Path.GetTempPath(), "mrl-save-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { action(dir); } finally { Directory.Delete(dir, true); }
        }
        private sealed class Dialog : ISaveRunDialog
        {
            internal string Path;
            internal Action OnChoose; internal string Suggestion;
            public string ChoosePath(string suggestedFileName) { Suggestion = suggestedFileName; OnChoose?.Invoke(); return Path; }
        }
        private sealed class Exporter : IHistoricalRunExporter
        {
            internal int Calls; internal bool Fail; internal HistoricalRunRecord Record;
            public void Export(HistoricalRunRecord record, string path) { Calls++; Record = record; if (Fail) throw new IOException("Expected export failure"); }
        }
        private sealed class Timers
        {
            internal Timer Last;
            internal IReplayPulseScheduler Create(TimeSpan interval) => Last = new Timer();
        }
        private sealed class Timer : IReplayPulseScheduler
        {
            public event EventHandler Pulse;
            public bool IsRunning { get; private set; }
            public void Start() { IsRunning = true; }
            public void Stop() { IsRunning = false; }
            public void Dispose() { Stop(); }
            internal void Fire() { Pulse?.Invoke(this, EventArgs.Empty); }
        }
    }
}
