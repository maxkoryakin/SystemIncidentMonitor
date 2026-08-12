namespace SystemIncidentMonitor.Infrastructure.Windows.Processes;

public sealed record ProcessCollectorOptions
{
    public ProcessCollectorOptions(
        int rawEventCapacity = 1_024,
        TimeSpan? pollingInterval = null,
        TimeSpan? responsivenessInterval = null,
        TimeSpan? responsivenessTimeout = null,
        int restartLoopThreshold = 3,
        TimeSpan? restartLoopWindow = null,
        TimeSpan? stopTimeout = null,
        int maximumTrackedInstances = 4_096)
    {
        if (rawEventCapacity is < 1 or > 65_536)
        {
            throw new ArgumentOutOfRangeException(nameof(rawEventCapacity));
        }

        if (maximumTrackedInstances is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumTrackedInstances));
        }

        PollingInterval = pollingInterval ?? TimeSpan.FromSeconds(1);
        ResponsivenessInterval =
            responsivenessInterval ?? TimeSpan.FromSeconds(5);
        ResponsivenessTimeout =
            responsivenessTimeout ?? TimeSpan.FromMilliseconds(75);
        RestartLoopWindow =
            restartLoopWindow ?? TimeSpan.FromSeconds(30);
        StopTimeout = stopTimeout ?? TimeSpan.FromSeconds(5);

        if (PollingInterval < TimeSpan.FromMilliseconds(250) ||
            PollingInterval > TimeSpan.FromMinutes(1) ||
            ResponsivenessInterval < PollingInterval ||
            ResponsivenessInterval > TimeSpan.FromMinutes(5) ||
            ResponsivenessTimeout < TimeSpan.FromMilliseconds(10) ||
            ResponsivenessTimeout > TimeSpan.FromSeconds(1) ||
            restartLoopThreshold is < 2 or > 20 ||
            RestartLoopWindow < TimeSpan.FromSeconds(2) ||
            RestartLoopWindow > TimeSpan.FromMinutes(10) ||
            StopTimeout < TimeSpan.FromMilliseconds(100) ||
            StopTimeout > TimeSpan.FromSeconds(30))
        {
            throw new ArgumentOutOfRangeException(
                nameof(pollingInterval),
                "One or more process collector timing values are outside their supported bounds.");
        }

        RawEventCapacity = rawEventCapacity;
        RestartLoopThreshold = restartLoopThreshold;
        MaximumTrackedInstances = maximumTrackedInstances;
    }

    public int RawEventCapacity { get; }

    public TimeSpan PollingInterval { get; }

    public TimeSpan ResponsivenessInterval { get; }

    public TimeSpan ResponsivenessTimeout { get; }

    public int RestartLoopThreshold { get; }

    public TimeSpan RestartLoopWindow { get; }

    public TimeSpan StopTimeout { get; }

    public int MaximumTrackedInstances { get; }
}
