using MarketReplayLab.Core.Matching;

namespace MarketReplayLab.Core.Portfolios
{
    /// <summary>
    /// Calculates cost for one execution, not one order. Implementations must return a non-null
    /// immutable result and must not reenter or mutate the calling portfolio.
    /// </summary>
    public interface IExecutionCostModel
    {
        ExecutionCost Calculate(OrderExecution execution);
    }
}
