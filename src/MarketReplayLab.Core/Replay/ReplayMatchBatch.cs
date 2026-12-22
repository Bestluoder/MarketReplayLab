using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Matching;

namespace MarketReplayLab.Core.Replay
{
    public sealed class ReplayMatchBatch
    {
        internal ReplayMatchBatch(IReadOnlyList<MarketTick> marketTicks,
            IReadOnlyList<OrderExecution> executions)
        {
            MarketTicks = new List<MarketTick>(marketTicks).AsReadOnly();
            Executions = new List<OrderExecution>(executions).AsReadOnly();
        }

        public IReadOnlyList<MarketTick> MarketTicks { get; }
        public IReadOnlyList<OrderExecution> Executions { get; }
    }
}
