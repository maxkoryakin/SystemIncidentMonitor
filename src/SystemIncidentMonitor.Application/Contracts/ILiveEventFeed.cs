using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface ILiveEventFeed
{
    long CurrentRevision { get; }

    LiveEventFeedSnapshot ReadAfter(
        long afterRevision,
        int maximumEventCount);

    ValueTask<long> WaitForChangeAsync(
        long afterRevision,
        CancellationToken cancellationToken);
}
