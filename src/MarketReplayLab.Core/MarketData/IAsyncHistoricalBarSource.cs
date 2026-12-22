using System;
using System.Threading;
using System.Threading.Tasks;

namespace MarketReplayLab.Core.MarketData
{
    /// <summary>Network-capable boundary; does not change the synchronous CSV contract.</summary>
    public interface IAsyncHistoricalBarSource
    {
        Task<HistoricalBarDownload> LoadAsync(HistoricalBarRequest request, CancellationToken cancellationToken);
    }

    /// <summary>Immutable dataset plus explicit provider-defined volume units; not file provenance.</summary>
    public sealed class HistoricalBarDownload
    {
        public HistoricalBarDownload(HistoricalBarDataSet dataSet, string volumeUnit)
        {
            if (dataSet == null) throw new ArgumentNullException(nameof(dataSet));
            if (string.IsNullOrWhiteSpace(volumeUnit)) throw new ArgumentException("Volume unit is required.", nameof(volumeUnit));
            DataSet = dataSet;
            VolumeUnit = volumeUnit;
        }
        public HistoricalBarDataSet DataSet { get; }
        public string VolumeUnit { get; }
    }
}
