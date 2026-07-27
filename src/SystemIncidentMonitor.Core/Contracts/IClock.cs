namespace SystemIncidentMonitor.Core.Contracts;

public interface IClock
{
    DateTimeOffset UtcNow { get; }

    DateTimeOffset ToLocalTime(DateTimeOffset timestampUtc);
}
