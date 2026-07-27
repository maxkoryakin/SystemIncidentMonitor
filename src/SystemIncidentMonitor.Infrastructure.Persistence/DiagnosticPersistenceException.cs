namespace SystemIncidentMonitor.Infrastructure.Persistence;

public sealed class DiagnosticPersistenceException : Exception
{
    public DiagnosticPersistenceException(
        string errorCode,
        Exception innerException)
        : base("The diagnostic event store is unavailable.", innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}
