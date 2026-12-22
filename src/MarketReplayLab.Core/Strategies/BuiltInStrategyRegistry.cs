using System;
using System.Collections.Generic;

namespace MarketReplayLab.Core.Strategies
{
    /// <summary>Explicit built-ins only. No reflection, plugins or external code loading.</summary>
    public sealed class BuiltInStrategyRegistry
    {
        private static readonly IReadOnlyList<StrategyDescriptor> descriptors = Array.AsReadOnly(new[]
        {
            new StrategyDescriptor(BuyAndHoldStrategy.StableId, "Strategy_BuyAndHold_Name"),
            new StrategyDescriptor(SmaCrossoverStrategy.StableId, "Strategy_SmaCrossover_Name")
        });

        public IReadOnlyList<StrategyDescriptor> Descriptors { get { return descriptors; } }

        /// <summary>Creates fresh state using built-in defaults (SMA fast 2, slow 3).</summary>
        public IStrategy Create(string id, string symbol)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            if (StringComparer.Ordinal.Equals(id, BuyAndHoldStrategy.StableId))
                return new BuyAndHoldStrategy(symbol);
            if (StringComparer.Ordinal.Equals(id, SmaCrossoverStrategy.StableId))
                return new SmaCrossoverStrategy(symbol);
            throw new ArgumentException("Unknown built-in strategy ID.", nameof(id));
        }
    }
}
