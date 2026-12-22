using System;

namespace MarketReplayLab.Core.Portfolios
{
    public sealed class ExecutionCost
    {
        public ExecutionCost(decimal effectivePrice, decimal fee)
        {
            if (effectivePrice <= 0m) throw new ArgumentOutOfRangeException(nameof(effectivePrice));
            if (fee < 0m) throw new ArgumentOutOfRangeException(nameof(fee));
            EffectivePrice = effectivePrice;
            Fee = fee;
        }

        public decimal EffectivePrice { get; }
        public decimal Fee { get; }
    }
}
