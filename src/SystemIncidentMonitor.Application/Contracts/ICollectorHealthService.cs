using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface ICollectorHealthService
{
    CollectorHealthSnapshot GetSnapshot();

    ValueTask<CollectorHealthSnapshot> WaitForChangeAsync(
        long afterRevision,
        CancellationToken cancellationToken);
}
