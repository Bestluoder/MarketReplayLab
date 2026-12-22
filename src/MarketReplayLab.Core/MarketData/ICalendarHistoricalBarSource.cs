using System.Threading;
using System.Threading.Tasks;

namespace MarketReplayLab.Core.MarketData
{
    // Additive calendar capabilities: existing fixed interfaces and Load(null) calls stay unambiguous.
    public interface ICalendarHistoricalBarSource
    {
        CalendarHistoricalBarDataSet LoadCalendar(CalendarHistoricalBarRequest request, CancellationToken cancellationToken);
    }
    public interface IAsyncCalendarHistoricalBarSource
    {
        Task<CalendarHistoricalBarDataSet> LoadCalendarAsync(CalendarHistoricalBarRequest request, CancellationToken cancellationToken);
    }
}
