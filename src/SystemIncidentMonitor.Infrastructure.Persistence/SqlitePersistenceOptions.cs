using SystemIncidentMonitor.Application.Models;

namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed record SqlitePersistenceOptions
{
    public const int DefaultSinkCapacity = 8_192;
    public const int DefaultBatchSize = 256;
    public const int DefaultRetentionDeleteBatchSize = 1_000;

    public SqlitePersistenceOptions(
        string databasePath,
        bool startInSessionOnlyMode = false,
        int retryCount = 4,
        TimeSpan? initialRetryDelay = null,
        TimeSpan? maximumRetryDelay = null,
        int retentionDeleteBatchSize =
            DefaultRetentionDeleteBatchSize,
        int sessionEventCapacity = 10_000,
        TimeSpan? sessionMaximumAge = null,
        DiagnosticEventSinkOptions? sinkOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        if (retryCount is < 0 or > 20)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retryCount),
                "Retry count must be between 0 and 20.");
        }

        TimeSpan normalizedInitialDelay =
            initialRetryDelay ?? TimeSpan.FromMilliseconds(50);
        TimeSpan normalizedMaximumDelay =
            maximumRetryDelay ?? TimeSpan.FromSeconds(2);

        if (normalizedInitialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(initialRetryDelay),
                "The initial retry delay must be positive.");
        }

        if (normalizedMaximumDelay < normalizedInitialDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumRetryDelay),
                "The maximum retry delay cannot be shorter than the initial delay.");
        }

        if (retentionDeleteBatchSize is < 1 or > 100_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retentionDeleteBatchSize),
                "The retention delete batch size must be between 1 and 100,000.");
        }

        if (sessionEventCapacity is < 1 or > 1_000_000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionEventCapacity),
                "Session capacity must be between 1 and 1,000,000.");
        }

        TimeSpan normalizedSessionAge =
            sessionMaximumAge ?? TimeSpan.FromHours(1);

        if (normalizedSessionAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(sessionMaximumAge),
                "Session maximum age must be positive.");
        }

        DatabasePath = Path.GetFullPath(databasePath);
        StartInSessionOnlyMode = startInSessionOnlyMode;
        RetryCount = retryCount;
        InitialRetryDelay = normalizedInitialDelay;
        MaximumRetryDelay = normalizedMaximumDelay;
        RetentionDeleteBatchSize = retentionDeleteBatchSize;
        SessionEventCapacity = sessionEventCapacity;
        SessionMaximumAge = normalizedSessionAge;
        SinkOptions = sinkOptions ?? new DiagnosticEventSinkOptions(
            DefaultSinkCapacity,
            DefaultBatchSize,
            TimeSpan.FromMilliseconds(100),
            DiagnosticEventSinkFullMode.Wait);
    }

    public string DatabasePath { get; }

    public bool StartInSessionOnlyMode { get; }

    public int RetryCount { get; }

    public TimeSpan InitialRetryDelay { get; }

    public TimeSpan MaximumRetryDelay { get; }

    public int RetentionDeleteBatchSize { get; }

    public int SessionEventCapacity { get; }

    public TimeSpan SessionMaximumAge { get; }

    public DiagnosticEventSinkOptions SinkOptions { get; }
}
