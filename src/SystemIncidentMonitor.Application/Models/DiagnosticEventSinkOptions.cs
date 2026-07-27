namespace SystemIncidentMonitor.Application.Models;

public sealed record DiagnosticEventSinkOptions
{
    public DiagnosticEventSinkOptions(
        int capacity,
        int maximumBatchSize,
        TimeSpan flushInterval,
        DiagnosticEventSinkFullMode fullMode)
    {
        if (capacity is < 1 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(capacity),
                "Sink capacity must be between 1 and 1,000,000.");
        }

        if (maximumBatchSize is < 1 || maximumBatchSize > capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumBatchSize),
                "Batch size must be positive and cannot exceed capacity.");
        }

        if (flushInterval <= TimeSpan.Zero ||
            flushInterval > TimeSpan.FromMinutes(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(flushInterval),
                "Flush interval must be positive and no longer than one minute.");
        }

        if (!Enum.IsDefined(fullMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(fullMode),
                "The sink full mode is not supported.");
        }

        Capacity = capacity;
        MaximumBatchSize = maximumBatchSize;
        FlushInterval = flushInterval;
        FullMode = fullMode;
    }

    public int Capacity { get; }

    public int MaximumBatchSize { get; }

    public TimeSpan FlushInterval { get; }

    public DiagnosticEventSinkFullMode FullMode { get; }
}
