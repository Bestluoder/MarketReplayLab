using MarketReplayLab.Core.MarketData;

namespace MarketReplayLab.Core.Strategies
{
    /// <summary>
    /// Synchronous single-symbol signal generation, not execution or position tracking.
    /// The caller must supply only finalized bars (Bar has no completion flag) in
    /// strictly increasing EndTimeUtc order. No wall clock determines completeness.
    /// Pause by stopping calls; serialize calls and Reset. A decision based on a
    /// closed bar must not be filled retroactively on that bar's triggering tick.
    /// </summary>
    public interface IStrategy
    {
        string Id { get; }
        string Symbol { get; }
        StrategyDecision OnBarClosed(Bar bar);
        /// <summary>Clears history and chronological validation; keeps identity and parameters.</summary>
        void Reset();
    }
}
