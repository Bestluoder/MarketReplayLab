using System;
using System.Collections.Generic;
using System.Threading;
using MarketReplayLab.Core.Portfolios;
using MarketReplayLab.Core.Replay;
using MarketReplayLab.Core.Strategies;

namespace MarketReplayLab.Core.Runs
{
    /// <summary>
    /// Synchronous, sequential built-in comparison; no shared strategy/account/coordinator state.
    /// Uses next-observed-Bar Open execution and close valuation unchanged. No forced liquidation,
    /// cash reservation, execution deduplication, parameter search, ranking or performance forecast.
    /// Dataset provenance is retained but is not required to simulate validated in-memory Bars.
    /// </summary>
    public sealed class HistoricalStrategyComparisonRunner
    {
        private readonly Action<string, string> checkpoint;
        public HistoricalStrategyComparisonRunner() { }
        // Deterministic test observer only; no strategy/plugin injection or public progress protocol.
        internal HistoricalStrategyComparisonRunner(Action<string, string> checkpoint) { this.checkpoint = checkpoint; }

        public IReadOnlyList<HistoricalStrategyComparisonResult> Run(HistoricalStrategyComparisonRequest request)
            => Run(request, CancellationToken.None);

        /// <summary>
        /// Cooperative cancellation at candidate/Bar boundaries and around performance calculation.
        /// No partial result collection is returned. Does not interrupt a strategy/booking/calculation
        /// already on the stack or roll back local work; the whole comparison is discarded on cancellation.
        /// </summary>
        public IReadOnlyList<HistoricalStrategyComparisonResult> Run(HistoricalStrategyComparisonRequest request, CancellationToken cancellationToken)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            cancellationToken.ThrowIfCancellationRequested();
            var results = new List<HistoricalStrategyComparisonResult>();
            var registry = new BuiltInStrategyRegistry();
            foreach (string id in request.StrategyIds)
            {
                Check(cancellationToken, id, "CandidateStarting");
                results.Add(RunCandidate(request, id, registry, cancellationToken));
                Check(cancellationToken, id, "CandidateCompleted");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return results.AsReadOnly();
        }

        private HistoricalStrategyComparisonResult RunCandidate(HistoricalStrategyComparisonRequest request,
            string id, BuiltInStrategyRegistry registry, CancellationToken cancellationToken)
        {
            var portfolio = new LongOnlyPortfolio(request.Symbol, request.InitialCash,
                new FixedExecutionCostModel(request.FeePerExecution, request.SlippagePerUnit));
            var steps = new List<HistoricalBarStrategyStepResult>();
            HistoricalBarStrategyCoordinator coordinator = null;
            string stage = "Initialize", failureStage = null, errorMessage = null;
            try
            {
                coordinator = new HistoricalBarStrategyCoordinator(
                    new HistoricalBarStrategySettings(request.Symbol, request.FixedOrderQuantity),
                    registry.Create(id, request.Symbol), portfolio);
                stage = "ProcessBar";
                foreach (var bar in request.Bars)
                {
                    Check(cancellationToken, id, "BeforeBar");
                    steps.Add(coordinator.ProcessBar(bar));
                    Check(cancellationToken, id, "BarProcessed");
                }
                stage = "Complete";
                cancellationToken.ThrowIfCancellationRequested();
                steps.Add(coordinator.Complete());
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // A coordinator fault already committed evidence; do not retry, finish or claim rollback.
                var failed = coordinator?.LastStepResult;
                if (failed != null && failed.IsFaulted && !steps.Contains(failed)) steps.Add(failed);
                failureStage = failed?.FailureStage ?? stage;
                errorMessage = failed?.FailureReason ?? error.Message;
            }
            Check(cancellationToken, id, "BeforePerformance");
            HistoricalPerformance performance = null;
            try { performance = HistoricalPerformanceCalculator.FromSteps(request.InitialCash, steps); }
            catch (Exception error)
            {
                // A metric overflow/error is local to this candidate too; retain raw account/steps.
                if (failureStage == null) failureStage = "Performance";
                errorMessage = (errorMessage == null ? "" : errorMessage + " | ") + "Performance: " + error.Message;
            }
            Check(cancellationToken, id, "AfterPerformance");
            return new HistoricalStrategyComparisonResult(request, id, steps,
                coordinator == null ? (IEnumerable<HistoricalBarOrderResult>)new HistoricalBarOrderResult[0] : coordinator.OrderResults,
                portfolio.Transactions, portfolio.Snapshot, performance, failureStage, errorMessage);
        }

        private void Check(CancellationToken token, string id, string stage)
        {
            token.ThrowIfCancellationRequested();
            checkpoint?.Invoke(id, stage);
            token.ThrowIfCancellationRequested();
        }
    }
}
