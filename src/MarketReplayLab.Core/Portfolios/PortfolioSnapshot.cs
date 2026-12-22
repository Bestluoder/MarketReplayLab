namespace MarketReplayLab.Core.Portfolios
{
    /// <summary>Immutable account valuation; costs include slippage in prices, fees separately.</summary>
    public sealed class PortfolioSnapshot
    {
        internal PortfolioSnapshot(decimal initialCash, decimal cash, long positionQuantity,
            decimal averageEntryPrice, decimal? lastMarketPrice, decimal realizedPnlGross, decimal totalFees)
        {
            InitialCash = initialCash;
            Cash = cash;
            PositionQuantity = positionQuantity;
            AverageEntryPrice = averageEntryPrice;
            LastMarketPrice = lastMarketPrice;
            RealizedPnlGross = realizedPnlGross;
            TotalFees = totalFees;
            checked
            {
                MarketValue = positionQuantity == 0L ? 0m : lastMarketPrice.Value * positionQuantity;
                UnrealizedPnl = positionQuantity == 0L ? 0m
                    : (lastMarketPrice.Value - averageEntryPrice) * positionQuantity;
                NetPnl = realizedPnlGross + UnrealizedPnl - totalFees;
                Equity = cash + MarketValue;
            }
        }

        public decimal InitialCash { get; }
        public decimal Cash { get; }
        public long PositionQuantity { get; }
        public decimal AverageEntryPrice { get; }
        /// <summary>Null until the first accepted execution or market tick; always excludes slippage.</summary>
        public decimal? LastMarketPrice { get; }
        public decimal MarketValue { get; }
        public decimal RealizedPnlGross { get; }
        public decimal UnrealizedPnl { get; }
        public decimal TotalFees { get; }
        public decimal NetPnl { get; }
        public decimal Equity { get; }
    }
}
