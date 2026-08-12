namespace SystemIncidentMonitor.Application.Models;

public sealed record WatchedProcessRegistryOptions
{
    public WatchedProcessRegistryOptions(
        IReadOnlyList<string>? initialExecutableNames = null,
        int maximumWatchedProcesses = 32)
    {
        if (maximumWatchedProcesses is < 1 or > 256)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumWatchedProcesses),
                "The watched-process limit must be between 1 and 256.");
        }

        InitialExecutableNames = Array.AsReadOnly(
            initialExecutableNames?.ToArray() ?? []);
        MaximumWatchedProcesses = maximumWatchedProcesses;
    }

    public IReadOnlyList<string> InitialExecutableNames { get; }

    public int MaximumWatchedProcesses { get; }
}
