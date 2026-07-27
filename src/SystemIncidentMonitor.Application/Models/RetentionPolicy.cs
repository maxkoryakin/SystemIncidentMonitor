namespace SystemIncidentMonitor.Application.Models;

public sealed record RetentionPolicy
{
    public RetentionPolicy(
        TimeSpan? maximumAge,
        long? maximumDatabaseBytes)
    {
        if (maximumAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumAge),
                "Maximum age must be positive when supplied.");
        }

        if (maximumDatabaseBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumDatabaseBytes),
                "Maximum database size must be positive when supplied.");
        }

        if (maximumAge is null && maximumDatabaseBytes is null)
        {
            throw new ArgumentException(
                "At least one retention limit is required.");
        }

        MaximumAge = maximumAge;
        MaximumDatabaseBytes = maximumDatabaseBytes;
    }

    public TimeSpan? MaximumAge { get; }

    public long? MaximumDatabaseBytes { get; }
}
