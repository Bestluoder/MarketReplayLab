using System.Collections.Generic;

namespace MarketReplayLab.Core.MarketData
{
    public interface IMarketDataSource
    {
        IReadOnlyList<MarketTick> Load();
    }
}
