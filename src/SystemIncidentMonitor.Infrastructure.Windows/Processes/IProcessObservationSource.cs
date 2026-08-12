namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public interface IProcessObservationSource : IAsyncDisposable
{
    int ActiveWatcherCount { get; }

    Task StartAsync(
        IReadOnlyCollection<string> executableNames,
        Action<RawProcessObservation> publish,
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
