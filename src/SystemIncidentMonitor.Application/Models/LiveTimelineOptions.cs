namespace SystemIncidentMonitor.Application.Models;

public sealed record LiveTimelineOptions
{
    public const int DefaultFeedCapacity = 2_000;
    public const int DefaultVisibleCapacity = 1_000;
    public const int DefaultReadBatchSize = 100;

    public LiveTimelineOptions(
        int feedCapacity = DefaultFeedCapacity,
        int visibleCapacity = DefaultVisibleCapacity,
        int readBatchSize = DefaultReadBatchSize,
        DiagnosticEventSinkOptions? sinkOptions = null)
    {
        if (feedCapacity is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(feedCapacity),
                "Feed capacity must be between 1 and 100,000.");
        }

        if (visibleCapacity < 1 ||
            visibleCapacity > feedCapacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(visibleCapacity),
                "Visible capacity must be positive and cannot exceed feed capacity.");
        }

        if (readBatchSize < 1 ||
            readBatchSize > visibleCapacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(readBatchSize),
                "Read batch size must be positive and cannot exceed visible capacity.");
        }

        FeedCapacity = feedCapacity;
        VisibleCapacity = visibleCapacity;
        ReadBatchSize = readBatchSize;
        SinkOptions = sinkOptions ?? new DiagnosticEventSinkOptions(
            capacity: 2_048,
            maximumBatchSize: readBatchSize,
            flushInterval: TimeSpan.FromMilliseconds(100),
            DiagnosticEventSinkFullMode.DropOldest);
    }

    public int FeedCapacity { get; }

    public int VisibleCapacity { get; }

    public int ReadBatchSize { get; }

    public DiagnosticEventSinkOptions SinkOptions { get; }
}
