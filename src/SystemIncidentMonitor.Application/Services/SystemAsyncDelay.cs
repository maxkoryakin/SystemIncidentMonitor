using SystemIncidentMonitor.Application.Contracts;

namespace SystemIncidentMonitor.Application.Services;

public sealed class SystemAsyncDelay : IAsyncDelay
{
    public ValueTask DelayAsync(
        TimeSpan delay,
        CancellationToken cancellationToken) =>
        new(Task.Delay(delay, cancellationToken));
}
