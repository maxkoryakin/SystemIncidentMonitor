namespace SystemIncidentMonitor.Application.Models;

public sealed record SyntheticCollectorOptions
{
    public SyntheticCollectorOptions(
        TimeSpan? interval = null,
        int eventsPerInterval = 1)
    {
        TimeSpan normalizedInterval =
            interval ?? TimeSpan.FromSeconds(1);

        if (normalizedInterval < TimeSpan.FromMilliseconds(10) ||
            normalizedInterval > TimeSpan.FromMinutes(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(interval),
                "Synthetic interval must be between 10 milliseconds and one minute.");
        }

        if (eventsPerInterval is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(eventsPerInterval),
                "Synthetic events per interval must be between 1 and 100.");
        }

        Interval = normalizedInterval;
        EventsPerInterval = eventsPerInterval;
    }

    public TimeSpan Interval { get; }

    public int EventsPerInterval { get; }
}
