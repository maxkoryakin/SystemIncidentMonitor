namespace SystemIncidentMonitor.Application.Models;

public sealed record CollectorSupervisorOptions
{
    public CollectorSupervisorOptions(
        int maximumRetryAttempts = 3,
        TimeSpan? initialRetryDelay = null,
        TimeSpan? maximumRetryDelay = null,
        double retryJitterRatio = 0.2,
        TimeSpan? shutdownTimeout = null)
    {
        TimeSpan initialDelay =
            initialRetryDelay ?? TimeSpan.FromMilliseconds(250);
        TimeSpan maximumDelay =
            maximumRetryDelay ?? TimeSpan.FromSeconds(5);
        TimeSpan stopTimeout =
            shutdownTimeout ?? TimeSpan.FromSeconds(5);

        if (maximumRetryAttempts is < 0 or > 20)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumRetryAttempts),
                "Maximum retry attempts must be between 0 and 20.");
        }

        if (initialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(initialRetryDelay),
                "The initial retry delay must be positive.");
        }

        if (maximumDelay < initialDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumRetryDelay),
                "The maximum retry delay cannot be shorter than the initial delay.");
        }

        if (retryJitterRatio is < 0 or > 0.5)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retryJitterRatio),
                "Retry jitter must be between 0 and 0.5.");
        }

        if (stopTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(shutdownTimeout),
                "The shutdown timeout must be positive.");
        }

        MaximumRetryAttempts = maximumRetryAttempts;
        InitialRetryDelay = initialDelay;
        MaximumRetryDelay = maximumDelay;
        RetryJitterRatio = retryJitterRatio;
        ShutdownTimeout = stopTimeout;
    }

    public int MaximumRetryAttempts { get; }

    public TimeSpan InitialRetryDelay { get; }

    public TimeSpan MaximumRetryDelay { get; }

    public double RetryJitterRatio { get; }

    public TimeSpan ShutdownTimeout { get; }
}
