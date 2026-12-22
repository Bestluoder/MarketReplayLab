namespace MarketReplayLab.Core.MarketData
{
    /// <summary>
    /// Synchronous provider boundary for a validated, filtered and resampled dataset.
    /// Providers supply their base interval and load time to BarResampler; errors return no partial dataset.
    /// No filesystem, network, UI or exchange dependency is part of this contract.
    /// </summary>
    public interface IHistoricalBarSource
    {
        HistoricalBarDataSet Load(HistoricalBarRequest request);
    }
}
