namespace SystemIncidentMonitor.Core.Models;

public sealed record CollectorHealth
{
    public CollectorHealth(
        string collectorId,
        CollectorStatus status,
        DateTimeOffset statusChangedUtc,
        bool requiresAdministrator,
        DateTimeOffset? lastEventUtc = null,
        string? errorCode = null,
        string? sanitizedError = null,
        int retryAttempt = 0,
        DateTimeOffset? nextRetryUtc = null,
        long droppedEventCount = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collectorId);
        ArgumentOutOfRangeException.ThrowIfNegative(retryAttempt);
        ArgumentOutOfRangeException.ThrowIfNegative(droppedEventCount);

        CollectorId = collectorId;
        Status = status;
        StatusChangedUtc = statusChangedUtc.ToUniversalTime();
        RequiresAdministrator = requiresAdministrator;
        LastEventUtc = lastEventUtc?.ToUniversalTime();
        ErrorCode = NormalizeOptional(errorCode);
        SanitizedError = NormalizeOptional(sanitizedError);
        RetryAttempt = retryAttempt;
        NextRetryUtc = nextRetryUtc?.ToUniversalTime();
        DroppedEventCount = droppedEventCount;
    }

    public string CollectorId { get; }

    public CollectorStatus Status { get; }

    public DateTimeOffset StatusChangedUtc { get; }

    public bool RequiresAdministrator { get; }

    public DateTimeOffset? LastEventUtc { get; }

    public string? ErrorCode { get; }

    public string? SanitizedError { get; }

    public int RetryAttempt { get; }

    public DateTimeOffset? NextRetryUtc { get; }

    public long DroppedEventCount { get; }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
