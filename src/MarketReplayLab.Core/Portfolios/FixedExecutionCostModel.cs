using System;
using MarketReplayLab.Core.Matching;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Portfolios
{
    /// <summary>
    /// Charges a fixed fee per execution and an adverse price adjustment per unit.
    /// Partial fills split across executions each incur the full fee. No taxes or rounding policy.
    /// </summary>
    public sealed class FixedExecutionCostModel : IExecutionCostModel
    {
        public FixedExecutionCostModel(decimal feePerExecution, decimal slippagePerUnit)
        {
            if (feePerExecution < 0m) throw new ArgumentOutOfRangeException(nameof(feePerExecution));
            if (slippagePerUnit < 0m) throw new ArgumentOutOfRangeException(nameof(slippagePerUnit));
            FeePerExecution = feePerExecution;
            SlippagePerUnit = slippagePerUnit;
        }

        public decimal FeePerExecution { get; }
        public decimal SlippagePerUnit { get; }

        public ExecutionCost Calculate(OrderExecution execution)
        {
            if (execution == null) throw new ArgumentNullException(nameof(execution));
            decimal effectivePrice;
            switch (execution.Side)
            {
                case OrderSide.Buy:
                    effectivePrice = checked(execution.ExecutionPrice + SlippagePerUnit);
                    break;
                case OrderSide.Sell:
                    effectivePrice = checked(execution.ExecutionPrice - SlippagePerUnit);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(execution), "Unknown execution side.");
            }
            return new ExecutionCost(effectivePrice, FeePerExecution);
        }
    }
}
