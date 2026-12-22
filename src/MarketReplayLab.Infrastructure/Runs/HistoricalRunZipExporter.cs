using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using MarketReplayLab.Core.Runs;

namespace MarketReplayLab.Infrastructure.Runs
{
    public sealed class HistoricalRunZipExporter : IHistoricalRunExporter
    {
        public void Export(HistoricalRunRecord record, string path)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            HistoricalRunIdentity.ValidateProvenance(record.Identity.Data);
            if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".mrlrun.zip", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a .mrlrun.zip target.", nameof(path));
            string target = Path.GetFullPath(path);
            string temp = Path.Combine(Path.GetDirectoryName(target), ".mrlrun-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool ownsTemp = false;
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemp = true;
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true)) Write(zip, record);
                    file.Flush(true);
                }
                // Same-directory commit. Never delete the old target or fall back to a non-atomic copy.
                if (File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
                ownsTemp = false;
            }
            finally { if (ownsTemp) File.Delete(temp); }
        }
        private static void Write(ZipArchive zip, HistoricalRunRecord r)
        {
            var i = r.Identity; var d = i.Data; var p = r.Portfolio;
            using (var w = Writer(zip, "run.csv"))
            {
                Row(w, "Field", "Value");
                Row(w, "SchemaVersion", r.SchemaVersion); Row(w, "RunId", i.RunId); Row(w, "CreatedAtUtc", i.CreatedAtUtc);
                Row(w, "RunStatus", r.Status); Row(w, "Symbol", d.Symbol); Row(w, "SourceId", d.SourceId);
                if (r.SchemaVersion == 1)
                { Row(w, "SourceFileName", i.Source.FileName); Row(w, "SourceSha256", i.Source.Sha256); }
                else Row(w, "ProvenanceEntry", "provenance.csv");
                Row(w, "RequestedStartUtc", d.RequestedStartTimeUtc); Row(w, "RequestedEndUtc", d.RequestedEndTimeUtc);
                Row(w, "TimeframeTicks", d.TargetInterval.Ticks); Row(w, "BaseIntervalTicks", d.BaseInterval.Ticks);
                Row(w, "StrategyId", i.StrategyId); Row(w, "InitialCash", i.InitialCash); Row(w, "FixedOrderQuantity", i.FixedOrderQuantity);
                Row(w, "FeePerExecution", i.FeePerExecution); Row(w, "SlippagePerUnit", i.SlippagePerUnit);
                Row(w, "Cash", p.Cash); Row(w, "Equity", p.Equity); Row(w, "PositionQuantity", p.PositionQuantity);
                Row(w, "AverageEntryPrice", p.AverageEntryPrice); Row(w, "LastMarketPrice", p.LastMarketPrice); Row(w, "MarketValue", p.MarketValue);
                Row(w, "RealizedPnlGross", p.RealizedPnlGross); Row(w, "UnrealizedPnl", p.UnrealizedPnl); Row(w, "TotalFees", p.TotalFees); Row(w, "NetPnl", p.NetPnl);
                Row(w, "LoadedBarCount", r.Bars.Count); Row(w, "ProcessedBarCount", r.EquityHistory.Count);
                Row(w, "SkippedLeadingPartialBucket", d.SkippedLeadingPartialBucket); Row(w, "SkippedTrailingPartialBucket", d.SkippedTrailingPartialBucket);
                Row(w, "FaultMessage", r.FaultMessage);
            }
            using (var w = Writer(zip, "bars.csv"))
            {
                Row(w, "StartTimeUtc", "EndTimeUtc", "Symbol", "Open", "High", "Low", "Close", "Volume");
                foreach (var b in r.Bars.OrderBy(b => b.StartTimeUtc)) Row(w, b.StartTimeUtc, b.EndTimeUtc, b.Symbol, b.Open, b.High, b.Low, b.Close, b.Volume);
            }
            using (var w = Writer(zip, "decisions.csv"))
            {
                Row(w, "EventSequence", "BarEndTimeUtc", "StrategyId", "Symbol", "Kind", "ReferencePrice");
                foreach (var s in r.Decisions) Row(w, s.EventSequence, s.Decision.BarEndTimeUtc, s.Decision.StrategyId, s.Decision.Symbol, s.Decision.Kind, s.Decision.ReferencePrice);
            }
            using (var w = Writer(zip, "orders.csv"))
            {
                Row(w, "CreatedEventSequence", "OrderId", "Symbol", "Side", "Quantity", "DecisionTimeUtc", "ReferencePrice", "ResultEventSequence", "Outcome", "ExecutionTimeUtc", "RawPrice", "Reason");
                foreach (var o in r.Orders) Row(w, o.Order.CreatedEventSequence, o.Order.OrderId, o.Order.Symbol, o.Order.Side, o.Order.Quantity, o.Order.CreatedTimeUtc,
                    o.Order.ReferencePrice, o.Result?.EventSequence, o.Result == null ? "Pending" : o.Result.Outcome.ToString(), o.Result?.Execution?.TimestampUtc, o.Result?.Execution?.ExecutionPrice, o.Result?.Reason);
            }
            using (var w = Writer(zip, "transactions.csv"))
            {
                Row(w, "EventSequence", "OrderId", "ExecutionTimeUtc", "Symbol", "Side", "Quantity", "RawPrice", "EffectivePrice", "Fee", "CashAfter", "PositionAfter", "RealizedPnlGrossDelta");
                foreach (var s in r.Transactions)
                {
                    var t = s.Transaction;
                    Row(w, s.EventSequence, t.OrderId, t.ExecutionTimeUtc, t.Symbol, t.Side, t.Quantity, t.ExecutionPrice, t.EffectivePrice, t.Fee, t.CashAfter, t.PositionAfter, t.RealizedPnlGross);
                }
            }
            using (var w = Writer(zip, "equity.csv"))
            {
                Row(w, "EventSequence", "BarEndTimeUtc", "Cash", "Equity", "PositionQuantity", "AverageEntryPrice", "RealizedPnlGross", "UnrealizedPnl", "TotalFees", "NetPnl", "IsFaulted");
                foreach (var e in r.EquityHistory) Row(w, e.EventSequence, e.BarEndTimeUtc, e.Portfolio.Cash, e.Portfolio.Equity, e.Portfolio.PositionQuantity,
                    e.Portfolio.AverageEntryPrice, e.Portfolio.RealizedPnlGross, e.Portfolio.UnrealizedPnl, e.Portfolio.TotalFees, e.Portfolio.NetPnl, e.IsFaulted);
            }
            if (r.SchemaVersion == 2)
            {
                var source = i.Provenance;
                using (var w = Writer(zip, "provenance.csv"))
                {
                    Row(w, "SourceKind", "ProviderId", "SafeSourceName", "RetrievedAtUtc", "Symbol", "Timeframe",
                        "RequestedStartUtc", "RequestedEndUtc", "VolumeUnitDescription", "DigestAlgorithm", "DigestBasis", "DigestVersion", "DigestSha256");
                    Row(w, source.SourceKind, source.ProviderId, source.SourceName, source.RetrievedAtUtc, source.Symbol,
                        source.Timeframe.ToString("c", CultureInfo.InvariantCulture), source.RequestedStartTimeUtc, source.RequestedEndTimeUtc,
                        source.VolumeUnit, "SHA-256", "AcceptedCanonicalBars", source.CanonicalVersion, source.Sha256);
                }
            }
            using (var w = Writer(zip, "README.txt"))
            {
                w.Write("MarketReplayLab run schema " + r.SchemaVersion.ToString(CultureInfo.InvariantCulture) + "\r\nHistorical simulation only; results do not guarantee live trading performance.\r\n"
                    + "Strategies decide after a completed Bar; orders execute at the NEXT observed Bar Open. ReferencePrice is not a fill price.\r\n"
                    + "Slippage and fees are simulation settings. A fixed fee is charged per execution. No liquidity guarantee or forced liquidation.\r\n"
                    + "Volume units are defined by the data source; BTC/base/quote/contract units are not standardized.\r\n"
                    + "bars.csv contains ALL loaded/resampled inputs, including future Bars for an unfinished run. equity.csv contains one point per processed Bar, not Complete.\r\n"
                    + "Faulted equity points retain the last committed account values; a close mark may have failed. Failed booking evidence is in orders.csv, not transactions.csv.\r\n"
                    + "run.csv is Field,Value metadata; timeframe/base interval are .NET ticks (100 ns). Pending and UnexecutedNoNextBar do not imply a fill.\r\n"
                    + "UTC ISO-8601, UTF-8, invariant decimals, quoted CSV fields. Import untrusted text columns as text in spreadsheet software.\r\n"
                    + "RunId and CreatedAtUtc identify the run, not each save. The snapshot is captured before the Save dialog; playback may subsequently advance.\r\n");
                if (r.SchemaVersion == 2)
                    w.Write("provenance.csv identifies the successfully loaded dataset; Timeframe is an invariant TimeSpan.\r\n"
                        + "SHA-256 covers accepted canonical Bars (mrl-bars-v1), NOT raw HTTP response bytes. Retrieval time is excluded.\r\n"
                        + "Canonical UTF-8 has no BOM, LF records, quoted CSV fields; record 1 is version/symbol/timeframe ticks, record 2 the Bar header.\r\n"
                        + "Bar fields: Symbol,StartTimeUtc,EndTimeUtc,Open,High,Low,Close,Volume; UTC seven-digit fractional seconds with Z; invariant exact decimals without trailing fractional zeros.\r\n"
                        + "Provenance is source integrity evidence, not a signed certificate of exchange authenticity. Redistribution must comply with the source provider's terms.\r\n");
            }
        }
        private static StreamWriter Writer(ZipArchive zip, string name) => new StreamWriter(zip.CreateEntry(name, CompressionLevel.Optimal).Open(), new UTF8Encoding(false, true)) { NewLine = "\r\n" };
        private static void Row(TextWriter writer, params object[] cells)
        {
            writer.WriteLine(string.Join(",", cells.Select(v => "\"" + Format(v).Replace("\"", "\"\"") + "\"")));
        }
        private static string Format(object value)
        {
            if (value == null) return string.Empty;
            if (value is DateTimeOffset time) return time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
            return value is IFormattable formatted ? formatted.ToString(null, CultureInfo.InvariantCulture) : value.ToString();
        }
    }
}
