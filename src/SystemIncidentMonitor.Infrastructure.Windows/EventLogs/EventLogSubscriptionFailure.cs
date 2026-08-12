namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed record EventLogSubscriptionFailure
{
    public EventLogSubscriptionFailure(
        string reasonCode,
        string sanitizedDescription,
        bool retryable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(
            sanitizedDescription);

        ReasonCode = reasonCode;
        SanitizedDescription = sanitizedDescription;
        Retryable = retryable;
    }

    public string ReasonCode { get; }

    public string SanitizedDescription { get; }

    public bool Retryable { get; }
}
