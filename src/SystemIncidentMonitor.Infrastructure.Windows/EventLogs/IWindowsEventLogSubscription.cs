namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public interface IWindowsEventLogSubscription :
    IAsyncDisposable
{
    int ActiveWatcherCount { get; }

    long RejectedCallbackCount { get; }

    Task StartAsync(
        Action<IWindowsEventLogRecord> publish,
        CancellationToken cancellationToken);

    Task<EventLogSubscriptionFailure> WaitForFailureAsync(
        CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);
}
