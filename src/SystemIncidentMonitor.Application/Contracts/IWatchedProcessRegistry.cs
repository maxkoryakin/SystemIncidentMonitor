using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Application.Contracts;

public interface IWatchedProcessRegistry
{
    WatchedProcessSnapshot GetSnapshot();

    ValueTask<WatchedProcessSnapshot> WaitForChangeAsync(
        long afterRevision,
        CancellationToken cancellationToken);

    bool TryAdd(
        string executableName,
        out string? normalizedExecutableName,
        out string? validationError);

    bool Remove(string executableName);
}
