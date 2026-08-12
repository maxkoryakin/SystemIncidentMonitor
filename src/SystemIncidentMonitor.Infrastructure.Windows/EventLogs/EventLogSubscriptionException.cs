namespace SystemIncidentMonitor.Infrastructure.Windows.EventLogs;

public sealed class EventLogSubscriptionException : Exception
{
    public EventLogSubscriptionException(
        EventLogSubscriptionFailure failure,
        Exception? innerException = null)
        : base(
            CreateMessage(failure),
            innerException)
    {
        Failure = failure;
    }

    public EventLogSubscriptionFailure Failure { get; }

    private static string CreateMessage(
        EventLogSubscriptionFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return "The Windows Event Log subscription is unavailable. " +
            $"Reason code: {failure.ReasonCode}.";
    }
}
