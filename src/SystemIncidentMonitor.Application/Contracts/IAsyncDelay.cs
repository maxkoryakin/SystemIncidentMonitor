namespace SystemIncidentMonitor.Application.Contracts;

public interface IAsyncDelay
{
    ValueTask DelayAsync(
        TimeSpan delay,
        CancellationToken cancellationToken);
}
