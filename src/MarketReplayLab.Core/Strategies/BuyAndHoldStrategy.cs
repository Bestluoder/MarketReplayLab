using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Strategies
{
    /// <summary>One entry signal per history, for workflow validation, not a profit claim.</summary>
    public sealed class BuyAndHoldStrategy : IStrategy
    {
        internal const string StableId = "buy-and-hold";
        private readonly StrategyInputState input;

        public BuyAndHoldStrategy(string symbol) { input = new StrategyInputState(symbol); }

        public string Id { get { return StableId; } }
        public string Symbol { get { return input.Symbol; } }

        public StrategyDecision OnBarClosed(Bar bar)
        {
            input.Validate(bar);
            bool hadPriorBar = input.HasHistory;
            var evidence = new StrategyDecisionEvidence(
                hadPriorBar ? "entry-already-signalled" : "first-completed-bar",
                !hadPriorBar, null, new BuyAndHoldDecisionContext(hadPriorBar), null);
            var decision = new StrategyDecision(Id, bar,
                hadPriorBar ? StrategyDecisionKind.Hold : StrategyDecisionKind.EnterLong, evidence);
            input.Commit(bar);
            return decision;
        }

        public void Reset() { input.Reset(); }
    }
}
