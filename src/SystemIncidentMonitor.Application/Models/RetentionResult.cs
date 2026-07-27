namespace SystemIncidentMonitor.Application.Models;

public sealed record RetentionResult
{
    public RetentionResult(
        long deletedEventCount,
        long databaseBytesBefore,
        long databaseBytesAfter)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deletedEventCount);
        ArgumentOutOfRangeException.ThrowIfNegative(databaseBytesBefore);
        ArgumentOutOfRangeException.ThrowIfNegative(databaseBytesAfter);

        DeletedEventCount = deletedEventCount;
        DatabaseBytesBefore = databaseBytesBefore;
        DatabaseBytesAfter = databaseBytesAfter;
    }

    public long DeletedEventCount { get; }

    public long DatabaseBytesBefore { get; }

    public long DatabaseBytesAfter { get; }
}
