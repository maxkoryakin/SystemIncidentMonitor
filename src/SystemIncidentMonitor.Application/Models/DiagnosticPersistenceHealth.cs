namespace SystemIncidentMonitor.Application.Models;

public sealed record DiagnosticPersistenceHealth
{
    public DiagnosticPersistenceHealth(
        PersistenceMode mode,
        bool isInitialized,
        string? lastErrorCode,
        DateTimeOffset? lastFailureUtc,
        long fallbackActivationCount)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(
            fallbackActivationCount);

        Mode = mode;
        IsInitialized = isInitialized;
        LastErrorCode = lastErrorCode;
        LastFailureUtc = lastFailureUtc?.ToUniversalTime();
        FallbackActivationCount = fallbackActivationCount;
    }

    public PersistenceMode Mode { get; }

    public bool IsInitialized { get; }

    public string? LastErrorCode { get; }

    public DateTimeOffset? LastFailureUtc { get; }

    public long FallbackActivationCount { get; }
}
