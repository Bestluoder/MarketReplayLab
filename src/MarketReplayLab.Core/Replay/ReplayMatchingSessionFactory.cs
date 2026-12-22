using System;
using System.Collections.Generic;
using MarketReplayLab.Core.MarketData;
using MarketReplayLab.Core.Orders;

namespace MarketReplayLab.Core.Replay
{
    public sealed class ReplayMatchingSessionFactory
    {
        private readonly IMarketDataSource marketDataSource;

        public ReplayMatchingSessionFactory(IMarketDataSource marketDataSource)
        {
            if (marketDataSource == null)
            {
                throw new ArgumentNullException(nameof(marketDataSource));
            }
            this.marketDataSource = marketDataSource;
        }

        public ReplayMatchingSession Create(IReadOnlyList<LimitOrder> orders)
        {
            IReadOnlyList<MarketTick> ticks = marketDataSource.Load();
            return new ReplayMatchingSession(ticks, orders);
        }
    }
}
