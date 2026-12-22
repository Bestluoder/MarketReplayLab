using System;
using System.Collections.Generic;
using System.Linq;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;

namespace MarketReplayLab.Core.Runs
{
    public enum HistoricalRunStatus { Playing, Paused, Completed, Faulted }
    public interface IHistoricalRunExporter { void Export(HistoricalRunRecord record, string path); }
    /// <summary>Optional source capability. Identity must describe the exact bytes of the last successful Load.</summary>
    public interface IHistoricalBarProvenance { HistoricalSourceIdentity LoadedSource { get; } }
    public sealed class HistoricalSourceIdentity
    {
        public HistoricalSourceIdentity(string fileName, string sha256)
        {
            if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                throw new ArgumentException("Supply a leaf filename, not a path.", nameof(fileName));
            if (sha256 == null || sha256.Length != 64 || sha256.Any(c => !Uri.IsHexDigit(c)))
                throw new ArgumentException("Expected a SHA-256 hex digest.", nameof(sha256));
            FileName = fileName; Sha256 = sha256.ToLowerInvariant();
        }
        public string FileName { get; }
        public string Sha256 { get; }
    }
    /// <summary>One identity per strategy run. Dataset and all elements are immutable; no local full path is stored.</summary>
    public sealed class HistoricalRunIdentity
    {
        public HistoricalRunIdentity(Guid runId, DateTimeOffset createdAtUtc, HistoricalBarDataSet data,
            HistoricalSourceIdentity source, string strategyId, decimal initialCash, long quantity, decimal fee, decimal slippage)
        {
            if (runId == Guid.Empty) throw new ArgumentException("Run ID is required.", nameof(runId));
            if (string.IsNullOrWhiteSpace(strategyId)) throw new ArgumentException("Strategy ID is required.", nameof(strategyId));
            if (initialCash <= 0m || quantity <= 0 || fee < 0m || slippage < 0m) throw new ArgumentOutOfRangeException(nameof(initialCash));
            RunId = runId; CreatedAtUtc = createdAtUtc.ToUniversalTime();
            Data = data ?? throw new ArgumentNullException(nameof(data));
            ValidateProvenance(data);
            var provenance = data.Provenance;
            if (source != null && (provenance.SourceKind != HistoricalSourceKind.File
                || source.FileName != provenance.SourceName || source.Sha256 != provenance.Sha256))
                throw new ArgumentException("Legacy file identity contradicts dataset provenance.", nameof(source));
            Source = provenance.SourceKind == HistoricalSourceKind.File
                ? new HistoricalSourceIdentity(provenance.SourceName, provenance.Sha256) : null;
            StrategyId = strategyId; InitialCash = initialCash; FixedOrderQuantity = quantity; FeePerExecution = fee; SlippagePerUnit = slippage;
        }
        public Guid RunId { get; }
        public DateTimeOffset CreatedAtUtc { get; }
        public HistoricalBarDataSet Data { get; }
        public HistoricalSourceIdentity Source { get; }
        public HistoricalDataProvenance Provenance => Data.Provenance;

        /// <summary>Export boundary validation, not a ZIP importer/validator. No UI fields are consulted.</summary>
        public static void ValidateProvenance(HistoricalBarDataSet data)
        {
            var p = data?.Provenance;
            if (p == null) throw new ArgumentException("Dataset source provenance is required.");
            if (p.ProviderId != data.SourceId || p.Symbol != data.Symbol || p.Timeframe != data.TargetInterval
                || p.RequestedStartTimeUtc != data.RequestedStartTimeUtc || p.RequestedEndTimeUtc != data.RequestedEndTimeUtc
                || p.RetrievedAtUtc != data.LoadedAtUtc)
                throw new ArgumentException("Source provenance contradicts the dataset.");
            if (p.SourceKind == HistoricalSourceKind.File)
            {
                if (p.DigestBasis != HistoricalDigestBasis.RawSourceBytes || p.CanonicalVersion != null)
                    throw new ArgumentException("File provenance must identify raw source bytes.");
            }
            else if (p.SourceKind == HistoricalSourceKind.Network)
            {
                if (p.DigestBasis != HistoricalDigestBasis.CanonicalBars || p.CanonicalVersion != "mrl-bars-v1"
                    || p.Sha256 != CanonicalBarDigest.Compute(data))
                    throw new ArgumentException("Network provenance must identify the accepted canonical Bars.");
            }
            else throw new ArgumentException("Unsupported provenance kind.");
        }
        public string StrategyId { get; }
        public decimal InitialCash { get; }
        public long FixedOrderQuantity { get; }
        public decimal FeePerExecution { get; }
        public decimal SlippagePerUnit { get; }
    }
    public sealed class HistoricalEquityPoint
    {
        /// <summary>Projects committed snapshots only; never reads unpublished input Bars or recalculates accounts.</summary>
        public static IReadOnlyList<HistoricalEquityPoint> FromSteps(IEnumerable<HistoricalBarStrategyStepResult> steps)
        {
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            var copy = steps.ToList();
            if (copy.Any(s => s == null)) throw new ArgumentException("Null step.", nameof(steps));
            return copy.Where(s => s.Bar != null).Select(s => new HistoricalEquityPoint(s)).ToList().AsReadOnly();
        }
        internal HistoricalEquityPoint(HistoricalBarStrategyStepResult step)
        { EventSequence = step.EventSequence; BarEndTimeUtc = step.Bar.EndTimeUtc; Portfolio = step.Portfolio; IsFaulted = step.IsFaulted; }
        public long EventSequence { get; }
        public DateTimeOffset BarEndTimeUtc { get; }
        public PortfolioSnapshot Portfolio { get; }
        /// <summary>On failure, Portfolio is the last successfully committed valuation, not a fabricated close mark.</summary>
        public bool IsFaulted { get; }
    }
    public sealed class HistoricalRunOrder
    {
        internal HistoricalRunOrder(HistoricalBarPendingOrder order, HistoricalBarOrderResult result) { Order = order; Result = result; }
        public HistoricalBarPendingOrder Order { get; }
        public HistoricalBarOrderResult Result { get; }
    }
    public sealed class HistoricalRunRecord
    {
        public HistoricalRunRecord(HistoricalRunIdentity identity, HistoricalRunStatus status, PortfolioSnapshot portfolio,
            IEnumerable<HistoricalBarStrategyStepResult> steps)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            Portfolio = portfolio ?? throw new ArgumentNullException(nameof(portfolio));
            if (!Enum.IsDefined(typeof(HistoricalRunStatus), status)) throw new ArgumentOutOfRangeException(nameof(status));
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            var copy = steps.ToList();
            if (copy.Any(s => s == null)) throw new ArgumentException("Null step.", nameof(steps));
            copy = copy.OrderBy(s => s.EventSequence).ToList();
            if (copy.Select(s => s.EventSequence).Distinct().Count() != copy.Count) throw new ArgumentException("Duplicate step.", nameof(steps));
            Status = status;
            Decisions = copy.Where(s => s.Decision != null).ToList().AsReadOnly();
            Transactions = copy.Where(s => s.Transaction != null).ToList().AsReadOnly();
            EquityHistory = HistoricalEquityPoint.FromSteps(copy);
            var results = copy.Where(s => s.OrderResult != null).ToDictionary(s => s.OrderResult.Order.OrderId, s => s.OrderResult, StringComparer.Ordinal);
            Orders = copy.Where(s => s.NewPendingOrder != null).Select(s => new HistoricalRunOrder(s.NewPendingOrder,
                results.ContainsKey(s.NewPendingOrder.OrderId) ? results[s.NewPendingOrder.OrderId] : null)).ToList().AsReadOnly();
            var fault = copy.LastOrDefault(s => s.IsFaulted);
            // No exception.ToString()/stack trace: avoid exporting local source paths or ambient diagnostics.
            FaultMessage = fault == null ? null : fault.FailureStage + ": " + fault.FailureReason;
        }
        public int SchemaVersion => Identity.Provenance.SourceKind == HistoricalSourceKind.File ? 1 : 2;
        public HistoricalRunIdentity Identity { get; }
        public HistoricalRunStatus Status { get; }
        public PortfolioSnapshot Portfolio { get; }
        public string FaultMessage { get; }
        /// <summary>All loaded/resampled input Bars, including unpublished future Bars. EquityHistory is the processed prefix.</summary>
        public IReadOnlyList<Bar> Bars => Identity.Data.Bars;
        public IReadOnlyList<HistoricalBarStrategyStepResult> Decisions { get; }
        public IReadOnlyList<HistoricalRunOrder> Orders { get; }
        public IReadOnlyList<HistoricalBarStrategyStepResult> Transactions { get; }
        public IReadOnlyList<HistoricalEquityPoint> EquityHistory { get; }
    }
}
